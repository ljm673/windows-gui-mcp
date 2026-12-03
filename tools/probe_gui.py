"""Standalone probe for the GUI session bridge.

Simulates what an MCP server will do, WITHOUT going through the MCP transport — so the
GUI side can be verified even when the server code is broken.

Usage:
    python tools/probe_gui.py                        # 3 heartbeats then bye
    python tools/probe_gui.py --seconds 30           # keep the session alive 30s
    python tools/probe_gui.py --workspace d:\\1\\2   # explicit workspace
    python tools/probe_gui.py --sid abc12345         # reuse a fixed session id
"""

from __future__ import annotations

import argparse
import json
import os
import socket
import sys
import time
import uuid
from pathlib import Path

DATA_DIR = Path(os.environ.get("LOCALAPPDATA", Path.home())) / "windows_gui_mcp"
ENDPOINT_FILE = DATA_DIR / "gui.json"

# Sample 最近动作 entries: one grant, four tool calls (one failed), one denial.
SAMPLE_AUDIT = [
    {"event": "grant", "caps": "read/control", "window": "Untitled - Notepad"},
    {"event": "tool", "tool": "list_windows", "detail": "8 windows"},
    {"event": "tool", "tool": "click_element", "window": "Wireshark", "target": "统计(S)"},
    {"event": "tool", "tool": "type_text", "window": "Notepad", "detail": "24 chars"},
    {"event": "tool", "tool": "verify_text_exists", "window": "Wireshark", "target": "Graph", "ok": False},
    {"event": "deny", "tool": "hotkey", "window": "Calculator", "detail": "no grant for control"},
    {"event": "revoke", "caps": "read", "window": "Untitled - Notepad"},
]


def read_endpoint() -> dict:
    if not ENDPOINT_FILE.is_file():
        raise SystemExit(f"GUI is not running: {ENDPOINT_FILE} does not exist")

    data = json.loads(ENDPOINT_FILE.read_text(encoding="utf-8-sig"))

    if "port" not in data:
        raise SystemExit(f"malformed endpoint file: {data!r}")

    return data


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Probe the Windows GUI MCP session bridge")
    parser.add_argument("--seconds", type=float, default=9.0, help="how long to stay connected")
    parser.add_argument("--interval", type=float, default=3.0, help="heartbeat interval")
    parser.add_argument("--workspace", default=os.getcwd(), help="workspace to report")
    parser.add_argument("--sid", default=uuid.uuid4().hex[:8], help="session id")
    parser.add_argument("--pid", type=int, default=os.getpid(), help="process id to report")
    parser.add_argument("--audit", action="store_true", help="send sample 最近动作 events")
    args = parser.parse_args(argv)

    endpoint = read_endpoint()
    host, port = endpoint.get("host", "127.0.0.1"), int(endpoint["port"])

    print(f"connecting to {host}:{port}  (sid={args.sid}, workspace={args.workspace})")

    deadline = time.time() + max(args.seconds, 1.0)

    with socket.create_connection((host, port), timeout=5.0) as sock:
        stream = sock.makefile("rwb", buffering=0)

        def send(payload: dict) -> None:
            line = json.dumps(payload, ensure_ascii=False) + "\n"
            stream.write(line.encode("utf-8"))
            reply = stream.readline().decode("utf-8").strip()
            print(f"  -> {payload.get('op')}: {reply}")

        send({"op": "hello", "sid": args.sid, "pid": args.pid, "workspace": args.workspace})

        if args.audit:
            for event in SAMPLE_AUDIT:
                send({"op": "audit", "sid": args.sid, **event})

        while time.time() < deadline:
            time.sleep(min(args.interval, max(0.0, deadline - time.time())))
            if time.time() < deadline:
                send({"op": "ping", "sid": args.sid})

        send({"op": "bye", "sid": args.sid})

    print("done")
    return 0


if __name__ == "__main__":
    sys.exit(main())
