"""Windows GUI Automation MCP server.

Run on the target Windows machine:
    windows-gui-mcp           # stdio MCP transport
    python -m windows_gui_mcp.server

Register with an MCP client:
    {
      "mcpServers": {
        "windows-gui": { "command": "windows-gui-mcp" }
      }
    }
"""

from __future__ import annotations

import atexit
import importlib.metadata
import json
import logging
import sys
import time
import urllib.parse
from importlib.metadata import PackageNotFoundError, version
from typing import Any

from mcp.server import Server
from mcp.server.stdio import stdio_server

try:  # decide the API surface from the *installed mcp version*, not from imports
    _MCP_MAJOR = int(importlib.metadata.version("mcp").split(".")[0])
except Exception:  # noqa: BLE001
    _MCP_MAJOR = 1

if _MCP_MAJOR >= 2:  # mcp 2.x moved the protocol models into the `mcp_types` package
    import mcp_types as types
else:  # mcp 1.x
    from mcp import types  # type: ignore[no-redef]

from .core import policy
from .core.bridge import GuiBridge, read_endpoint
from .tools import dispatch
from .tools.schemas import (
    ClickElementArgs,
    DumpUITreeArgs,
    FallbackClickArgs,
    FindElementArgs,
    FocusWindowArgs,
    GenScriptArgs,
    HotkeyArgs,
    ListWindowsArgs,
    ScreenshotArgs,
    TypeTextArgs,
    VerifyTextExistsArgs,
    WaitUntilElementArgs,
)

logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s %(message)s")
log = logging.getLogger("windows_gui_mcp.server")


# Issue-1: mcp 2.x dropped the @server.list_tools()/@server.call_tool()
# decorators in favour of constructor handlers. ``_MCP_MAJOR`` is resolved at
# import time above so the same module works on both 1.x and 2.x.

_HELP = """windows-gui-mcp

Windows GUI Automation MCP server for AI coding agents.

Usage:
  windows-gui-mcp             Start the MCP stdio server
  windows-gui-mcp --probe     Start only the GUI heartbeat bridge (no MCP transport)
  windows-gui-mcp --help      Show this help message
  windows-gui-mcp --version   Show the installed package version

Environment:
  WGMCP_ENFORCE=1             Refuse tool calls that hold no grant
  WGMCP_WORKSPACE=<path>      Workspace reported to the GUI (defaults to cwd)
"""

# Map tool name -> (schema model, dispatch fn, description)
TOOL_REGISTRY: dict[str, tuple[type, Any, str]] = {
    "list_windows": (
        ListWindowsArgs,
        dispatch.list_windows,
        "Enumerate top-level windows. Use this FIRST to discover handles + titles.",
    ),
    "focus_window": (
        FocusWindowArgs,
        dispatch.focus_window,
        "Bring a window matching `title_regex` to foreground. Verifies via GetForegroundWindow.",
    ),
    "dump_ui_tree": (
        DumpUITreeArgs,
        dispatch.dump_ui_tree,
        "Dump UIA tree of focused window. Read this BEFORE clicking — find stable automation_id / name.",
    ),
    "find_element": (
        FindElementArgs,
        dispatch.find_element,
        "Locate a single element by automation_id (preferred) / name / control_type. Polls until timeout.",
    ),
    "click_element": (
        ClickElementArgs,
        dispatch.click_element,
        "Click an element identified semantically. NEVER pass coordinates. Verifies state change after.",
    ),
    "type_text": (
        TypeTextArgs,
        dispatch.type_text,
        "Type text into target element (or focused control). Verifies element value contains expected text.",
    ),
    "hotkey": (
        HotkeyArgs,
        dispatch.hotkey,
        "Send a keyboard chord. Use pywinauto syntax: '^s' = Ctrl+S, '%{F4}' = Alt+F4, '+{TAB}' = Shift+Tab.",
    ),
    "screenshot": (
        ScreenshotArgs,
        dispatch.screenshot,
        "Capture full screen, a window (handle), or a region. Saves PNG; optionally returns base64.",
    ),
    "wait_until_element": (
        WaitUntilElementArgs,
        dispatch.wait_until_element,
        "Block until element reaches state ∈ {visible,enabled,exists}. Use after async UI transitions.",
    ),
    "verify_text_exists": (
        VerifyTextExistsArgs,
        dispatch.verify_text_exists,
        "Confirm text appears. source='ui_tree' walks UIA (cheap). source='ocr' captures + OCRs (last resort).",
    ),
    "fallback_click_by_image_or_ocr": (
        FallbackClickArgs,
        dispatch.fallback_click_by_image_or_ocr,
        "LAST RESORT click by image template or OCR text anchor. Only after UIA + win32 lookups failed.",
    ),
    "generate_stable_script_from_trace": (
        GenScriptArgs,
        dispatch.generate_stable_script_from_trace,
        "Emit a Python pywinauto script replaying this session — uses ONLY semantic identifiers.",
    ),
}


def _package_version_safe() -> str:
    try:
        return version("windows-gui-mcp")
    except PackageNotFoundError:
        return "0.1.0"


def _make_tool(name: str, desc: str, schema: dict) -> Any:
    """Build a Tool model on mcp 2.x (``input_schema``) or 1.x (``inputSchema``)."""
    try:
        return types.Tool(name=name, description=desc, input_schema=schema)
    except Exception:  # noqa: BLE001 — mcp 1.x has no ``input_schema`` field
        return types.Tool(name=name, description=desc, inputSchema=schema)


_TOOLS = [
    _make_tool(name, desc, schema_cls.model_json_schema())
    for name, (schema_cls, _, desc) in TOOL_REGISTRY.items()
]

# --------------------------------------------------------------------------- GUI link
# Everything below degrades silently: a missing GUI (or any error on this path) must
# leave the tools working exactly as before, just without authorization.
_BRIDGE: GuiBridge | None = None

# (sid, window, capability) pairs the user has already been asked about. Asking twice
# for the same window would only interrupt them again, and a refusal has to hold.
_ASKED: set[tuple[str, str, str]] = set()

# The client tells us who it is and which folders it has open during the MCP handshake;
# both only become available inside a request, so they are resolved on the first one.
_IDENTITY_RESOLVED = False
_WORKSPACE_RESOLVED = False


def _uri_to_path(uri: str) -> str:
    """Windows path from a file:// URI, or an empty string for anything else."""
    text = uri.strip()

    if text.lower().startswith("file:///"):
        # file:///d:/1/2  ->  d:/1/2
        return urllib.parse.unquote(text[8:]).replace("/", "\\")

    if text.lower().startswith("file://"):
        return urllib.parse.unquote(text[7:]).replace("/", "\\")

    return ""


async def _resolve_identity(session: Any) -> None:
    """Learn the client name and workspace from the MCP session.

    The two halves resolve independently: a client may expose client_info but no roots,
    and a roots call that fails once (the client is still starting) must be retried on
    the next opportunity instead of being written off.
    """
    global _IDENTITY_RESOLVED, _WORKSPACE_RESOLVED

    if _BRIDGE is None or (_IDENTITY_RESOLVED and _WORKSPACE_RESOLVED):
        return

    if not _IDENTITY_RESOLVED:
        try:
            params = getattr(session, "client_params", None)
            info = getattr(params, "client_info", None)
            name = str(getattr(info, "name", "") or "")

            if name:
                _BRIDGE.set_harness(name)
                _IDENTITY_RESOLVED = True
        except Exception as ex:  # noqa: BLE001
            log.debug("cannot read client info: %s", ex)

    if _WORKSPACE_RESOLVED:
        return

    try:
        result = await session.list_roots()
        roots = list(getattr(result, "roots", None) or [])

        log.info("client roots: %s", [str(getattr(root, "uri", "")) for root in roots])

        for root in roots:
            path = _uri_to_path(str(getattr(root, "uri", "")))

            if path:
                log.info("workspace from roots: %s", path)
                _BRIDGE.set_workspace(path)
                _WORKSPACE_RESOLVED = True
                break
    except Exception as ex:  # noqa: BLE001 - roots is optional
        log.info("cannot list roots: %s", ex)


def _start_bridge() -> GuiBridge | None:
    """Connect to the GUI heartbeat port, if one is listening."""
    global _BRIDGE

    if _BRIDGE is not None:
        return _BRIDGE

    try:
        bridge = GuiBridge()
        bridge.start()
        atexit.register(bridge.stop)
        _BRIDGE = bridge
        return bridge
    except Exception as ex:  # noqa: BLE001 - never block startup
        log.debug("GUI bridge unavailable: %s", ex)
        return None


def _window_title(handle: int | None) -> str:
    """Title of ``handle``, or of the foreground window when no handle was passed."""
    try:
        import ctypes

        user32 = ctypes.windll.user32  # type: ignore[attr-defined]
        hwnd = int(handle or 0) or int(user32.GetForegroundWindow())

        if not hwnd:
            return ""

        length = int(user32.GetWindowTextLengthW(hwnd))

        if length <= 0:
            return ""

        buf = ctypes.create_unicode_buffer(length + 1)
        user32.GetWindowTextW(hwnd, buf, length + 1)
        return buf.value
    except Exception:  # noqa: BLE001 - a title lookup must never break a tool
        return ""


def _target_label(args: Any) -> str:
    """Best human-readable name of the element a call targets, for the audit log."""
    spec = getattr(args, "spec", None)

    if spec is None:
        return ""

    for field in ("name", "automation_id", "control_type", "class_name"):
        value = getattr(spec, field, None)

        if value:
            return str(value)

    return ""


def _authorize(name: str, args: Any) -> tuple[str, str]:
    """Returns ``(refusal_json, observation_warning)``.

    ``refusal`` is non-empty only when the call must not run. In observation mode the
    call proceeds and ``warning`` carries the reason instead, so the GUI can annotate the
    single 最近动作 line rather than writing a separate [DENIED] entry per call.

    When the GUI is up and a window has no grant yet, the first attempt for each
    ``(session, window, capability)`` triggers a dialog there; the user's answer decides
    this call and the GUI records a grant when they allow it.
    """
    bridge = _BRIDGE

    if bridge is None:
        return "", ""

    try:
        cap = policy.cap_for_tool(name)
        window = _window_title(getattr(args, "window_handle", None))
        reason = policy.Policy.load().deny_reason(bridge.sid, cap, window)

        if not reason:
            return "", ""

        # Ask once per window and capability: a second prompt for the same pair would be
        # noise, and the user's refusal has to stick for the rest of the session.
        ask_key = (bridge.sid, window or "", cap)

        if window and ask_key not in _ASKED:
            _ASKED.add(ask_key)
            answer = bridge.ask(tool=name, window=window, caps=[cap])

            if answer is not None and answer.get("allow") is True:
                return "", ""

            if answer is not None and answer.get("allow") is False:
                # An explicit "deny" is the user's decision and ends the attempt.
                bridge.audit(event="deny", tool=name, window=window,
                             detail="refused in the authorization dialog")
                return (
                    json.dumps(
                        {
                            "ok": False,
                            "error": "not authorized",
                            "tool": name,
                            "window": window,
                            "reason": "the user refused the request in the GUI",
                        },
                        ensure_ascii=False,
                    ),
                    "",
                )

            # Nobody answered (timeout, X button, or no GUI): forget the attempt so the
            # next call may ask again, and leave the decision to the policy below.
            _ASKED.discard(ask_key)

        if policy.enforce_enabled():
            bridge.audit(event="deny", tool=name, window=window, detail=reason)
            return (
                json.dumps(
                    {
                        "ok": False,
                        "error": "not authorized",
                        "tool": name,
                        "window": window,
                        "reason": reason,
                        "hint": (
                            "Grant this window in the Windows GUI MCP app (Permissions tab), "
                            f"or unset {policy.ENFORCE_ENV} to keep the fallback behaviour."
                        ),
                    },
                    ensure_ascii=False,
                ),
                "",
            )

        return "", "no grant"
    except Exception as ex:  # noqa: BLE001 - a policy error must not block a tool
        log.debug("authorization check skipped: %s", ex)

    return "", ""


def _audit_tool(name: str, args: Any, result: Any, warn: str = "") -> None:
    """Report a finished call so the GUI can show it in 最近动作."""
    bridge = _BRIDGE

    if bridge is None:
        return

    try:
        ok = not (isinstance(result, dict) and result.get("ok") is False)
        bridge.audit(
            event="tool",
            tool=name,
            window=_window_title(getattr(args, "window_handle", None)),
            target=_target_label(args),
            ok=ok,
            warn=warn,
        )
    except Exception as ex:  # noqa: BLE001
        log.debug("audit skipped: %s", ex)


def _invoke(name: str, arguments: dict | None) -> str:
    """Validate + authorize + dispatch a single tool call, always returning JSON text."""
    if name not in TOOL_REGISTRY:
        return f"unknown tool: {name}"
    schema_cls, fn, _ = TOOL_REGISTRY[name]
    try:
        args = schema_cls(**(arguments or {}))
    except Exception as e:  # noqa: BLE001
        return f"argument validation error: {e}"

    refusal, warn = _authorize(name, args)

    if refusal:
        return refusal

    result = fn(args)
    _audit_tool(name, args, result, warn)
    return json.dumps(result, ensure_ascii=False, default=str)


if _MCP_MAJOR >= 2:
    # mcp 2.x: handlers are passed to the constructor and take (context, params).
    async def _on_list_tools(ctx: Any, params: Any) -> Any:
        # Clients list tools right after the handshake, so this is the earliest point
        # where the session (and with it the roots) exists.
        await _resolve_identity(getattr(ctx, "session", None))
        return types.ListToolsResult(tools=_TOOLS)

    async def _on_call_tool(ctx: Any, params: Any) -> Any:
        await _resolve_identity(getattr(ctx, "session", None))
        text = _invoke(params.name, params.arguments)
        return types.CallToolResult(content=[types.TextContent(type="text", text=text)])

    server: Server = Server(
        "windows-gui-mcp",
        version=_package_version_safe(),
        on_list_tools=_on_list_tools,
        on_call_tool=_on_call_tool,
    )
else:
    # mcp 1.x: decorator registration.
    server = Server("windows-gui-mcp")

    @server.list_tools()  # type: ignore[attr-defined]
    async def _list_tools() -> list[Any]:
        try:
            await _resolve_identity(server.request_context.session)  # type: ignore[attr-defined]
        except Exception:  # noqa: BLE001, S110 - identity is a nicety, not a requirement
            pass

        return _TOOLS

    @server.call_tool()  # type: ignore[attr-defined]
    async def _call_tool(name: str, arguments: dict | None) -> list[Any]:
        try:
            await _resolve_identity(server.request_context.session)  # type: ignore[attr-defined]
        except Exception:  # noqa: BLE001, S110 - identity is a nicety, not a requirement
            pass

        return [types.TextContent(type="text", text=_invoke(name, arguments))]


async def _amain() -> None:
    async with stdio_server() as (read, write):
        await server.run(read, write, server.create_initialization_options())


def _package_version() -> str:
    try:
        return version("windows-gui-mcp")
    except PackageNotFoundError:
        from . import __version__

        return __version__


def _probe(seconds: float) -> None:
    """Run only the GUI heartbeat bridge, with no MCP transport.

    Lets the GUI side be verified (session appears, grants reach policy.json, audit
    entries show up) without touching the server VS Code is connected to.
    """
    bridge = _start_bridge()

    if bridge is None:
        raise SystemExit("bridge could not start")

    endpoint = read_endpoint()
    print(f"sid={bridge.sid}")
    print(f"workspace={bridge.workspace!r}")
    print(f"endpoint={endpoint}")
    print(f"policy={policy.POLICY_FILE} (enforcing={policy.enforce_enabled()})")

    deadline = 0.0 if seconds <= 0 else time.time() + seconds

    try:
        while deadline == 0.0 or time.time() < deadline:
            time.sleep(0.5)
    except KeyboardInterrupt:
        pass
    finally:
        bridge.stop()

    print("stopped")


def main(argv: list[str] | None = None) -> None:
    args = sys.argv[1:] if argv is None else argv
    if args in (["--help"], ["-h"]):
        print(_HELP.strip())
        return
    if args == ["--version"]:
        print(_package_version())
        return
    if args and args[0] == "--probe":
        seconds = float(args[1]) if len(args) > 1 else 0.0
        _probe(seconds)
        return
    if args:
        raise SystemExit(f"unknown argument(s): {' '.join(args)}")

    import anyio

    _start_bridge()
    anyio.run(_amain)


if __name__ == "__main__":
    main()
