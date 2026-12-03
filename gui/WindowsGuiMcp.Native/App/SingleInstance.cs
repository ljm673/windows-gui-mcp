using System.Threading;

namespace WindowsGuiMcp.Native;

/// <summary>
/// Single-instance support. A second launch must not just die silently: the window is
/// usually parked in the tray, so the new process asks the running instance to come back
/// to the foreground and then exits.
/// </summary>
internal static class SingleInstance
{
    public const string MutexName = @"Local\WindowsGuiMcpNativePolicyGui";
    public const string WindowClass = "WindowsGuiMcpMainWindow";

    /// <summary>Posted by a second instance; the owner restores and focuses itself.</summary>
    public const uint WmActivate = Native.WM_APP + 2;

    /// <summary>
    /// Finds the running window and brings it to the foreground.
    /// Returns false when no window could be located (the other copy is probably
    /// still starting up, or it is shutting down).
    /// </summary>
    public static bool ActivateExisting()
    {
        IntPtr hwnd = IntPtr.Zero;

        // The owner may still be inside CreateWindow when the second copy gets here.
        for (int attempt = 0; attempt < 40 && hwnd == IntPtr.Zero; attempt++)
        {
            hwnd = Native.FindWindowW(WindowClass, null);

            if (hwnd == IntPtr.Zero)
            {
                Thread.Sleep(50);
            }
        }

        if (hwnd == IntPtr.Zero)
        {
            Program.Log("activate: window not found");
            return false;
        }

        // Let the owner run its own restore path: it knows whether it was hidden to the
        // tray and can fix up its layout afterwards.
        Native.PostMessageW(hwnd, WmActivate, IntPtr.Zero, IntPtr.Zero);

        // Windows refuses foreground rights to a background process, so briefly share
        // this thread's input queue with whichever thread currently owns the foreground.
        IntPtr foreground = Native.GetForegroundWindow();
        uint foregroundThread = foreground == IntPtr.Zero
            ? 0
            : Native.GetWindowThreadProcessId(foreground, out _);
        uint currentThread = Native.GetCurrentThreadId();

        bool attached = foregroundThread != 0
            && foregroundThread != currentThread
            && Native.AttachThreadInput(currentThread, foregroundThread, true);

        Native.ShowWindow(hwnd, Native.SW_RESTORE);
        Native.SetForegroundWindow(hwnd);

        if (attached)
        {
            Native.AttachThreadInput(currentThread, foregroundThread, false);
        }

        Program.Log($"activate: hwnd={hwnd} attached={attached}");
        return true;
    }
}
