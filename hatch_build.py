"""Hatch build hook: mark the wheel as Windows-only when it carries the GUI.

The permission GUI is a NativeAOT win-x64 executable, so a wheel that contains it must
not advertise itself as platform independent — otherwise pip would install a Windows
binary on Linux and macOS. A build without the exe (a plain checkout, or CI on Linux)
stays a normal pure-Python wheel.
"""

from __future__ import annotations

from pathlib import Path

from hatchling.builders.hooks.plugin.interface import BuildHookInterface


class GuiWheelHook(BuildHookInterface):
    PLUGIN_NAME = "custom"

    def initialize(self, version: str, build_data: dict) -> None:
        exe = Path(self.root) / "src" / "windows_gui_mcp" / "bin" / "WindowsGuiMcp.exe"

        if not exe.is_file():
            # Nothing compiled: the wheel is pure Python and installable anywhere.
            return

        build_data["pure_python"] = False
        build_data["tag"] = "py3-none-win_amd64"
