"""Heartbeat client for the Windows GUI MCP permission front end.

Each MCP server process owns one session id and keeps a TCP connection open to the GUI,
sending a JSON line every few seconds so the GUI knows it is still alive:

    {"op": "hello", "sid": "3f9a1c2e", "pid": 9472, "workspace": "d:\\\\1\\\\2"}
    {"op": "ping",  "sid": "3f9a1c2e"}
    {"op": "bye",   "sid": "3f9a1c2e"}

The port lives in ``gui.json`` (published by the GUI, removed when it exits), so the GUI can
be started or restarted at any time.

Everything here is best effort: if the GUI is missing or dies, the tools must keep working
without authorization enforcement, so no exception from this module ever reaches the caller.
"""

from __future__ import annotations

import json
import logging
import os
import socket
import subprocess
import threading
import time
import uuid
from pathlib import Path

log = logging.getLogger("windows_gui_mcp.bridge")

DATA_DIR = Path(os.environ.get("LOCALAPPDATA", Path.home())) / "windows_gui_mcp"
ENDPOINT_FILE = DATA_DIR / "gui.json"

# Written by the GUI on start-up so we know where its exe lives.
GUI_PATH_FILE = DATA_DIR / "gui_path.txt"

# Left behind by an older build that honoured a deliberate quit; removed when seen so it
# cannot confuse anyone reading the data directory.
GUI_CLOSED_FILE = DATA_DIR / "gui_closed.flag"

# Setting WGMCP_NO_AUTOSTART=1 keeps the GUI strictly manual.
AUTOSTART_ENV = "WGMCP_NO_AUTOSTART"

# A GUI that is missing is restarted, so this only limits how often a broken exe can spawn.
AUTOSTART_THROTTLE_S = 10.0

HEARTBEAT_INTERVAL_S = 4.0
TICK_S = 1.0
CONNECT_TIMEOUT_S = 1.5
READ_TIMEOUT_S = 5.0

# Environment variables other clients use to advertise the project directory.
WORKSPACE_ENV_VARS = ("WGMCP_WORKSPACE", "CLAUDE_PROJECT_DIR")


def detect_workspace() -> str:
    """Best-effort project directory. Empty string when nothing sensible is found."""
    for name in WORKSPACE_ENV_VARS:
        value = os.environ.get(name)
        if value:
            return value

    try:
        cwd = os.getcwd()
    except Exception:  # noqa: BLE001 - a missing cwd must not break startup
        return ""

    # Launchers that do not set a working directory start us in the user profile. That is
    # nobody's project, and reporting it would label every session with the home folder
    # until the client's roots arrive.
    try:
        if os.path.normcase(cwd) == os.path.normcase(os.path.expanduser("~")):
            return ""
    except Exception:  # noqa: BLE001, S110 - a broken home lookup is not fatal
        pass

    return cwd


def gui_executable() -> Path | None:
    """The GUI exe, or None when it cannot be located.

    Order: explicit override, the path the GUI recorded for itself, the copy shipped next
    to this package (``windows_gui_mcp/bin``, where ``publish-gui.ps1`` deploys), then an
    uninstalled checkout's ``dist`` or ``artifacts/gui`` folder as a last resort.
    """
    override = os.environ.get("WGMCP_GUI_EXE")

    if override:
        candidate = Path(override)

        if candidate.is_file():
            return candidate

    try:
        recorded = GUI_PATH_FILE.read_text(encoding="utf-8-sig").strip()

        if recorded and Path(recorded).is_file():
            return Path(recorded)
    except Exception as ex:  # noqa: BLE001 - a missing file is normal on first run
        log.debug("cannot read recorded gui path: %s", ex)

    # Shipped next to the package: `publish-gui.ps1` drops the exe here, and a wheel built
    # on Windows can carry it along. Kept ahead of the repo layout so an installed copy
    # never picks up a stale build from a checkout.
    bundled = Path(__file__).resolve().parent.parent / "bin" / "WindowsGuiMcp.exe"

    if bundled.is_file():
        return bundled

    # Last resort: an uninstalled checkout, built into the repository layout.
    for parent in Path(__file__).resolve().parents:
        for folder in ("dist", "artifacts/gui"):
            candidate = parent / folder / "WindowsGuiMcp.exe"

            if candidate.is_file():
                return candidate

    return None


_last_launch = 0.0
_launch_lock = threading.Lock()


def ensure_gui() -> bool:
    """Starts the GUI when it is missing. True when a launch was actually attempted.

    The GUI is expected to stay up for as long as an agent is connected, so a missing one
    is always restarted - whether it was closed, crashed or killed. ``WGMCP_NO_AUTOSTART``
    turns the behaviour off entirely.
    """
    if os.environ.get(AUTOSTART_ENV):
        return False

    try:
        GUI_CLOSED_FILE.unlink(missing_ok=True)
    except Exception:  # noqa: BLE001, S110 - a leftover file is harmless
        pass

    exe = gui_executable()

    if exe is None:
        return False

    global _last_launch

    now = time.monotonic()

    with _launch_lock:
        if now - _last_launch < AUTOSTART_THROTTLE_S:
            return False

        _last_launch = now

    try:
        # Detached: the GUI outlives this server, and closing our stdio must not kill it.
        # --tray keeps it out of the way: the window stays closed and only the authorization
        # prompt and the tray icon appear until the user opens it.
        subprocess.Popen(
            [str(exe), "--tray"],
            cwd=str(exe.parent),
            close_fds=True,
            creationflags=(
                getattr(subprocess, "DETACHED_PROCESS", 0)
                | getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0)
            ),
        )
        log.info("started the GUI from %s", exe)
        return True
    except Exception as ex:  # noqa: BLE001 - never break a tool call over this
        log.info("could not start the GUI: %s", ex)
        return False


def read_endpoint() -> tuple[str, int] | None:
    """(host, port) from gui.json, or None when the GUI is not running."""
    try:
        if not ENDPOINT_FILE.is_file():
            return None

        data = json.loads(ENDPOINT_FILE.read_text(encoding="utf-8-sig"))
        port = int(data["port"])
    except Exception as ex:  # noqa: BLE001 - stale or half-written file
        log.debug("cannot read endpoint: %s", ex)
        return None

    return str(data.get("host") or "127.0.0.1"), port


class GuiBridge:
    """Keeps one heartbeat connection alive until :meth:`stop` is called."""

    def __init__(self, workspace: str | None = None, sid: str | None = None,
                 harness: str = "") -> None:
        self.sid = sid or uuid.uuid4().hex[:8]
        self.workspace = detect_workspace() if workspace is None else workspace
        self.harness = harness

        self._stop = threading.Event()
        self._thread: threading.Thread | None = None
        self._sock: socket.socket | None = None
        self._reader = None
        self._lock = threading.Lock()

        # One writer at a time: audit entries come from tool threads while the heartbeat
        # thread is pinging, and interleaved writes would corrupt the protocol.
        self._send_lock = threading.Lock()

        # Entries raised before the connection exists (the very first tool call often comes
        # before hello) wait here and are flushed as soon as hello succeeds.
        self._outbox: list[dict] = []
        self._outbox_lock = threading.Lock()

    # -- lifecycle --------------------------------------------------------- #

    def start(self) -> None:
        if self._thread is not None:
            return

        self._thread = threading.Thread(target=self._run, daemon=True,
                                        name=f"wgmcp-bridge-{self.sid}")
        self._thread.start()

    def stop(self, timeout: float = 2.0) -> None:
        self._stop.set()

        with self._lock:
            sock = self._sock
            reader = self._reader
            self._sock = None
            self._reader = None

        if sock is not None:
            try:
                self._send(sock, reader or sock.makefile("rb"), {"op": "bye", "sid": self.sid})
            except Exception:  # noqa: BLE001, S110 - the peer may already be gone
                pass

            try:
                sock.close()
            except Exception:  # noqa: BLE001, S110 - closing a dead socket is fine
                pass

        if self._thread is not None:
            self._thread.join(timeout=timeout)
            self._thread = None

    # -- outbound events --------------------------------------------------- #

    def set_workspace(self, path: str) -> None:
        """Replace the workspace once the client tells us its real root."""
        if not path or path == self.workspace:
            return

        self.workspace = path
        self._announce()

    def set_harness(self, name: str) -> None:
        """Replace the harness label with the client's own name."""
        if not name or name == self.harness:
            return

        self.harness = name
        self._announce()

    def _announce(self) -> None:
        """Re-send hello so the GUI picks up a changed identity."""
        with self._lock:
            sock, reader = self._sock, self._reader

        if sock is None or reader is None:
            return

        try:
            self._send(sock, reader, {
                "op": "hello",
                "sid": self.sid,
                "pid": os.getpid(),
                "workspace": self.workspace,
                "harness": self.harness,
            })
        except Exception as ex:  # noqa: BLE001 - the heartbeat will retry
            log.debug("identity announce failed: %s", ex)

    def audit(self, **fields: object) -> None:
        """Queue one 最近动作 entry.

        Called from the tool threads, i.e. *not* the heartbeat thread. Sent immediately
        under ``_send_lock`` when the connection is up; otherwise it waits in a bounded
        outbox and goes out right after the next hello.
        """
        payload = {"op": "audit", "sid": self.sid, **fields}

        with self._lock:
            sock = self._sock
            reader = self._reader

        if sock is not None and reader is not None:
            try:
                self._send(sock, reader, payload)
                return
            except Exception as ex:  # noqa: BLE001 - fall through to the outbox
                log.debug("audit send failed: %s", ex)

        with self._outbox_lock:
            if len(self._outbox) >= 128:
                self._outbox.pop(0)

            self._outbox.append(payload)

    def _flush_audit(self, sock: socket.socket, reader) -> None:
        with self._outbox_lock:
            pending = self._outbox
            self._outbox = []

        for payload in pending:
            self._send(sock, reader, payload)

    def ask(self, response_timeout_s: float = 90.0, **fields: object) -> dict | None:
        """Ask the GUI a question and wait for the user's answer.

        Uses a *separate* connection on purpose: the GUI blocks that thread until someone
        clicks a button, and holding the heartbeat socket for that long would make this
        session look dead. Returns the parsed reply, or ``None`` when the GUI is absent,
        refuses the request or the user never answers.
        """
        endpoint = read_endpoint()

        if endpoint is None:
            ensure_gui()

            # A launch needs a moment to publish gui.json, so give it a few seconds
            # before giving up on this call.
            if not os.environ.get(AUTOSTART_ENV):
                deadline = time.monotonic() + 5.0

                while endpoint is None and time.monotonic() < deadline:
                    time.sleep(0.25)
                    endpoint = read_endpoint()

        if endpoint is None:
            return None

        host, port = endpoint

        try:
            with socket.create_connection((host, port), timeout=CONNECT_TIMEOUT_S) as sock:
                sock.settimeout(response_timeout_s)
                reader = sock.makefile("rb")
                payload = {"op": "ask", "sid": self.sid, **fields}
                sock.sendall((json.dumps(payload, ensure_ascii=False) + "\n").encode("utf-8"))
                reply = reader.readline()

                if not reply:
                    return None

                return json.loads(reply.decode("utf-8"))
        except Exception as ex:  # noqa: BLE001 - a missing GUI must not block a tool
            log.debug("ask failed: %s", ex)
            ensure_gui()
            return None

    # -- internals --------------------------------------------------------- #

    def _run(self) -> None:
        while not self._stop.is_set():
            endpoint = read_endpoint()

            if endpoint is None:
                # gui.json is absent: the GUI was closed. Start it again so the agent keeps
                # a front end for authorizations; tools work either way.
                self._stop.wait(1.5 if ensure_gui() else HEARTBEAT_INTERVAL_S)
                continue

            try:
                self._session(endpoint)
            except Exception as ex:  # noqa: BLE001 - never propagate
                log.debug("bridge session ended: %s", ex)
                # A GUI that was killed leaves gui.json behind, so the endpoint exists but
                # nobody listens. Bring it back and retry quickly - waiting a full heartbeat
                # would leave the app missing for four seconds after every crash.
                ensure_gui()
                self._stop.wait(1.5)
                continue

            self._stop.wait(HEARTBEAT_INTERVAL_S)

    def _session(self, endpoint: tuple[str, int]) -> None:
        host, port = endpoint

        with socket.create_connection((host, port), timeout=CONNECT_TIMEOUT_S) as sock:
            sock.settimeout(READ_TIMEOUT_S)

            # One stream for the whole session: creating a fresh makefile per message
            # would drop whatever the previous buffer had already read.
            reader = sock.makefile("rb")

            with self._lock:
                self._sock = sock
                self._reader = reader

            try:
                self._send(sock, reader, {
                    "op": "hello",
                    "sid": self.sid,
                    "pid": os.getpid(),
                    "workspace": self.workspace,
                    "harness": self.harness,
                })
                log.info("registered with GUI at %s:%s as %s", host, port, self.sid)

                # Anything logged before the socket existed goes out first.
                self._flush_audit(sock, reader)

                elapsed = 0.0

                while not self._stop.wait(TICK_S):
                    self._flush_audit(sock, reader)
                    elapsed += TICK_S

                    if elapsed >= HEARTBEAT_INTERVAL_S:
                        elapsed = 0.0
                        self._send(sock, reader, {"op": "ping", "sid": self.sid})
            finally:
                with self._lock:
                    if self._sock is sock:
                        self._sock = None
                        self._reader = None

                try:
                    reader.close()
                except Exception:  # noqa: BLE001, S110 - best effort cleanup
                    pass

    def _send(self, sock: socket.socket, reader, payload: dict) -> None:
        line = json.dumps(payload, ensure_ascii=False) + "\n"

        with self._send_lock:
            sock.sendall(line.encode("utf-8"))

            # The GUI answers one line per request; drain it so the socket stays in sync.
            try:
                reader.readline()
            except Exception:  # noqa: BLE001, S110 - the reply is not needed
                pass
