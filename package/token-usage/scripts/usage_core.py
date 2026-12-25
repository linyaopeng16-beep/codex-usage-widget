"""Accounting primitives shared by the local Windows widget and its snapshot view.

The batch input consists of accounting events from rollout_reader.py. The live view
provides already selected counters. Neither path needs a copy of chat text.
"""
import json
import re
import sqlite3
from contextlib import closing
from datetime import datetime, timezone
from pathlib import Path
from types import SimpleNamespace

MAX_TRANSCRIPT_BYTES = 256 << 20  # dashboard's large-file reporting threshold
_UUID_RE_TEXT = "-".join("[a-fA-F0-9]{%d}" % n for n in (8, 4, 4, 4, 12))
_FILENAME = re.compile(rf"rollout-.+-({_UUID_RE_TEXT})(?:_{_UUID_RE_TEXT})?\.jsonl(?:\.zst)?")
_REQUEST_MARKERS = {
    "task_started", "user_message", "function_call_output", "custom_tool_call_output",
    "tool_search_output", "mcp_tool_call_end", "turn_aborted",
}
_TIME = re.compile(r'"timestamp"\s*:\s*"([0-9:T.Z+-]{10,48})"')
_CHARGES = ("input_tokens", "cache_read_tokens", "cache_creation_tokens", "output_tokens")


def _rollout_thread_id(path):
    matched = _FILENAME.fullmatch(path.name)
    return matched[1].lower() if matched else None


def _resolve_within(candidate, root):
    """An absent rollout is allowed here so the live reader can try its compressed sibling."""
    if not candidate.is_absolute() or candidate.drive.casefold() != root.drive.casefold():
        return None
    try:
        if candidate.is_symlink():
            return None
        target = candidate.resolve()
        target.relative_to(root.resolve())
        return target
    except (ValueError, RuntimeError, OSError):
        return None


def _state_db_query(home, sql, params):
    """Use the latest available local state schema without initializing a database."""
    try:
        choices = sorted(home.glob("state_*.sqlite"), key=lambda p: p.stat().st_mtime_ns, reverse=True)
    except OSError:
        return []
    for path in choices:
        db = _resolve_within(path, home)
        if db is None or not db.is_file():
            continue
        try:
            with closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True, timeout=0.3)) as conn:
                conn.execute("PRAGMA query_only=ON")
                conn.execute("PRAGMA trusted_schema=OFF")
                return conn.execute(sql, params).fetchall()
        except sqlite3.Error:
            continue
    return []


def _strip_control_chars(text):
    return "".join(ch for ch in text if ch.isprintable())


def _safe_int(value):
    if isinstance(value, bool) or not isinstance(value, (int, str, float)):
        return None
    try:
        return int(value)
    except (OverflowError, ValueError):
        return None


def _line_timestamp(prefix):
    found = _TIME.search(prefix)
    return found[1] if found else None


def _parse_iso_timestamp(stamp):
    if not isinstance(stamp, str):
        return None
    try:
        parsed = datetime.fromisoformat(stamp.replace("Z", "+00:00"))
    except ValueError:
        return None
    return parsed if parsed.tzinfo else parsed.replace(tzinfo=timezone.utc)


def _elapsed(row):
    start = _parse_iso_timestamp(row.get("turn_start"))
    end = _parse_iso_timestamp(row.get("turn_end"))
    if not start or not end or not row.get("output_tokens"):
        return None
    seconds = (end - start).total_seconds()
    # Ignore simultaneous writes and very long gaps, which can include idle time.
    return seconds if 0.1 <= seconds <= 600 else None


def _throughput(rows):
    seconds = emitted = 0
    for row in rows:
        interval = _elapsed(row)
        if interval:
            seconds += round(interval, 2)
            emitted += row["output_tokens"]
    return {"weighted_avg_tps": round(emitted / seconds, 1) if seconds else None}


speed_telemetry = SimpleNamespace(record_duration_seconds=_elapsed, compute_speed=_throughput)


def load_pricing_catalog(*, env=None):
    """Use only the bundled, editable USD snapshot. No network or key is needed."""
    data = json.loads(Path(__file__).with_name("rates.json").read_text(encoding="utf-8"))
    for table in (data["standard"], data["long"]):
        for prices in table.values():
            if prices[2] is None:
                prices[2] = prices[0] * data["estimated_write_factor_if_null"]
    return data


def _estimate(row, rates):
    # Only strip a dated release suffix. New or custom models stay unpriced.
    key = re.sub(r"-\d{4}-\d{2}-\d{2}$", "", row["model"].casefold())
    prices = rates["standard"].get(key)
    prompt = row["total_tokens"] - row["output_tokens"]
    if prompt > rates["long_above_input_tokens"]:
        prices = rates["long"].get(key, prices)
    if prices is None:
        return None
    return sum(price * row[field] for field, price in zip(_CHARGES, prices)) / 1_000_000


def _usage_record(usage, model, keys, created_at, is_context=True):
    """Convert nested API counts into four non-overlapping billing categories."""
    def count(name):
        return max(0, _safe_int(usage.get(name)) or 0)

    prompt = count("input_tokens")
    generated = count("output_tokens")
    reused = min(count("cached_input_tokens"), prompt)
    charged = prompt - reused
    stored = min(count("cache_write_input_tokens"), charged)
    label = _strip_control_chars(model).strip()[:96] if isinstance(model, str) else ""
    return dict(model=label or "unknown", keys=keys, created_at=created_at,
                total_tokens=prompt + generated, output_tokens=generated,
                input_tokens=charged - stored, cache_creation_tokens=stored, cache_read_tokens=reused,
                thinking_tokens=min(generated, count("reasoning_output_tokens")))


def _read_transcript(path, *, usage_stream, max_bytes):
    """Group the filtered events. A file uses one generation of usage accounting."""
    thread = _rollout_thread_id(path) or path.name
    context = {}
    model = started = cursor = None
    modern, legacy = [], []
    consumed = 0
    for index, line in enumerate(usage_stream):
        consumed += len(line)
        if consumed > max_bytes:
            raise ValueError("Filtered usage stream too large")
        try:
            event = json.loads(line)
        except ValueError:
            continue
        if not isinstance(event, dict) or not isinstance(event.get("payload"), dict):
            continue
        body, tag, time = event["payload"], event.get("type"), event.get("timestamp")
        action = body.get("type")
        if tag == "session_meta":
            if isinstance(body.get("id"), str) and body["id"]:
                thread = body["id"]
        elif tag == "turn_context":
            model = body.get("model") or model
        elif action in _REQUEST_MARKERS:
            started = time
        elif tag == "token_usage_record" and isinstance(body.get("usage"), dict):
            ident = body.get("response_id") or (thread, "row", index)
            record = _usage_record(body["usage"], body.get("model") or model, (ident,), time)
            modern.append(dict(record, turn_start=started, turn_end=time))
            started = time
        elif tag == "event_msg" and action == "token_count":
            info = body.get("info") or {}
            if not isinstance(info, dict) or not isinstance(info.get("last_token_usage"), dict):
                continue
            last = info["last_token_usage"]
            context["used_tokens"] = _safe_int(last.get("total_tokens"))
            context["max_tokens"] = _safe_int(info.get("model_context_window")) or context.get("max_tokens")
            if modern:
                continue
            running = info.get("total_token_usage")
            current = _safe_int(running.get("total_tokens")) if isinstance(running, dict) else None
            if current is None:
                continue
            # A replayed snapshot or a counter reset is not a new response.
            if cursor is None or current > cursor:
                item = _usage_record(last, model, ((thread, "counter", current),), time)
                legacy.append(dict(item, turn_start=started, turn_end=time))
                started = time
            cursor = current
    return dict(path=path, thread_id=thread, meta={"id": thread},
                records=modern or legacy, context=context)


def _summarize_transcript(transcripts, seen, catalog, *, env=None):
    """Charge each completed response once across the supplied files or polling intervals."""
    result = []
    unpriced = 0
    for tx in transcripts:
        for item in tx["records"]:
            identity = item["keys"][0]
            if identity in seen:
                continue
            when = _parse_iso_timestamp(item.get("created_at"))
            if when is None:
                continue
            seen.add(identity)
            usd = _estimate(item, catalog)
            unpriced += int(usd is None)
            result.append(dict(item, when=when, cost_usd=usd, unpriced_calls=int(usd is None)))
    totals = {name: sum(row[name] for row in result)
              for name in (*_CHARGES, "total_tokens", "thinking_tokens")}
    totals.update(calls=len(result), unpriced_calls=unpriced)
    return dict(totals=totals, speed_records=result,
                latest_model=result[-1]["model"] if result else None)
