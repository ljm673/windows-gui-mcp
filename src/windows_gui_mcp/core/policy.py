"""Authorization policy written by the Windows GUI front end.

The GUI owns *who may touch which window*: when the user grants a window on its
Permissions tab it rewrites ``policy.json``. This module is the read side — the MCP
server consults it before running a tool.

Shape (produced by ``App/PolicyStore.cs``)::

    {
      "version": 1,
      "updated_at": 1796225701,
      "grants": [
        {"sid": "ccc33333", "window": "Untitled - Notepad",
         "caps": ["read", "control"], "expires_at": 1796226301}
      ]
    }

``expires_at`` 0 means "until the session ends". ``sid`` is the id this process
advertised in its heartbeat, so a grant never leaks to another agent.

Damage control: the file is read on every tool call, so it is treated as untrusted input.
It is size-capped, parsed with :func:`json.loads` (never ``eval``), and every field is
validated and sanitised before use — control characters are dropped because ``window``
end up in log lines and in the line-delimited bridge protocol. A missing or corrupt file
is restored from ``policy.json.bak`` when possible, and otherwise rebuilt as an empty
table, which grants nothing.
"""

from __future__ import annotations

import json
import logging
import os
import time
from dataclasses import dataclass

from .bridge import DATA_DIR

log = logging.getLogger("windows_gui_mcp.policy")

POLICY_FILE = DATA_DIR / "policy.json"

# The GUI copies the previous table here before overwriting, so a truncated or hand-edited
# file can be rolled back instead of silently losing every grant.
BACKUP_FILE = POLICY_FILE.with_name(POLICY_FILE.name + ".bak")

# A real policy is a few hundred bytes. Anything larger is either an accident or an attempt
# to make the server chew on a huge document on every tool call.
MAX_POLICY_BYTES = 256 * 1024

_SID_LIMIT = 64
_WINDOW_LIMIT = 512
_CAP_LIMIT = 32

# Grants may only ever carry these; an unknown capability is not a capability.
_VALID_CAPS = {"read", "control"}

# A grant further out than this is treated as corruption, not as a longer lease.
_MAX_LEASE_S = 366 * 24 * 3600

# Rebuilding a damaged file must not turn into a write storm when the directory is
# read-only or another process keeps removing it.
_REBUILD_INTERVAL_S = 30.0
_last_rebuild = 0.0

# Observation mode is the default: an unauthorized call is reported to the GUI's
# 最近动作 log but still runs. Set WGMCP_ENFORCE=1 to turn refusals into errors.
ENFORCE_ENV = "WGMCP_ENFORCE"
_TRUTHY = {"1", "true", "yes", "on"}


def enforce_enabled() -> bool:
    """Whether an unauthorized call must fail instead of running anyway."""
    return os.environ.get(ENFORCE_ENV, "").strip().lower() in _TRUTHY


CAP_READ = "read"
CAP_CONTROL = "control"

# Capability each tool needs. A tool missing from this table is treated as ``control``
# so a newly added tool can never slip through unchecked.
TOOL_CAPS: dict[str, str] = {
    # Observation only — reading pixels, the UIA tree or window metadata.
    "list_windows": CAP_READ,
    "dump_ui_tree": CAP_READ,
    "find_element": CAP_READ,
    "wait_until_element": CAP_READ,
    "verify_text_exists": CAP_READ,
    "screenshot": CAP_READ,
    "generate_stable_script_from_trace": CAP_READ,
    # Anything that moves the pointer, types, or changes focus.
    "focus_window": CAP_CONTROL,
    "click_element": CAP_CONTROL,
    "type_text": CAP_CONTROL,
    "hotkey": CAP_CONTROL,
    "fallback_click_by_image_or_ocr": CAP_CONTROL,
}


def cap_for_tool(tool: str) -> str:
    """Capability a tool call requires."""
    return TOOL_CAPS.get(tool, CAP_CONTROL)


# -- untrusted input handling ----------------------------------------------- #
def _clean_text(value: object, limit: int) -> str:
    """Printable, length-capped text.

    Everything read here eventually reaches a log line, a tool result or the bridge, which
    is newline-delimited. Dropping non-printable characters keeps a crafted window title
    from forging extra protocol lines or terminal escapes.
    """
    if not isinstance(value, str):
        return ""

    return "".join(ch for ch in value if ch.isprintable())[:limit].strip()


def _clean_caps(value: object) -> frozenset[str]:
    """Known capabilities only; anything else is ignored rather than kept around."""
    if not isinstance(value, list):
        return frozenset()

    return frozenset(
        cap for cap in (_clean_text(item, _CAP_LIMIT) for item in value)
        if cap in _VALID_CAPS
    )


def _clean_expiry(value: object, now: float) -> int:
    """A plausible unix expiry, or 0 for "until the session ends"."""
    # bool is an int subclass; True would otherwise read as 1 (expired in 1970).
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        return 0

    try:
        stamp = int(value)
    except (ValueError, OverflowError):
        return 0

    if stamp <= 0:
        return 0

    return min(stamp, int(now) + _MAX_LEASE_S)


def _read_bytes(path) -> bytes | None:
    try:
        with path.open("rb") as handle:
            data = handle.read(MAX_POLICY_BYTES + 1)
    except Exception as ex:  # noqa: BLE001 - missing or locked files are normal
        log.debug("cannot read %s: %s", path, ex)
        return None

    if len(data) > MAX_POLICY_BYTES:
        log.warning("ignoring %s: larger than %d bytes", path, MAX_POLICY_BYTES)
        return None

    return data


def _parse_grants(data: bytes, moment: float) -> tuple[Grant, ...] | None:
    """Grants from raw file content, or None when this is not a policy document."""
    try:
        document = json.loads(data.decode("utf-8-sig"))
    except Exception as ex:  # noqa: BLE001 - bad encoding, bad JSON, deep nesting
        log.warning("policy file is not valid JSON: %s", ex)
        return None

    if not isinstance(document, dict):
        log.warning("policy file does not hold an object at the top level")
        return None

    rows = document.get("grants")

    if rows is None:
        rows = []

    if not isinstance(rows, list):
        log.warning("policy file grants is not a list")
        return None

    grants: list[Grant] = []

    for row in rows:
        if not isinstance(row, dict):
            continue

        grant = Grant(
            sid=_clean_text(row.get("sid"), _SID_LIMIT),
            window=_clean_text(row.get("window"), _WINDOW_LIMIT),
            caps=_clean_caps(row.get("caps")),
            expires_at=_clean_expiry(row.get("expires_at"), moment),
        )

        # A row with no session, no capability or an elapsed lease authorizes nothing.
        if grant.sid and grant.caps and not grant.expired(moment):
            grants.append(grant)

    return tuple(grants)


def _write_bytes(path, data: bytes) -> bool:
    """Atomic replace: a reader never sees a half-written policy."""
    try:
        tmp = path.with_name(path.name + ".tmp")
        tmp.write_bytes(data)
        os.replace(tmp, path)
        return True
    except Exception as ex:  # noqa: BLE001 - never break a tool call over this
        log.warning("cannot write %s: %s", path, ex)
        return False


def _document(grants: tuple[Grant, ...], moment: float) -> bytes:
    """Canonical JSON for these grants.

    The output is rebuilt from validated fields rather than echoed from the file it came
    from, so unknown keys and anything else that was smuggled in cannot survive a rewrite.
    """
    payload = {
        "version": 1,
        "updated_at": int(moment),
        "grants": [
            {
                "sid": grant.sid,
                "window": grant.window,
                "caps": sorted(grant.caps),
                "expires_at": grant.expires_at,
            }
            for grant in grants
        ],
    }

    return json.dumps(payload, ensure_ascii=False, separators=(",", ":")).encode("utf-8")


@dataclass(frozen=True)
class Grant:
    """One row of ``policy.json``."""

    sid: str
    window: str
    caps: frozenset[str]
    expires_at: int

    def expired(self, now: float) -> bool:
        return self.expires_at > 0 and self.expires_at <= now


@dataclass(frozen=True)
class Policy:
    """Immutable snapshot of ``policy.json``.

    Reloaded on every tool call: the file is a few hundred bytes and the GUI may change
    it at any moment, so caching would only hide revocations.
    """

    grants: tuple[Grant, ...]
    enforcing: bool

    # -- construction ------------------------------------------------------ #

    @classmethod
    def load(cls, now: float | None = None) -> Policy:
        moment = time.time() if now is None else now

        data = _read_bytes(POLICY_FILE)
        grants = _parse_grants(data, moment) if data is not None else None

        if grants is None:
            grants = cls._recover(moment)

        return cls(grants, enforcing=True)

    @classmethod
    def _recover(cls, moment: float) -> tuple[Grant, ...]:
        """Restores a damaged or missing ``policy.json``.

        The backup comes first because it still holds the user's real grants. When only the
        live file is gone there is nothing to restore, so an empty table is written instead:
        it authorizes nothing, which is the safe default, and the GUI overwrites it as soon
        as it starts.
        """
        backup = _read_bytes(BACKUP_FILE)
        recovered = _parse_grants(backup, moment) if backup is not None else None

        if recovered is not None:
            log.warning("policy.json was unreadable; restored it from %s", BACKUP_FILE.name)
            _write_bytes(POLICY_FILE, _document(recovered, moment))
            return recovered

        log.warning("policy.json was unreadable and no usable backup exists; rebuilding it empty")
        cls._write_once(_document((), moment))
        return ()

    @staticmethod
    def _write_once(data: bytes) -> None:
        global _last_rebuild

        now = time.monotonic()

        if now - _last_rebuild < _REBUILD_INTERVAL_S:
            return

        _last_rebuild = now
        _write_bytes(POLICY_FILE, data)

    # -- queries ----------------------------------------------------------- #

    def grants_for(self, sid: str) -> tuple[Grant, ...]:
        return tuple(g for g in self.grants if g.sid == sid)

    def allows(self, sid: str, cap: str, window: str = "") -> bool:
        """True when ``sid`` may use ``cap`` on ``window``.

        ``window`` is the exact title the action targets; an empty title means the target
        could not be determined, and then any grant holding the capability is accepted.
        That is deliberately loose: refusing every call whose target we cannot name would
        make the whole check unusable, while the GUI never shows such a call as granted.
        """
        if not self.enforcing:
            return True

        candidates = self.grants_for(sid)

        if not candidates:
            return False

        if window:
            candidates = tuple(g for g in candidates if g.window == window)

            if not candidates:
                return False

        return any(cap in g.caps for g in candidates)

    def deny_reason(self, sid: str, cap: str, window: str = "") -> str:
        """Human-readable reason for a refusal, for the tool result and the audit log.

        Empty string when the call is allowed — callers can treat it as a boolean.
        """
        if self.allows(sid, cap, window):
            return ""

        if not self.grants_for(sid):
            return f"session {sid} holds no grant"

        if window and not any(g.window == window for g in self.grants_for(sid)):
            return f"no grant for window {window!r}"

        return f"grant for {window or sid} does not include {cap!r}"
