"""In-memory usage snapshots for the Windows popup. One refresh per stdin line."""
import json
import os
import re
import sys
from collections import Counter
from datetime import datetime, timedelta
from pathlib import Path

SCRIPTS = Path(__file__).resolve().parents[1] / "scripts"
sys.path.insert(0, str(SCRIPTS))
import dashboard as dash

MODEL_FIELDS = ("model", "tokens", "calls", "hit", "cost", "unpriced")
TOTAL_FIELDS = ("tokens", "sessions", "messages", "days", "peak", "calls", "hit", "cost", "unpriced")


PAGE_SIZE = 6
_UNSAFE_TITLE = re.compile(
    r"(?:[A-Za-z]:[\\/]|\\\\|(?:^|\s)/\S|file://|(?:^|\s)~[\\/]|"
    + dash.tu._UUID_RE_TEXT + r"|\b(?:thread|resp|msg)_[a-zA-Z0-9_-]{12,}\b)", re.I)
_DEFAULT_NAMES = {"user": "未命名会话", "review": "自动审查", "agent": "子任务", "other": "其他任务"}


# Keep URLs distinct from drive paths (e.g. the "s:/" in "https://").
_WEB = re.compile(r"https?://[a-z0-9.-]+(?=[/:?#\s]|$)", re.I)
_DRIVE = re.compile(r"[a-z]:[\\/]", re.I)
_SHORT_CAPTION = re.compile(r"[\w \-·，。！？、（）()]{1,40}")
_PRIVATE = re.compile(r"\b(?:sk-|ghp_|github_pat_)[a-z0-9_-]{8,}", re.I)
_SENSITIVE_CAPTION = re.compile(r"(?:[a-z0-9_-]{20,}|\d{8,}|password|secret|api.?key|access.?token|密码|密钥|验证码)", re.I)


def _title(value):
    if not isinstance(value, str):
        return ""
    name = dash.tu._strip_control_chars(" ".join(value.split())).strip()
    if not name or _PRIVATE.search(name):
        return ""
    if _WEB.search(name) and any(c in name for c in "@?#"):
        return ""
    if _UNSAFE_TITLE.search(_WEB.sub("host", name)):
        return ""
    return name[:100]


def _display_name(value):
    """Only redact a path in an explicit name, never a bare file path."""
    name = _title(value)
    if name or not isinstance(value, str) or "://" in value:
        return name
    # Stop at the path, including any spaces in its directory names.
    drive = _DRIVE.search(value)
    if drive and drive.start():
        prefix = _title(value[:drive.start()])
        if prefix and any(c.isalnum() for c in prefix):
            return prefix + " […]"
    return ""


def _metadata(home, groups, targets=None):
    """Resolve the desktop name by ID. No transcript or message body lookup."""
    if not groups:
        return {}
    fields = {row[1] for row in dash.tu._state_db_query(home, "PRAGMA table_info(threads)", ())}
    names, titles, kinds, attachments = {}, {}, {}, {}
    archived = set()
    if "id" in fields:
        def col(key):
            return key if key in fields else "NULL"

        # An unnamed thread's title can be a copy of the initial prompt.
        # Accept only a short, single-line desktop caption when preview agrees.
        title = col("title")
        copied = f"coalesce({title} = {col('first_user_message')},0)"
        confirmed = f"{title} = {col('preview')} AND length({title}) <= 40"
        select = [
            "id", f"substr(nullif({col('name')},{col('first_user_message')}),1,256)",
            f"CASE WHEN NOT {copied} OR ({confirmed}) THEN substr({title},1,256) END",
            copied, col("thread_source"), col("model"), col("archived"),
            f"{title} LIKE '# Files mentioned by the user:%'",
            f"substr({title},1,2048) LIKE '%Image attachment: true%'",
        ]
        sql = "SELECT " + ",".join(select) + " FROM threads"
        for tid, name, title, duplicate, source, model, hidden, files, image in dash.tu._state_db_query(home, sql, ()):
            if tid not in groups:
                continue
            # Only desktop-indexed threads can be opened, never a filename fallback.
            if (targets is not None and isinstance(tid, str) and re.fullmatch(dash.tu._UUID_RE_TEXT, tid)
                    and tid != "00000000-0000-0000-0000-000000000000"):
                targets.add(tid)
            names[tid] = _display_name(name)
            if hidden == 1:
                archived.add(tid)
            if files:
                attachments[tid] = "图片附件" if image else "文件附件"
            elif not duplicate or (isinstance(title, str) and _SHORT_CAPTION.fullmatch(title)
                                   and not _SENSITIVE_CAPTION.search(title)):
                titles[tid] = _title(title)
            if model == "codex-auto-review" or source in ("review", "guardian", "auto_review"):
                kinds[tid] = "review"
            elif source in ("agent", "subagent"):
                kinds[tid] = "agent"
            elif source in ("automation", "exec", "internal"):
                kinds[tid] = "other"
    missing = {tid for tid in groups if not names.get(tid)}
    if missing:
        index = dash.tu._resolve_within(home / "session_index.jsonl", home)
        if index is not None:
            try:
                with index.open("rb") as f:
                    for raw in f:
                        try:
                            item = json.loads(raw)
                        except (ValueError, RecursionError):
                            continue
                        tid = item.get("id") if isinstance(item, dict) else None
                        if isinstance(tid, str) and tid in missing:
                            names[tid] = _display_name(item.get("thread_name"))
            except OSError:
                pass
    fallback = Counter()
    labels = {}
    for tid, group in groups.items():
        kind = "review" if group["review"] else kinds.get(tid, "user")
        name = names.get(tid) or titles.get(tid)
        if not name:
            label = _DEFAULT_NAMES[kind]
            if kind == "user":
                label = attachments.get(tid, label)
            fallback[label] += 1
            name = f"{label} {fallback[label]:02d}"
        labels[tid] = (name, kind, tid in archived)
    return labels


def _threads(rows, start):
    """Use the same de-duplicated, individually priced records as the overview."""
    groups = {}
    for day, _, tid, metrics in rows:
        if day < start:
            continue
        if tid not in groups:
            groups[tid] = dict(tokens=0, cost=0, unpriced=0, calls=0, updated="", review=True)
        group = groups[tid]
        group["tokens"] += metrics["total_tokens"]
        group["cost"] += metrics["cost_usd"] or 0
        group["unpriced"] += metrics["unpriced_calls"]
        group["calls"] += 1
        group["updated"] = max(group["updated"], metrics["local_time"])
        group["review"] &= metrics["model"] == "codex-auto-review"
    return groups


def _price(cost, calls, unpriced):
    return round(cost, 6) if calls > unpriced else None


def _listing(groups, labels, order, scope, targets):
    rows = []
    tokens = calls = unpriced = 0
    cost = 0.0
    for tid, group in groups.items():
        title, kind, archived = labels[tid]
        if scope == "user" and kind != "user":
            continue
        tokens += group["tokens"]
        calls += group["calls"]
        unpriced += group["unpriced"]
        cost += group["cost"]
        row = dict(title=title, kind=kind, archived=archived, updated=group["updated"],
                   tokens=group["tokens"], unpriced=group["unpriced"],
                   cost=_price(group["cost"], group["calls"], group["unpriced"]))
        if kind == "user" and tid in targets:
            row["threadId"] = tid.lower()
        rows.append(row)
    rows.sort(key=lambda row: row["updated"], reverse=True)
    if order != "recent":
        # A known zero is distinct from an unknown price.
        rows.sort(key=lambda row: row[order] if row[order] is not None else -1, reverse=True)
    totals = dict(total=len(rows), tokens=tokens, cost=_price(cost, calls, unpriced), unpriced=unpriced)
    return totals, rows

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
        metrics["local_time"] = row["when"].astimezone().isoformat(" ", timespec="microseconds")
        yield row["keys"][0], (day, hour, tid, metrics)


def aggregate(files, today, groups=None):
    dates = [(today - timedelta(days=n)).isoformat() for n in range(181, -1, -1)]
    daily = dict.fromkeys(dates, 0)
    hours = {date: [0] * 24 for date in dates[-30:]}
    priced_tokens = Counter()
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
            if metrics["cost_usd"] is not None:
                priced_tokens[day] += metrics["total_tokens"]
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
        # Match the cost numerator, including priced models outside the top 30.
        result["pricedTokens"] = sum(n for day, n in priced_tokens.items() if day >= start)
        result["models"] = [{name: m[name] for name in MODEL_FIELDS} for m in report["models"][:30]]
        periods[key] = result
        if groups is not None:
            groups[key] = _threads(rows, start)
    return dict(today=dates[-1], periods=periods, daily=daily, hours=hours, errors=errors)


class History:
    def __init__(self, home=dash.HOME):
        self.home = home
        self.catalog = dash.tu.load_pricing_catalog(env={})
        self.cache = {}
        self.snapshot = self.report = None
        self.groups = {}
        self.labels = self.selection = None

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
            self.snapshot = aggregate((current[p] for p in paths if p in current), now.date(), self.groups)
        self.cache = current
        report = dict(self.snapshot, ok=True, stamp=now.strftime("%H:%M"))
        report["errors"] += len(paths) - len(stamps) + stats["errors"]
        self.report = {"ok": False} if not current and report["errors"] else report
        self.labels = self.selection = None
        self.rows = []
        return self.report

    def command(self, line):
        parts = line.split()
        if parts == ["refresh"]:
            return self.refresh()
        if len(parts) != 5:
            return {"ok": False}
        action, period, order, scope, number = parts
        if (action not in ("list", "refresh") or period not in ("all", "30", "7")
                or order not in ("recent", "cost", "tokens") or scope not in ("user", "all")
                or not re.fullmatch("[0-9]{1,9}", number)):
            return {"ok": False}
        if action == "refresh" or self.report is None:
            self.refresh()
        if not self.report["ok"]:
            return self.report
        if self.labels is None:
            self.targets = set()
            self.labels = _metadata(self.home, self.groups["all"], self.targets)
        key = (period, order, scope)
        if key != self.selection:
            self.totals, self.rows = _listing(self.groups[period], self.labels, order, scope, self.targets)
            self.selection = key
        page = min(int(number), max(0, len(self.rows) - 1) // PAGE_SIZE)
        begin = page * PAGE_SIZE
        rows = [dict(row, updated=row["updated"][:16]) for row in self.rows[begin:begin + PAGE_SIZE]]
        return dict(self.report, listing=dict(self.totals, key=" ".join(parts[1:]), page=page, rows=rows))


if __name__ == "__main__":
    history = History()
    for command in sys.stdin:
        try:
            data = history.command(command)
            reply = json.dumps(data, separators=(",", ":"), ensure_ascii=True, allow_nan=False)
        except Exception:
            reply = '{"ok":false}'
        try:
            print(reply, flush=True)
        except BrokenPipeError:
            break
