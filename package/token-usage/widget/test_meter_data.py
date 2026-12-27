"""Offline regression checks. No user session data is read."""
import io
import json
import sqlite3
from compression import zstd
from datetime import datetime
import sys
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
import meter_data as md
import meter_server as server


def event(kind, sec=0, **fields):
    entry = {"timestamp": f"2026-12-25T00:00:{sec:02d}.000Z", "type": kind, "payload": fields}
    return json.dumps(entry).encode() + b"\n"


usage = dict(input_tokens=100, cached_input_tokens=60, cache_write_input_tokens=10,
             output_tokens=30, reasoning_output_tokens=5, total_tokens=130)
context = event("turn_context", model="gpt-6.3-astra")
snapshot = event("event_msg", 2, type="token_count", info=dict(
    last_token_usage=usage, total_token_usage=usage, model_context_window=1000))
modern = event("token_usage_record", 2, response_id="first", usage=usage)
parts = ("ctxFresh", "ctxRead", "ctxOutput")


def count(sec, used, limit):
    # Compaction preserves the lifetime counter even when the current window changes.
    return event("event_msg", sec, type="token_count", info=dict(
        last_token_usage=dict(total_tokens=used, input_tokens=0, output_tokens=0),
        model_context_window=limit, total_token_usage=usage))


class MeterTests(unittest.TestCase):
    def setUp(self):
        self.raw = context + event("event_msg", type="task_started")
        self.data = md.Usage(Path("unused"))
        def open_file(*args):
            stream = io.BytesIO(self.raw)
            stream.fileno = lambda: 1
            return stream
        def stat_file(fd):
            return SimpleNamespace(st_dev=1, st_ino=1, st_ctime_ns=1, st_size=len(self.raw))
        self.enterContext(patch.object(Path, "open", open_file))
        self.enterContext(patch.object(Path, "is_file", return_value=True))
        self.enterContext(patch.object(md.os, "fstat", stat_file))

    def test_idle_append_partial_repeated_and_truncated(self):
        self.raw += modern + snapshot + modern
        initial = self.data.update()
        self.assertEqual([initial[k] for k in ("tokens", "calls", "fresh", "read", "write",
                                              "output", "reasoning", "hit", "used", "capacity", "tps")],
                         [130, 1, 30, 60, 10, 30, 5, 60, 130, 1000, 15])
        self.assertAlmostEqual(initial["cost"], .001564, places=6)
        self.assertEqual(initial["duration"], 2)
        self.assertEqual([initial[k] for k in parts], [40, 60, 30])
        with patch.object(md.Usage, "consume", side_effect=AssertionError):
            self.assertEqual(initial, self.data.update())
        second = event("token_usage_record", 4, response_id="second", usage=usage)
        self.raw += second[:-8]
        self.assertEqual(initial, self.data.update())
        self.raw += second[-8:] + event("event_msg", 4, type="task_complete", time_to_first_token_ms=1620)
        report = self.data.update()
        self.assertEqual((report["tokens"], report["first"], report["calls"]), (260, 1.62, 2))
        self.assertEqual(report["duration"], 4)
        self.assertEqual([report[k] for k in parts], [40, 60, 30])
        self.raw = event("token_usage_record", response_id="third", model="unlisted", usage=usage)
        report = self.data.update()
        self.assertEqual((report["tokens"], report["unpriced"], report["cost"], report["used"]),
                         (130, 1, None, None))
        self.assertIsNone(report["duration"])
        self.assertEqual([report[k] for k in parts], [None]*3)

    def test_legacy_then_transition(self):
        self.raw += snapshot + snapshot
        legacy = self.data.update()
        self.assertEqual(legacy["tokens"], 130)
        self.assertEqual([legacy[k] for k in parts], [40, 60, 30])
        self.raw += modern + snapshot + event("token_usage_record", 4, response_id="second", usage=usage)
        self.assertEqual(self.data.update()["tokens"], 260)

    def test_compaction_live_tail_and_reload(self):
        mark = event("compacted", 4, replacement_history=["PRIVATE" * 100000])
        self.raw += modern + snapshot + count(3, 950, 1000) + mark[:-1]
        self.assertEqual(self.data.update()["compactions"], [])
        self.raw += b"\n"
        partial = self.data.update()
        stamp = datetime.fromisoformat("2026-12-25T00:00:04Z").astimezone().strftime("%Y-%m-%d %H:%M:%S")
        self.assertEqual(partial["compactions"], [dict(at=stamp, before=.95, after=None)])
        self.assertNotIn("PRIVATE", json.dumps(partial))
        self.raw += mark + context + count(5, 200, 1250) + count(6, 100, 1250)
        report = self.data.update()
        self.assertEqual(report["compactions"], [dict(at=stamp, before=.95, after=.16)])
        self.assertEqual((report["used"], report["tokens"], report["calls"]), (100, 130, 1))
        self.assertIsNone(partial["compactions"][0]["after"])
        self.assertEqual(self.data.update(), report)
        self.raw = modern + snapshot
        self.assertEqual(self.data.update()["compactions"], [])

    def test_markers_missing_samples_and_ordinary_context_drops(self):
        self.raw += modern + count(2, 800, 1000) + count(3, 20, 1000)
        self.raw += event("response_item", 4, type="compacted") + event("event_msg", 5, type="compacted")
        self.assertEqual(self.data.update()["compactions"], [])
        self.raw += event("compacted", 6) + event("compacted", 7)
        self.raw += count(8, 10, None) + count(9, -1, 500) + count(10, 10, 0) + count(11, True, 500)
        rows = self.data.update()["compactions"]
        self.assertEqual([(r["before"], r["after"]) for r in rows], [(.02, None), (None, None)])
        self.raw += count(12, 0, 500) + count(13, 501, 500) + event("compacted", 14)
        rows = self.data.update()["compactions"]
        self.assertEqual([(r["before"], r["after"]) for r in rows], [(.02, None), (None, 0), (1, None)])

    def test_context_only_tracks_complete_consistent_snapshots(self):
        self.raw += modern
        for bad in [None, {}, {k:v for k,v in usage.items() if k!="cached_input_tokens"},
                    dict(usage, total_tokens=129), dict(usage, cached_input_tokens=101),
                    dict(usage, cached_input_tokens=-1), dict(usage, output_tokens=-1, total_tokens=99)]:
            self.raw += snapshot
            self.assertEqual(self.data.update()["ctxRead"], 60)
            self.raw += event("event_msg", 3, type="token_count", info={"last_token_usage":bad})
            report = self.data.update()
            self.assertEqual([report[k] for k in parts], [None]*3)
            self.assertEqual(report["tokens"], 130)
        latest = dict(usage, cached_input_tokens=0, output_tokens=10, total_tokens=110)
        self.raw += event("event_msg", 4, type="token_count", info={"last_token_usage":latest})
        report = self.data.update()
        self.assertEqual([report[k] for k in parts], [100, 0, 10])
        self.assertEqual(sum(report[k] for k in parts), report["used"])
        self.assertEqual((report["tokens"], report["cost"]), (130, .001564))

    def test_distinct_active_titles_and_recent(self):
        self.raw += modern
        home = Path.cwd()
        meter = md.Meter(home)
        db = sqlite3.connect(":memory:")
        self.addCleanup(db.close)
        db.execute("CREATE TABLE threads(id,rollout_path,name,title,thread_source,originator,model,archived,updated_at_ms)")
        sources = ["user", "user", "subagent", "guardian_review", "user", "agent_created_thread"]
        ids = [f"00000000-0000-0000-0000-{n:012d}" for n in range(len(sources))]
        for i, source in enumerate(sources):
            file = str(home / "sessions" / ("rollout-x-"+ids[i]+".jsonl"))
            db.execute("INSERT INTO threads VALUES (?,?,?,?,?,?,?,?,?)",
                       (ids[i], file, str(i), "same", source, "Codex Desktop", "gpt-6.3-astra", i == 4, i))
        with patch.object(md.tu, "_state_db_query", lambda _,sql,p: list(db.execute(sql,p))):
            for request, index, source in [({}, 1, "recent"), ({"title":"same"}, 1, "recent"),
                                           ({"title":"0"}, 0, "title"), ({"thread":ids[0]}, 0, "id"),
                                           ({"title":"no match"}, 1, "recent"),
                                           ({"title":"4"}, 1, "recent"), ({"thread":ids[4]}, 4, "id"),
                                           ({"title":"5"}, 1, "recent"), ({"thread":ids[5]}, 5, "id")]:
                result = meter.query(request)
                self.assertEqual((result["thread"], result["source"]), (ids[index], source))
                self.assertNotIn("title", result)
                self.assertNotIn("path", result)
            for tid in ["../bad", ids[2], ids[3]]:
                self.assertEqual(meter.query({"thread":tid}), {"ok": False})
            db.execute("UPDATE threads SET model='codex-auto-review' WHERE id=?", (ids[5],))
            self.assertFalse(meter.query({"thread": ids[5]})["ok"])
            db.execute("UPDATE threads SET model=NULL, originator='other' WHERE id=?", (ids[5],))
            self.assertFalse(meter.query({"thread": ids[5]})["ok"])


class RolloutPathTests(unittest.TestCase):
    tid = "00000000-0000-4000-8000-000000000001"
    other = "00000000-0000-4000-8000-000000000002"

    def setUp(self):
        self.home = Path(self.enterContext(tempfile.TemporaryDirectory())).resolve()
        self.path = self.home / "sessions/2026/12/25" / f"rollout-2026-12-25T01-00-00-{self.tid}.jsonl"
        self.meter = md.Meter(self.home)

    def write(self, path, ident=None):
        path.parent.mkdir(parents=True, exist_ok=True)
        data = (event("session_meta", id=ident or self.tid) + context +
                event("event_msg", type="task_started") + modern + snapshot)
        if path.suffix == ".zst":
            data = zstd.compress(data)
        path.write_bytes(data)

    def query(self, path):
        with patch.object(md.tu, "_state_db_query", return_value=[(self.tid, str(path), False)]):
            return self.meter.query({"thread": self.tid})

    def check_usage(self, path):
        r = self.query(path)
        self.assertTrue(r["ok"])
        self.assertEqual((r["tokens"], r["calls"], r["used"], r["capacity"]), (130, 1, 130, 1000))
        self.assertEqual([r[k] for k in parts], [40, 60, 30])

    def test_plain_and_extended_windows_path(self):
        self.write(self.path)
        self.check_usage(self.path)
        if sys.platform == "win32":
            self.check_usage("\\\\?\\" + str(self.path))

    def test_archived_compressed_sibling_and_id(self):
        archived = self.home / "archived_sessions" / self.path.name
        self.write(archived.with_suffix(".jsonl.zst"))
        self.check_usage(archived)
        self.assertFalse(self.query(archived.with_name(self.other+".jsonl"))["ok"])

    def test_compaction_in_plain_and_zstd(self):
        self.write(self.path)
        raw = self.path.read_bytes() + event("compacted", 3, message="PRIVATE" * 100000) + count(4, 20, 1000)
        self.path.write_bytes(raw)
        plain = self.query(self.path)
        self.assertEqual(plain["compactions"][0]["before"], .13)
        self.assertEqual(plain["compactions"][0]["after"], .02)
        archive = self.path.with_suffix(".jsonl.zst")
        archive.write_bytes(zstd.compress(raw))
        self.assertEqual(self.query(archive), plain)
        self.assertEqual(self.query(archive), plain)
        self.assertNotIn("PRIVATE", json.dumps(plain))

    def test_compressed_sibling_and_explicit_path(self):
        compressed = self.path.with_suffix(".jsonl.zst")
        self.write(compressed)
        self.check_usage(self.path)
        self.check_usage(compressed)

    def test_imported_compressed_file_wins_over_older_copy(self):
        original = self.path.with_suffix(".jsonl.zst")
        self.write(original, self.other)
        imported = self.path.with_name(self.path.stem + "_" + self.other + ".jsonl")
        self.write(imported.with_suffix(".jsonl.zst"))
        self.check_usage(imported)
        with patch.object(md, "accounting_lines", side_effect=AssertionError):
            self.check_usage(imported)

    def test_no_usage_distinct_from_missing_and_corrupt(self):
        self.assertEqual(self.query(self.path)["state"], "missing")
        self.path.parent.mkdir(parents=True)
        compressed = self.path.with_suffix(".jsonl.zst")
        compressed.write_bytes(b"corrupt")
        self.assertEqual(self.query(self.path)["state"], "error")
        self.path.write_bytes(context)
        self.assertEqual(self.query(self.path)["state"], "empty")
        with self.path.open("ab") as log:
            log.write(modern + snapshot)
        self.check_usage(self.path)

    def test_switch_does_not_publish_another_sessions_values(self):
        meter = SimpleNamespace(query=lambda req: {"ok": True, "tokens": 1, "thread": req["thread"]})
        state = {}
        active = SimpleNamespace(current=lambda pid: self.tid)
        new = SimpleNamespace(current=lambda pid: self.other)
        self.assertEqual(server.read(meter, active, 1, state), {"ok":True, "tokens":1})
        switching = {"ok":False, "state":"switching"}
        self.assertEqual(server.read(meter, new, 1, state), switching)
        self.assertEqual(server.read(meter, new, 1, state), {"ok":True, "tokens":1})
        routes = iter([self.other, self.tid])
        self.assertEqual(server.read(meter, SimpleNamespace(current=lambda pid: next(routes)), 1, state), switching)
        missing = SimpleNamespace(query=lambda req: {"ok":False, "state":"empty"})
        self.assertEqual(server.read(missing, active, 1), {"ok":False, "source":"id", "state":"empty"})

    def test_route_probe_reuses_only_the_same_visible_reading(self):
        state = {}
        active = SimpleNamespace(current=lambda pid: self.tid)
        other = SimpleNamespace(current=lambda pid: self.other)
        self.write(self.path)
        with patch.object(md.tu, "_state_db_query", return_value=[(self.tid, str(self.path), False)]) as select:
            first = server.read(self.meter, active, 1, state)
            self.assertTrue(first["ok"])
            self.assertNotIn("thread", first)
            self.assertEqual(server.read(self.meter, active, 1, state, probe=True), first)
            self.assertEqual(server.read(self.meter, other, 1, state, probe=True),
                             {"ok": False, "state": "switching"})
            self.assertEqual(select.call_count, 1)
            select.return_value = []
            self.assertEqual(server.read(self.meter, other, 1, state)["state"], "missing")
            self.assertEqual(server.read(self.meter, other, 2, state, probe=True)["state"], "switching")
            self.assertEqual(select.call_count, 2)

    def test_compressed_rollout_moved_to_another_date(self):
        moved = self.home / "sessions/2026/12/26" / f"rollout-2026-12-26T09-00-00-{self.tid}.jsonl.zst"
        self.write(moved)
        self.check_usage(self.path)

    def test_reject_outside_and_mismatched_ids(self):
        outside = self.home / "outside" / self.path.name
        wrong_name = self.path.with_name(self.path.name.replace(self.tid, self.other))
        for path in [outside, wrong_name]:
            self.write(path)
            self.assertFalse(self.query(path)["ok"])
        self.write(self.path.with_suffix(".jsonl.zst"), self.other)
        self.assertFalse(self.query(self.path)["ok"])


if __name__ == "__main__":
    unittest.main()

