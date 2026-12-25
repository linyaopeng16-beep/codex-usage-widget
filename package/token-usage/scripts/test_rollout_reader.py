"""Synthetic coverage for the isolated Windows runtime, no Codex state needed."""
from collections import Counter
from compression import zstd
from io import BytesIO
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parent))
import dashboard
import rollout_reader as reader


THREAD = "00000000-0000-4000-8000-000000000001"


def event(second, kind, **payload):
    value = dict(timestamp=f"2026-01-02T00:00:{second:02}Z", type=kind, payload=payload)
    return json.dumps(value, separators=(",", ":")).encode() + b"\n"


def fixture():
    usage = dict(input_tokens=100, cached_input_tokens=60, cache_write_input_tokens=10,
                 output_tokens=30, reasoning_output_tokens=7, total_tokens=130)
    return b"".join((
        event(0, "session_meta", id=THREAD, instructions="PRIVATE_TEXT"),
        event(0, "turn_context", model="gpt-6.3-astra"),
        event(0, "event_msg", type="task_started"),
        event(0, "response_item", type="message", role="user", content="PRIVATE_TEXT"),
        event(1, "response_item", type="function_call_output", output="PRIVATE_TEXT"+"X"*2**21),
        event(3, "token_usage_record", response_id="r1", usage=usage),
        event(3, "event_msg", type="token_count", info=dict(last_token_usage=usage,
              total_token_usage=usage, model_context_window=1000)),
        event(3, "response_item", type="message", role="assistant", content="PRIVATE_TEXT"),
        event(4, "event_msg", type="task_complete", time_to_first_token_ms=1320, duration_ms=4000)
    )).rstrip(b"\n")


class ReaderTests(unittest.TestCase):
    def test_plain_and_split_archive_match(self):
        data = fixture()
        with tempfile.TemporaryDirectory() as folder:
            plain = Path(folder) / "data.jsonl"
            compressed = plain.with_suffix(".jsonl.zst")
            plain.write_bytes(data)
            split = len(data) // 2
            compressed.write_bytes(zstd.compress(data[:split]) + zstd.compress(data[split:]))
            output = b"".join(reader.accounting_lines(compressed, expected_id=THREAD))
            self.assertNotIn(b"PRIVATE_TEXT", output)
            self.assertLess(len(output), 2048)
            results = [dashboard.collect([p], THREAD) for p in [plain, compressed]]
            for key in ("current", "periods", "daily"):
                self.assertEqual(results[0][key], results[1][key])
            merged = dashboard.collect([plain, compressed], THREAD)
            self.assertEqual(merged["periods"]["all"], results[0]["periods"]["all"])
            self.assertEqual(merged["stats"]["duplicates"], 1)
            current = merged["current"]
            for key, value in dict(tokens=130, used=130, capacity=1000, messages=2,
                                   fresh=30, read=60, write=10, reasoning=7, output=30,
                                   tps=15.0, first=1.32, hit=60.0, calls=1).items():
                self.assertEqual(current[key], value, key)
            self.assertGreater(current["cost"], 0)

    def test_bad_frame_does_not_publish_partial_totals(self):
        with tempfile.TemporaryDirectory() as folder:
            good = Path(folder) / "data.jsonl"
            bad = Path(folder) / "broken.jsonl.zst"
            good.write_bytes(fixture())
            bad.write_bytes(zstd.compress(good.read_bytes()) + zstd.compress(b"partial")[:-1])
            stats = Counter()
            files = list(dashboard.read_files([bad, good], stats))
            self.assertEqual((len(files), stats["files"], stats["errors"]), (1, 1, 1))
            self.assertEqual(files[0][0]["path"], good)

    def test_large_partial_line_keeps_newline_state(self):
        chunk = b"X" * reader._CHUNK * 3
        self.assertLessEqual(len(reader.read_line(BytesIO(chunk))), 512)
        stream = BytesIO(chunk + b"\nnext\n")
        self.assertTrue(reader.read_line(stream).endswith(b"\n"))
        self.assertEqual(reader.read_line(stream), b"next\n")


if __name__ == "__main__":
    unittest.main()
