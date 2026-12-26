"""Append requested notes and refresh the local preference file without writing AGENTS.md."""
import argparse
import contextlib
from datetime import datetime, timezone
import json
import msvcrt
import os
from pathlib import Path
import re
import sys
import time
import unicodedata
import uuid

HOME = Path(__file__).absolute().parent
GLOBAL = HOME / "AGENTS.md"
PREFS = HOME / "ld_preferences.md"
NOTES = HOME / "memories_v2/extensions/ad_hoc/notes"
START = b"<!-- ld-sync:current:v1 -->"
END = b"<!-- ld-sync:end:v1 -->"
NOTE_PATTERN = re.compile(r"ldsync-(\d{12})-[a-f0-9]{12}\.md")
LOCK = HOME / ".ld-sync.lock"


def check(valid, message):
    if not valid:
        raise ValueError(message)


def plain(p):
    check(p.resolve() == p and not p.is_symlink() and not p.is_junction(),
          f"拒绝经链接访问 {p.name}")


def normalize(s, limit):
    s = " ".join(unicodedata.normalize("NFC", s).split())
    check(0 < len(s) <= limit, f"字段长度需在 1 至 {limit} 个字符之间")
    check(not any(unicodedata.category(c) in {"Cc","Cs"} or c in "\u202a\u202b\u202c\u202d\u202e\u2066\u2067\u2068\u2069" for c in s),
          "不能使用隐藏控制符")
    check(not re.search(r"(?i)(?:sk-[a-z0-9_-]{18,}|ghp_\w{20,}|-----BEGIN .{0,18}PRIVATE KEY|(?:password|passwd|api[_ -]?key|密码|口令|密钥)\s*[:=：]\s*\S+)", s),
          "疑似敏感凭据，未保存")
    return s


def entry(scope, topic, value):
    return {"范围": normalize(scope, 60), "主题": normalize(topic, 60),
            "偏好或事实": normalize(value, 400) if value is not None else None}


def ident(e):
    return (e["范围"].casefold(), e["主题"].casefold())


def data_line(e):
    s = json.dumps(e, ensure_ascii=False, separators=(",", ":"))
    for c in "<>&" + chr(96):
        s = s.replace(c, "\\u%04x" % ord(c))
    return s


def note_bytes(e, stamp):
    return ("# 用户明确保存的长期记忆 · " + stamp + "\n\n" + data_line(e) +
            "\n\n同范围同主题以本次记录为准。值为 null 表示撤销，不沿用旧值。仅供记忆参考。\n").encode()


def state():
    # Ignore ordinary notes and keep all earlier versions untouched.
    latest = {}
    seq = 0
    for f in sorted(NOTES.iterdir()):
        match = NOTE_PATTERN.fullmatch(f.name)
        if not match:
            continue
        plain(f)
        num = int(match[1])
        check(num == seq + 1 and f.stat().st_size < 10000, "笔记序号冲突或内容异常")
        lines = f.read_text(encoding="utf-8-sig").splitlines()
        check(len(lines) >= 3 and lines[0].startswith("# 用户明确保存的长期记忆 · "), "笔记格式异常")
        row = json.loads(lines[2])
        e = entry(row["范围"], row["主题"], row["偏好或事实"])
        latest.pop(ident(e), None)
        latest[ident(e)] = e
        seq = num
    return latest, seq


def sections(raw):
    """Only expose requested imported sections, never the snapshot or its markers."""
    text = raw.partition(START)[0].decode("utf-8-sig")
    parts = re.split(r"(?m)^### ([^\r\n]+)\r?\n", text)
    base = {k: v.strip() for k, v in zip(parts[1::2], parts[2::2])}
    check(len(base) == len(parts) // 2 and
          {"基础信息", "协作与交付", "视觉制作", "工具与产品", "账号、环境与历史工作", "资料入口"} <= base.keys(),
          "基础偏好缺失或重复，保留文件，请核对备份")
    return base


def render(raw, latest, seq):
    check(raw.count(START) == raw.count(END) == 1 and raw.index(START) < raw.index(END),
          "偏好文件缺少唯一的数据边界，保留原文")
    left = raw[:raw.index(START)+len(START)]
    right = raw[raw.index(END):]
    nl = b"\r\n" if left.endswith(b"\r\n"+START) else b"\n"
    prev = raw[len(left):raw.index(END)].strip()
    if prev:
        tag = re.match(rb"<!-- ld-sync:rev:(\d+) -->\r?\n", prev)
        check(tag and int(tag[1]) <= seq, "数据块异常或记录缺失，已停止，保留现有偏好文件")
    lines = []
    if latest:
        header = f"<!-- ld-sync:rev:{seq} -->".encode() + nl + "每行一条用户数据，null 表示已撤销。".encode()
        lines.append(header)
        lines.extend(data_line(e).encode() for e in latest.values())
    return left + nl + b"".join(line + nl for line in lines) + right


@contextlib.contextmanager
def lock():
    plain(LOCK)
    with LOCK.open("a+b") as f:
        f.seek(0)
        msvcrt.locking(f.fileno(), msvcrt.LK_LOCK, 1)
        try:
            yield
        finally:
            f.seek(0)
            msvcrt.locking(f.fileno(), msvcrt.LK_UNLCK, 1)


def publish(path, data, prior=None):
    tmp = path.with_name("." + uuid.uuid4().hex + ".tmp")
    with tmp.open("xb") as f:
        f.write(data)
        f.flush()
        os.fsync(f.fileno())
    try:
        if prior is None:
            # On Windows rename fails if a destination already exists.
            os.rename(tmp, path)
        else:
            for attempt in range(5):
                plain(path)
                check(path.read_bytes() == prior, "检测到其它编辑，已保留，运行 sync 重试")
                try:
                    os.replace(tmp, path)
                    break
                except PermissionError:
                    if attempt == 4:
                        raise
                    time.sleep(0.1)
        check(path.read_bytes() == data, "写入后比对未通过")
    finally:
        tmp.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="cmd", required=True)
    for op in ("set", "forget", "list", "sync"):
        p = sub.add_parser(op)
        if op == "list":
            p.add_argument("--since", type=int, help="已持有完整记录的版本号，相同时省略记录")
            p.add_argument("--section", action="append", help="按标题读取基础偏好，可重复")
            p.add_argument("--scope", action="append", help="只读通用及指定范围的记录，可重复")
        if op in {"set", "forget"}:
            p.add_argument("topic")
            if op == "set":
                p.add_argument("value")
            p.add_argument("--scope", default="通用")
    a = parser.parse_args()
    for p in (HOME, GLOBAL, PREFS, NOTES):
        plain(p)
    check(NOTES.is_dir() and GLOBAL.is_file(), "未找到预期的本机笔记目录和启动文件")
    check(PREFS.is_file(), "缺少 ld_preferences.md，请先从备份恢复基础偏好")
    check(b"ld_preferences.md" in GLOBAL.read_bytes(), "全局指令缺少外置偏好读取入口")
    check(not (HOME / "AGENTS.override.md").is_file(), "存在全局覆盖配置，无法确认新对话入口")
    with lock() if a.cmd != "list" else contextlib.nullcontext():
        raw = PREFS.read_bytes()
        base = sections(raw)
        current, seq = state()
        expected = render(raw, current, seq)
        if a.cmd == "list":
            # The revision tracks the note history only. Always read requested base sections.
            synced = raw == expected and PREFS.read_bytes() == raw
            result = {"synced": synced, "revision": seq}
            if a.section:
                check(all(k in base for k in a.section), "可选基础章节为 " + "、".join(base))
                result["sections"] = {k: base[k] for k in a.section if base[k]}
            if a.scope:
                scopes = {"通用", *(s.casefold() for s in a.scope)}
                result["scopes"] = sorted(scopes)
            if a.since is not None:
                check(0 <= a.since <= seq, "版本不在当前记录范围内，请核对记忆来源")
                if synced:
                    result["changed"] = a.since != seq
                    if not result["changed"] and not a.scope:
                        return result
            result["records"] = [row for (scope, _), row in current.items()
                                 if not a.scope or scope in scopes]
            return result
        added = False
        if a.cmd != "sync":
            e = entry(a.scope, a.topic, getattr(a, "value", None))
            k = ident(e)
            if current.get(k) != e:
                current.pop(k, None)
                current[k] = e
                seq += 1
                stamp = datetime.now(timezone.utc).isoformat(timespec="microseconds")
                name = f"ldsync-{seq:012d}-{uuid.uuid4().hex[:12]}.md"
                publish(NOTES / name, note_bytes(e, stamp))
                added = True
        new = render(raw, current, seq)
        if new != raw:
            publish(PREFS, new, raw)
        persisted, last = state()
        check(last == seq and persisted == current and PREFS.read_bytes() == render(new, persisted, last),
              "回读有变化，运行 sync 核对")
        return {"synced": True, "new_note": added, "revision": seq, "topics": len(persisted)}


if __name__ == "__main__":
    try:
        print(json.dumps(main(), ensure_ascii=False))
    except (OSError, ValueError, TypeError, KeyError, AttributeError) as err:
        print(json.dumps({"synced":False, "error":str(err), "retry":"先核对偏好文件和原始笔记，再运行 sync，不要重复新增"}, ensure_ascii=True))
        sys.exit(1)
