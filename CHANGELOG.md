# Changelog

All notable changes to this project will be documented here.

## Unreleased

- Added PyPI Trusted Publishing workflow and release documentation.
- Added contributor, security, pull request, and issue-reporting guidance.

## 0.1.0+fork.1 - 2026-12-03

- Added an optional native permission front end (`gui/WindowsGuiMcp.Native`, Win32 +
  NativeAOT): window list, per-window read/control grants with a TTL, live activity log,
  tray icon and a native authorization dialog.
- Added `core/policy.py`, read before every tool call, with recovery from `policy.json.bak`
  and strict validation of every field.
- Added `core/bridge.py`: heartbeat, audit and authorization channel between the server and
  the GUI, plus on-demand start of the GUI.
- Added `core/userpresence.py` to centralise the idle check used by input, fallback and
  window handling.
- The compiled GUI now ships inside the wheel, which is tagged `win_amd64` when it does.

## 0.1.0 - 2026-06-03

- Initial public release of `windows-gui-mcp`.
- Added MCP stdio server entrypoint with `--help` and `--version`.
- Added UI Automation-first tools for window discovery, focusing, tree dumps,
  element lookup, action verification, screenshots, waits, OCR/image fallback,
  and trace-to-script generation.
- Added Notepad and Calculator examples.
- Added MIT license, package metadata, GitHub Actions CI, and release artifacts.
