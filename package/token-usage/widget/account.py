"""Read only account aggregates on demand through the installed Codex app server."""
from datetime import date, datetime
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from threading import Timer


def executable():
    """Use official install locations, never a command from PATH or the working directory."""
    local = Path(os.environ.get("LOCALAPPDATA", ""))
    if not local.is_absolute():
        return None
    root = local / "OpenAI/Codex/bin"
    choices = (p for p in root.glob("*/codex.exe") if re.fullmatch("[0-9a-fA-F]{16}", p.parent.name))
    files = sorted(choices, key=lambda p: p.stat().st_mtime_ns, reverse=True)
    files.extend([root / "codex.exe", local / "Programs/OpenAI/Codex/bin/codex.exe",
                  local / "Programs/Codex/resources/codex.exe"])
    for path in files:
        if path.is_file() and path.resolve() == path:
            return path


def _count(value, maximum=2**63-1):
    return value if type(value) is int and 0 <= value <= maximum else None


def snapshot(usage, limits, now):
    """Allowlist counters and quota reset times. Missing data is not a zero."""
    result = dict(ok=True, today=now.date().isoformat(), stamp=now.strftime("%H:%M"), daily={})
    summary = usage.get("summary")
    if isinstance(summary, dict):
        for key, name in (("lifetimeTokens", "lifetime"), ("peakDailyTokens", "peak"),
                          ("currentStreakDays", "streak"), ("longestStreakDays", "longest")):
            n = _count(summary.get(key), 2**31-1 if key.endswith("Days") else 2**63-1)
            if n is not None:
                result[name] = n
    buckets = usage.get("dailyUsageBuckets")
    for item in buckets if isinstance(buckets, list) else ():
        if not isinstance(item, dict):
            continue
        day, tokens = item.get("startDate"), _count(item.get("tokens"))
        if tokens is None or not isinstance(day, str):
            continue
        try:
            if date.fromisoformat(day).isoformat() == day:
                result["daily"][day] = tokens
        except ValueError:
            continue
    if not result["daily"] and "lifetime" not in result and "peak" not in result:
        return dict(ok=False, error="unavailable")

    by_id = limits.get("rateLimitsByLimitId")
    quota = by_id.get("codex") if isinstance(by_id, dict) else None
    if not isinstance(quota, dict):
        quota = limits.get("rateLimits")
    if isinstance(quota, dict) and quota.get("limitId") in (None, "codex"):
        for window in (quota.get("primary"), quota.get("secondary")):
            if not isinstance(window, dict):
                continue
            minutes = _count(window.get("windowDurationMins"))
            window_id = {10080: "weekly", 300: "fiveHour"}.get(minutes)
            used = window.get("usedPercent")
            if window_id and type(used) in (int, float) and 0 <= used <= 100:
                result[window_id + "Remaining"] = 100 - used
                key = window_id + "ResetsAt"
                result.pop(key, None)  # Never pair one window's time with another's percentage.
                reset = _count(window.get("resetsAt"))
                # The app server reports Unix seconds. Allow a minute of clock skew.
                if reset and now.timestamp() < reset <= now.timestamp() + minutes * 60 + 60:
                    result[key] = reset
    return result


class Unavailable(Exception):
    pass


def _send(child, message):
    child.stdin.write(json.dumps(message) + "\n")
    child.stdin.flush()


def _read(child, method, number, **kwargs):
    _send(child, dict(method=method, id=number, **kwargs))
    while True:
        line = child.stdout.readline(2**21)
        if not line.endswith("\n"):
            raise Unavailable("unavailable")
        response = json.loads(line)
        if not isinstance(response, dict) or "method" in response or response.get("id") != number:
            continue
        if isinstance(response.get("result"), dict):
            return response["result"]
        error = response.get("error")
        if not isinstance(error, dict):
            raise Unavailable("unavailable")
        message = str(error.get("message", "")).lower()
        if error.get("code") == -32601 or "unknown method" in message or "unknown variant" in message:
            raise Unavailable("unsupported")
        if any(s in message for s in ("auth", "login", "log in", "sign in", "401", "api key")):
            raise Unavailable("auth")
        raise Unavailable("unavailable")


def refresh(timeout=12, limits_timeout=3, on_usage=None):
    cli = executable()
    if not cli:
        return dict(ok=False, error="missing")
    with subprocess.Popen([str(cli), "app-server", "--listen", "stdio://"], cwd=cli.parent,
                          stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                          encoding="utf-8", creationflags=subprocess.CREATE_NO_WINDOW) as child:
        timed_out = False

        def expire():
            nonlocal timed_out
            timed_out = True
            child.kill()

        timer = Timer(timeout, expire)
        timer.start()
        try:
            version_file = Path(__file__).resolve().parents[1] / "VERSION"
            version = version_file.read_text(encoding="ascii").strip() if version_file.is_file() else "dev"
            info = dict(name="codex_meter", title="Codex Meter", version=version)
            _read(child, "initialize", 0, params=dict(clientInfo=info))
            _send(child, dict(method="initialized"))
            usage = _read(child, "account/usage/read", 1)
            queried = datetime.now()
            first = snapshot(usage, {}, queried)
            if not first["ok"]:
                return first
            if on_usage is not None:
                on_usage(dict(first, partial=True))
            # A slow optional quota lookup must not stall an already successful Token query.
            quota_timer = Timer(limits_timeout, expire)
            quota_timer.start()
            try:
                limits = _read(child, "account/rateLimits/read", 2, params={})
            except (Unavailable, OSError, ValueError):
                limits = {}  # Optional limits must not hide a successful usage read.
            finally:
                quota_timer.cancel()
            return snapshot(usage, limits, queried)
        except (Unavailable, OSError, ValueError) as exc:
            reason = str(exc) if isinstance(exc, Unavailable) else "unavailable"
            return dict(ok=False, error="timeout" if timed_out else reason)
        finally:
            timer.cancel()
            try:
                child.stdin.close()
            except OSError:
                pass
            try:
                child.wait(timeout=2)
            except subprocess.TimeoutExpired:
                child.kill()


def serve(commands, emit):
    for command in commands:
        try:
            action = command.strip()
            if action == "stream":
                report = refresh(on_usage=emit)
            elif action == "refresh":
                report = refresh()  # Preserve the original one-line protocol.
            else:
                report = dict(ok=False, error="unavailable")
        except BrokenPipeError:
            break
        except Exception:
            report = dict(ok=False, error="unavailable")
        emit(report)


if __name__ == "__main__":
    def send(report):
        print(json.dumps(report, separators=(",", ":"), ensure_ascii=True, allow_nan=False), flush=True)

    try:
        serve(sys.stdin, send)
    except BrokenPipeError:
        pass
