"""Offline regression checks for the local input to device sync."""
from compression import zstd
from datetime import datetime, timezone
from pathlib import Path
import sqlite3
import sys
import tempfile
import unittest
from unittest.mock import patch
from uuid import uuid4

sys.path.insert(0, str(Path(__file__).resolve().parent))
from device_records import DeviceRecords, dash
from test_meter_data import event, modern, snapshot, usage


def header(thread, **changes):
    fields = dict(id=thread, creator_user_id="local-user", creator_account_id="workspace",
                  model_provider="openai")
    fields.update(changes)
    return event("session_meta", **fields)


class DeviceRecordTests(unittest.TestCase):
    def setUp(self):
        self.home = Path(self.enterContext(tempfile.TemporaryDirectory())).resolve()
        self.worker = DeviceRecords(self.home)
        self.thread = str(uuid4())
        self.path = self.write(self.thread, header(self.thread) + modern)
        db = sqlite3.connect(self.home / "state_1.sqlite")
        try:
            db.execute("CREATE TABLE threads(id, rollout_path, thread_source, originator)")
            db.execute("INSERT INTO threads VALUES (?, ?, 'user', 'Codex Desktop')",
                       (self.thread, str(self.path)))
            db.commit()
        finally:
            db.close()
        self.route = self.enterContext(patch.object(self.worker.routes, "current", return_value=self.thread))
        self.account = self.worker.active(42)
        self.assertRegex(self.account, "^[a-f0-9]{32}$")

    def write(self, thread, data, archived=False):
        dest = self.home / ("archived_sessions" if archived else "sessions")
        dest.mkdir(exist_ok=True)
        path = dest / f"rollout-x-{thread}.jsonl"
        if archived:
            path = path.with_suffix(".jsonl.zst")
            data = zstd.compress(data)
        path.write_bytes(data)
        return path

    def test_exact_route_owner_and_no_recent_fallback(self):
        for route in (None, "", str(uuid4())):
            self.route.return_value = route
            self.assertIsNone(self.worker.active(42))
        self.route.side_effect = [self.thread, str(uuid4())]
        self.assertIsNone(self.worker.active(42))
        self.route.side_effect = None
        self.route.return_value = self.thread
        for changes in (dict(creator_user_id=None), dict(creator_account_id=" "),
                        dict(account_scoped=False), dict(model_provider="third-party"), dict(id=str(uuid4()))):
            self.write(self.thread, header(self.thread, **changes) + modern)
            self.assertIsNone(self.worker.active(42))

    def test_user_and_workspace_isolation(self):
        for changes in (dict(creator_user_id="other"), dict(creator_account_id="other")):
            self.write(self.thread, header(self.thread, **changes) + modern)
            other = self.worker.active(42)
            self.assertNotEqual(other, self.account)
            self.assertEqual(self.worker.scan(self.account), ({}, 0, 0))
            self.assertEqual(len(self.worker.scan(other)[0]), 1)
        self.write(self.thread, header(self.thread) + modern + header(str(uuid4()), **changes) + modern)
        self.assertIsNone(self.worker.active(42))
        self.assertEqual(self.worker.scan(self.account), ({}, 2, 0))

    def test_fork_archive_dedup_missing_keys_and_incremental_read(self):
        fork = str(uuid4())
        second = event("token_usage_record", 5, response_id="second", usage=usage)
        self.write(fork, header(fork) + header(self.thread) + modern + second, archived=True)
        old, anonymous = str(uuid4()), str(uuid4())
        self.write(old, header(old) + snapshot)
        self.write(anonymous, header(anonymous, creator_account_id=None) + modern)
        self.write(self.thread, header(self.thread) + modern + event("token_usage_record", usage=usage))
        rows, skipped, errors = self.worker.scan(self.account)
        self.assertEqual((len(rows), skipped, errors), (2, 3, 0))
        self.assertTrue(all(isinstance(k, bytes) and len(k) == 16 for k in rows))
        stamp = int(datetime(2026, 12, 25, tzinfo=timezone.utc).timestamp())
        self.assertEqual(sorted(rows.values()), [(stamp + 2, 130), (stamp + 5, 130)])
        with patch.object(dash, "read_files", wraps=dash.read_files) as reads:
            self.assertEqual(self.worker.scan(self.account), (rows, skipped, errors))
            reads.assert_not_called()
            with self.path.open("ab") as stream:
                stream.write(event("token_usage_record", 9, response_id="third", usage=usage))
            self.assertEqual(len(self.worker.scan(self.account)[0]), 3)
            self.assertEqual([c.args[0] for c in reads.call_args_list], [[self.path]])

    def test_bad_or_unordered_header_fails_closed(self):
        for data in (modern + header(self.thread), header(self.thread) + modern + b'{"type":"session_meta"\n'):
            self.write(self.thread, data)
            self.assertIsNone(self.worker.active(42))
            self.assertEqual(self.worker.scan(self.account), ({}, 0, 1))
