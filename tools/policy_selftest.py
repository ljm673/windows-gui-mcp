"""Standalone checks for core.policy / core.bridge — no MCP transport involved.

    python tools/policy_selftest.py

Writes a temporary policy.json under %LOCALAPPDATA%\\windows_gui_mcp (restoring the real
one afterwards) and asserts the capability decisions. Exits non-zero on the first failure.
"""

from __future__ import annotations

import json
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))

from windows_gui_mcp.core import policy as pol

BACKUP = pol.POLICY_FILE.with_suffix(".json.selftest-backup")


def write_policy(grants: list[dict]) -> None:
    pol.POLICY_FILE.parent.mkdir(parents=True, exist_ok=True)
    pol.POLICY_FILE.write_text(
        json.dumps({"version": 1, "updated_at": int(time.time()), "grants": grants}),
        encoding="utf-8",
    )


def check(label: str, actual: object, expected: object) -> None:
    if actual == expected:
        print(f"  ok   {label}")
        return

    raise SystemExit(f"  FAIL {label}: expected {expected!r}, got {actual!r}")


def main() -> int:
    had_policy = pol.POLICY_FILE.exists()
    had_backup = pol.BACKUP_FILE.exists()
    saved_policy = pol.POLICY_FILE.read_bytes() if had_policy else None
    saved_backup = pol.BACKUP_FILE.read_bytes() if had_backup else None

    def reset() -> None:
        """Clean slate per case, including the rebuild throttle."""
        pol.POLICY_FILE.unlink(missing_ok=True)
        pol.BACKUP_FILE.unlink(missing_ok=True)
        pol._last_rebuild = 0.0

    try:
        # 1. No file at all -> rebuilt as an empty table, which grants nothing.
        reset()
        snapshot = pol.Policy.load()
        check("missing file enforces", snapshot.enforcing, True)
        check("missing file refuses control", snapshot.allows("s1", pol.CAP_CONTROL), False)
        check("missing file is recreated", pol.POLICY_FILE.exists(), True)
        check("recreated file is an empty table",
              json.loads(pol.POLICY_FILE.read_text(encoding="utf-8"))["grants"], [])

        # 2. Empty grant table (GUI running, nothing granted yet) -> refuse.
        write_policy([])
        snapshot = pol.Policy.load()
        check("empty table enforces", snapshot.enforcing, True)
        check("empty table refuses read", snapshot.allows("s1", pol.CAP_READ), False)

        # 3. A read-only grant on one window.
        write_policy([{"sid": "s1", "window": "Untitled - Notepad",
                       "caps": ["read"], "expires_at": 0}])
        snapshot = pol.Policy.load()
        check("read grant allows read", snapshot.allows("s1", pol.CAP_READ, "Untitled - Notepad"), True)
        check("read grant blocks control", snapshot.allows("s1", pol.CAP_CONTROL, "Untitled - Notepad"), False)
        check("read grant blocks other window", snapshot.allows("s1", pol.CAP_READ, "Calculator"), False)
        check("unknown window when unnamed", snapshot.allows("s1", pol.CAP_READ), True)
        check("other session refused", snapshot.allows("s2", pol.CAP_READ), False)

        # 4. Expired grant is dropped at load time.
        write_policy([{"sid": "s1", "window": "Notepad", "caps": ["read", "control"],
                       "expires_at": int(time.time()) - 10}])
        snapshot = pol.Policy.load()
        check("expired grant dropped", len(snapshot.grants), 0)
        check("expired grant refuses", snapshot.allows("s1", pol.CAP_READ), False)

        # 5. Corrupt file -> rebuilt empty rather than raising, and never silently allows.
        reset()
        pol.POLICY_FILE.write_text("{ not json", encoding="utf-8")
        snapshot = pol.Policy.load()
        check("corrupt file enforces", snapshot.enforcing, True)
        check("corrupt file refuses", snapshot.allows("s1", pol.CAP_READ), False)
        check("corrupt file rebuilt empty",
              json.loads(pol.POLICY_FILE.read_text(encoding="utf-8"))["grants"], [])

        # 6. Corrupt file with a good backup -> the backup wins and is written back.
        reset()
        pol.POLICY_FILE.write_text("<<< truncated", encoding="utf-8")
        pol.BACKUP_FILE.write_text(json.dumps({
            "version": 1, "updated_at": int(time.time()),
            "grants": [{"sid": "s1", "window": "Notepad", "caps": ["read"], "expires_at": 0}],
        }), encoding="utf-8")
        snapshot = pol.Policy.load()
        check("grant restored from backup", snapshot.allows("s1", pol.CAP_READ, "Notepad"), True)
        check("live file rewritten from backup",
              json.loads(pol.POLICY_FILE.read_text(encoding="utf-8"))["grants"][0]["sid"], "s1")

        # 7. Oversized file is treated as damage, not parsed.
        reset()
        pol.POLICY_FILE.write_bytes(b"{" + b" " * (pol.MAX_POLICY_BYTES + 10))
        check("oversized file refuses", pol.Policy.load().allows("s1", pol.CAP_READ), False)

        # 8/9. Wrong document shape.
        reset()
        pol.POLICY_FILE.write_text("[]", encoding="utf-8")
        check("non-object document is ignored", pol.Policy.load().allows("s1", pol.CAP_READ), False)

        reset()
        pol.POLICY_FILE.write_text('{"grants": "read"}', encoding="utf-8")
        check("non-list grants is ignored", pol.Policy.load().allows("s1", pol.CAP_READ), False)

        # 10. Injected text is sanitised: the bridge protocol is line-delimited, so a
        #     newline inside a window title must never survive a read.
        reset()
        write_policy([{"sid": "s1\n{\"op\":\"bye\"}", "window": "Note\npad\x1b[31m",
                       "caps": ["read", "root"], "expires_at": 0}])
        grant = pol.Policy.load().grants[0]
        check("sid is sanitised", grant.sid, 's1{"op":"bye"}')
        check("window is sanitised", grant.window, "Notepad[31m")
        check("unknown capability dropped", sorted(grant.caps), ["read"])

        # 11. A row whose only capability is unknown authorizes nothing.
        reset()
        write_policy([{"sid": "s9", "window": "W", "caps": ["root"], "expires_at": 0}])
        check("row with no valid cap is dropped", len(pol.Policy.load().grants), 0)

        # 12. Hostile expiry values.
        reset()
        write_policy([
            {"sid": "a", "window": "W", "caps": ["read"], "expires_at": True},
            {"sid": "b", "window": "W", "caps": ["read"], "expires_at": "soon"},
            {"sid": "c", "window": "W", "caps": ["read"], "expires_at": 10 ** 12},
        ])
        by_sid = {g.sid: g for g in pol.Policy.load().grants}
        check("boolean expiry becomes session-long", by_sid["a"].expires_at, 0)
        check("string expiry becomes session-long", by_sid["b"].expires_at, 0)
        check("far-future expiry is clamped",
              by_sid["c"].expires_at <= int(time.time()) + pol._MAX_LEASE_S, True)

        # 13. Non-string sid cannot authorize anything.
        reset()
        write_policy([{"sid": 123, "window": "W", "caps": ["read"], "expires_at": 0}])
        check("non-string sid is dropped", len(pol.Policy.load().grants), 0)

        # 14. Capability table covers every registered tool and defaults to control.
        check("unknown tool needs control", pol.cap_for_tool("brand_new_tool"), pol.CAP_CONTROL)
        check("screenshot is read", pol.cap_for_tool("screenshot"), pol.CAP_READ)
        check("click_element is control", pol.cap_for_tool("click_element"), pol.CAP_CONTROL)

        # 15. Reason text is populated only when refusing.
        reset()
        write_policy([{"sid": "s1", "window": "Notepad", "caps": ["read"], "expires_at": 0}])
        snapshot = pol.Policy.load()
        check("no reason when allowed", snapshot.deny_reason("s1", pol.CAP_READ, "Notepad"), "")
        check("reason names the missing cap",
              "control" in snapshot.deny_reason("s1", pol.CAP_CONTROL, "Notepad"), True)
    finally:
        pol.POLICY_FILE.unlink(missing_ok=True)
        pol.BACKUP_FILE.unlink(missing_ok=True)

        if saved_policy is not None:
            pol.POLICY_FILE.write_bytes(saved_policy)

        if saved_backup is not None:
            pol.BACKUP_FILE.write_bytes(saved_backup)

        pol._last_rebuild = 0.0

    print("policy selftest: all checks passed")
    return 0


if __name__ == "__main__":
    sys.exit(main())
