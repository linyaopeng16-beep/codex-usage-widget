import io
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch
from uuid import uuid4

import meter_route as routes


def nav(route):
    return ("2026-12-24T21:00:00.123Z info [electron-message-handler] "
            "IAB_LIFECYCLE received browser ownerRoutePath=" + route + " windowId=1\r\n").encode()


class Log:
    def __init__(self, data):
        self.data = data
        self.inode = 1

    def open(self, mode):
        assert mode == "rb"
        self.stream = io.BytesIO(self.data)
        self.stream.fileno = lambda: self.inode
        self.stream.readline = unittest.mock.Mock(wraps=self.stream.readline)
        return self.stream


class TestRouteReader(unittest.TestCase):
    def setUp(self):
        self.a, self.b = str(uuid4()), str(uuid4())
        self.log = Log(nav("/local/" + self.a))
        self.files = {42: [self.log]}
        self.reader = routes.RouteReader()
        self.reader.root = Path("example")
        self.enterContext(patch.object(routes, "_logs", lambda _, pid: iter(self.files.get(pid, []))))
        self.enterContext(patch.object(routes.os, "fstat", lambda i: SimpleNamespace(st_ino=i)))

    def test_tail_without_rereading(self):
        self.assertTrue(self.reader.current(42) == self.a)
        self.assertTrue(self.reader.current(42) == self.a)
        self.log.stream.readline.assert_not_called()
        self.log.data += nav("/local/" + self.b)[:-1]
        self.assertTrue(self.reader.current(42) == self.a)
        self.log.data += b"\n"
        self.assertTrue(self.reader.current(42) == self.b)
        self.log.data += b"unrelated ownerRoutePath=/settings\r\n"
        self.assertTrue(self.reader.current(42) == self.b)

    def test_non_thread_and_invalid(self):
        for page in ("/", "/settings/usage", "/local/client-new-thread:" + self.b):
            self.log.data += nav(page)
            self.assertTrue(self.reader.current(42) == "")
        for invalid in (self.b + "/path", self.b[:-1], "0" * 36, "not-an-id"):
            self.log.data += nav("/local/" + invalid)
            self.assertIsNone(self.reader.current(42))

    def test_pid_rotation_and_truncation(self):
        following = Log(b"header\n")
        self.files[42].insert(0, following)
        self.assertTrue(self.reader.current(42) == self.a)
        following.data += nav("/local/" + self.b)
        self.assertTrue(self.reader.current(42) == self.b)
        self.files[42].insert(0, Log(b"fresh segment\n"))
        self.assertTrue(self.reader.current(42) == self.b)
        self.files[42][0].data = b""
        self.assertIsNone(self.reader.current(42))
        self.assertIsNone(self.reader.current(99))
        self.files[99] = [Log(nav("/local/" + self.a))]
        self.assertTrue(self.reader.current(99) == self.a)
        self.files[99][0].inode += 1
        self.files[99][0].data = nav("/local/" + self.b)
        self.assertTrue(self.reader.current(99) == self.b)


class TestRotationOrder(unittest.TestCase):
    def test_date_and_numeric_segment(self):
        today = datetime.now(timezone.utc).date()
        yesterday = today - timedelta(days=1)
        latest = Path("test") / today.strftime("%Y/%m/%d")
        prior = Path("test") / yesterday.strftime("%Y/%m/%d")
        def folder_files(p, pattern):
            if "-42-t0-i1-" not in pattern:
                return []
            return [p / ("codex-desktop-install-42-t0-i1-" + suffix + ".log")
                    for suffix in (["000001-9", "000001-10"] if p == latest else ["235959-0"])]
        with patch.object(Path, "glob", folder_files), patch.object(Path, "is_symlink", return_value=False):
            files = list(routes._logs(Path("test"), 42))
        self.assertTrue(files[0].name.endswith("10.log"))
        self.assertEqual(files[-1].parent, prior)


if __name__ == "__main__":
    unittest.main()
