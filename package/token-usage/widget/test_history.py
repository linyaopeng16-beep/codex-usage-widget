"""Regression tests for history.py. All log inputs and timestamps are synthetic."""
import json
import sys
import unittest
from collections import Counter
from datetime import datetime, timedelta
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
import history as h

NOW = datetime(2026, 10, 9, 16, 5)
A, B = Path("a.jsonl"), Path("b.jsonl.zst")


def row(key, age, tokens, model="gpt-6.3-astra"):
    when = (NOW - timedelta(days=age)).astimezone()
    return h.dash.tu._usage_record(dict(input_tokens=tokens-5, cached_input_tokens=5,
                                         output_tokens=5, reasoning_output_tokens=1),
                                  model, (key,), when.isoformat(), True)


class HistoryTests(unittest.TestCase):
    def setUp(self):
        self.versions = {A: 1, B: 1}
        self.reads = []
        self.rows = {A: [row("shared", 0, 50), row("week", 6, 20), row("month", 29, 40)],
                     B: [row("shared", 0, 50), row("old", 182, 30, "missing")]}
        self.enterContext(patch.object(h.dash, "sources", lambda home: sorted(self.versions)))
        self.enterContext(patch.object(h, "signature", self.versions.__getitem__))

        def files(paths, stats):
            self.reads.extend(paths)
            for path in paths:
                tx = dict(path=path, thread_id="hidden-"+path.name, records=self.rows[path])
                yield tx, Counter({NOW.date().isoformat(): 1}), []
        self.enterContext(patch.object(h.dash, "read_files", files))
        self.worker = h.History()

    def test_periods_dedup_and_midnight(self):
        report = self.worker.refresh(NOW)
        self.assertEqual((len(report["daily"]),len(report["hours"])), (182,30))
        self.assertEqual(report["hours"]["2026-10-09"][16], 50)
        self.assertEqual([r["tokens"] for r in report["periods"].values()], [140,110,70])
        self.assertEqual(sum(report["daily"].values()), 110)
        p = report["periods"]["all"]
        self.assertEqual((p["sessions"],p["messages"],p["calls"],p["unpriced"]), (2,2,4,1))
        self.assertEqual(p["peak"], 16)
        self.assertNotIn("hidden-", json.dumps(report))
        self.assertNotIn("shared", json.dumps(report))
        tomorrow = self.worker.refresh(NOW + timedelta(days=1))
        self.assertEqual([r["tokens"] for r in tomorrow["periods"].values()], [140,70,50])
        self.assertEqual(tomorrow["hours"]["2026-10-10"], [0]*24)
        self.assertEqual(self.reads, [A,B])

    def test_changed_removed_and_reassigned(self):
        self.worker.refresh(NOW)
        self.worker.refresh(NOW)
        self.assertEqual(self.reads, [A,B])
        self.versions[B] += 1
        self.rows[B].append(row("new", 0, 15))
        self.assertEqual(self.worker.refresh(NOW)["periods"]["all"]["tokens"], 155)
        self.assertEqual(self.reads, [A,B,B])
        del self.versions[A]
        self.assertEqual(self.worker.refresh(NOW)["periods"]["7"]["tokens"], 65)
        self.assertEqual(self.reads, [A,B,B])
        del self.versions[B]
        p = self.worker.refresh(NOW)["periods"]["all"]
        self.assertEqual((p["tokens"], p["sessions"], p["peak"], p["models"]), (0,0,None,[]))

    def test_model_limit_does_not_change_totals(self):
        self.rows[A] = [row(str(n), 0, n+10, "test-"+str(n)) for n in range(32)]
        self.rows[B] = []
        report = self.worker.refresh(NOW)["periods"]["all"]
        self.assertEqual([m["tokens"] for m in report["models"]], list(range(41,11,-1)))
        self.assertEqual(report["tokens"], sum(range(10,42)))
        self.assertIsNone(report["cost"])


if __name__ == "__main__":
    unittest.main()
