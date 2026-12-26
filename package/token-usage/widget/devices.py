"""Opt-in local folder sync. Only Exchange writes to the shared folder."""
import base64
from datetime import datetime, timedelta
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import sys
from uuid import uuid4

sys.path.insert(0, str(Path(__file__).resolve().parent))
from device_records import DeviceRecords, dash
from device_exchange import Exchange


def settings_path(home=dash.HOME):
    suffix = ""
    if home.resolve() != (Path.home() / ".codex").resolve():
        suffix = "-" + sha256(os.fsencode(os.path.normcase(home.resolve()))).hexdigest()[:16]
    return Path(os.environ["LOCALAPPDATA"]) / "CodexUsageWidget" / f"devices-v1{suffix}.json"


def totals(peers, device, now):
    start = now.replace(hour=0, minute=0, second=0, microsecond=0)
    # Compare instants at local midnights, including days with a DST transition.
    cutoffs = [int((start - timedelta(days=n)).timestamp()) for n in (0, 6, 29)]
    end = int((start + timedelta(days=1)).timestamp())

    def row(records):
        day = week = month = total = latest = 0
        for when, tokens in records.values():
            if when >= end:
                continue
            latest = max(latest, when)
            total += tokens
            if when >= cutoffs[2]:
                month += tokens
                if when >= cutoffs[1]:
                    week += tokens
                    if when >= cutoffs[0]:
                        day += tokens
        return dict(today=day, week=week, month=month, total=total,
                    last=datetime.fromtimestamp(latest).strftime("%m/%d %H:%M") if latest else None)

    unique, devices = {}, []
    conflicts = duplicates = 0
    for key, records in sorted(peers.items()):
        if records:
            devices.append(dict(row(records), name=key[:6].upper(), local=key == device))
        for digest, value in records.items():
            if digest in unique:
                duplicates += 1
                conflicts += unique[digest] != value
            else:
                unique[digest] = value
    devices.sort(key=lambda d: (not d["local"], -d["today"], d["name"]))
    return dict(devices=devices, total=row(unique), duplicates=duplicates, conflicts=conflicts)


class Devices:
    def __init__(self, path=None, source=None):
        self.path = path or settings_path()
        self.source = source or DeviceRecords()
        self.channel = self.snapshot = None

    def _load(self):
        try:
            with self.path.open("rb") as f:
                data = json.loads(f.read(32768))
        except FileNotFoundError:
            return {}
        if not isinstance(data, dict) or not re.fullmatch("[0-9a-f]{32}", data.get("device", "")):
            raise ValueError
        if "folder" in data and (not Path(data["folder"]).is_absolute()
                                  or not re.fullmatch("[0-9a-f]{32}", data.get("account", ""))):
            raise ValueError
        return data

    def _save(self, data):
        self.path.parent.mkdir(parents=True, exist_ok=True)
        temp = self.path.with_suffix(".json.new")
        temp.write_text(json.dumps(data), encoding="ascii")
        temp.replace(self.path)
        self.channel = self.snapshot = None

    def command(self, line):
        action, *args = line.strip().split()
        try:
            settings = self._load()
        except (OSError, ValueError, TypeError, RecursionError):
            if action != "stop":
                return dict(status="config", enabled=True)
            settings = {}
        device = settings.get("device")
        enabled = "folder" in settings
        if action == "stop":
            # Keep the anonymous client ID stable when reconnecting. Never delete shared data.
            self._save(dict(device=device or uuid4().hex))
            return dict(status="off", enabled=False)
        if action == "sync" and not enabled:
            return dict(status="off", enabled=False)
        if action not in ("connect", "sync") or len(args) != (2 if action == "connect" else 1):
            raise ValueError
        pid = int(args[0])
        account = self.source.active(pid)
        if not account:
            return dict(status="account", enabled=enabled)
        if action == "connect":
            folder = Path(base64.b64decode(args[1], validate=True).decode("utf-8"))
            if not folder.is_absolute() or not folder.is_dir() or folder.is_symlink() or folder.is_junction():
                return dict(status="folder", enabled=enabled)
            device = device or uuid4().hex
            settings = dict(account=account, device=device, folder=str(folder))
            self._save(settings)
        elif settings["account"] != account:
            return dict(status="changed", enabled=True)
        folder = Path(settings["folder"])
        if not self.channel or (self.channel.folder, self.channel.account, self.channel.device) != (folder, account, device):
            self.channel = Exchange(folder, account, device)
            self.snapshot = None
        local, skipped, errors = self.source.scan(account)
        if self.source.active(pid) != account:
            return dict(status="account", enabled=True)
        try:
            peers, broken, written, read = self.channel.sync(local)
        except OSError:
            return dict(self.snapshot or {}, status="offline", enabled=True, written=0, read=0)
        now = datetime.now()
        report = totals(peers, device, now)
        self.snapshot = dict(report, stamp=now.strftime("%H:%M"), skipped=skipped,
                             errors=errors + broken + report["conflicts"])
        return dict(self.snapshot, status="ready", enabled=True, written=written, read=read)


if __name__ == "__main__":
    worker = Devices()
    for request in sys.stdin:
        try:
            result = worker.command(request)
            reply = json.dumps(result, separators=(",", ":"), ensure_ascii=True)
        except Exception:
            reply = '{"status":"error","enabled":true}'
        try:
            print(reply, flush=True)
        except OSError:
            break
