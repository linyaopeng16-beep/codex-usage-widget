"""Local account attribution and compact, de-duplicated inputs for device sync."""
from collections import Counter
from hashlib import sha256
import json

from history import dash, signature
from meter_data import _thread_file
from meter_route import RouteReader


def _owner(meta, thread):
    user, account = meta.get("creator_user_id"), meta.get("creator_account_id")
    # Older sessions predate the scope flag. Never infer either ID from a
    # nearby thread, a display name, a login file or the current date.
    if (not isinstance(thread, str) or not thread or meta.get("id") != thread
            or meta.get("model_provider") != "openai"
            or meta.get("account_scoped", True) is not True
            or not all(isinstance(v, str) and v.strip() for v in (user, account))):
        return None
    key = json.dumps([user, account], separators=(",", ":")).encode()
    return sha256(b"codex-meter-owner-v1\0" + key).hexdigest()[:32]


def _compact(rows, account):
    records = {}
    skipped = 0
    prefix = b"codex-meter-response-v1\0" + account.encode() + b"\0"
    for row in rows:
        identity, tokens = row["keys"][0], row["total_tokens"]
        when = dash.tu._parse_iso_timestamp(row["created_at"])
        # Tuple keys are local row numbers or legacy counter snapshots.
        # They cannot identify a shared response on another machine.
        if not isinstance(identity, str) or not identity.strip() or not when:
            skipped += 1
            continue
        stamp = int(when.timestamp())
        if not (0 < tokens < 2**32 and 0 < stamp < 2**32):
            skipped += 1
            continue
        key = sha256(prefix + identity.encode()).digest()[:16]
        records.setdefault(key, (stamp, tokens))
    return records, skipped


class DeviceRecords:
    def __init__(self, home=dash.HOME):
        self.home = home.resolve()
        self.routes = RouteReader()
        self.cache = {}

    def _load(self, path):
        try:
            stamp = signature(path)
            if path in self.cache and self.cache[path][0] == stamp:
                return self.cache[path][1]
            owners, stats = set(), Counter()
            thread = dash.tu._rollout_thread_id(path)

            def observe(meta):
                # A fork can include its parent's header after the fork's own.
                # Only the first ID must match the file, but every owner must agree.
                owners.add(_owner(meta, meta.get("id") if owners else thread))

            result = next(dash.read_files([path], stats, on_meta=observe), None)
            if not result:
                return None, {}, 0, 1
            rows = result[0]["records"]
            owner = owners.pop() if len(owners) == 1 else None
            records, skipped = _compact(rows, owner) if owner else ({}, len(rows))
            data = owner, records, skipped, stats["bad_lines"]
            self.cache[path] = stamp, data
            return data
        except (OSError, ValueError, OverflowError):
            return None, {}, 0, 1

    def active(self, pid):
        """Bind only from the exact visible desktop thread, never from recency."""
        thread = self.routes.current(pid)
        if not thread:
            return None
        rows = dash.tu._state_db_query(self.home, """SELECT rollout_path FROM threads
            WHERE id=? AND thread_source='user'
              AND (originator IS NULL OR originator='Codex Desktop')""", (thread,))
        if len(rows) != 1 or not isinstance(rows[0][0], str):
            return None
        path = _thread_file(self.home, rows[0][0], thread)
        if path:
            owner = self._load(path)[0]
            if self.routes.current(pid) == thread:
                return owner
        return None

    def scan(self, account):
        """Return only scoped hashes, UTC seconds and counts for one binding."""
        paths = dash.sources(self.home)
        self.cache = {path: self.cache[path] for path in paths if path in self.cache}
        records = {}
        skipped = errors = 0
        for path in paths:
            owner, rows, missing, bad = self._load(path)
            if owner and owner != account:
                continue
            skipped += missing
            errors += bad
            for key, value in rows.items():
                records.setdefault(key, value)
        return records, skipped, errors
