using System.Runtime.InteropServices;

namespace WindowsGuiMcp.Native;

/// <summary>
/// Pure Win32 / comctl32 v6 shell: two tabs (permissions / settings), a notification-area
/// icon, and an animated auto-height when switching tabs.
/// No XAML, no WinRT, no managed UI framework → ~1.7 MB NativeAOT single exe.
/// </summary>
internal sealed unsafe class MainWindow : IDisposable
{
    private const string ClassName = SingleInstance.WindowClass;

    private const int IDC_TAB = 900;
    private const int TIMER_ANIM = 1;
    private const int TIMER_WINDOWS = 2;
    private const int TIMER_ASK = 3;
    private static readonly IntPtr TIMER_ANIM_ID = (IntPtr)TIMER_ANIM;
    private static readonly IntPtr TIMER_WINDOWS_ID = (IntPtr)TIMER_WINDOWS;
    private static readonly IntPtr TIMER_ASK_ID = (IntPtr)TIMER_ASK;

    /// <summary>
    /// Closes the authorization prompt when nobody answers, so a forgotten dialog cannot
    /// hold the UI thread hostage. The duration is an option on the settings tab.
    /// </summary>
    private const int AskPromptDefaultMs = 70_000;

    /// <summary>How often the available-windows list re-reads the desktop. Slow enough to stay invisible.</summary>
    private const uint WindowsRefreshMs = 3000;

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint WM_TIMER = 0x0113;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_NULL = 0x0000;

    private readonly WndProcDelegate _wndProc;
    private readonly PermissionsPage _permissions = new();
    private readonly AgentsPage _agentsPage = new();
    private GuiBridge? _bridge;
    private readonly SettingsPage _settingsPage = new();
    private readonly FooterBar _footer = new();

    private IntPtr _hwnd;
    private IntPtr _tab;
    private IntPtr _font;
    private IntPtr _monoFont;
    private IntPtr _iconLarge;
    private IntPtr _iconSmall;
    private int _fontHeight = 16;
    private uint _dpi = 96;
    private Settings _settings = new();
    private TrayIcon? _tray;
    private int _currentTab;
    private int _logicalWidth = 820;
    private int _logicalHeight;
    private bool _trayHintShown;
    private bool _disposed;

    // Height animation (10 steps x 14 ms ≈ 140 ms). Content is hidden for the
    // duration and reappears when the window settles.
    private int _animFrom;
    private int _animTo;
    private int _animFrame;
    private const int AnimFrames = 10;
    private const uint AnimIntervalMs = 14;

    public MainWindow()
    {
        _wndProc = WndProc;
    }

    public IntPtr HandleValue => _hwnd;

    private double Scale => _dpi / 96.0;
    private int S(int logical) => (int)Math.Round(logical * Scale);

    // ------------------------------------------------------------------ creation
    public bool Create(int logicalWidth, int logicalHeight, string title)
    {
        _logicalWidth = logicalWidth;
        _logicalHeight = logicalHeight;
        _settings = Settings.Load();

        // Build the icon before registering the class: WNDCLASSEX needs it. Use the
        // system DPI here and refresh once the window reports its real DPI.
        uint sysDpi = Native.GetDpiForSystem();
        if (sysDpi == 0)
        {
            sysDpi = 96;
        }

        _iconLarge = IconFactory.Create(Native.GetSystemMetricsForDpi(Native.SM_CXICON, sysDpi));
        _iconSmall = IconFactory.Create(Native.GetSystemMetricsForDpi(Native.SM_CXSMICON, sysDpi));

        IntPtr hInstance = Native.GetModuleHandleW(null);

        var wc = new Native.WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<Native.WNDCLASSEX>(),
            style = 0x0002 | 0x0001, // CS_HREDRAW | CS_VREDRAW
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = hInstance,
            hIcon = _iconLarge,
            hCursor = Native.LoadCursorW(IntPtr.Zero, Native.MakeIntResource(Native.IDC_ARROW)),
            hbrBackground = (IntPtr)(Native.COLOR_WINDOW + 1),
            lpszClassName = ClassName,
            hIconSm = _iconSmall,
        };

        if (Native.RegisterClassExW(ref wc) == 0)
        {
            Program.Log("RegisterClassExW failed err=" + Marshal.GetLastWin32Error());
            return false;
        }

        _hwnd = Native.CreateWindowExW(
            Native.WS_EX_APPWINDOW, ClassName, title,
            Native.WS_OVERLAPPEDWINDOW | Native.WS_CLIPCHILDREN,
            200, 120, 800, 600, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
        {
            Program.Log("CreateWindowExW failed err=" + Marshal.GetLastWin32Error());
            return false;
        }

        _dpi = Native.GetDpiForWindow(_hwnd);
        if (_dpi == 0)
        {
            _dpi = 96;
        }

        ApplyWindowIcons();

        _font = CreateMessageFont();
        _monoFont = CreateMonoFont();
        Ui.Attach(_hwnd, _font, _fontHeight, _dpi);
        Ui.ControlHeight = MeasureControlHeight(hInstance);

        CreateTabs(hInstance);
        _permissions.Create(_hwnd, hInstance);
        _permissions.SetAuditFont(_monoFont);
        _agentsPage.Create(_hwnd, hInstance);
        _settingsPage.Create(_hwnd, hInstance, _settings);
        _footer.Create(_hwnd, hInstance);

        _permissions.StatusChanged += SetStatus;
        _permissions.RefreshRequested += RefreshAvailableWindows;
        _agentsPage.NameChanged += _permissions.RenameAgent;
        _footer.RevokeAndQuitRequested += RevokeAllAndQuit;
        _footer.QuitDirectRequested += Quit;
        _settingsPage.SettingsSaved += OnSettingsSaved;

        _tray = new TrayIcon(_hwnd, _iconSmall);
        _tray.Show(Strings.T("app.tray.tooltip"));

        // Accept heartbeats from MCP servers; the port is published in gui.json.
        _bridge = new GuiBridge(_hwnd);
        _bridge.Start();

        // Sessions from a previous run are gone, so start from a clean grant table —
        // the MCP server reads this file on every tool call.
        try
        {
            PolicyStore.Clear();
        }
        catch (Exception ex)
        {
            Program.Log($"policy init failed: {ex.Message}");
        }

        // The available-windows list comes from the real desktop: policy.json is keyed by the exact title,
        // so a sample list could never match an actual grant.
        RefreshAvailableWindows();
        Native.SetTimer(_hwnd, TIMER_WINDOWS_ID, WindowsRefreshMs, IntPtr.Zero);

        ApplyInitialGeometry();
        ShowTab(0, animate: false);
        return true;
    }

    /// <summary>Refreshes both session views after a heartbeat changed the table.</summary>
    private void OnSessionsChanged()
    {
        if (_bridge is null)
        {
            return;
        }

        List<GuiBridge.SessionInfo> sessions = _bridge.Snapshot();

        _agentsPage.SetSessions(sessions);

        // The permissions tab labels grants with the same display name shown on the sessions tab.
        _permissions.SetAgents(sessions, _agentsPage.DisplayNameFor);

        // The session page sizes itself from the row count, so re-run layout when it is
        // the visible one.
        if (_currentTab == 1)
        {
            LayoutAll();
            SetClientHeight(DesiredClientHeight(1));
            LayoutAll();
        }
    }

    /// <summary>Re-render both icon sizes for the current DPI and hand them to the window.</summary>
    private void ApplyWindowIcons()
    {
        IntPtr large = IconFactory.Create(Native.GetSystemMetricsForDpi(Native.SM_CXICON, _dpi));
        IntPtr small = IconFactory.Create(Native.GetSystemMetricsForDpi(Native.SM_CXSMICON, _dpi));

        IntPtr previousLarge = _iconLarge;
        IntPtr previousSmall = _iconSmall;

        _iconLarge = large;
        _iconSmall = small;

        Native.SendMessageW(_hwnd, Native.WM_SETICON, (IntPtr)Native.ICON_BIG, _iconLarge);
        Native.SendMessageW(_hwnd, Native.WM_SETICON, (IntPtr)Native.ICON_SMALL, _iconSmall);

        // Point the tray at the new handle before releasing the old one.
        _tray?.SetIcon(_iconSmall);

        if (previousLarge != IntPtr.Zero)
        {
            Native.DestroyIcon(previousLarge);
        }

        if (previousSmall != IntPtr.Zero)
        {
            Native.DestroyIcon(previousSmall);
        }
    }

    private IntPtr CreateMessageFont()
    {
        var ncm = new Native.NONCLIENTMETRICS
        {
            cbSize = Marshal.SizeOf<Native.NONCLIENTMETRICS>(),
        };

        if (Native.SystemParametersInfoW(Native.SPI_GETNONCLIENTMETRICS, (uint)ncm.cbSize, ref ncm, 0))
        {
            var lf = ncm.lfMessageFont;

            // SystemParametersInfo reports metrics for the *system* DPI; only rescale
            // when this window lives on a monitor with a different DPI.
            uint systemDpi = Native.GetDpiForSystem();
            if (systemDpi != 0 && systemDpi != _dpi)
            {
                lf.lfHeight = (int)Math.Round((double)lf.lfHeight * _dpi / systemDpi);
            }

            _fontHeight = Math.Abs(lf.lfHeight);
            return Native.CreateFontIndirectW(ref lf);
        }

        _fontHeight = S(16);
        return Native.GetStockObject(Native.DEFAULT_GUI_FONT);
    }

    /// <summary>
    /// Monospaced face for the audit log. Only Latin letters and digits change;
    /// GDI font linking still resolves CJK through the system fallback
    /// (Microsoft YaHei UI), so Chinese keeps its normal proportional shape.
    /// </summary>
    private IntPtr CreateMonoFont()
    {
        var lf = new Native.LOGFONT
        {
            lfHeight = -_fontHeight,
            lfWeight = 400,
            lfCharSet = 1,           // DEFAULT_CHARSET → enables font linking
            lfQuality = 5,           // CLEARTYPE_QUALITY
            lfPitchAndFamily = 0x31, // FIXED_PITCH | FF_MODERN
            lfFaceName = "Consolas",
        };

        IntPtr font = Native.CreateFontIndirectW(ref lf);
        if (font != IntPtr.Zero)
        {
            return font;
        }

        lf.lfFaceName = "Cascadia Mono";
        font = Native.CreateFontIndirectW(ref lf);
        return font != IntPtr.Zero ? font : _font;
    }

    /// <summary>
    /// Ask a throw-away push button for its ideal size and use that height for every
    /// single-line control, so nothing is hand-tuned against the DPI/text scale.
    /// </summary>
    private unsafe int MeasureControlHeight(IntPtr hInstance)
    {
        IntPtr probe = Native.CreateWindowExW(0, "BUTTON", "Cancel",
            Native.WS_CHILD | Native.BS_PUSHBUTTON, 0, 0, 10, 10, _hwnd, IntPtr.Zero, hInstance, IntPtr.Zero);

        if (probe == IntPtr.Zero)
        {
            return _fontHeight + S(8);
        }

        try
        {
            Ui.ApplyFont(probe);
            var sz = new Native.SIZE();
            Native.SendMessageW(probe, Native.BCM_GETIDEALSIZE, IntPtr.Zero, ref sz);
            return sz.cy > 0 ? sz.cy : _fontHeight + S(8);
        }
        finally
        {
            Native.DestroyWindow(probe);
        }
    }

    private void CreateTabs(IntPtr hInstance)
    {
        _tab = Native.CreateWindowExW(0, "SysTabControl32", null,
            Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_CLIPCHILDREN,
            0, 0, 10, 10, _hwnd, (IntPtr)IDC_TAB, hInstance, IntPtr.Zero);

        Ui.ApplyFont(_tab);

        AddTab(0, Strings.T("tab.permissions"));
        AddTab(1, Strings.T("tab.agents"));
        AddTab(2, Strings.T("tab.settings"));
    }

    private void AddTab(int index, string text)
    {
        IntPtr mem = Marshal.StringToHGlobalUni(text);

        try
        {
            var item = new Native.TCITEM
            {
                mask = Native.TCIF_TEXT,
                pszText = mem,
            };

            Native.SendMessageW(_tab, Native.TCM_INSERTITEMW, (IntPtr)index, ref item);
        }
        finally
        {
            Marshal.FreeHGlobal(mem);
        }
    }

    // ------------------------------------------------------------------ geometry
    private void ApplyInitialGeometry()
    {
        int clientH = DesiredClientHeight(_currentTab);
        var rc = new Native.RECT { Left = 0, Top = 0, Right = S(_logicalWidth), Bottom = clientH };
        Native.AdjustWindowRectExForDpi(ref rc, Native.WS_OVERLAPPEDWINDOW, false, Native.WS_EX_APPWINDOW, _dpi);

        int w = rc.Width;
        int h = rc.Height;
        int left = 200;
        int top = 120;

        IntPtr mon = Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };

        if (mon != IntPtr.Zero && Native.GetMonitorInfoW(mon, ref mi))
        {
            w = Math.Min(w, (int)(mi.rcWork.Width * 0.95));
            h = Math.Min(h, (int)(mi.rcWork.Height * 0.92));
            left = mi.rcWork.Left + (mi.rcWork.Width - w) / 2;
            top = mi.rcWork.Top + (int)((mi.rcWork.Height - h) * 0.16);
        }

        Native.SetWindowPos(_hwnd, IntPtr.Zero, left, top, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        LayoutAll();
    }

    /// <summary>Client height needed so the given tab's content fits exactly.</summary>
    private int DesiredClientHeight(int tabIndex)
    {
        int pageW = S(_logicalWidth) - S(8);
        int pageH = tabIndex switch
        {
            0 => _permissions.PreferredHeight(pageW),
            1 => _agentsPage.PreferredHeight(pageW),
            _ => _settingsPage.PreferredHeight(pageW),
        };

        // bLarger = TRUE: pass the *client* rect, get back the *window* rect
        // (i.e. page + tab header + borders).
        var rc = new Native.RECT { Left = 0, Top = 0, Right = pageW, Bottom = pageH };
        Native.SendMessageW(_tab, Native.TCM_ADJUSTRECT, (IntPtr)1, ref rc);

        // The footer bar is outside the tab pages and is always visible.
        return Math.Max(S(240), rc.Bottom - rc.Top) + _footer.Height;
    }

    private Native.RECT PageRect(int clientW, int clientH)
    {
        var rc = new Native.RECT { Left = 0, Top = 0, Right = clientW, Bottom = clientH };
        Native.SendMessageW(_tab, Native.TCM_ADJUSTRECT, IntPtr.Zero, ref rc);
        return rc;
    }

    private void LayoutAll()
    {
        if (_hwnd == IntPtr.Zero || _tab == IntPtr.Zero || !Native.GetClientRect(_hwnd, out var cr))
        {
            return;
        }

        // The tab control only owns the strip of tab headers. Letting it cover the
        // whole client area makes it repaint (and hide) the page controls that sit
        // in the content region, because they are siblings rather than children.
        int footerH = _footer.Height;
        Native.RECT page = PageRect(cr.Width, Math.Max(0, cr.Height - footerH));
        int tabStripH = Math.Max(S(28), page.Top + S(4));
        Native.MoveWindow(_tab, 0, 0, cr.Width, tabStripH, true);
        int pageW = Math.Max(0, page.Width);
        int pageH = Math.Max(0, page.Height);

        _permissions.Layout(page.Left, page.Top, pageW, pageH);
        _agentsPage.Layout(page.Left, page.Top, pageW, pageH);
        _settingsPage.Layout(page.Left, page.Top, pageW, pageH);
        _footer.Layout(0, page.Bottom, cr.Width, footerH);

        // Child controls no longer repaint themselves when moved, so every layout
        // pass must end with a synchronous full repaint or stale pixels remain.
        RepaintAll();
    }

    // ------------------------------------------------------------------ tab switching
    private void ShowTab(int index, bool animate)
    {
        _currentTab = index;
        Native.SendMessageW(_tab, Native.TCM_SETCURSEL, (IntPtr)index, IntPtr.Zero);

        _permissions.ResetColumnSizing();

        // Coming back to the permissions tab should not wait for the next timer tick.
        RefreshAvailableWindows();

        if (animate)
        {
            // Blank the content while the window resizes so nothing gets squashed or
            // clipped mid-flight; the page reappears once the height settles.
            _permissions.SetVisible(false);
            _agentsPage.SetVisible(false);
            _settingsPage.SetVisible(false);
            LayoutAll();
            AnimateClientHeight(DesiredClientHeight(index));
        }
        else
        {
            _permissions.SetVisible(index == 0);
            _agentsPage.SetVisible(index == 1);
            _settingsPage.SetVisible(index == 2);
            LayoutAll();
            SetClientHeight(DesiredClientHeight(index));
            LayoutAll();
        }
    }

    private void RevealCurrentPage()
    {
        _permissions.SetVisible(_currentTab == 0);
        _agentsPage.SetVisible(_currentTab == 1);
        _settingsPage.SetVisible(_currentTab == 2);
    }

    /// <summary>Re-reads the desktop for the available-windows list; skipped while another tab is showing.</summary>
    private void RefreshAvailableWindows()
    {
        if (_currentTab != 0 || _hwnd == IntPtr.Zero)
        {
            return;
        }

        _permissions.RefreshWindows(WindowEnumerator.Enumerate());
    }

    /// <summary>
    /// Answers the pending "may this agent touch this window?" questions. Each one blocks
    /// a session thread on the bridge side, so the answer has to come back here.
    /// </summary>
    private void HandleAuthorizationAsks()
    {
        if (_bridge is null)
        {
            return;
        }

        foreach (GuiBridge.AskRequest request in _bridge.DrainAsks())
        {
            request.Complete(AskUserToAuthorize(request));
        }
    }

    /// <summary>
    /// Asks the user and returns 1 (allow), 2 (refused) or 0 (closed with no answer).
    /// </summary>
    private int AskUserToAuthorize(GuiBridge.AskRequest request)
    {
        var prompt = new AskPromptData
        {
            Agent = _permissions.AgentDisplayName(request.Sid),
            Window = request.Window,
            Tool = request.Tool,
            Caps = PermissionsPage.CapsText(request.Caps),
            DefaultTtlIndex = _permissions.CurrentTtlIndex,
        };

        // The dialog brings itself to the front; the main window keeps whatever state it was
        // in. When the server started us we live in the tray, and popping the full window
        // open just to ask one question would hijack the screen.
        Native.SetTimer(_hwnd, TIMER_ASK_ID, AskPromptTimeout(), IntPtr.Zero);

        int answer;

        try
        {
            answer = AuthorizationDialog.Show(_hwnd, prompt);
        }
        finally
        {
            Native.KillTimer(_hwnd, TIMER_ASK_ID);
        }

        if (answer == 1)
        {
            _permissions.GrantFromPrompt(request.Sid, request.Window, request.Caps, prompt.SelectedTtlIndex);
        }

        return answer;
    }

    /// <summary>Closes the modal authorization prompt, if one is currently up.</summary>
    private void CloseActivePrompt()
    {
        // The dialog tracks itself: GetLastActivePopup only searches popups owned by the
        // window it is given, and a prompt whose owner sits in the tray is easy to miss.
        IntPtr dialog = AuthorizationDialog.Active;

        if (dialog == IntPtr.Zero)
        {
            dialog = Native.GetLastActivePopup(_hwnd);
        }

        if (dialog != IntPtr.Zero && dialog != _hwnd)
        {
            Native.PostMessageW(dialog, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>Prompt timeout from settings, in milliseconds.</summary>
    private static uint AskPromptTimeout()
    {
        int seconds;

        try
        {
            seconds = Settings.Load().AskTimeoutS;
        }
        catch (Exception)
        {
            return AskPromptDefaultMs;
        }

        return (uint)(Math.Clamp(seconds, 10, 600) * 1000);
    }

    private void OnTabChanged()
    {
        int sel = (int)Native.SendMessageW(_tab, Native.TCM_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64();
        if (sel < 0 || sel == _currentTab)
        {
            return;
        }

        ShowTab(sel, animate: true);
    }

    // ---- animated client-height --------------------------------------- //
    private void AnimateClientHeight(int targetClientH)
    {
        if (!Native.GetClientRect(_hwnd, out var cr))
        {
            SetClientHeight(targetClientH);
            return;
        }

        if (cr.Height == targetClientH)
        {
            return;
        }

        _animFrom = cr.Height;
        _animTo = targetClientH;
        _animFrame = 0;
        Native.SetTimer(_hwnd, TIMER_ANIM_ID, AnimIntervalMs, IntPtr.Zero);
    }

    private void StepAnimation()
    {
        _animFrame++;
        double t = Math.Min(1.0, _animFrame / (double)AnimFrames);
        double eased = 1 - Math.Pow(1 - t, 3); // ease-out cubic
        int h = _animFrom + (int)Math.Round((_animTo - _animFrom) * eased);

        SetClientHeight(h, layout: false);

        if (_animFrame >= AnimFrames)
        {
            Native.KillTimer(_hwnd, TIMER_ANIM_ID);
            SetClientHeight(_animTo, layout: false);
            LayoutAll();
            RevealCurrentPage();
            RepaintAll();
        }
    }

    private void SetClientHeight(int clientH, bool layout = true)
    {
        if (!Native.GetWindowRect(_hwnd, out var wr))
        {
            return;
        }

        var rc = new Native.RECT { Left = 0, Top = 0, Right = 100, Bottom = clientH };
        Native.AdjustWindowRectExForDpi(ref rc, Native.WS_OVERLAPPEDWINDOW, false, Native.WS_EX_APPWINDOW, _dpi);

        Native.SetWindowPos(_hwnd, IntPtr.Zero, wr.Left, wr.Top, wr.Width, rc.Height,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);

        if (layout)
        {
            LayoutAll();
        }

        RepaintAll();
    }

    /// <summary>
    /// Full synchronous repaint of the window and all its children. Child controls no
    /// longer repaint themselves when moved (MoveWindow bRepaint = false), so this is
    /// the single place that guarantees no stale pixels survive a resize.
    /// </summary>
    private void RepaintAll()
    {
        Native.RedrawWindow(_hwnd, IntPtr.Zero, IntPtr.Zero,
            Native.RDW_INVALIDATE | Native.RDW_ERASE | Native.RDW_ALLCHILDREN | Native.RDW_UPDATENOW);
    }

    private void SetStatus(string status)
    {
        // The title bar and the tray tip both keep the plain app name; status text is not
        // surfaced anywhere for now, but callers still pass it for future use.
        _ = status;
        _tray?.SetTooltip(Strings.T("app.tray.tooltip"));
    }

    private void OnSettingsSaved(Settings settings)
    {
        _settings = settings;
        SetStatus(Strings.T("settings.status.saved"));
    }

    // ------------------------------------------------------------------ tray / show / hide
    public void Show()
    {
        Native.ShowWindow(_hwnd, Native.SW_SHOW);
        Native.UpdateWindow(_hwnd);
        LayoutAll();
    }

    private void ShowFromTray()
    {
        // SW_RESTORE also un-minimises and un-hides, so one call covers every case.
        Native.ShowWindow(_hwnd, Native.SW_RESTORE);
        Native.SetForegroundWindow(_hwnd);
        LayoutAll();
    }

    private void HideToTray()
    {
        Native.ShowWindow(_hwnd, Native.SW_HIDE);

        if (!_trayHintShown)
        {
            _trayHintShown = true;
            _tray?.Notify(Strings.T("app.title"), Strings.T("app.tray.hint"));
        }
    }

    public static int RunMessageLoop()
    {
        while (Native.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            Native.TranslateMessage(ref msg);
            Native.DispatchMessageW(ref msg);
        }

        return 0;
    }

    private void CloseFromUser()
    {
        if (_settings.CloseToTray)
        {
            HideToTray();
            return;
        }

        Quit();
    }

    /// <summary>"Revoke all grants and quit" — clear every grant and terminate, regardless
    /// of the close-to-tray preference (the button says it quits).</summary>
    private void RevokeAllAndQuit()
    {
        _permissions.RevokeAll();
        Quit();
    }

    private void Quit()
    {
        Dispose();
        Native.DestroyWindow(_hwnd);
    }

    /// <summary>
    /// Relaunches this executable. The replacement has to start only after this process
    /// has released the single-instance mutex, so it is spawned with a short delay
    /// instead of being started immediately.
    /// </summary>
    private void Restart()
    {
        try
        {
            string? exe = Environment.ProcessPath;

            if (!string.IsNullOrEmpty(exe))
            {
                // ping instead of timeout: `timeout` refuses to run without a console.
                var info = new System.Diagnostics.ProcessStartInfo("cmd.exe",
                    $"/c ping -n 3 127.0.0.1 >nul & start \"\" \"{exe}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                };

                System.Diagnostics.Process.Start(info);
            }
        }
        catch (Exception ex)
        {
            Program.Log("restart failed: " + ex.Message);
        }

        Quit();
    }

    private void HandleTrayMessage(IntPtr lParam)
    {
        uint evt = (uint)(lParam.ToInt64() & 0xFFFF);

        switch (evt)
        {
            case WM_LBUTTONDBLCLK:
                ShowFromTray();
                break;

            case WM_RBUTTONUP:
                switch (_tray!.ShowMenu())
                {
                    case TrayIcon.MenuShow:
                        ShowFromTray();
                        break;

                    case TrayIcon.MenuRevoke:
                        _permissions.RevokeAll();
                        SetStatus(Strings.T("perm.status.revoked_all"));
                        break;

                    case TrayIcon.MenuRevokeAndQuit:
                        _permissions.RevokeAll();
                        Quit();
                        break;

                    case TrayIcon.MenuRestart:
                        Restart();
                        break;

                    case TrayIcon.MenuQuitDirect:
                        Quit();
                        break;
                }
                break;
        }
    }

    // ------------------------------------------------------------------ window proc
    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case 0x0001: // WM_CREATE
                return IntPtr.Zero;

            case Native.WM_SIZE:
                LayoutAll();
                return IntPtr.Zero;
            case WM_TIMER when wParam == TIMER_ANIM_ID:
                StepAnimation();
                return IntPtr.Zero;

            case WM_TIMER when wParam == TIMER_WINDOWS_ID:
                RefreshAvailableWindows();
                return IntPtr.Zero;

            case WM_TIMER when wParam == TIMER_ASK_ID:
                // The prompt is a modal MessageBox; closing it is the only way out when
                // nobody answers. IDCANCEL reaches AskUserToAuthorize as a refusal.
                Native.KillTimer(_hwnd, TIMER_ASK_ID);
                CloseActivePrompt();
                return IntPtr.Zero;

            case Native.WM_TRAY:
                HandleTrayMessage(lParam);
                return IntPtr.Zero;

            case SingleInstance.WmActivate:
                // A second copy of the exe was launched; come back from the tray.
                ShowFromTray();
                return IntPtr.Zero;

            case AgentsPage.WmReopenEdit:
                _agentsPage.ReopenEdit((int)wParam.ToInt64());
                return IntPtr.Zero;

            case GuiBridge.WmSessionsChanged:
                OnSessionsChanged();
                return IntPtr.Zero;

            case GuiBridge.WmAuditPending:
                // Bridge threads only enqueue; the RichEdit is touched here, on the
                // thread that owns it.
                if (_bridge is not null)
                {
                    _permissions.AppendAudit(_bridge.DrainAudit());
                }

                return IntPtr.Zero;

            case GuiBridge.WmAskPending:
                HandleAuthorizationAsks();
                return IntPtr.Zero;

            case Native.WM_COMMAND:
                if (HandleCommand(wParam))
                {
                    return IntPtr.Zero;
                }
                break;

            case FooterBar.WmShowMenu:
                _footer.ShowMenuDeferred();
                return IntPtr.Zero;
            case Native.WM_NOTIFY:
                return OnNotify(lParam);

            case Native.WM_CLOSE:
                CloseFromUser();
                return IntPtr.Zero;

            case Native.WM_DESTROY:
                Native.PostQuitMessage(0);
                return IntPtr.Zero;

            case Native.WM_DPICHANGED:
                OnDpiChanged(wParam, lParam);
                return IntPtr.Zero;

            case Native.WM_CTLCOLORSTATIC:
                return OnCtlColorStatic(wParam, lParam);

            case Native.WM_ERASEBKGND:
            {
                // Fill the whole client area ourselves: with WS_CLIPCHILDREN the
                // default erase can leave gaps where controls used to be.
                Native.GetClientRect(_hwnd, out var bg);
                Native.FillRect(wParam, ref bg, (IntPtr)(Native.COLOR_WINDOW + 1));
                return (IntPtr)1;
            }
        }

        return Native.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    /// <summary>Static controls paint with the 3-D face brush by default; force the
    /// window background and grey out the secondary hint text.</summary>
    private IntPtr OnCtlColorStatic(IntPtr hdc, IntPtr hCtl)
    {
        Native.SetBkMode(hdc, Native.TRANSPARENT);

        if (SettingsPage.IsHintId(Native.GetDlgCtrlID(hCtl)))
        {
            Native.SetTextColor(hdc, Native.GetSysColor(Native.COLOR_GRAYTEXT));
        }

        return (IntPtr)(Native.COLOR_WINDOW + 1);
    }

    private bool HandleCommand(IntPtr wParam)
    {
        long v = wParam.ToInt64();
        int id = (int)(v & 0xFFFF);
        int code = (int)((v >> 16) & 0xFFFF);

        if (_footer.HandleCommand(id, code))
        {
            return true;
        }

        if (_permissions.HandleCommand(id, code))
        {
            return true;
        }

        if (_agentsPage.HandleCommand(id, code))
        {
            return true;
        }

        return _currentTab == 2 && _settingsPage.HandleCommand(id, code);
    }

    private IntPtr OnNotify(IntPtr lParam)
    {
        if (lParam == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var hdr = Marshal.PtrToStructure<Native.NMHDR>(lParam);

        if (hdr.hwndFrom == _tab)
        {
            if (hdr.code == Native.TCN_SELCHANGE)
            {
                OnTabChanged();
            }

            return IntPtr.Zero;
        }

        // Header custom draw needs the CDRF_* value returned to comctl32.
        IntPtr permissionResult = _permissions.HandleNotify(lParam);

        return permissionResult != IntPtr.Zero
            ? permissionResult
            : _agentsPage.HandleNotify(lParam);
    }

    private void OnDpiChanged(IntPtr wParam, IntPtr lParam)
    {
        uint newDpi = (uint)(wParam.ToInt64() & 0xFFFF);
        _dpi = newDpi == 0 ? 96 : newDpi;

        if (_font != IntPtr.Zero)
        {
            Native.DeleteObject(_font);
        }

        if (_monoFont != IntPtr.Zero && _monoFont != _font)
        {
            Native.DeleteObject(_monoFont);
        }

        _font = CreateMessageFont();
        _monoFont = CreateMonoFont();
        Ui.Attach(_hwnd, _font, _fontHeight, _dpi);
        Ui.ControlHeight = MeasureControlHeight(Native.GetModuleHandleW(null));

        _permissions.ApplyFont();
        _permissions.SetAuditFont(_monoFont);
        _agentsPage.ApplyFont();
        _settingsPage.ApplyFont();
        Ui.ApplyFont(_tab);
        ApplyWindowIcons();

        if (lParam != IntPtr.Zero)
        {
            var r = Marshal.PtrToStructure<Native.RECT>(lParam);
            Native.SetWindowPos(_hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height,
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        LayoutAll();
    }

    // ------------------------------------------------------------------ dispose
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Native.KillTimer(_hwnd, TIMER_ANIM_ID);
        Native.KillTimer(_hwnd, TIMER_WINDOWS_ID);

        // Removes gui.json as well, so servers stop trying this port.
        _bridge?.Dispose();
        _bridge = null;

        _tray?.Dispose();
        _tray = null;

        if (_monoFont != IntPtr.Zero && _monoFont != _font)
        {
            Native.DeleteObject(_monoFont);
        }

        _monoFont = IntPtr.Zero;

        if (_iconLarge != IntPtr.Zero)
        {
            Native.DestroyIcon(_iconLarge);
            _iconLarge = IntPtr.Zero;
        }

        if (_iconSmall != IntPtr.Zero)
        {
            Native.DestroyIcon(_iconSmall);
            _iconSmall = IntPtr.Zero;
        }

        if (_font != IntPtr.Zero)
        {
            Native.DeleteObject(_font);
            _font = IntPtr.Zero;
        }
    }
}
