"""Allow ``python -m windows_gui_mcp`` — same entry point as the console script.

Keeping it means the GUI can be probed with
``python -m windows_gui_mcp --probe 30`` even when the package is not installed.
"""

from .server import main

if __name__ == "__main__":
    main()
