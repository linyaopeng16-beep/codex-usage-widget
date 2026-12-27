"""Regression tests for history.py. All log inputs and timestamps are synthetic."""
import json
import sqlite3
import tempfile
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
        self.ids = {}
        self.rows = {A: [row("shared", 0, 50), row("week", 6, 20), row("month", 29, 40)],
                     B: [row("shared", 0, 50), row("old", 182, 30, "missing")]}
        self.enterContext(patch.object(h.dash, "sources", lambda home: sorted(self.versions)))
        self.enterContext(patch.object(h, "signature", self.versions.__getitem__))

        def files(paths, stats):
            self.reads.extend(paths)
            for path in paths:
                tx = dict(path=path, thread_id=self.ids.get(path,"hidden-"+path.name), records=self.rows[path])
                yield tx, Counter({NOW.date().isoformat(): 1}), []
        self.enterContext(patch.object(h.dash, "read_files", files))
        self.home = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.worker = h.History(self.home)

    def test_periods_dedup_and_midnight(self):
        report = self.worker.refresh(NOW)
        self.assertEqual((len(report["daily"]),len(report["hours"])), (182,30))
        self.assertEqual(report["hours"]["2026-10-09"][16], 50)
        self.assertEqual([r["tokens"] for r in report["periods"].values()], [140,110,70])
        self.assertEqual([r["pricedTokens"] for r in report["periods"].values()], [110,110,70])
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
        self.assertEqual(report["pricedTokens"], 0)

    def metadata(self, rows):
        db = sqlite3.connect(self.home / "state_5.sqlite")
        try:
            db.execute("CREATE TABLE threads(id, name, title, thread_source, model, first_user_message)")
            db.executemany("INSERT INTO threads VALUES(?,?,?,?,?,?)", rows)
            db.commit()
        finally:
            db.close()

    def test_list_dedup_periods_missing_prices_and_privacy(self):
        self.metadata([
            ("hidden-a.jsonl", "相同名称", "PRIVATE", "user", "gpt", "PRIVATE"),
            ("hidden-b.jsonl.zst", "相同名称", "PRIVATE", "subagent", "gpt", "PRIVATE"),
        ])
        report = self.worker.refresh(NOW)
        for period in ("all", "7", "30"):
            key = f"{period} tokens all 0"
            data = self.worker.command("list " + key)
            listing = data["listing"]
            expected = report["periods"][period]
            self.assertEqual(listing["key"], key)
            self.assertEqual(listing["total"], expected["sessions"])
            for metric in ("tokens", "cost", "unpriced"):
                self.assertEqual(listing[metric], expected[metric])
            self.assertEqual(sum(r["tokens"] for r in listing["rows"]), expected["tokens"])
            self.assertEqual(listing["rows"][0]["updated"], NOW.strftime("%Y-%m-%d %H:%M"))
            for value in ("PRIVATE", "hidden-", "shared", "jsonl"):
                self.assertNotIn(value, json.dumps(listing))
        full = self.worker.command("list all cost all 0")["listing"]
        self.assertEqual([r["title"] for r in full["rows"]], ["相同名称"] * 2)
        self.assertEqual([r["tokens"] for r in full["rows"]], [110,30])
        self.assertIsNone(full["rows"][1]["cost"])
        self.assertEqual(full["rows"][1]["unpriced"], 1)
        owned = self.worker.command("list all recent user 0")["listing"]
        self.assertEqual((owned["tokens"],owned["total"],owned["unpriced"]), (110,1,0))
        self.assertNotIn("listing", report)
        self.assertNotIn("相同名称", json.dumps(self.worker.snapshot, ensure_ascii=False))
        self.assertNotIn("listing", self.worker.command("refresh"))

    def test_in_memory_pagination_sort_and_refresh(self):
        self.rows.clear()
        self.versions.clear()
        for i in range(15):
            p = Path(f"{i}.jsonl")
            self.versions[p] = 1
            self.rows[p] = [row(str(i), i, 100 + i)]
        self.worker.refresh(NOW)
        with patch.object(h.dash, "sources", side_effect=AssertionError("rescan")), \
                patch.object(h, "_metadata", wraps=h._metadata) as metadata:
            recent = self.worker.command("list all recent user 0")["listing"]
            self.assertEqual([r["tokens"] for r in recent["rows"]], list(range(100,106)))
            pages = [self.worker.command(f"list all tokens all {i}")["listing"] for i in (0,1,2)]
            self.assertEqual([p["page"] for p in pages], [0,1,2])
            self.assertEqual([r["tokens"] for p in pages for r in p["rows"]], list(range(114,99,-1)))
            self.assertEqual(len({r["title"] for p in pages for r in p["rows"]}), 15)
            end = self.worker.command("list all tokens all 999")["listing"]
            self.assertEqual((end["page"],end["key"]), (2,"all tokens all 999"))
            self.assertEqual(metadata.call_count, 1)
        self.rows.clear()
        self.versions.clear()
        empty = self.worker.command("refresh all recent user 0")["listing"]
        self.assertEqual((empty["rows"],empty["page"],empty["total"]), ([],0,0))
        for invalid in ("list", "list all recent all -1", "list 3 recent all 0",
                        "refresh all money user 1", "list all cost bad 1", "bogus"):
            self.assertFalse(self.worker.command(invalid)["ok"])

    def test_jump_targets_follow_the_row_and_never_enter_summary(self):
        self.rows.clear()
        self.versions.clear()
        ids = [f"12345678-1234-7123-8123-{i:012x}" for i in range(8)]
        for i, tid in enumerate(ids):
            p = Path(f"source-{i}.jsonl")
            self.versions[p] = 1
            self.ids[p] = tid
            self.rows[p] = [row(f"call-{i}", i, 100 + i)]
        self.metadata([(tid, "同名", None, "user", "gpt", None) for tid in ids])
        with sqlite3.connect(self.home / "state_5.sqlite") as db:
            db.execute("ALTER TABLE threads ADD COLUMN archived DEFAULT 0")
            db.execute("UPDATE threads SET archived=1 WHERE id=?", (ids[-1],))
        db.close()
        self.worker.refresh(NOW)
        for order in ("tokens", "recent", "cost"):
            data = [self.worker.command(f"list all {order} user {i}") for i in range(2)]
            rows = [r for item in data for r in item["listing"]["rows"]]
            self.assertEqual(len(rows), len(ids))
            self.assertEqual({r["title"] for r in rows}, {"同名"})
            self.assertEqual({r["threadId"] for r in rows}, set(ids))
            for r in rows:
                self.assertEqual(r["threadId"], ids[r["tokens"] - 100])
                self.assertEqual(r["archived"], r["threadId"] == ids[-1])
            for item in data:
                page = item.pop("listing")
                self.assertEqual(item, self.worker.report)
                for tid in set(ids) - {r["threadId"] for r in page["rows"]}:
                    self.assertNotIn(tid, json.dumps(page))
        for report in (self.worker.report, self.worker.snapshot):
            encoded = json.dumps(report)
            self.assertNotIn("threadId", encoded)
            self.assertNotIn(ids[0].split("-")[0], encoded)

    def test_no_jump_for_invalid_or_unindexed_ids_and_background_work(self):
        valid = "12345678-1234-7123-8123-000000000001"
        bad = [valid + "?view=review", valid + "/other", "hidden.jsonl", "00000000-0000-0000-0000-000000000000"]
        self.metadata([(valid,"task",None,"subagent","gpt",None)]
                      + [(tid,"invalid",None,"user","gpt",None) for tid in bad])
        for other in bad + [valid[:-1] + "2"]:
            self.ids.update({A:valid, B:other})
            for p in self.versions:
                self.versions[p] += 1
            self.worker.refresh(NOW)
            listing = self.worker.command("list all recent all 0")["listing"]
            self.assertEqual([r["kind"] for r in listing["rows"]], ["agent","user"])
            self.assertNotIn("threadId", json.dumps(listing))
            self.assertNotIn(other, json.dumps(listing))

    def test_sidebar_id_priority_archive_and_rename(self):
        a,b = "hidden-a.jsonl","hidden-b.jsonl.zst"
        self.metadata([(a,"当前名称","旧摘要","user","gpt","private"),
                       (b,None,"旧摘要","user","gpt","private")])
        index = self.home / "session_index.jsonl"
        index.write_text("\n".join(json.dumps({"id":tid,"thread_name":name})
                                    for tid,name in [(a,"旧名称"),(b,"索引1"),(b,"索引2")]),encoding="utf8")
        with sqlite3.connect(self.home / "state_5.sqlite") as db:
            db.execute("ALTER TABLE threads ADD COLUMN archived DEFAULT 0")
            db.execute("UPDATE threads SET archived=1 WHERE id=?", (b,))
        db.close()
        def read():
            self.worker.refresh(NOW)
            return self.worker.command("list all tokens user 0")["listing"]["rows"]
        rows = read()
        self.assertEqual([(r["title"],r["archived"]) for r in rows],[("当前名称",False),("索引2",True)])
        with sqlite3.connect(self.home / "state_5.sqlite") as db:
            db.execute("UPDATE threads SET name=?,archived=0 WHERE id=?", ("新名称",b))
        db.close()
        new = read()
        self.assertEqual((new[1]["title"],new[1]["archived"]), ("新名称",False))
        for field in ("tokens","cost","updated"):
            self.assertEqual([r[field] for r in rows],[r[field] for r in new])
        self.assertNotIn("新名称",json.dumps(self.worker.snapshot,ensure_ascii=False))

    def test_sidebar_captions_and_attachments(self):
        media = "# Files mentioned by the user:\n## hidden.png: C:/hidden.png\nImage attachment: true\n## My request:\n"
        docs = "# Files mentioned by the user:\n## hidden.txt: C:/hidden.txt"
        values = ["剪辑方案",media,docs,media,"密码 12345678","a"*41,"多行\n正文","无确认", "private"]
        self.metadata([(str(i), None, v, "user", "gpt", v) for i,v in enumerate(values)])
        with sqlite3.connect(self.home / "state_5.sqlite") as db:
            db.execute("ALTER TABLE threads ADD COLUMN preview")
            db.execute("UPDATE threads SET preview=title WHERE id!='7'")
            db.execute("UPDATE threads SET name='改过的名称' WHERE id='8'")
        db.close()
        labels = h._metadata(self.home,{str(i):{"review":False} for i in range(len(values))})
        titles = [v[0] for v in labels.values()]
        self.assertEqual(titles[:4],["剪辑方案","图片附件 01","文件附件 01","图片附件 02"])
        self.assertTrue(all(n.startswith("未命名会话") for n in titles[4:8]))
        self.assertEqual(titles[8],"改过的名称")
        self.assertNotIn("hidden",str(labels))

    def test_url_drive_and_credential_filter(self):
        for name in ("https://example.org/post/123456789", "查看 http://example.com/page"):
            self.assertEqual(h._display_name(name),name)
        self.assertEqual(h._display_name(r"整理 C:\Local Folder\notes.txt"),"整理 […]")
        for raw in (r"C:\private\notes.txt", "file:///c:/notes", "https://example.org/?key=private",
                    "https://example.org/private#anchor","https://user:pass@example.org", "sk-"+"x"*25):
            self.assertFalse(h._display_name(raw))

    def test_index_fallback_sanitization_and_review(self):
        self.rows[A].append(row("unknown", 1, 25, "missing"))
        self.rows[B] = [row("auto", 0, 200, "codex-auto-review")]
        self.metadata([
            ("hidden-a.jsonl", None, "PRIVATE", "user", "gpt", "PRIVATE"),
            ("hidden-b.jsonl.zst", r"C:\private\notes.txt", "PRIVATE", "review", "gpt", "PRIVATE"),
        ])
        self.worker.refresh(NOW)
        first = self.worker.command("list all recent all 0")["listing"]
        self.assertNotIn("PRIVATE", json.dumps(first))
        self.assertNotIn("private", json.dumps(first))
        index = self.home / "session_index.jsonl"
        entry = {"id":"hidden-a.jsonl", "thread_name":"会话\n标题\x00" + "字"*120}
        index.write_text("bad\n" + json.dumps(entry), encoding="utf8")
        self.worker.refresh(NOW)
        owned = self.worker.command("list all recent user 0")["listing"]
        self.assertEqual(owned["total"],1)
        self.assertEqual(owned["tokens"],135)
        self.assertGreater(owned["cost"],0)
        self.assertEqual(owned["unpriced"],1)
        title = owned["rows"][0]["title"]
        self.assertEqual(len(title),100)
        self.assertTrue(title.startswith("会话 标题字"))
        full = self.worker.command("list all tokens all 0")["listing"]
        self.assertEqual(full["rows"][0]["kind"], "review")
        self.assertEqual(full["total"],2)


if __name__ == "__main__":
    unittest.main()
