"""Read one Codex Desktop thread on demand. The wire format contains usage only."""
import json
import os
import re
import sys
from collections import Counter
from pathlib import Path

SCRIPTS = Path(__file__).resolve().parents[1] / "scripts"
sys.path.insert(0, str(SCRIPTS))
import usage_core as tu
from rollout_reader import READ_ERRORS, accounting_lines, read_line

HOME = Path(os.environ.get("CODEX_HOME") or Path.home() / ".codex")
RATES = tu.load_pricing_catalog(env={})
UUID = re.compile(tu._UUID_RE_TEXT)
KIND = re.compile(rb'"type"\s*:\s*"([^"]+)"')
ORDINAL = re.compile(rb'"ordinal"\s*:\s*(\d+)')
REQUESTS = {x.strip('"').encode() for x in tu._REQUEST_MARKERS}
FIELDS = dict(tokens="total_tokens", fresh="input_tokens", read="cache_read_tokens",
              write="cache_creation_tokens", output="output_tokens", reasoning="thinking_tokens",
              calls="calls", unpriced="unpriced_calls")


def _file_id(path):
    plain = path.with_suffix("") if path.suffix == ".zst" else path
    # Some imported rollouts append a second UUID after the thread ID.
    name, sep, extra = plain.stem.rpartition("_")
    if plain.suffix == ".jsonl" and sep and UUID.fullmatch(extra):
        plain = plain.with_name(name + ".jsonl")
    return tu._rollout_thread_id(plain)


def _thread_file(home, filename, ident):
    """Accept only an exact UUID under a local Codex session directory."""
    # Windows records both C:\... and \\?\C:\... . Normalize *drive paths*
    # before the existing containment check. Do not rewrite device or UNC names.
    if re.match(r"^\\\\\?\\[A-Za-z]:\\", filename):
        filename = filename[4:]
    root = home / "sessions"
    path = tu._resolve_within(Path(filename), root)
    if not path:
        root = home / "archived_sessions"
        path = tu._resolve_within(Path(filename), root)
    if not path or _file_id(path) != ident:
        return None

    def matching(candidate):
        if not candidate.is_file() or candidate.is_symlink():
            return None
        resolved = tu._resolve_within(candidate, root)
        if not resolved:
            return None
        return resolved if _file_id(resolved) == ident else None

    if path.is_file():
        return matching(path)
    # Codex may compress a closed session without updating its database path.
    alternate = path.with_suffix("") if path.suffix == ".zst" else path.with_suffix(".jsonl.zst")
    if alternate.is_file():
        return matching(alternate)
    # An imported thread may also move to a new date folder. Never guess by
    # title or recency when a user has a particular thread open.
    hits = [p for p in root.rglob("rollout-*-" + ident + ".jsonl*") if matching(p)]
    return matching(hits[0]) if len(hits) == 1 else None


class Usage:
    def __init__(self, path):
        self.path = path
        self.offset = 0
        self.identity = None
        self.start = self.model = self.context = self.capacity = None
        self.ctx_fresh = self.ctx_read = self.ctx_output = None
        self.compactions = []
        self.compaction_ids = set()
        self.fraction = self.pending = None
        self.n_first = self.ms_first = 0
        self.modern = False
        self.last_total = None
        self.seen = set()
        self.sums = Counter()
        self.rows = []

    def _compacted(self, header):
        # The replacement history may be huge. Read only the outer marker.
        if not KIND.search(header):
            return
        stamp = tu._parse_iso_timestamp(tu._line_timestamp(header.decode("utf-8", "ignore")))
        ordinal = ORDINAL.search(header)
        key = (stamp, ordinal[1] if ordinal else None)
        if not stamp or key in self.compaction_ids:
            return
        self.compaction_ids.add(key)
        self.pending = dict(at=stamp.astimezone().strftime("%Y-%m-%d %H:%M:%S"),
                            before=self.fraction, after=None)
        self.compactions.append(self.pending)
        self.fraction = None  # Two markers without a count cannot share a measurement.

    def consume(self, raw):
        # Skip chat, tool results and images without JSON decoding them.
        prefix = raw[:512]
        types = KIND.findall(prefix)
        if not types:
            return
        if types[0] == b"compacted":
            self._compacted(prefix.partition(b'"payload"')[0])
            return
        if types[0] in (b'event_msg', b'response_item') and len(types) > 1 and types[1] in REQUESTS:
            self.start = tu._line_timestamp(prefix.decode("utf-8", "ignore")) or self.start
            return
        if types[0] not in (b"token_usage_record", b"turn_context") and not (
                types[0] == b"event_msg" and len(types) > 1 and types[1] in (b"token_count", b"task_complete")):
            return
        try:
            obj = json.loads(raw)
        except (ValueError, UnicodeError):
            return
        p = obj.get("payload") or {}
        stamp = obj.get("timestamp")
        if obj["type"] == "turn_context":
            self.model = p.get("model") or self.model
            return
        if p.get("type") == "task_complete":
            first = tu._safe_int(p.get("time_to_first_token_ms"))
            if first is not None and first >= 0:
                self.n_first += 1
                self.ms_first += first
            return
        if obj["type"] == "token_usage_record":
            usage = p.get("usage")
            if not isinstance(usage, dict):
                return
            if not self.modern:
                # token_count snapshots are a fallback, not additional requests.
                self.rows.clear()
                self.sums.clear()
                self.seen.clear()
                self.modern = True
            key = p.get("response_id") or str(self.offset)
        elif p.get("type") == "token_count":
            info = p.get("info") or {}
            usage = info.get("last_token_usage")
            self.ctx_fresh = self.ctx_read = self.ctx_output = None
            if not isinstance(usage, dict):
                return
            self.context = tu._safe_int(usage.get("total_tokens"))
            self.capacity = tu._safe_int(info.get("model_context_window")) or self.capacity
            # Compaction can reset the window without a new billable call.
            # Use each sample's own limit, even if its input/output split is absent.
            used, limit = usage.get("total_tokens"), info.get("model_context_window")
            if type(used) is int and used >= 0 and type(limit) is int and limit > 0:
                self.fraction = min(used, limit) / limit
                if self.pending is not None:
                    self.pending["after"] = self.fraction
                    self.pending = None
            # The last request describes the context window. Cache writes are
            # part of its non-cached input, unlike the cumulative billing rows.
            inp = usage.get("input_tokens")
            read = usage.get("cached_input_tokens")
            out = usage.get("output_tokens")
            if (all(type(n) is int and n >= 0 for n in (inp, read, out, usage.get("total_tokens")))
                    and read <= inp and inp + out == self.context):
                self.ctx_fresh, self.ctx_read, self.ctx_output = inp - read, read, out
            total = tu._safe_int((info.get("total_token_usage") or {}).get("total_tokens"))
            if self.modern or total is None or total == self.last_total:
                return
            old, self.last_total = self.last_total, total
            if old is not None and total < old:
                return
            key = "legacy:" + str(total)
        else:
            return
        model = p.get("model") or self.model or "unknown"
        item = tu._usage_record(usage, model, (key,), stamp, is_context=True)
        item.update(turn_start=self.start, turn_end=stamp)
        self.rows.append(item)
        self.start = stamp

    def _read_compressed(self):
        st = self.path.stat()
        signature = (st.st_dev, st.st_ino, st.st_size, st.st_mtime_ns)
        if signature == self.identity:
            return
        self.__init__(self.path)
        for line in accounting_lines(self.path, expected_id=_file_id(self.path), on_compacted=self._compacted):
            self.offset += len(line)
            self.consume(line)
        self.identity = signature

    def _read_plain(self):
        with self.path.open("rb") as fh:
            stat = os.fstat(fh.fileno())  # Windows dir entries can lag a file held open by Codex
            # Python 3.14 exposes creation time separately on Windows.
            created = getattr(stat, "st_birthtime_ns", None)
            identity = (stat.st_dev, stat.st_ino, created if created is not None else stat.st_ctime_ns)
            if self.identity != identity or stat.st_size < self.offset:
                self.__init__(self.path)
                self.identity = identity
            fh.seek(self.offset)
            while self.offset < stat.st_size:
                line = read_line(fh)
                if not line.endswith(b"\n"):
                    break  # wait for Codex to finish the last JSON line
                self.offset = fh.tell()
                self.consume(line)

    def update(self):
        if self.path.suffix == ".zst":
            self._read_compressed()
        else:
            self._read_plain()
        if self.rows:
            result = tu._summarize_transcript([{"path": self.path, "records": self.rows}],
                                              self.seen, RATES, env={})
            self.rows.clear()
            totals = result["totals"]
            self.sums.update({k: totals[v] for k, v in FIELDS.items()})
            for rec in result["speed_records"]:
                # Round once at display, regardless of how often the host polls.
                self.sums["cost"] += rec.get("cost_usd") or 0
                self.last_model = rec["model"]
                self.last_time = rec["when"].astimezone().strftime("%H:%M:%S")
                sec = tu.speed_telemetry.record_duration_seconds(rec)
                if sec and rec["output_tokens"] > 0:
                    self.sums["duration"] += round(sec, 2)
                    self.sums["timed"] += rec["output_tokens"]
        s = self.sums
        if not s["calls"]:
            return None
        inputs = s["fresh"] + s["read"] + s["write"]
        return dict({k: s[k] for k in FIELDS}, at=self.last_time,
                    model=tu._strip_control_chars(self.last_model)[:96],
                    used=self.context, capacity=self.capacity,
                    compactions=[row.copy() for row in self.compactions],
                    ctxFresh=self.ctx_fresh, ctxRead=self.ctx_read, ctxOutput=self.ctx_output,
                    hit=round(100*s["read"]/inputs, 2) if inputs else None,
                    cost=round(s["cost"], 6) if s["calls"] > s["unpriced"] else None,
                    duration=round(s["duration"], 2) if s["duration"] else None,
                    tps=round(s["timed"]/s["duration"], 1) if s["duration"] else None,
                    first=round(self.ms_first/1000/self.n_first, 2) if self.n_first else None)


class Meter:
    def __init__(self, home=HOME):
        self.home = home.resolve()
        self.cache = {}

    def query(self, req):
        tid = str(req.get("thread") or "").strip().lower()
        title = str(req.get("title") or "").strip()
        no = {"ok": False}
        if tid and not UUID.fullmatch(tid):
            return no
        # Desktop can open a conversation created from another chat. Only
        # select it by its exact route, never as a title/recent fallback.
        if tid:
            sql = """SELECT id, rollout_path, 0 FROM threads
                     WHERE id=? AND thread_source IN ('user', 'agent_created_thread')"""
            params = (tid,)
        else:
            sql = """SELECT id, rollout_path, (name=? OR title=?) FROM threads
                     WHERE thread_source='user' AND archived=0"""
            params = (title, title)
        sql += """ AND (originator IS NULL OR originator='Codex Desktop')
                   AND coalesce(model, '')!='codex-auto-review'"""
        if not tid:
            sql += " ORDER BY updated_at_ms DESC"
        rows = tu._state_db_query(self.home, sql, params)
        matched = [row for row in rows if title and row[2]]
        source = "id" if tid else "title" if len(matched) == 1 else "recent"
        if source == "title":
            rows = matched
        for ident, filename, _ in rows:
            if not filename or not UUID.fullmatch(ident):
                continue
            try:
                path = _thread_file(self.home, filename, ident.lower())
                if path is None:
                    if tid:
                        return dict(no, state="missing")
                    continue
                usage = self.cache.pop(path, None) or Usage(path)
                result = usage.update()
            except READ_ERRORS:
                if tid:
                    return dict(no, state="error")
                continue
            self.cache[path] = usage
            if len(self.cache) > 5:
                del self.cache[next(iter(self.cache))]
            if result and result["model"] != "codex-auto-review":
                return dict(result, ok=True, thread=ident, source=source)
            if tid and not result:
                return dict(no, state="empty")
        return no


if __name__ == "__main__":
    meter = Meter()
    for line in sys.stdin:
        try:
            reply = json.dumps(meter.query(json.loads(line)), separators=(",", ":"), allow_nan=False)
        except Exception:
            reply = '{"ok":false}'
        try:
            print(reply, flush=True)
        except BrokenPipeError:
            break
