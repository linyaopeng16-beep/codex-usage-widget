"""Offline tests for batch accounting with synthetic, in-memory events."""
import io
import json
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parent))
import usage_core as core


def line(second, tag, **fields):
    return json.dumps({"timestamp": f"2026-12-25T12:00:{second:02d}Z",
                       "type": tag, "payload": fields}) + "\n"


def parse(events):
    return core._read_transcript(Path("sample.jsonl"), max_bytes=65536,
                                 usage_stream=io.StringIO(events))


USAGE = {"input_tokens": 100, "cached_input_tokens": 60, "cache_write_input_tokens": 10,
         "output_tokens": 30, "reasoning_output_tokens": 7, "total_tokens": 130}
RATE = core.load_pricing_catalog()
MODEL = "gpt-6.3-astra"
INITIAL = line(0, "session_meta", id="demo") + line(0, "turn_context", model=MODEL)
START = line(0, "event_msg", type="task_started")
REPORT = line(2, "token_usage_record", response_id="one", usage=USAGE)
SNAPSHOT = line(2, "event_msg", type="token_count", info={"last_token_usage": USAGE,
                "total_token_usage": USAGE, "model_context_window": 1000})


class AccountingTests(unittest.TestCase):
    def test_mixed_duplicate_and_fork(self):
        first = parse(INITIAL + START + REPORT + SNAPSHOT + REPORT)
        second = parse(INITIAL + REPORT + line(3, "response_item", type="function_call_output")
                       + line(7, "token_usage_record", response_id="two", usage=USAGE))
        self.assertEqual(first["context"], {"used_tokens": 130, "max_tokens": 1000})
        consumed = set()
        result = core._summarize_transcript([first, second], consumed, RATE)
        self.assertEqual(result["totals"]["calls"], 2)
        self.assertEqual(result["totals"]["total_tokens"], 260)
        self.assertEqual(result["totals"]["thinking_tokens"], 14)
        self.assertAlmostEqual(result["speed_records"][0]["cost_usd"], .001564)
        self.assertEqual(core.speed_telemetry.compute_speed(result["speed_records"])["weighted_avg_tps"], 10)
        self.assertFalse(core._summarize_transcript([first], consumed, RATE)["speed_records"])

    def test_legacy_and_incomplete_lines(self):
        tx = parse(INITIAL + START + SNAPSHOT + SNAPSHOT + '{"partial":')
        result = core._summarize_transcript([tx], set(), RATE)
        self.assertEqual(result["totals"]["total_tokens"], 130)
        self.assertEqual(result["latest_model"], MODEL)
        self.assertEqual(result["speed_records"][0]["when"].hour, 12)

    def test_price_tier_uses_entire_prompt_and_keeps_unknown_unpriced(self):
        def price(n, model=MODEL):
            tx = parse(line(0, "token_usage_record", model=model, response_id="cost",
                            usage={"input_tokens": n, "cached_input_tokens": n - 1,
                                   "output_tokens": 20}))
            return core._summarize_transcript([tx], set(), RATE)["speed_records"][0]
        self.assertAlmostEqual(price(272000)["cost_usd"], (8 + 271999*.4 + 20*40)/1e6)
        self.assertAlmostEqual(price(272001)["cost_usd"], (16 + 272000*.8 + 20*60)/1e6)
        self.assertEqual(price(10, "private")["unpriced_calls"], 1)
        self.assertIsNone(price(10, "private")["cost_usd"])
        self.assertEqual(price(10, MODEL + "-2026-12-25")["cost_usd"], price(10)["cost_usd"])


if __name__ == "__main__":
    unittest.main()
