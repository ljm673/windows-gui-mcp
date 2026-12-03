using System.Runtime.InteropServices;
using System.Text;

namespace WindowsGuiMcp.Native;

internal static class Program
{
    private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "wgmcp-native.log");

    internal static void Log(string message)
    {
        try
        {
            File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}", Encoding.UTF8);
        }
        catch
        {
            // diagnostics must never break startup
        }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SetCurrentProcessExplicitAppUserModelID(string appId);

    /// <summary>AUMID of this app. Also used as the AppUserModelId key the shell reads the
    /// notification header icon from.</summary>
    internal const string AppUserModelId = "WindowsGuiMcp.Native";

    /// <summary>
    /// Publishes the app identity the shell uses for the notification header icon. An
    /// AUMID alone is not enough: unless it is registered with an IconUri the shell has
    /// nothing to point the toast's top-left icon at and shows a generic app glyph.
    /// The shell will not extract an icon out of an exe for this value, so the .ico
    /// shipped as an embedded resource is written to LocalAppData first.
    /// </summary>
    private static void RegisterAppIcon()
    {
        string? iconPath = ExtractIconFile();

        if (iconPath is null)
        {
            return;
        }

        using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
            @"Software\Classes\AppUserModelId\" + AppUserModelId);

        if (key is null)
        {
            return;
        }

        key.SetValue("DisplayName", "Windows GUI MCP");
        key.SetValue("IconUri", iconPath);
    }

    /// <summary>Writes the embedded app.ico next to the app's data and returns its path.</summary>
    private static string? ExtractIconFile()
    {
        try
        {
            using Stream? src = typeof(Program).Assembly.GetManifestResourceStream("app.ico");

            if (src is null)
            {
                return null;
            }

            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WindowsGuiMcp");
            Directory.CreateDirectory(dir);

            string path = Path.Combine(dir, "app.ico");
            using (var dst = File.Create(path))
            {
                src.CopyTo(dst);
            }

            return path;
        }
        catch (Exception ex)
        {
            Log("icon extract failed: " + ex.Message);
            return null;
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        // Started by the MCP server rather than the user: stay in the tray with the main
        // window closed, so a background agent does not push a window in front of whatever
        // the user is doing. Opening it from the tray still works.
        bool startInTray = Array.Exists(
            args, a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));

        try
        {
            Log($"pid={Environment.ProcessId} args={string.Join(' ', args)}");

            // Windows shows the notification header icon (top-left of the toast) from the
            // app identity, not from hBalloonIcon. Without an explicit AUMID the shell has
            // no way to associate the toast with our exe and falls back to a generic app icon.
            try
            {
                SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
                RegisterAppIcon();
                Log($"aumid={AppUserModelId}");
            }
            catch (Exception ex)
            {
                Log("aumid failed: " + ex.Message);
            }

            // Single instance: a second launch brings the running window forward instead
            // of silently exiting (the window is usually hidden in the tray by then).
            using var mutex = new Mutex(true, SingleInstance.MutexName, out bool createdNew);
            Log($"mutex createdNew={createdNew}");
            if (!createdNew)
            {
                bool activated = SingleInstance.ActivateExisting();
                Log($"second instance, activated={activated}");
                return activated ? 0 : 3;
            }

            // Only the instance that sticks around owns the log file. Clearing it before
            // the mutex check would erase the diagnostics of the running instance.
            try
            {
                File.WriteAllText(
                    LogPath,
                    $"start {DateTime.Now:HH:mm:ss}{Environment.NewLine}pid={Environment.ProcessId}{Environment.NewLine}",
                    Encoding.UTF8);
            }
            catch
            {
                // diagnostics must never break startup
            }

            // NativeAOT has no satellite assemblies, so the UI strings come from
            // lang\<language>.json next to the exe.
            Strings.Load();

            var icc = new Native.INITCOMMONCONTROLSEX
            {
                dwSize = Marshal.SizeOf<Native.INITCOMMONCONTROLSEX>(),
                dwICC = Native.ICC_LISTVIEW_CLASSES | Native.ICC_BAR_CLASSES | Native.ICC_STANDARD_CLASSES,
            };
            Log($"InitCommonControlsEx ok={Native.InitCommonControlsEx(ref icc)}");

            using var window = new MainWindow();
            bool created = window.Create(820, 780, Strings.T("app.title"));
            Log($"Create={created} hwnd={window.HandleValue} err={Marshal.GetLastWin32Error()}");
            if (!created)
            {
                return 1;
            }

            if (startInTray)
            {
                Log("started in the tray (window hidden)");
            }
            else
            {
                window.Show();
                Log("shown, entering message loop");
            }

            int rc = MainWindow.RunMessageLoop();
            Log($"loop exited rc={rc}");
            return rc;
        }
        catch (Exception ex)
        {
            Log("EXCEPTION " + ex);
            return 2;
        }
    }
}
