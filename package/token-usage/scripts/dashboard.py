"""Local Windows usage panel. No network, transcript copies or index."""
import argparse
from collections import Counter, defaultdict
from datetime import datetime, timedelta
from io import StringIO
import json
import os
from pathlib import Path
import re
import subprocess

import usage_core as tu

HERE = Path(__file__).resolve().parent
HOME = Path(os.environ.get("CODEX_HOME") or Path.home()/".codex")
FIELDS = dict(tokens="total_tokens", fresh="input_tokens", read="cache_read_tokens",
              write="cache_creation_tokens", output="output_tokens", reasoning="thinking_tokens",
              cost="cost_usd", unpriced="unpriced_calls")
WINDOWS = ("all", "30", "7", "1")


def sources(home, thread=None):
    paths = []
    for folder in ("sessions", "archived_sessions"):
        root = (home/folder).resolve()
        for file in root.rglob("rollout-*.jsonl*"):
            if not file.name.endswith((".jsonl", ".jsonl.zst")) or file.is_symlink():
                continue
            if thread and thread.lower() not in file.name.lower():
                continue
            if file.is_file() and file.resolve().is_relative_to(root):
                paths.append(file)
    return sorted(paths, key=lambda f: f.name)


def read_files(paths, stats):
    """One local Node process streams Zstandard and plain files without temporary logs."""
    if not paths:
        return
    with subprocess.Popen([os.environ.get("CODEX_WIDGET_NODE", "node"), str(HERE/"rollouts.cjs")], stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, text=True, encoding="utf-8") as proc:
        proc.stdin.write(json.dumps([str(p) for p in paths]))
        proc.stdin.close()
        for path in paths:
            rows, messages, turns = StringIO(), Counter(), []
            for line in proc.stdout:
                if line.startswith('{"end":'):
                    end = json.loads(line)
                    break
                if line.startswith('{"time":'):
                    entry = json.loads(line)
                    if entry["metric"] == "turn":
                        turns.append(entry)
                    else:
                        dt = tu._parse_iso_timestamp(entry["time"])
                        if dt:
                            messages[dt.astimezone().date().isoformat()] += 1
                else:
                    rows.write(line)
            else:
                raise RuntimeError("Incomplete rollout stream")
            if end.get("error"):
                stats["errors"] += 1
                continue
            stats["bad_lines"] += end["bad"]
            stats["files"] += 1
            stats["compressed"] += int(path.suffix == ".zst")
            stats["large"] += int(path.stat().st_size > tu.MAX_TRANSCRIPT_BYTES)
            rows.seek(0)
            # Only filtered records reach this reader, even for multi-GB rollouts.
            tx = tu._read_transcript(path, max_bytes=max(path.stat().st_size, 2**31),
                                     usage_stream=rows)
            tx["thread_id"] = tx["meta"].get("id") or tx["thread_id"]
            yield tx, messages, turns
        if proc.wait():
            raise RuntimeError("Local reader failed")


def summary(rows, messages):
    values, by_model, by_day, hours, threads = Counter(), defaultdict(Counter), Counter(), Counter(), set()
    for day, hour, thread, row in rows:
        metrics = {k:row.get(field) or 0 for k, field in FIELDS.items()}
        metrics["calls"] = 1
        values.update(metrics)
        by_model[row["model"]].update(metrics)
        by_day[day] += metrics["tokens"]
        hours[hour] += 1
        threads.add(thread)

    def clean(v):
        item = {k:v[k] for k in (*FIELDS, "calls")}
        item["cost"] = round(v["cost"], 6) if v["calls"] > v["unpriced"] else None
        denom = v["fresh"] + v["read"] + v["write"]
        item["hit"] = round(v["read"] * 100 / denom, 2) if denom else None
        return item

    models = [dict(model=k, **clean(v)) for k,v in sorted(by_model.items(),key=lambda kv:-kv[1]["tokens"])]
    return dict(**clean(values), sessions=len(threads), messages=messages, days=len(by_day),
                peak=hours.most_common(1)[0][0] if hours else None, models=models)


def local_rows(records, thread):
    for row in records:
        t = row["when"].astimezone()
        yield t.date().isoformat(), t.hour, thread, row


def collect(paths, thread, session_only=False):
    today = datetime.now().date()
    stats = Counter()
    catalog = tu.load_pricing_catalog(env={})
    seen, daily, messages = set(), Counter(), Counter()
    rows, current = [], None
    for tx, counts, turns in read_files(paths, stats):
        tid = tx["thread_id"]
        if thread and tid.lower() == thread.lower():
            session = tu._summarize_transcript([tx], set(), catalog, env={})
            records = session["speed_records"]
            current = summary(local_rows(records, tid), sum(counts.values()))
            ctx = tx.get("context") or {}
            speed = tu.speed_telemetry.compute_speed(records)
            ttft = [t["ttft"] for t in turns if isinstance(t.get("ttft"),(int,float)) and t["ttft"]>=0]
            current.update(model=session["latest_model"], used=ctx.get("used_tokens"),
                           capacity=ctx.get("max_tokens"), tps=speed.get("weighted_avg_tps"),
                           first=round(sum(ttft)/len(ttft)/1000,2) if ttft else None)
        if session_only:
            continue
        result = tu._summarize_transcript([tx], seen, catalog, env={})
        records = result["speed_records"]
        stats["duplicates"] += len(tx["records"]) - len(records)
        if records:
            messages.update(counts)
        for day, hour, ident, record in local_rows(records, tid):
            daily[day] += record["total_tokens"]
            rows.append((day, hour, ident, record))
    data = dict(stamp=datetime.now().strftime("%Y-%m-%d %H:%M"), today=today.isoformat(),
                current=current, stats=dict(stats), daily=dict(daily), periods={})
    if not session_only:
        for w in WINDOWS:
            start = (today-timedelta(days=int(w)-1)).isoformat() if w!="all" else ""
            report = summary((r for r in rows if r[0]>=start), sum(n for d,n in messages.items() if d>=start))
            assert report["tokens"] == sum(n for day,n in daily.items() if day>=start)
            data["periods"][w] = report
    return data


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--period",choices=WINDOWS,default="all")
    p.add_argument("--session",action="store_true",help="Only the current thread, without historical scans")
    p.add_argument("--output",type=Path,help="New inline HTML fragment in the thread visualization directory")
    args = p.parse_args()
    thread = os.environ.get("CODEX_THREAD_ID")
    if args.session and not thread:
        p.error("Missing CODEX_THREAD_ID")
    paths = sources(HOME, thread if args.session else None)
    if not paths:
        p.error("No matching local rollouts")
    data = collect(paths, thread, args.session)
    if not data["stats"].get("files"):
        p.error("No readable files")
    if args.session and not data["current"]:
        p.error("Current thread not found")
    data["selection"] = "session" if args.session else args.period
    if args.output:
        if args.output.suffix.lower() != ".html":
            p.error("Use a new .html file")
        template = (HERE.parent/"ui"/"panel.html").read_text(encoding="utf-8")
        payload = json.dumps(data, ensure_ascii=True, separators=(",",":")).replace("<",r"\u003c")
        assert template.count("__USAGE_DATA__")==1
        with args.output.open("x",encoding="utf-8") as out:
            out.write(template.replace("__USAGE_DATA__",payload))
    print(json.dumps({"stamp":data["stamp"], "stats":data["stats"], "current":data["current"],
                      "period":data["periods"].get(args.period)},ensure_ascii=True))


if __name__ == "__main__":
    main()
