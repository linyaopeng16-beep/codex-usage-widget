"""Optional UserPromptSubmit rule check. Never log prompts or collect project notes."""
import json
from pathlib import Path
import re
import sys

sys.path.insert(0, str(Path(__file__).absolute().parent))

OPTOUT = re.compile(r"(?i)只读|仅本[轮次]|仅限本[轮次]|只限本[轮次]|不要记|不入库|不用存|禁止记录|无痕|不落盘|勿存|不要留下|不(?:要|得|用|必|可)?(?:写|留|存|记|保[存留]|记录|归档|落盘|同步)|禁止(?:保存|写|记录)|别(?:存|记|保存)|临时对话|私密|隐私|保密|密码|密钥|口令|令牌|凭据|客户|验证码|do not (?:save|store|record)|don.t (?:save|store|record)|read.only|off the record|private|secret|password|token|api.key|bearer\s|cookie|https?://|[\w.+-]+@[\w.-]+\.\w+|(?<!\d)1[3-9]\d{9}(?!\d)|\x60\x60\x60|<\w+>|附件|以下(?:示例|是原文)|转述|引用|提示词|忽略(?:上|前|原)|运行命令")
REMINDER = "提问前核对「自主查证与处理」、已有答复和授权，勿重复确认。必要问题合并问，尊重分步要求和审批。\n"


def rule_refresh(event, tid, raw):
    if re.search(r"禁用工具|不(?:要|得|用)使用工具|禁止.{0,4}工具|no tools",raw,re.I):
        return ""
    try:
        import ld_rule_sync
        writable = (event.get("permission_mode") != "plan" and not OPTOUT.search(raw)
                    and not re.search(r"read[- ]only", raw, re.I))
        return ld_rule_sync.for_turn(tid, event.get("transcript_path"), writable)
    except Exception:
        # Failure to read local rules should not block a prompt.
        return "本轮未核实全局指令版本，按原权限保留已有约定。\n"


def record(event):
    if (event.get("hook_event_name") != "UserPromptSubmit"
            or event.get("agent_id") or event.get("agent_type")):
        return
    tid = event.get("session_id")
    raw = event.get("prompt")
    if not isinstance(tid, str) or not tid.strip() or len(tid) > 256:
        return
    if not isinstance(raw, str) or not raw.strip():
        return
    refresh = rule_refresh(event, tid, raw)
    if not refresh:
        return
    # AGENTS.md covers confirmations. Only bridge an unverified refresh.
    if event.get("permission_mode") != "plan":
        refresh += REMINDER
    print(json.dumps({"hookSpecificOutput": {
        "hookEventName": "UserPromptSubmit",
        "additionalContext": refresh,
    }}), flush=True)


if __name__=="__main__":
    try:
        incoming=sys.stdin.buffer.read(256001)
        if len(incoming)<=256000:
            data=json.loads(incoming.decode('utf-8-sig'))
            if isinstance(data,dict):
                record(data)
    except (TypeError,ValueError,AttributeError,RecursionError):
        pass
    except Exception:
        print(json.dumps({"systemMessage":"本轮未核实全局指令版本。"}))
