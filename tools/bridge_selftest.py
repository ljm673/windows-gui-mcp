"""Run the GUI heartbeat bridge on its own, without starting the MCP server.

This is the debugging entry point: the MCP transport in VS Code restarts the server on
every source change, so a broken import there would take the tools offline. Running this
script exercises exactly the same GuiBridge code path with nothing else in the way.

Usage:
    python tools/bridge_selftest.py                      # 20s, workspace = cwd
    python tools/bridge_selftest.py --seconds 60
    python tools/bridge_selftest.py --workspace d:\\1\\2 --sid 3f9a1c2e
"""

from __future__ import annotations

import argparse
import logging
import sys
import time
from pathlib import Path

# Allow running straight from a checkout without installing the package.
SRC = Path(__file__).resolve().parents[1] / "src"
if SRC.is_dir() and str(SRC) not in sys.path:
    sys.path.insert(0, str(SRC))

from windows_gui_mcp.core.bridge import GuiBridge, read_endpoint


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Self-test the GUI heartbeat bridge")
    parser.add_argument("--seconds", type=float, default=20.0)
    parser.add_argument("--workspace", default=None)
    parser.add_argument("--sid", default=None)
    args = parser.parse_args(argv)

    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(message)s")

    endpoint = read_endpoint()

    if endpoint is None:
        print("GUI is not running (gui.json missing). Start WindowsGuiMcp.exe first.")
        return 1

    print(f"GUI endpoint: {endpoint[0]}:{endpoint[1]}")

    bridge = GuiBridge(workspace=args.workspace, sid=args.sid)
    print(f"sid={bridge.sid} workspace={bridge.workspace!r}")

    bridge.start()

    try:
        time.sleep(max(args.seconds, 1.0))
    except KeyboardInterrupt:
        pass
    finally:
        bridge.stop()

    print("stopped")
    return 0


if __name__ == "__main__":
    sys.exit(main())
