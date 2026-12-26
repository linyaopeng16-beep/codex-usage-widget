"""Exchange de-identified counters in a private folder. One writer per device."""
import os
from pathlib import Path
import re
import stat
import struct
import tempfile
import zlib


_ID = re.compile("[0-9a-f]{32}")
_BLOCK = re.compile(r"[0-9]{8}\.cmu")
_ROW = struct.Struct("<16sII")  # response digest, UTC seconds, total tokens
_CRC = struct.Struct("<I")
_BATCH, _TAIL = 4096, 128
_MAX_BYTES = _CRC.size + _BATCH * _ROW.size


def _directory(path, create=False):
    # Cloud placeholders may be reparse points. Reject links and junctions,
    # rather than all reparse points, before traversing a shared directory.
    try:
        info = path.lstat()
    except FileNotFoundError:
        if not create:
            raise
        path.mkdir(exist_ok=True)
        info = path.lstat()
    if not stat.S_ISDIR(info.st_mode) or (
            os.name == "nt" and info.st_reparse_tag == stat.IO_REPARSE_TAG_MOUNT_POINT):
        raise NotADirectoryError("Invalid sync directory")


def _checksum(path, data):
    # Bind blocks to their namespace for accidental moves and partial copies.
    # As with all counters here, the user must trust the selected folder.
    key = "/".join(path.parts[-3:]).encode("ascii")
    return _CRC.pack(zlib.crc32(data, zlib.crc32(key)))


def _write(path, rows):
    data = b"".join(_ROW.pack(key, when, tokens) for key, (when, tokens) in rows.items())
    data += _checksum(path, data)
    temp = tempfile.NamedTemporaryFile(dir=path.parent, suffix=".tmp", delete=False)
    try:
        with temp:
            temp.write(data)
        os.replace(temp.name, path)
    except OSError:
        Path(temp.name).unlink(missing_ok=True)
        raise
    return len(data)


def _stamp(info):
    return info.st_size, info.st_mtime_ns, info.st_ctime_ns


class Exchange:
    def __init__(self, folder, account, device):
        self.folder = Path(folder)
        if not self.folder.is_absolute() or not _ID.fullmatch(account) or not _ID.fullmatch(device):
            raise ValueError("Invalid sync settings")
        self.account, self.device = account, device
        self.cache = {}

    def _read(self, entry, cache, remaining):
        """Never open unchanged blocks. Keep a prior good block on a torn copy."""
        path = Path(entry.path)
        info = entry.stat(follow_symlinks=False)
        size = info.st_size
        if not stat.S_ISREG(info.st_mode) or size // _ROW.size > remaining:
            return {}, 1, 0
        prior = self.cache.get(path)
        stamp = _stamp(info)
        if not _CRC.size < size <= _MAX_BYTES or (size - _CRC.size) % _ROW.size:
            if prior:
                cache[path] = prior
            return prior[1] if prior else {}, 1, 0
        if prior and stamp == prior[0]:
            cache[path] = prior
            return prior[1], prior[2], 0
        with path.open("rb", buffering=0) as stream:
            data = stream.read(size + 1)
        rows = {}
        if len(data) == size and data[-_CRC.size:] == _checksum(path, data[:-_CRC.size]):
            rows = {key: (when, tokens) for key, when, tokens in _ROW.iter_unpack(data[:-_CRC.size])
                    if when and tokens}
        bad = int(len(rows) != size // _ROW.size)
        if bad:
            rows = prior[1] if prior else {}
        cache[path] = stamp, rows, bad
        return rows, bad, len(data)

    def sync(self, records):
        """Return per-device records, damaged block count, bytes written and bytes read."""
        root = self.folder
        _directory(root)  # Never recreate a missing mount or chosen directory.
        for name in ("CodexMeter", "v1", self.account, self.device):
            root = root / name
            _directory(root, create=True)

        peers, cache = {}, {}
        errors = written = read = 0
        remaining = 1000000
        latest, tail = -1, {}
        devices = [root]
        with os.scandir(root.parent) as entries:
            for entry in entries:
                if entry.name != self.device and _ID.fullmatch(entry.name):
                    if len(devices) >= 64:
                        errors += 1
                        break
                    devices.append(Path(entry.path))
        for device in devices:
            rows = {}
            try:
                _directory(device)
                with os.scandir(device) as entries:
                    for entry in entries:
                        if not _BLOCK.fullmatch(entry.name):
                            continue
                        if remaining <= 0 or len(cache) >= 16384:
                            errors += 1
                            break
                        try:
                            block, bad, size = self._read(entry, cache, remaining)
                        except OSError:
                            if device == root:
                                raise
                            block, bad, size = {}, 1, 0
                        rows.update(block)
                        remaining -= len(block)
                        errors += bad
                        read += size
                        if device == root and int(entry.name[:8]) > latest:
                            latest = int(entry.name[:8])
                            tail = {} if bad else block
            except OSError:
                if device == root:
                    raise
                errors += 1
            if rows or device == root:
                peers[device.name] = rows

        # History is append-only, even when Codex rotates local files. Batch a
        # backfill into large sealed blocks. Only the small live tail can change.
        own = peers[self.device]
        new = [key for key in records if key not in own]
        if len(new) > remaining or len(cache) >= 16384:
            self.cache = cache
            return peers, errors + 1, 0, read
        pos = 0
        while pos < len(new):
            if not tail or len(tail) >= _TAIL or len(new) - pos >= _TAIL:
                latest += 1
                tail = {}
            if latest > 99999999:
                raise OSError("Sync block limit")
            count = _BATCH if not tail else _TAIL - len(tail)
            block = dict(tail)
            block.update((key, records[key]) for key in new[pos:pos+count])
            path = root / f"{latest:08d}.cmu"
            written += _write(path, block)
            cache[path] = _stamp(path.stat()), block, 0
            own.update(block)
            pos += count
            tail = block
        self.cache = cache
        return peers, errors, written, read
