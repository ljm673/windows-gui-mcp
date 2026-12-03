using System.Text;

namespace WindowsGuiMcp.Native;

/// <summary>One visible top-level window, as listed in the available windows table.</summary>
internal sealed class WindowSnapshot
{
    public string Title = "";
    public int Pid;
    public string ClassName = "";
}

/// <summary>
/// Enumerates the windows a grant can apply to. The MCP side reports the same tuple
/// (title, pid, class) and policy.json is keyed by the exact title, so this list has to
/// come from the real desktop rather than from sample data.
/// </summary>
internal static class WindowEnumerator
{
    /// <summary>Shell windows that are technically visible but mean nothing to a user.</summary>
    private static readonly string[] IgnoredClasses =
    [
        "Progman",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "ApplicationManager_DesktopShellWindow",
        "ThumbnailDeviceHelperWnd",
        "DummyDWMListenerWindow",
        "EdgeUiInputTopWndClass",
    ];

    // Held in a static field so the delegate cannot be collected while EnumWindows runs.
    private static readonly Native.EnumWindowsProc Callback = Visit;

    private static List<WindowSnapshot>? _sink;

    public static List<WindowSnapshot> Enumerate()
    {
        var windows = new List<WindowSnapshot>();
        _sink = windows;

        try
        {
            Native.EnumWindows(Callback, IntPtr.Zero);
        }
        finally
        {
            _sink = null;
        }

        windows.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));
        return windows;
    }

    private static bool Visit(IntPtr hwnd, IntPtr lParam)
    {
        List<WindowSnapshot>? sink = _sink;

        if (sink is null || !Native.IsWindowVisible(hwnd))
        {
            return true;
        }

        int length = Native.GetWindowTextLengthW(hwnd);

        if (length <= 0)
        {
            return true;
        }

        var title = new StringBuilder(length + 1);

        if (Native.GetWindowTextSb(hwnd, title, title.Capacity) <= 0)
        {
            return true;
        }

        var cls = new char[256];
        int clsLength = Native.GetClassNameW(hwnd, cls, cls.Length);
        string className = clsLength > 0 ? new string(cls, 0, clsLength) : "";

        if (Array.IndexOf(IgnoredClasses, className) >= 0)
        {
            return true;
        }

        // The GUI itself is never something an agent may be granted.
        if (className == SingleInstance.WindowClass)
        {
            return true;
        }

        Native.GetWindowThreadProcessId(hwnd, out uint pid);

        // Never list our own windows: the main window and the authorization dialogs are
        // things the user is driving, not targets for an agent.
        if (pid == (uint)Environment.ProcessId)
        {
            return true;
        }

        sink.Add(new WindowSnapshot
        {
            Title = title.ToString(),
            Pid = (int)pid,
            ClassName = className,
        });

        return true;
    }
}
