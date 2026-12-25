"""Read just the visible Codex route and its usage. No logs, network or persistent state."""
from pathlib import Path
import sys
import json

sys.path.insert(0, str(Path(__file__).resolve().parent))
from meter_route import RouteReader
from meter_data import Meter


def read(meter, routes, pid, previous=None):
    route = routes.current(pid)
    if previous is not None:
        # Discard the old amounts before scanning a newly selected large file.
        key = (pid, route)
        changed = previous.get("key", key) != key
        previous["key"] = key
        if changed:
            return {"ok": False, "state": "switching"}
    # Settings, new threads and home do not have an active conversation yet.
    # Fall back to recent activity, explicitly labelled in the panel.
    result = meter.query({"thread": route} if route else {})
    # A large log can take a moment. Do not publish its amounts if the
    # foreground conversation changed while the reader was busy.
    if routes.current(pid) != route:
        return {"ok": False, "state": "switching"}
    if not result.get("ok") and route:
        return {"ok": False, "source": "id", "state": result.get("state", "missing")}
    result.pop("thread", None)
    return result


if __name__ == "__main__":
    meter = Meter()
    routes = RouteReader()
    previous = {}
    for line in sys.stdin:
        try:
            pid = int(line)
            if pid <= 0:
                break
            reply = json.dumps(read(meter, routes, pid, previous), allow_nan=False, separators=(",",":"))
        except Exception:
            reply = '{"ok":false,"state":"error"}'
        try:
            print(reply, flush=True)
        except (OSError, BrokenPipeError):
            break
