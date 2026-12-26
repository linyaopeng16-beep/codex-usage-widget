"""File exchange regression tests. All records exist only in a temporary share."""
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
from device_exchange import Exchange


ACCOUNT, LEFT, RIGHT = "1" * 32, "a" * 32, "b" * 32


def records(first, stop):
    return {i.to_bytes(16, "big"): (1700000000 + i, i + 1) for i in range(first, stop)}


class ExchangeTests(unittest.TestCase):
    def setUp(self):
        self.folder = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.left = Exchange(self.folder, ACCOUNT, LEFT)
        self.right = Exchange(self.folder, ACCOUNT, RIGHT)
        self.root = self.folder / "CodexMeter" / "v1" / ACCOUNT

    def test_history_idle_and_tail(self):
        history = records(0, 8192)
        peers, errors, written, read = self.left.sync(history)
        self.assertEqual((peers, errors, written, read), ({LEFT: history}, 0, 8192 * 24 + 8, 0))
        peer = records(8191, 8200)
        peers, errors, delta, read = self.right.sync(peer)
        self.assertEqual((peers, errors, delta, read), ({LEFT: history, RIGHT: peer}, 0, 220, written))
        self.assertEqual(self.left.sync(history), (peers, 0, 0, 220))
        # No block opens, writes, or timestamp-only heartbeats when idle.
        with patch.object(Path, "open", side_effect=AssertionError), patch.object(os, "replace", side_effect=AssertionError):
            self.assertEqual(self.left.sync(history), (peers, 0, 0, 0))
            self.assertEqual(self.right.sync(peer), (peers, 0, 0, 0))
        for count in range(1, 131):
            _, errors, written, read = self.left.sync(records(8192, 8192 + count))
            self.assertEqual((errors, written, read), (0, (1 + (count - 1) % 128) * 24 + 4, 0))
            current, errors, delta, read = self.right.sync(peer)
            self.assertEqual((len(current[LEFT]), errors, delta, read), (8192 + count, 0, 0, written))
        # Source rotation and process restarts must not erase published history.
        all_peers, errors, written, _ = Exchange(self.folder, ACCOUNT, LEFT).sync({})
        self.assertEqual((all_peers, errors, written), ({LEFT: records(0, 8322), RIGHT: peer}, 0, 0))

    def test_offline_reconnect_and_blocked_write(self):
        initial = records(0, 4)
        self.left.sync(initial)
        share = self.folder / "CodexMeter"
        with patch.object(os, "replace", side_effect=PermissionError):
            with self.assertRaises(PermissionError):
                self.left.sync(records(4, 6))
        self.assertEqual(len(list((self.root / LEFT).iterdir())), 1)
        self.assertEqual(self.right.sync({})[0][LEFT], initial)
        with self.assertRaises(FileNotFoundError):
            Exchange(self.folder / "unmounted", ACCOUNT, RIGHT).sync(initial)
        self.assertFalse((self.folder / "unmounted").exists())
        self.assertTrue(share.exists())
        self.left.sync(records(4, 6))
        self.assertEqual(self.right.sync({})[0][LEFT], records(0, 6))

    def test_namespace_invalid_paths_and_damaged_peer(self):
        rows = records(0, 5)
        self.left.sync(rows)
        self.assertEqual(Exchange(self.folder, "2" * 32, RIGHT).sync({}), ({RIGHT: {}}, 0, 0, 0))
        for name in ("..", "../other", "a" * 31, "z" * 32):
            with self.assertRaises(ValueError):
                Exchange(self.folder, name, RIGHT)
            with self.assertRaises(ValueError):
                Exchange(self.folder, ACCOUNT, name)
        self.right.sync({})
        block = next((self.root / LEFT).glob("*.cmu"))
        original = block.read_bytes()
        block.write_bytes(b"torn")
        (block.parent / "00000001.cmu").write_bytes(bytes(100000))
        (block.parent / "in-progress.tmp").write_bytes(b"not a block")
        self.assertEqual(self.right.sync({}), ({LEFT: rows, RIGHT: {}}, 2, 0, 0))
        block.write_bytes(original[:-1] + bytes([original[-1] ^ 1]))
        cold = Exchange(self.folder, ACCOUNT, RIGHT)
        self.assertEqual(cold.sync({}), ({RIGHT: {}}, 2, 0, len(original)))
        self.assertEqual(cold.sync({}), ({RIGHT: {}}, 2, 0, 0))
        block.write_bytes(original)
        os.utime(block, (1700000000, 1700000000))
        self.assertEqual(cold.sync({}), ({LEFT: rows, RIGHT: {}}, 1, 0, len(original)))

    def test_directory_link(self):
        target = self.folder / "elsewhere"
        target.mkdir()
        link = self.folder / "CodexMeter"
        if os.name == "nt":
            import _winapi
            _winapi.CreateJunction(str(target), str(link))
        else:
            link.symlink_to(target, target_is_directory=True)
        with self.assertRaises(NotADirectoryError):
            self.left.sync(records(0, 1))
        self.assertFalse(list(target.iterdir()))


if __name__ == "__main__":
    unittest.main()
