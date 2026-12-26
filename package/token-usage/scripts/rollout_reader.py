"""Bounded-memory accounting input for desktop JSONL and Zstandard archives."""
from compression import zstd
import json
import re

import usage_core as core


READ_ERRORS = (OSError, ValueError, EOFError, zstd.ZstdError)
_CHUNK = 256 * 1024
_TAG = re.compile(rb'"type"\s*:\s*"([^"]+)"')
_ACTION = re.compile(rb'"payload"\s*:\s*\{\s*"type"\s*:\s*"([^"]+)"')
_STAMP = re.compile(rb'"timestamp"\s*:\s*"([0-9T:.+Z-]+)"')
_MESSAGE = re.compile(rb'"role"\s*:\s*"(user|assistant)"')
_START = {s.encode() for s in core._REQUEST_MARKERS}
_NEED_BODY = {b"turn_context", b"session_meta", b"token_usage_record"}


def read_line(stream):
    """Skip large image, message and tool bodies without joining their chunks.

    For the live reader, the presence of a newline must match the source so a
    partial tail can be retried from the same file offset on the next poll.
    """
    first = stream.readline(_CHUNK)
    if len(first) < _CHUNK or first.endswith(b"\n"):
        return first
    head = first[:512]
    tag, action = _TAG.search(head), _ACTION.search(head)
    required = ((tag and tag[1] in _NEED_BODY)
                or (action and action[1] in (b"token_count", b"task_complete")))
    pieces = [first] if required else None
    tail = first
    while len(tail) == _CHUNK and not tail.endswith(b"\n"):
        tail = stream.readline(_CHUNK)
        if pieces is not None:
            pieces.append(tail)
    if pieces is not None:
        return b"".join(pieces)
    return head + (b"\n" if tail.endswith(b"\n") else b"")


def accounting_lines(path, *, expected_id=None, messages=None, turns=None, stats=None, on_meta=None):
    """Yield only accounting events. No extracted file, subprocess or chat text."""
    opener = zstd.open if path.suffix == ".zst" else open
    verified = False
    with opener(path, "rb") as stream:
        while line := read_line(stream):
            head = line[:512]
            tag_match = _TAG.search(head)
            if not tag_match:
                continue
            tag = tag_match[1]
            if tag in (b"event_msg", b"response_item"):
                action_match = _ACTION.search(head)
                if not action_match:
                    continue
                action = action_match[1]
                if action == b"message":
                    if messages is not None and _MESSAGE.search(head.partition(b'"content"')[0]):
                        stamp = _STAMP.search(head)
                        dt = core._parse_iso_timestamp(stamp[1].decode()) if stamp else None
                        if dt:
                            messages[dt.astimezone().date().isoformat()] += 1
                    continue
                if action in _START:
                    stamp = _STAMP.search(head)
                    if stamp:
                        yield (b'{"timestamp":"' + stamp[1] + b'","type":"' + tag +
                               b'","payload":{"type":"' + action + b'"}}\n')
                    continue
                if action not in (b"token_count", b"task_complete"):
                    continue
            elif tag not in _NEED_BODY:
                continue
            try:
                event = json.loads(line)
                payload = event["payload"]
                if not isinstance(payload, dict) or not isinstance(event.get("timestamp"), str):
                    raise ValueError
            except (KeyError, TypeError, ValueError, RecursionError):
                if on_meta is not None and tag == b"session_meta":
                    raise ValueError("Unreadable session owner")
                if stats is not None:
                    stats["bad_lines"] += 1
                continue
            if tag == b"session_meta":
                ident = payload.get("id")
                if expected_id is not None and str(ident).lower() != expected_id:
                    raise ValueError("Session mismatch")
                if on_meta is not None:
                    on_meta(payload)
                verified = True
                event["payload"] = {"id": ident}
            elif tag == b"turn_context":
                event["payload"] = {"model": payload.get("model")}
            elif tag == b"token_usage_record":
                if on_meta is not None and not verified:
                    raise ValueError("Unattributed response")
                event["payload"] = {k: payload.get(k) for k in ("usage", "model", "response_id")}
            elif payload.get("type") == "task_complete":
                first = payload.get("time_to_first_token_ms")
                if turns is not None:
                    turns.append(dict(time=event["timestamp"], metric="turn", ttft=first,
                                      ms=payload.get("duration_ms")))
                    continue
                event["payload"] = {"type": "task_complete", "time_to_first_token_ms": first}
            else:
                event["payload"] = {"type": "token_count", "info": payload.get("info")}
            yield json.dumps(dict(timestamp=event["timestamp"], type=event["type"],
                                  payload=event["payload"]), separators=(",", ":")).encode() + b"\n"
    if expected_id is not None and not verified:
        raise ValueError("Archived session lacks metadata")
