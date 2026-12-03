"""Send one authorization question to the running GUI and print the answer.

    python tools\ask_probe.py --sid test1234 --window Notepad --cap control

Used to verify the prompt round-trip without going through the MCP transport.
"""

from __future__ import annotations

import argparse
import json
import socket
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))

from windows_gui_mcp.core.bridge import CONNECT_TIMEOUT_S, read_endpoint


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Ask the GUI for a grant and print the answer")
    parser.add_argument("--sid", default="probe001")
    parser.add_argument("--tool", default="click_element")
    parser.add_argument("--window", default="Notepad")
    parser.add_argument("--cap", default="control", choices=["read", "control"])
    parser.add_argument("--timeout", type=float, default=90.0)
    args = parser.parse_args(argv)

    endpoint = read_endpoint()

    if endpoint is None:
        raise SystemExit("GUI is not running (no gui.json)")

    payload = {
        "op": "ask",
        "sid": args.sid,
        "tool": args.tool,
        "window": args.window,
        "caps": [args.cap],
    }

    with socket.create_connection(endpoint, timeout=CONNECT_TIMEOUT_S) as sock:
        sock.settimeout(args.timeout)
        sock.sendall((json.dumps(payload, ensure_ascii=False) + "\n").encode("utf-8"))
        reply = sock.makefile("rb").readline().decode("utf-8").strip()

    print(f"reply: {reply}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
