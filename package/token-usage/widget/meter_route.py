"""Read Codex desktop navigation hints. No UI automation or persistent index."""
import os
import re
from datetime import datetime, timedelta, timezone
from pathlib import Path
from uuid import UUID


_NAV = re.compile(
    rb"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?Z info "
    rb"\[electron-message-handler\] IAB_LIFECYCLE received .*?"
    rb"\bownerRoutePath=([^\s]+)"
)
_THREAD = re.compile(rb"/local/([0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12})")


def _thread(route):
    if route.startswith(b"/local/client-new-thread:"):
        return ""
    if not route.startswith(b"/local/"):
        return "" if route.startswith(b"/") else None
    match = _THREAD.fullmatch(route)
    if match:
        value = UUID(match[1].decode("ascii"))
        if value.version in range(1, 9):
            return str(value)
    return None


def _logs(root, pid):
    """The app uses UTC dates. Sort rotation numbers numerically, not by mtime."""
    today = datetime.now(timezone.utc).date()
    for date in (today, today - timedelta(days=1)):
        folder = root / date.strftime("%Y/%m/%d")
        matches = []
        for path in folder.glob(f"codex-desktop-*-{pid}-t0-i1-*.log"):
            stamp, _, idx = path.stem.rpartition("-t0-i1-")[2].partition("-")
            if stamp.isdigit() and idx.isdigit() and not path.is_symlink():
                matches.append((int(stamp), int(idx), path))
        for _, _, path in sorted(matches, reverse=True):
            yield path


class RouteReader:
    """A UUID is a local thread, '' is a non-thread page, None means unknown."""

    def __init__(self):
        base = os.environ.get("LOCALAPPDATA")
        self.root = Path(base) / "Codex" / "Logs" if base else None
        self._pid = self._file = self._route = None
        self._offset = 0

    def current(self, pid: int) -> str | None:
        if not self.root or not isinstance(pid, int) or pid < 1:
            return None
        if self._pid != pid:
            self._pid, self._file, self._route, self._offset = pid, None, None, 0
        try:
            paths = _logs(self.root, pid)
            latest = next(paths, None)
            if latest is None:
                return None
            with latest.open("rb") as stream:
                key = (latest, os.fstat(stream.fileno()).st_ino)
                # Windows directory listings can show zero bytes until the writer closes.
                end = stream.seek(0, os.SEEK_END)
                if key != self._file or end < self._offset:
                    self._offset = 0
                    if self._file and self._file[0] == latest:
                        self._route = None
                found, route, self._offset = self._scan(stream, self._offset, end)
                if found:
                    self._route = route
                elif self._file is None:
                    # A new day or log segment may begin before the next navigation.
                    prior = next(paths, None)
                    if prior:
                        with prior.open("rb") as prev:
                            _, self._route, _ = self._scan(prev, 0, prev.seek(0, os.SEEK_END))
                self._file = key
                return self._route
        except OSError:
            return None

    @staticmethod
    def _scan(stream, offset, end):
        stream.seek(offset)
        found, route = False, None
        while offset < end:
            line = stream.readline(end - offset)
            if not line.endswith(b"\n"):
                break  # Retry from the beginning of a partially written line next time.
            offset += len(line)
            if b"ownerRoutePath=" in line:
                match = _NAV.match(line)
                if match:
                    found, route = True, _thread(match[1])
        return found, route, offset
