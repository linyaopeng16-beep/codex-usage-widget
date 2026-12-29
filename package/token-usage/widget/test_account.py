"""Offline tests for the account-only worker. No login, network or local history."""
from datetime import datetime
import io
import json
from pathlib import Path
import sys
import tempfile
from threading import Event
import unittest
from unittest.mock import MagicMock, patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
import account as a

NOW = datetime(2026, 10, 9, 16, 5)


class AccountTests(unittest.TestCase):
    def test_only_install_locations(self):
        root = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.enterContext(patch.dict(a.os.environ, LOCALAPPDATA=str(root), PATH=str(root)))
        (root / "codex.exe").touch()
        self.assertIsNone(a.executable())
        for relative in ("Programs/OpenAI/Codex/bin", "OpenAI/Codex/bin/abcdef1234567890"):
            cli = root / relative / "codex.exe"
            cli.parent.mkdir(parents=True)
            cli.touch()
            self.assertEqual(a.executable(), cli)

    def test_summary_and_sparse_days(self):
        summary = dict(lifetimeTokens=2**34, peakDailyTokens=None, currentStreakDays=0,
                       longestStreakDays=7, private="hidden")
        rows = [dict(startDate="2026-10-07", tokens=0), dict(startDate="2026-10-09", tokens=99),
                dict(startDate="2026-09-31", tokens=1), dict(startDate="2026-10-08", tokens=True)]
        usage = dict(summary=summary, dailyUsageBuckets=rows, private="hidden")
        self.assertEqual(a.snapshot(usage, {}, NOW), dict(ok=True, today="2026-10-09", stamp="16:05",
                         lifetime=2**34, streak=0, longest=7, daily={"2026-10-07":0, "2026-10-09":99}))
        self.assertEqual(a.snapshot(dict(summary=None, dailyUsageBuckets=rows), {}, NOW)["daily"]["2026-10-09"], 99)

    def test_missing_counts_and_invalid_values(self):
        for n in [None, -1, True, "15", 2**63, 9.5]:
            usage = dict(summary=dict(lifetimeTokens=n, currentStreakDays=2), dailyUsageBuckets=None)
            self.assertEqual(a.snapshot(usage, {}, NOW), dict(ok=False, error="unavailable"))

    def test_window_duration_not_primary_order(self):
        now = int(NOW.timestamp())
        quota = dict(primary=dict(usedPercent=100, windowDurationMins=10080, resetsAt=now + 604800),
                     secondary=dict(usedPercent=31.5, windowDurationMins=300, resetsAt=now + 18000))
        usage = dict(summary=dict(lifetimeTokens=0))
        for data in [dict(rateLimits=quota), dict(rateLimitsByLimitId=dict(codex=quota))]:
            report = a.snapshot(usage, data, NOW)
            self.assertEqual((report["weeklyRemaining"], report["fiveHourRemaining"]), (0, 68.5))
            self.assertEqual((report["weeklyResetsAt"], report["fiveHourResetsAt"]), (now + 604800, now + 18000))
        self.assertEqual(a.snapshot(usage, dict(rateLimits=dict(limitId="other", **quota)), NOW),
                         a.snapshot(usage, {}, NOW))

    def test_unusable_reset_does_not_hide_quota(self):
        usage = dict(summary=dict(lifetimeTokens=1))
        now = int(NOW.timestamp())
        for reset in (None, True, "private", now, now - 1, now * 1000, now + 86400, 2**63):
            window = dict(usedPercent=25, windowDurationMins=300, resetsAt=reset)
            report = a.snapshot(usage, dict(rateLimits=dict(primary=window)), NOW)
            self.assertEqual(report["fiveHourRemaining"], 75)
            self.assertNotIn("fiveHourResetsAt", report)

    def test_reset_stays_with_its_window(self):
        usage = dict(summary=dict(lifetimeTokens=1))
        first = dict(usedPercent=20, windowDurationMins=300, resetsAt=int(NOW.timestamp()) + 600)
        second = dict(usedPercent=55, windowDurationMins=300)
        report = a.snapshot(usage, dict(rateLimits=dict(primary=first, secondary=second)), NOW)
        self.assertEqual(report["fiveHourRemaining"], 45)
        self.assertNotIn("fiveHourResetsAt", report)
        for window in (dict(first, usedPercent=True), dict(first, windowDurationMins=60)):
            self.assertEqual(a.snapshot(usage, dict(rateLimits=dict(primary=window)), NOW),
                             a.snapshot(usage, {}, NOW))

    def child(self, *messages):
        self.enterContext(patch.object(a, "executable", return_value=Path("codex.exe")))
        proc = MagicMock()
        proc.stdout = io.StringIO("".join(json.dumps(msg)+"\n" for msg in messages))
        launch = self.enterContext(patch.object(a.subprocess, "Popen"))
        launch.return_value.__enter__.return_value = proc
        return proc

    def test_handshake_and_optional_limits(self):
        proc = self.child(dict(id=0, result={}), dict(method="notification"),
                          dict(id=1, result=dict(summary=dict(lifetimeTokens=1))),
                          dict(id=2, error=dict(message="private")))
        self.assertEqual(a.refresh()["lifetime"], 1)
        sent = [json.loads(call.args[0]) for call in proc.stdin.write.call_args_list]
        self.assertEqual([m["method"] for m in sent],
                         ["initialize", "initialized", "account/usage/read", "account/rateLimits/read"])
        self.assertNotIn("params", sent[2])
        proc.stdin.close.assert_called_once()

    def test_errors_are_sanitized(self):
        self.child(dict(id=0, result={}), dict(id=1, error=dict(message="401 private")))
        self.assertEqual(a.refresh(), dict(ok=False, error="auth"))
        self.child(dict(id=0, result={}), dict(id=1, error=dict(code=-32601)))
        self.assertEqual(a.refresh(), dict(ok=False, error="unsupported"))
        self.child()
        self.assertEqual(a.refresh(), dict(ok=False, error="unavailable"))

    def test_stream_sends_usage_before_requesting_quota(self):
        proc = self.child(dict(id=0, result={}),
                          dict(id=1, result=dict(summary=dict(lifetimeTokens=999), private="hidden")),
                          dict(id=2, result=dict(rateLimits=dict(primary=dict(usedPercent=20, windowDurationMins=300)))))
        outputs = []
        a.serve(["stream"], lambda row: outputs.append((proc.stdin.write.call_count, row)))
        self.assertEqual([n for n, _ in outputs], [3, 4])
        first, last = (row for _, row in outputs)
        self.assertTrue(first["partial"])
        self.assertEqual(first["lifetime"], last["lifetime"])
        self.assertNotIn("fiveHourRemaining", first)
        self.assertNotIn("partial", last)
        self.assertEqual(last["fiveHourRemaining"], 80)
        self.assertNotIn("hidden", str(outputs))

    def test_legacy_protocol_and_denied_stream_are_single_reply(self):
        self.child(dict(id=0, result={}), dict(id=1, result=dict(summary=dict(lifetimeTokens=999))),
                   dict(id=2, result={}))
        outputs = []
        a.serve(["refresh"], outputs.append)
        self.assertEqual(len(outputs), 1)
        self.assertNotIn("partial", outputs[0])
        self.child(dict(id=0, result={}), dict(id=1, error=dict(message="401")))
        a.serve(["stream"], outputs.append)
        self.assertEqual(outputs[1:], [dict(ok=False, error="auth")])

    def test_timeout_closes_child(self):
        proc = self.child()
        done = Event()
        proc.kill.side_effect = done.set
        proc.stdout = MagicMock()
        proc.stdout.readline.side_effect = lambda size: "" if done.wait(2) else "invalid"
        self.assertEqual(a.refresh(timeout=0.03), dict(ok=False, error="timeout"))
        proc.kill.assert_called_once()
        proc.stdin.close.assert_called_once()

    def test_slow_quota_keeps_usage(self):
        proc = self.child()
        closed = Event()
        proc.kill.side_effect = closed.set
        lines = iter(['{"id":0,"result":{}}\n',
                      '{"id":1,"result":{"summary":{"lifetimeTokens":123}}}\n'])
        def line(size):
            item = next(lines, None)
            if item is not None:
                return item
            self.assertTrue(closed.wait(1))
            return ""
        proc.stdout = MagicMock()
        proc.stdout.readline.side_effect = line
        result = a.refresh(timeout=2, limits_timeout=.04)
        self.assertTrue(result["ok"])
        self.assertEqual(result["lifetime"], 123)
        self.assertNotIn("weeklyRemaining", result)
        proc.kill.assert_called_once()


if __name__ == "__main__":
    unittest.main()
