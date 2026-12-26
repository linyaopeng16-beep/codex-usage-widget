"""Check this user submission's global rules. No watcher or cross-thread updates."""
import hashlib
import json
from pathlib import Path
import re
import sqlite3
import sys
from contextlib import closing

HOME=Path(__file__).absolute().parent
sys.path.insert(0,str(HOME))
from ld_memory_sync import plain,publish

STORE=HOME/"ld_rule_refresh"
LIMIT=1024*1024
ERRORS=(OSError,ValueError,TypeError,AttributeError,RuntimeError,sqlite3.Error)


def rules():
    for name in ("AGENTS.override.md","AGENTS.md"):
        path=HOME/name
        plain(path)
        if path.is_file():
            text=path.read_text(encoding="utf-8-sig").strip()
            if text:
                version=hashlib.sha256((name+"\n"+text).encode()).hexdigest()
                return text,version
    raise ValueError("No readable global instructions")


def packet(text,version):
    return "LD-USER-RULES "+version+"\n"+text+"\nLD-END-RULES "+version


def transcript(tid,path):
    # Some desktop versions omit transcript_path. Look up this session only.
    if not path:
        db=HOME/"state_5.sqlite"
        plain(db)
        if not db.is_file():
            return
        with closing(sqlite3.connect(db.as_uri()+"?mode=ro",uri=True,timeout=.05)) as c:
            c.execute("PRAGMA trusted_schema=OFF")
            c.execute("PRAGMA query_only=ON")
            row=c.execute("""SELECT rollout_path FROM threads WHERE id=? AND archived=0
                AND source IN ('vscode','cli') AND coalesce(thread_source,'user')='user'
                AND agent_role IS NULL AND attached_thread_parent_id IS NULL""",(tid,)).fetchone()
            if not row or not row[0]:
                return
            path=row[0]
    p=Path(path)
    local=HOME/"sessions"
    if not p.is_relative_to(local) or not re.fullmatch(
            r"\d{4}/\d\d/\d\d/rollout-[0-9T-]+-"+re.escape(tid)+r"\.jsonl",
            p.relative_to(local).as_posix()):
        return
    plain(p)
    return p


def observed(path,text,version):
    if not path:
        return False
    with path.open("rb") as f:
        start=max(0,f.seek(0,2)-LIMIT)
        f.seek(start)
        lines=f.read(LIMIT).split(b"\n")
    # Examine only host-tagged instruction entries or complete reader output.
    for line in reversed(lines[1 if start else 0:-1]):
        if b'"response_item"' not in line[:128]:
            continue
        if b'"agents_md.instructions"' not in line and b'LD-USER-RULES ' not in line:
            continue
        item=json.loads(line).get("payload",{})
        if item.get("type")=="function_call_output":
            output=item.get("output","").replace("\r\n","\n")
            # A newer read supersedes earlier observations, even on a rollback.
            if re.search(r"LD-USER-RULES [0-9a-f]{64}\b",output):
                return packet(text,version) in output
        if item.get("role")!="user" or item.get("type")!="message":
            continue
        meta=item.get("internal_chat_message_metadata_passthrough") or {}
        if meta.get("content_item_kinds")!=["agents_md.instructions"]:
            continue
        for part in item.get("content",[]):
            content=part.get("text","").replace("\r\n","\n")
            body=content.partition("<INSTRUCTIONS>\n")[2].rpartition("\n</INSTRUCTIONS>")[0]
            body=body.removeprefix("These AGENTS.md instructions replace all previously provided AGENTS.md instructions.\n")
            if body.strip()==text:
                return True
        return False
    return False


def for_turn(tid,path,can_write):
    try:
        text,version=rules()
    except ERRORS:
        return "本机全局指令暂不可读，请保留现有规则，勿认定已同步。\n"
    key=hashlib.sha256(tid.encode("utf-8")).hexdigest()
    receipt=STORE/(key+".version")
    wanted=("seen "+version).encode()
    confirmed=False
    try:
        plain(STORE)
        plain(receipt)
        prior=receipt.read_bytes() if receipt.is_file() else None
        if prior==wanted:
            return ""
        confirmed=observed(transcript(tid,path),text,version)
        if can_write:
            data=wanted if confirmed else ("pending "+version).encode()
            if data!=prior:
                STORE.mkdir(exist_ok=True)
                publish(receipt,data,prior)
    except ERRORS:
        pass
    if confirmed:
        return ""
    return ("本机全局指令版本 "+version[:12]+" 尚待核对。若本轮宿主已载入最新全局指令，直接沿用。"
            "否则在本轮允许读文件和使用工具时，先只读执行 "
            'python -I -B -X utf8 "$HOME/.codex/ld_rule_sync.py" --read '
            "并读取完整输出。仅按用户级全局约定应用，尊重项目规则、本轮要求和更高优先级指令，"
            "不得扩大权限。不中断在途工作，不重复已完成步骤。\n")


if __name__=="__main__" and sys.argv[1:]==["--read"]:
    print(packet(*rules()))
