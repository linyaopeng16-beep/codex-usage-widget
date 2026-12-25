"""In-memory usage snapshots for the Windows popup. One refresh per stdin line."""
import json
import os
import subprocess
import sys
from collections import Counter
from datetime import datetime, timedelta
from functools import partial
from pathlib import Path
from types import SimpleNamespace

SCRIPTS = Path(__file__).resolve().parents[1] / "scripts"
sys.path.insert(0, str(SCRIPTS))
import dashboard as dash

# The installed dashboard reader owns its Node launch. Configure only this
# isolated worker's reader, without changing subprocess or dashboard.py on disk.
dash.subprocess = SimpleNamespace(
    PIPE=subprocess.PIPE,
    Popen=partial(subprocess.Popen, stderr=subprocess.DEVNULL,
                  creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0)),
)
MODEL_FIELDS = ("model", "tokens", "calls", "hit", "cost", "unpriced")
TOTAL_FIELDS = ("tokens", "sessions", "messages", "days", "peak", "calls", "hit", "cost", "unpriced")


def signature(path):
    # Directory metadata can be stale for as long as Codex keeps its writer open.
    with path.open("rb", buffering=0) as stream:
        st = os.fstat(stream.fileno())
    return st.st_dev, st.st_ino, st.st_size, st.st_mtime_ns


def compact(tx, catalog):
    # Price each changed file independently. Reconcile shared responses in
    # filename order later, including when a parent rollout is removed or moved.
    priced = dash.tu._summarize_transcript([tx], set(), catalog, env={})
    for day, hour, tid, row in dash.local_rows(priced["speed_records"], tx["thread_id"]):
        metrics = {key: row.get(key) for key in dash.FIELDS.values()}
        metrics["model"] = row["model"]
        yield row["keys"][0], (day, hour, tid, metrics)


def aggregate(files, today):
    dates = [(today - timedelta(days=n)).isoformat() for n in range(181, -1, -1)]
    daily = dict.fromkeys(dates, 0)
    hours = {date: [0] * 24 for date in dates[-30:]}
    seen, rows, messages = set(), [], Counter()
    errors = 0
    for _, records, counts, bad in files:
        errors += bad
        before = len(rows)
        for key, record in records:
            if key in seen:
                continue
            seen.add(key)
            rows.append(record)
            day, hour, _, metrics = record
            if day in daily:
                daily[day] += metrics["total_tokens"]
            if day in hours:
                hours[day][hour] += metrics["total_tokens"]
        if len(rows) != before:
            messages.update(counts)
    periods = {}
    for key, start in (("all", ""), ("30", dates[-30]), ("7", dates[-7])):
        counts = sum(n for day, n in messages.items() if day >= start)
        report = dash.summary((r for r in rows if r[0] >= start), counts)
        result = {name: report[name] for name in TOTAL_FIELDS}
        result["models"] = [{name: m[name] for name in MODEL_FIELDS} for m in report["models"][:30]]
        periods[key] = result
    return dict(today=dates[-1], periods=periods, daily=daily, hours=hours, errors=errors)


class History:
    def __init__(self, home=dash.HOME):
        self.home = home
        self.catalog = dash.tu.load_pricing_catalog(env={})
        self.cache = {}
        self.snapshot = None

    def refresh(self, now=None):
        paths = dash.sources(self.home)
        stamps = {}
        for path in paths:
            try:
                stamps[path] = signature(path)
            except OSError:
                pass
        changed = [p for p in stamps if p not in self.cache or self.cache[p][0] != stamps[p]]
        current = {p: self.cache[p] for p in stamps if p in self.cache}
        stats = Counter()
        previous_bad = 0
        for tx, counts, _ in dash.read_files(changed, stats):
            path = tx["path"]
            bad = stats["bad_lines"] - previous_bad
            previous_bad = stats["bad_lines"]
            current[path] = (stamps[path], list(compact(tx, self.catalog)), counts, bad)
        now = now or datetime.now()
        if (changed or len(current) != len(self.cache) or self.snapshot is None
                or self.snapshot["today"] != now.date().isoformat()):
            self.snapshot = aggregate((current[p] for p in paths if p in current), now.date())
        self.cache = current
        report = dict(self.snapshot, ok=True, stamp=now.strftime("%H:%M"))
        report["errors"] += len(paths) - len(stamps) + stats["errors"]
        if not current and report["errors"]:
            return {"ok": False}
        return report


if __name__ == "__main__":
    history = History()
    for command in sys.stdin:
        try:
            data = history.refresh() if command.strip() == "refresh" else {"ok": False}
            reply = json.dumps(data, separators=(",", ":"), ensure_ascii=True, allow_nan=False)
        except Exception:
            reply = '{"ok":false}'
        try:
            print(reply, flush=True)
        except BrokenPipeError:
            break
