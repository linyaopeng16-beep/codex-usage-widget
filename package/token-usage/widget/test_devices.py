"""Exercise the same command protocol as the installed widget, without a network."""
import base64
from datetime import datetime, timedelta
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import Mock

sys.path.insert(0, str(Path(__file__).resolve().parent))
from devices import Devices, totals
from test_device_exchange import records


class DevicesTest(unittest.TestCase):
    def setUp(self):
        root = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.share = root / "私有 同步"
        self.share.mkdir()
        self.connect = "connect 42 " + base64.b64encode(str(self.share).encode()).decode()
        self.left = Devices(root / "left.json", Mock())
        self.right = Devices(root / "right.json", Mock())
        for client in (self.left, self.right):
            client.source.active.return_value = "a" * 32
        self.left.source.scan.return_value = records(0, 4), 1, 0
        self.right.source.scan.return_value = records(2, 6), 0, 0

    def test_combined_restart_offline_recover_disconnect(self):
        self.assertEqual(self.left.command("sync 42")["status"], "off")
        self.left.source.active.assert_not_called()
        self.assertFalse(list(self.share.iterdir()))
        self.assertEqual(self.left.command(self.connect)["total"]["total"], 10)
        right = self.right.command(self.connect)
        self.assertEqual([d["total"] for d in right["devices"]], [18, 10])
        self.assertEqual((right["total"]["total"], right["duplicates"]), (21, 2))
        restarted = Devices(self.left.path, self.left.source)
        report = restarted.command("sync 42")
        self.assertEqual((report["total"], report["written"], report["skipped"]), (right["total"], 0, 1))
        old = self.share.rename(self.share.with_name("away"))
        self.left.source.scan.return_value = records(0, 7), 0, 0
        offline = restarted.command("sync 42")
        self.assertEqual((offline["status"], offline["total"]), ("offline", report["total"]))
        old.rename(self.share)
        self.assertGreater(restarted.command("sync 42")["written"], 0)
        self.assertEqual(self.right.command("sync 42")["total"]["total"], 28)
        self.assertFalse(restarted.command("stop")["enabled"])
        self.assertFalse(restarted.command("sync 42")["enabled"])
        self.assertEqual(restarted.command(self.connect)["written"], 0)
        self.assertEqual(len(self.right.command("sync 42")["devices"]), 2)

    def test_fail_closed_on_route_change_or_settings_error(self):
        self.left.source.active.return_value = None
        self.assertFalse(self.left.command(self.connect)["enabled"])
        self.assertFalse(self.left.path.exists())
        self.left.source.active.side_effect = ["a" * 32, "b" * 32, "b" * 32]
        self.assertEqual(self.left.command(self.connect)["status"], "account")
        self.assertEqual(self.left.command("sync 42")["status"], "changed")
        self.assertFalse(list(self.share.iterdir()))
        self.left.path.write_bytes(b"invalid")
        self.assertEqual(self.left.command("sync 42")["status"], "config")
        self.assertFalse(self.left.command("stop")["enabled"])

    def test_local_midnights_and_consistent_dedup(self):
        now = datetime(2026, 1, 2)
        data = {i: (int((now - timedelta(days=n)).timestamp()), 10**9)
                for i, n in enumerate([0, 6, 7, 29, 30, -1])}
        peers = {"b": {0: (data[0][0], 20)}, "a": data}
        result = totals(peers, "a", now)
        self.assertEqual(result["conflicts"], 1)
        self.assertEqual(result["total"], totals(dict(reversed(peers.items())), "b", now)["total"])
        self.assertEqual([result["total"][k] for k in ("today", "week", "month", "total")],
                         [10**9, 2 * 10**9, 4 * 10**9, 5 * 10**9])


if __name__ == "__main__":
    unittest.main()
