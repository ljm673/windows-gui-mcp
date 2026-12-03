using System.Runtime.InteropServices;
using System.Text;

namespace WindowsGuiMcp.Native;

/// <summary>Settings tab: the eight runtime tunables, persisted to settings.json.</summary>
internal sealed class SettingsPage
{
    private const int IDC_SAVE = 1101;
    private const int IDC_RESET = 1102;
    private const int IDC_EDIT_BASE = 1200;
    private const int IDC_SPIN_BASE = 1300;
    private const int IDC_CHK_BASE = 1400;
    private const int IDC_TTL_COMBO = 1500;
    private const int IDC_LANG_COMBO = 1501;
    private const int IDC_LANG_LABEL = 1903;

    /// <summary>Values stored in settings.json, parallel to <see cref="LanguageChoices"/>.</summary>
    private static readonly string[] LanguageValues = { "auto", "zh-CN", "en" };

    private static string[] LanguageChoices =>
    [
        Strings.T("settings.lang.auto"),
        "简体中文",
        "English",
    ];

    private static int LanguageIndex(string value)
    {
        int index = Array.IndexOf(LanguageValues, value);
        return index < 0 ? 0 : index;
    }

    private static string[] TtlChoices =>
    [
        Strings.T("perm.ttl.5"),
        Strings.T("perm.ttl.10"),
        Strings.T("perm.ttl.30"),
        Strings.T("perm.ttl.60"),
        Strings.T("perm.ttl.session"),
    ];
    private static readonly int[] TtlValues = { 5, 10, 30, 60, 0 };

    private sealed class SpinRow
    {
        public string Label = "";
        public string Hint = "";
        public int Low;
        public int High;
        public int Value;
        public IntPtr LabelHwnd;
        public IntPtr Edit;
        public IntPtr UpDown;
        public IntPtr HintHwnd;
    }

    private sealed class CheckRow
    {
        public string Label = "";
        public string Hint = "";
        public bool Value;
        public IntPtr Check;
        public IntPtr HintHwnd;
    }

    private readonly List<SpinRow> _spins = new();
    private readonly List<CheckRow> _checks = new();
    private readonly List<IntPtr> _controls = new();

    private IntPtr _owner;
    private IntPtr _ttlLabel;
    private IntPtr _ttlCombo;
    private IntPtr _ttlHint;
    private IntPtr _langLabel;
    private IntPtr _langCombo;
    private IntPtr _save;
    private IntPtr _reset;
    private Settings _settings = new();
    private int _ttlIndex = 1;

    public event Action<Settings>? SettingsSaved;

    /// <summary>True for the grey secondary text that sits to the right of each row.</summary>
    public static bool IsHintId(int id) => (id >= 1700 && id <= 1802) || id == 1902;

    public void Create(IntPtr owner, IntPtr hInstance, Settings settings)
    {
        _owner = owner;
        _settings = settings;

        // ---- numeric rows -------------------------------------------------
        AddSpin(hInstance, Strings.T("settings.spin.idle.label"), Strings.T("settings.spin.idle.hint"), 0, 5000, settings.UserIdleMs);
        AddSpin(hInstance, Strings.T("settings.spin.busy.label"), Strings.T("settings.spin.busy.hint"), 0, 10000, settings.UserBusyWaitMs);
        AddSpin(hInstance, Strings.T("settings.spin.heartbeat.label"), Strings.T("settings.spin.heartbeat.hint"), 3, 300, settings.ClientTimeoutS);
        AddSpin(hInstance, Strings.T("settings.spin.idle_quit.label"), Strings.T("settings.spin.idle_quit.hint"), 5, 600, settings.IdleGraceS);
        AddSpin(hInstance, Strings.T("settings.spin.ask_timeout.label"), Strings.T("settings.spin.ask_timeout.hint"), 10, 600, settings.AskTimeoutS);

        // ---- TTL combo ----------------------------------------------------
        _ttlLabel = CreateChild(hInstance, "STATIC", Strings.T("settings.field.default_ttl"), 0, 1901);
        _ttlCombo = CreateChild(hInstance, "COMBOBOX", null,
            Native.CBS_DROPDOWNLIST | Native.WS_VSCROLL, IDC_TTL_COMBO);

        foreach (string choice in TtlChoices)
        {
            Native.SendMessageW(_ttlCombo, Native.CB_ADDSTRING, IntPtr.Zero, choice);
        }

        _ttlIndex = Math.Max(0, Array.IndexOf(TtlValues, settings.DefaultTtlMinutes));
        Native.SendMessageW(_ttlCombo, Native.CB_SETCURSEL, (IntPtr)_ttlIndex, IntPtr.Zero);
        _ttlHint = CreateChild(hInstance, "STATIC", Strings.T("settings.hint.default_ttl"), 0, 1902);

        // ---- checkboxes ---------------------------------------------------
        AddCheck(hInstance, Strings.T("settings.check.hook.label"), Strings.T("settings.check.hook.hint"), settings.InputHookEnabled);
        AddCheck(hInstance, Strings.T("settings.check.read_consent.label"), Strings.T("settings.check.read_consent.hint"), settings.RequireReadConsent);
        AddCheck(hInstance, Strings.T("settings.check.close_to_tray.label"), Strings.T("settings.check.close_to_tray.hint"), settings.CloseToTray);

        // ---- language -----------------------------------------------------
        _langLabel = CreateChild(hInstance, "STATIC", Strings.T("settings.field.language"), 0, 1903);
        _langCombo = CreateChild(hInstance, "COMBOBOX", null,
            Native.CBS_DROPDOWNLIST | Native.WS_VSCROLL, IDC_LANG_COMBO);

        foreach (string choice in LanguageChoices)
        {
            Native.SendMessageW(_langCombo, Native.CB_ADDSTRING, IntPtr.Zero, choice);
        }

        Native.SendMessageW(_langCombo, Native.CB_SETCURSEL, (IntPtr)LanguageIndex(settings.Language), IntPtr.Zero);

        // ---- buttons ------------------------------------------------------
        _save = CreateChild(hInstance, "BUTTON", Strings.T("settings.btn.save"), Native.BS_PUSHBUTTON | Native.BS_DEFPUSHBUTTON, IDC_SAVE);
        _reset = CreateChild(hInstance, "BUTTON", Strings.T("settings.btn.reset"), Native.BS_PUSHBUTTON, IDC_RESET);
    }

    private void AddSpin(IntPtr hInstance, string label, string hint, int low, int high, int value)
    {
        var row = new SpinRow
        {
            Label = label,
            Hint = hint,
            Low = low,
            High = high,
            Value = value,
            LabelHwnd = CreateChild(hInstance, "STATIC", label, 0, 1600 + _spins.Count),
            Edit = CreateChild(hInstance, "EDIT", null,
                Native.WS_BORDER | Native.ES_NUMBER | Native.ES_AUTOHSCROLL, IDC_EDIT_BASE + _spins.Count),
            HintHwnd = CreateChild(hInstance, "STATIC", hint, 0, 1700 + _spins.Count),
        };

        row.UpDown = Native.CreateWindowExW(0, "msctls_updown32", null,
            Native.WS_CHILD | Native.WS_VISIBLE | Native.UDS_SETBUDDYINT | Native.UDS_ARROWKEYS | Native.UDS_NOTHOUSANDS,
            0, 0, Ui.S(18), Ui.ControlHeight, _owner,
            (IntPtr)(IDC_SPIN_BASE + _spins.Count), hInstance, IntPtr.Zero);

        Ui.ApplyFont(row.UpDown);
        _controls.Add(row.UpDown);

        Native.SendMessageW(row.UpDown, Native.UDM_SETBUDDY, row.Edit, IntPtr.Zero);
        Native.SendMessageW(row.UpDown, Native.UDM_SETRANGE32, (IntPtr)low, (IntPtr)high);
        Native.SendMessageW(row.UpDown, Native.UDM_SETPOS32, IntPtr.Zero, (IntPtr)value);
        Native.SendMessageW(row.Edit, Native.EM_SETLIMITTEXT, (IntPtr)6, IntPtr.Zero);

        // UDS_SETBUDDYINT is unreliable when the buddy is wired up after creation,
        // so seed the text directly as well.
        Native.SetWindowTextW(row.Edit, value.ToString());

        _spins.Add(row);
    }

    private void AddCheck(IntPtr hInstance, string label, string hint, bool value)
    {
        var row = new CheckRow
        {
            Label = label,
            Hint = hint,
            Value = value,
            Check = CreateChild(hInstance, "BUTTON", label, Native.BS_AUTOCHECKBOX, IDC_CHK_BASE + _checks.Count),
            HintHwnd = CreateChild(hInstance, "STATIC", hint, 0, 1800 + _checks.Count),
        };

        Native.SendMessageW(row.Check, Native.BM_SETCHECK,
            (IntPtr)(value ? (int)Native.BST_CHECKED : 0), IntPtr.Zero);

        _checks.Add(row);
    }

    private IntPtr CreateChild(IntPtr hInstance, string cls, string? text, uint style, int id)
    {
        IntPtr h = Native.CreateWindowExW(0, cls, text,
            Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_TABSTOP | style,
            0, 0, 10, 10, _owner, (IntPtr)id, hInstance, IntPtr.Zero);

        Ui.ApplyFont(h);
        _controls.Add(h);
        return h;
    }

    // ------------------------------------------------------------------ layout
    /// <summary>Hint column is right-aligned against the form's total width.</summary>
    private int _labelWidth;
    private int _hintWidth;

    private void Measure()
    {
        _labelWidth = 0;
        _hintWidth = 0;

        foreach (SpinRow r in _spins)
        {
            _labelWidth = Math.Max(_labelWidth, Ui.TextWidth(r.Label));
            _hintWidth = Math.Max(_hintWidth, Ui.TextWidth(r.Hint));
        }

        _labelWidth = Math.Max(_labelWidth, Ui.TextWidth(Strings.T("settings.field.default_ttl")));
        _labelWidth = Math.Max(_labelWidth, Ui.TextWidth(Strings.T("settings.field.language")));
        _hintWidth = Math.Max(_hintWidth, Ui.TextWidth(Strings.T("settings.hint.default_ttl")));

        foreach (CheckRow r in _checks)
        {
            _hintWidth = Math.Max(_hintWidth, Ui.TextWidth(r.Hint));
        }
    }

    /// <summary>Exact height: top padding + rows + button row + bottom padding.</summary>
    public int PreferredHeight(int width)
        => Ui.S(20) + RowCount * (Ui.ControlHeight + Ui.RowGap)
           + Ui.S(8) + Ui.ControlHeight + Ui.S(20);

    private int RowCount => _spins.Count + 2 + _checks.Count;

    public void Layout(int left, int top, int width, int height)
    {
        Measure();

        int pad = Ui.S(20);
        int gap = Ui.RowGap;
        int rowH = Ui.ControlHeight;
        int nameW = _labelWidth + Ui.S(16);

        // two columns: inputs on the left, hints right-aligned on the far right
        int editW = Ui.S(90);
        int spinW = Ui.S(18);
        int comboW = Math.Max(Ui.TextWidth(Strings.T("perm.ttl.60")), Ui.TextWidth(Strings.T("perm.ttl.session"))) + Ui.S(44);
        int hintW = _hintWidth + Ui.S(8);
        int hintX = left + width - pad - hintW;

        int x = left + pad;
        int y = top + Ui.S(20);

        foreach (SpinRow r in _spins)
        {
            Move(r.LabelHwnd, x, y + (rowH - Ui.TextHeight) / 2, nameW, Ui.TextHeight);
            Move(r.Edit, x + nameW, y, editW, rowH);
            Move(r.UpDown, x + nameW + editW, y, spinW, rowH);
            Move(r.HintHwnd, hintX, y + (rowH - Ui.TextHeight) / 2, hintW, Ui.TextHeight);
            y += rowH + gap;
        }

        Move(_ttlLabel, x, y + (rowH - Ui.TextHeight) / 2, nameW, Ui.TextHeight);
        Move(_ttlCombo, x + nameW, y, comboW, rowH + Ui.S(240));
        Move(_ttlHint, hintX, y + (rowH - Ui.TextHeight) / 2, hintW, Ui.TextHeight);
        y += rowH + gap;

        foreach (CheckRow r in _checks)
        {
            int chkW = Ui.TextWidth(r.Label) + Ui.S(30);
            Move(r.Check, x, y, chkW, rowH);
            Move(r.HintHwnd, hintX, y + (rowH - Ui.TextHeight) / 2, hintW, Ui.TextHeight);
            y += rowH + gap;
        }

        Move(_langLabel, x, y + (rowH - Ui.TextHeight) / 2, nameW, Ui.TextHeight);
        Move(_langCombo, x + nameW, y, comboW, rowH + Ui.S(240));
        y += rowH + gap;

        y += Ui.S(8);
        int btnW = Ui.TextWidth(Strings.T("settings.btn.reset")) + Ui.S(34);
        Move(_save, x, y, btnW, rowH);
        Move(_reset, x + btnW + Ui.S(8), y, btnW, rowH);
    }

    /// <summary>Repaint is deferred to the window-level RedrawWindow so shrinking
    /// the window cannot leave stale pixels behind child controls.</summary>
    private static void Move(IntPtr h, int x, int y, int w, int hgt)
        => Native.MoveWindow(h, x, y, Math.Max(0, w), Math.Max(0, hgt), false);

    public void SetVisible(bool visible)
    {
        foreach (IntPtr h in _controls)
        {
            Native.ShowWindow(h, visible ? Native.SW_SHOW : Native.SW_HIDE);
        }
    }

    /// <summary>0 = fully transparent, 255 = opaque. Drives the tab fade-in.</summary>
    public void SetAlpha(byte alpha)
    {
        _ = alpha;
    }

    public void ApplyFont()
    {
        foreach (IntPtr h in _controls)
        {
            Ui.ApplyFont(h);
        }
    }

    // ------------------------------------------------------------------ form values
    private static int GetIntText(IntPtr h, int fallback)
    {
        int len = Native.GetWindowTextLengthW(h);
        if (len <= 0)
        {
            return fallback;
        }

        var sb = new StringBuilder(len + 2);
        Native.GetWindowTextSb(h, sb, sb.Capacity);
        return int.TryParse(sb.ToString().Trim(), out int v) ? v : fallback;
    }

    private static bool GetChecked(IntPtr h)
        => (int)Native.SendMessageW(h, Native.BM_GETCHECK, IntPtr.Zero, IntPtr.Zero).ToInt64() == Native.BST_CHECKED;

    private void ApplyToSettings(Settings s)
    {
        s.UserIdleMs = GetIntText(_spins[0].Edit, s.UserIdleMs);
        s.UserBusyWaitMs = GetIntText(_spins[1].Edit, s.UserBusyWaitMs);
        s.ClientTimeoutS = GetIntText(_spins[2].Edit, s.ClientTimeoutS);
        s.IdleGraceS = GetIntText(_spins[3].Edit, s.IdleGraceS);
        s.AskTimeoutS = GetIntText(_spins[4].Edit, s.AskTimeoutS);

        int idx = (int)Native.SendMessageW(_ttlCombo, Native.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64();
        s.DefaultTtlMinutes = idx >= 0 && idx < TtlValues.Length ? TtlValues[idx] : s.DefaultTtlMinutes;

        s.InputHookEnabled = GetChecked(_checks[0].Check);
        s.RequireReadConsent = GetChecked(_checks[1].Check);
        s.CloseToTray = GetChecked(_checks[2].Check);

        int langIndex = (int)Native.SendMessageW(_langCombo, Native.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64();
        s.Language = langIndex >= 0 && langIndex < LanguageValues.Length ? LanguageValues[langIndex] : s.Language;
    }

    private void PushToControls(Settings s)
    {
        Native.SendMessageW(_spins[0].UpDown, Native.UDM_SETPOS32, IntPtr.Zero, (IntPtr)s.UserIdleMs);
        Native.SendMessageW(_spins[1].UpDown, Native.UDM_SETPOS32, IntPtr.Zero, (IntPtr)s.UserBusyWaitMs);
        Native.SendMessageW(_spins[2].UpDown, Native.UDM_SETPOS32, IntPtr.Zero, (IntPtr)s.ClientTimeoutS);
        Native.SendMessageW(_spins[3].UpDown, Native.UDM_SETPOS32, IntPtr.Zero, (IntPtr)s.IdleGraceS);
        Native.SendMessageW(_spins[4].UpDown, Native.UDM_SETPOS32, IntPtr.Zero, (IntPtr)s.AskTimeoutS);

        Native.SetWindowTextW(_spins[0].Edit, s.UserIdleMs.ToString());
        Native.SetWindowTextW(_spins[1].Edit, s.UserBusyWaitMs.ToString());
        Native.SetWindowTextW(_spins[2].Edit, s.ClientTimeoutS.ToString());
        Native.SetWindowTextW(_spins[3].Edit, s.IdleGraceS.ToString());
        Native.SetWindowTextW(_spins[4].Edit, s.AskTimeoutS.ToString());

        int idx = Math.Max(0, Array.IndexOf(TtlValues, s.DefaultTtlMinutes));
        Native.SendMessageW(_ttlCombo, Native.CB_SETCURSEL, (IntPtr)idx, IntPtr.Zero);

        Native.SendMessageW(_checks[0].Check, Native.BM_SETCHECK, (IntPtr)(s.InputHookEnabled ? (int)Native.BST_CHECKED : 0), IntPtr.Zero);
        Native.SendMessageW(_checks[1].Check, Native.BM_SETCHECK, (IntPtr)(s.RequireReadConsent ? (int)Native.BST_CHECKED : 0), IntPtr.Zero);
        Native.SendMessageW(_checks[2].Check, Native.BM_SETCHECK, (IntPtr)(s.CloseToTray ? (int)Native.BST_CHECKED : 0), IntPtr.Zero);

        Native.SendMessageW(_langCombo, Native.CB_SETCURSEL, (IntPtr)LanguageIndex(s.Language), IntPtr.Zero);
    }

    public bool HandleCommand(int id, int code)
    {
        if (code != 0)
        {
            return false;
        }

        switch (id)
        {
            case IDC_SAVE:
                ApplyToSettings(_settings);
                _settings.Save();
                Notify(Strings.T("settings.status.saved"));
                SettingsSaved?.Invoke(_settings);
                return true;

            case IDC_RESET:
                _settings = new Settings();
                _settings.Save();
                PushToControls(_settings);
                Notify(Strings.T("settings.status.reset"));
                SettingsSaved?.Invoke(_settings);
                return true;
        }

        return false;
    }

    /// <summary>Confirmation shown as a native info box rather than inline text.</summary>
    private void Notify(string text)
        => Native.MessageBoxW(_owner, text, Strings.T("tab.settings"), Native.MB_OK | Native.MB_ICONINFORMATION);
}
