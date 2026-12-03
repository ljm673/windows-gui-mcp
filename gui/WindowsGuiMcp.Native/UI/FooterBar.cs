using System.Runtime.InteropServices;

namespace WindowsGuiMcp.Native;

/// <summary>
/// Always-visible bottom bar holding the "revoke all grants and quit" split button.
///
/// It lives at window level rather than inside the permissions page so the command
/// stays reachable from both tabs — revoking access must never depend on which
/// page happens to be open.
///
/// The split button's arrow is hit-tested by hand: BCN_DROPDOWN proved unreliable
/// (it arrives with unclear timing and also fires outside of real clicks), so the
/// right-hand square opens the menu and the rest of the button is the main command.
/// </summary>
internal sealed unsafe class FooterBar
{
    public const int IdQuit = 1006;
    public const int IdmQuitDirect = 2001;

    /// <summary>Posted to the owner so the menu opens after the click finishes.</summary>
    public const int WmShowMenu = 0x0400 + 77;

    private const uint WmLeftButtonDown = 0x0201;
    private const uint WmLeftButtonUp = 0x0202;

    private delegate IntPtr ProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static readonly ProcDelegate ProcRef = ButtonProc;
    private static readonly Dictionary<IntPtr, IntPtr> _oldProcs = new();
    private static IntPtr _owner;
    private static bool _arrowPressed;

    private IntPtr _button;

    /// <summary>Split-button body: revoke every grant, then quit.</summary>
    public event Action? RevokeAndQuitRequested;

    /// <summary>Split-button arrow → quit directly: quit without touching grants.</summary>
    public event Action? QuitDirectRequested;

    /// <summary>Height of the whole bar, including the vertical padding.</summary>
    public int Height => Ui.ControlHeight + 2 * Ui.S(10);

    public void Create(IntPtr owner, IntPtr hInstance)
    {
        _owner = owner;

        _button = Native.CreateWindowExW(0, "BUTTON", Strings.T("footer.revoke_quit"),
            Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_TABSTOP |
            Native.BS_PUSHBUTTON | Native.BS_SPLITBUTTON,
            0, 0, 10, 10, owner, (IntPtr)IdQuit, hInstance, IntPtr.Zero);

        Ui.ApplyFont(_button);

        IntPtr old = Native.SetWindowLongPtrW(_button, Native.GWLP_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(ProcRef));

        if (old != IntPtr.Zero)
        {
            _oldProcs[_button] = old;
        }
    }

    /// <summary>Right-aligns the button inside the bar.</summary>
    public void Layout(int left, int top, int width, int height)
    {
        if (_button == IntPtr.Zero || width <= 0)
        {
            return;
        }

        int pad = Ui.S(12);
        int w = Ui.TextWidth(Strings.T("footer.revoke_quit")) + Ui.S(46);
        int h = Ui.ControlHeight;
        int y = top + Math.Max(0, (height - h) / 2);

        Native.MoveWindow(_button, left + Math.Max(0, width - pad - w), y, w, h, false);
    }

    public bool HandleCommand(int id, int code)
    {
        switch (id)
        {
            case IdQuit when code == 0:
                RevokeAndQuitRequested?.Invoke();
                return true;

            case IdmQuitDirect:
                QuitDirectRequested?.Invoke();
                return true;
        }

        return false;
    }

    /// <summary>Called from WM_SHOW_MENU, i.e. after the button released capture.</summary>
    public void ShowMenuDeferred() => ShowMenu();

    private static IntPtr ButtonProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if ((msg == WmLeftButtonDown || msg == WmLeftButtonUp) && Native.GetClientRect(hWnd, out var rc))
        {
            int x = unchecked((short)(lParam.ToInt64() & 0xFFFF));
            int zone = Math.Max(Ui.ControlHeight, Ui.S(18));
            bool inArrow = x >= rc.Width - zone;

            if (inArrow)
            {
                if (msg == WmLeftButtonDown)
                {
                    _arrowPressed = true;

                    // The real button would capture the mouse here; since the message
                    // is swallowed, take over the capture so the input state stays
                    // consistent (otherwise hover breaks afterwards).
                    Native.SetCapture(hWnd);
                    return IntPtr.Zero;
                }

                if (_arrowPressed)
                {
                    _arrowPressed = false;
                    Native.ReleaseCapture();

                    // Defer so the menu opens after this click finishes.
                    Native.PostMessageW(_owner, WmShowMenu, IntPtr.Zero, IntPtr.Zero);
                    return IntPtr.Zero;
                }
            }

            _arrowPressed = false;
        }

        return _oldProcs.TryGetValue(hWnd, out IntPtr old)
            ? Native.CallWindowProcW(old, hWnd, msg, wParam, lParam)
            : Native.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        IntPtr menu = Native.CreatePopupMenu();

        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)IdmQuitDirect, Strings.T("footer.quit_direct"));
            Native.GetWindowRect(_button, out var br);

            // TrackPopupMenuEx takes the focus for its own window and never gives it
            // back, so remember who had it and restore afterwards.
            IntPtr previousFocus = Native.GetFocus();

            Native.SetForegroundWindow(_owner);

            // Plain TrackPopupMenu: the command comes back as WM_COMMAND, which is the
            // best-behaved variant (TPM_RETURNCMD made the menu wait for mouse input).
            Native.TrackPopupMenuEx(menu,
                Native.TPM_LEFTALIGN | Native.TPM_TOPALIGN | Native.TPM_RIGHTBUTTON,
                br.Left, br.Bottom, _owner, IntPtr.Zero);

            // Suppress any late notifications after the menu closes.
            _arrowPressed = false;

            // Required or the menu can stay on screen after the command runs.
            Native.PostMessageW(_owner, 0x0000 /*WM_NULL*/, IntPtr.Zero, IntPtr.Zero);

            // Belt and braces: the menu's own loop grabs the mouse; make sure nothing
            // is left behind or the controls stop seeing hover afterwards.
            Native.ReleaseCapture();
            Native.SetForegroundWindow(_owner);

            if (previousFocus != IntPtr.Zero && Native.IsWindow(previousFocus))
            {
                Native.SetFocus(previousFocus);
            }
            else
            {
                Native.SetFocus(_button);
            }

            // The menu ran its own message loop; make sure the button repaints.
            Native.InvalidateRect(_owner, IntPtr.Zero, true);
        }
        finally
        {
            Native.DestroyMenu(menu);
        }
    }
}
