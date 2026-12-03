using System.Runtime.InteropServices;

namespace WindowsGuiMcp.Native;

/// <summary>Shell notification-area icon with a right-click menu.</summary>
internal sealed class TrayIcon : IDisposable
{
    public const int MenuShow = 3001;
    public const int MenuRevoke = 3002;
    public const int MenuRevokeAndQuit = 3003;
    public const int MenuQuitDirect = 3004;
    public const int MenuRestart = 3005;

    private readonly IntPtr _owner;
    private readonly uint _id = 1;
    private Native.NOTIFYICONDATA _data;
    private IntPtr _icon;
    private bool _added;
    private bool _disposed;

    public TrayIcon(IntPtr owner, IntPtr icon)
    {
        _owner = owner;
        _icon = icon != IntPtr.Zero
            ? icon
            : Native.LoadIconW(IntPtr.Zero, Native.MakeIntResource(Native.IDI_APPLICATION));
    }

    /// <summary>Show (or refresh) the icon. Safe to call repeatedly.</summary>
    public void Show(string tooltip)
    {
        _data = new Native.NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<Native.NOTIFYICONDATA>(),
            hWnd = _owner,
            uID = _id,
            uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP,
            uCallbackMessage = Native.WM_TRAY,
            hIcon = _icon,
            szTip = Truncate(tooltip, 127),
            szInfo = "",
            szInfoTitle = "",
        };

        if (_added)
        {
            Native.Shell_NotifyIconW(Native.NIM_MODIFY, ref _data);
        }
        else
        {
            _added = Native.Shell_NotifyIconW(Native.NIM_ADD, ref _data);
            if (!_added)
            {
                Program.Log("tray add failed err=" + Marshal.GetLastWin32Error());
            }
        }
    }

    /// <summary>Swap the icon (used when the DPI changes and it is re-rendered).</summary>
    public void SetIcon(IntPtr icon)
    {
        if (icon == IntPtr.Zero)
        {
            return;
        }

        _icon = icon;

        if (!_added)
        {
            return;
        }

        _data.hIcon = icon;
        _data.uFlags = Native.NIF_ICON;
        Native.Shell_NotifyIconW(Native.NIM_MODIFY, ref _data);
    }

    public void SetTooltip(string tooltip)    {
        if (!_added)
        {
            return;
        }

        _data.szTip = Truncate(tooltip, 127);
        _data.uFlags = Native.NIF_TIP;
        Native.Shell_NotifyIconW(Native.NIM_MODIFY, ref _data);
    }

    /// <summary>Baloon/toast hint — used the first time the window hides to the tray.</summary>
    public void Notify(string title, string text)
    {
        if (!_added)
        {
            return;
        }

        _data.szInfoTitle = Truncate(title, 63);
        _data.szInfo = Truncate(text, 255);

        // Let the shell draw its own notification artwork. dwInfoFlags defaults to
        // NIIF_NONE, which renders the toast with no image at all, so NIIF_INFO is
        // required for the standard blue badge to appear.
        _data.dwInfoFlags = Native.NIIF_INFO;
        _data.hBalloonIcon = IntPtr.Zero;

        _data.uFlags = Native.NIF_INFO;

        Native.Shell_NotifyIconW(Native.NIM_MODIFY, ref _data);
    }

    public void Hide()
    {
        if (!_added)
        {
            return;
        }

        Native.Shell_NotifyIconW(Native.NIM_DELETE, ref _data);
        _added = false;
    }

    /// <summary>Pop the context menu at the cursor. Returns the chosen command id (0 = cancelled).</summary>
    public int ShowMenu()
    {
        IntPtr menu = Native.CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return 0;
        }

        try
        {
            Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)MenuShow, Strings.T("tray.menu.show"));
            Native.AppendMenuW(menu, Native.MF_SEPARATOR, IntPtr.Zero, null);
            Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)MenuRevoke, Strings.T("tray.menu.revoke_all"));
            Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)MenuRevokeAndQuit, Strings.T("tray.menu.revoke_quit"));
            Native.AppendMenuW(menu, Native.MF_SEPARATOR, IntPtr.Zero, null);
            Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)MenuRestart, Strings.T("tray.menu.restart"));
            Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)MenuQuitDirect, Strings.T("tray.menu.quit"));

            Native.GetCursorPos(out var pt);

            // Required so the menu dismisses when the user clicks elsewhere.
            Native.SetForegroundWindow(_owner);
            int cmd = Native.TrackPopupMenuEx(menu,
                Native.TPM_RETURNCMD | Native.TPM_NONOTIFY | Native.TPM_RIGHTBUTTON,
                pt.X, pt.Y, _owner, IntPtr.Zero);
            Native.PostMessageW(_owner, 0x0000 /*WM_NULL*/, IntPtr.Zero, IntPtr.Zero);
            return cmd;
        }
        finally
        {
            Native.DestroyMenu(menu);
        }
    }

    private static string Truncate(string text, int max)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        return text.Length <= max ? text : text[..max];
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Hide();
    }
}
