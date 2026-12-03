using System.Runtime.InteropServices;
using System.Text;

namespace WindowsGuiMcp.Native;

/// <summary>Semantic colour of an audit token; mapped to a COLORREF in AuditColorRef.</summary>
internal enum AuditColor
{
    Normal,
    Grant,
    Revoke,
    Tool,
    ToolName,
    Cap,
    Failed,
    Sid,
}

/// <summary>One coloured run of text inside an audit line.</summary>
internal readonly record struct Tok(string Text, AuditColor Color = AuditColor.Normal);

internal sealed class WindowRow
{
    public bool Checked;
    public string Title = "";
    public int Pid;
    public string ClassName = "";
    public bool Granted;
}

internal sealed class AgentProfile
{
    public string Id = "";

    /// <summary>Display name from the Sessions tab, e.g. "2 - MCP Server". Shown everywhere in this tab.</summary>
    public string Name = "";

    /// <summary>Workspace path; the fallback label when no display name exists.</summary>
    public string Label = "";
    public int Pid;
}

internal sealed class GrantRow
{
    public string AgentId = "";
    public string Who = "";
    public string Caps = "";
    public string Left = "";
    public string Until = "";

    /// <summary>Underlying capability flags; <see cref="Caps"/> is only the localized label.</summary>
    public bool Read;
    public bool Control;

    /// <summary>Unix seconds, 0 = until the session ends.</summary>
    public long ExpiresAt;
}

/// <summary>
/// Permissions tab — four sections: available windows, grant options, active grants and
/// recent activity, each wrapped in a native group box (BS_GROUPBOX).
/// </summary>
internal sealed unsafe class PermissionsPage
{
    private const int IDC_LIST = 1001;
    private const int IDC_CHK_READ = 1002;
    private const int IDC_CHK_INTERACT = 1003;
    private const int IDC_TTL = 1004;
    private const int IDC_GRANT = 1005;

    private const int IDC_TTL_LABEL = 1007;
    private const int IDC_GRANT_LIST = 1008;
    private const int IDC_AUDIT = 1009;
    private const int IDC_AGENT_LABEL = 1010;
    private const int IDC_AGENT = 1011;
    private const int IDC_GRANT_INFO = 1012;
    private const int IDC_REFRESH = 1013;
    private const int IDM_REVOKE_SELECTED = 2002;
    private const int IDM_REVOKE_ALL = 2003;

    private const int COL_CHECK = 0;
    private const int COL_TITLE = 1;
    private const int COL_PID = 2;
    private const int COL_CLASS = 3;

    private static string[] TtlChoices =>
    [
        Strings.T("perm.ttl.5"),
        Strings.T("perm.ttl.10"),
        Strings.T("perm.ttl.30"),
        Strings.T("perm.ttl.60"),
        Strings.T("perm.ttl.session"),
    ];
    private static readonly int[] TtlMinutes = { 5, 10, 30, 60, 0 };

    /// <summary>Labels of the duration list, shared with the authorization dialog.</summary>
    internal static string[] TtlLabels => TtlChoices;

    /// <summary>Minutes behind each duration label; 0 means "this session".</summary>
    internal static int[] TtlValues => TtlMinutes;

    /// <summary>What the grant options currently have selected, so a new prompt starts from it.</summary>
    public int CurrentTtlIndex
    {
        get
        {
            int index = (int)Native.SendMessageW(_ttl, Native.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64();
            return Math.Clamp(index < 0 ? 0 : index, 0, TtlMinutes.Length - 1);
        }
    }
    private static string[] ColumnNames =>
    [
        "",
        Strings.T("perm.col.title"),
        Strings.T("perm.col.pid"),
        Strings.T("perm.col.class"),
    ];

    private static string[] GrantHeaders =>
    [
        Strings.T("perm.grant.col.agent"),
        Strings.T("perm.grant.col.window"),
        Strings.T("perm.grant.col.caps"),
        Strings.T("perm.grant.col.left"),
        Strings.T("perm.grant.col.until"),
    ];

    private readonly List<WindowRow> _rows = new();
    private readonly List<GrantRow> _grants = new();
    private readonly List<AgentProfile> _agents = new();
    private readonly List<IntPtr> _controls = new();

    private IntPtr _owner;
    private IntPtr _grpWindows;
    private IntPtr _grpOptions;
    private IntPtr _grpGrants;
    private IntPtr _grpAudit;
    private IntPtr _list;
    private IntPtr _refresh;
    private IntPtr _chkRead;
    private IntPtr _chkInteract;
    private IntPtr _ttlLabel;
    private IntPtr _ttl;
    private IntPtr _agentLabel;
    private IntPtr _agent;
    private IntPtr _agentTip;
    private IntPtr _agentTipText;
    private IntPtr _grant;
    private IntPtr _grantList;
    private IntPtr _grantInfo;
    private IntPtr _grantTip;
    private IntPtr _grantInfoFont;
    private IntPtr _grantTipText;
    private IntPtr _audit;
    private Tok[][] _auditLines = [];
    private string _windowSignature = "";
    private int _sortColumn = -1;
    private bool _sortAscending = true;
    private int _grantSortColumn = -1;
    private bool _grantAscending = true;
    private bool _columnsSized;
    private bool _refilling;
    private bool _allChecked;
    private IntPtr _header;

    private const uint WM_NOTIFY = 0x004E;

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static readonly WndProcDelegate ListProcRef = ListProc;
    private static readonly WndProcDelegate InfoProcRef = InfoProc;
    private static readonly Dictionary<IntPtr, IntPtr> _listOldProcs = new();
    private static PermissionsPage? _self;
    private static IntPtr _infoOldProc;
    /// <summary>
    /// The header control is a child of the list view, so its NM_CUSTOMDRAW stops at
    /// the list view and never reaches our owner window. Intercepting it here is what
    /// lets us paint the select-all box on the column-0 header.
    /// </summary>
    private static IntPtr ListProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_NOTIFY && lParam != IntPtr.Zero && _self is not null)
        {
            var n = Marshal.PtrToStructure<Native.NMHDR>(lParam);

            if (n.code == Native.NM_CUSTOMDRAW && n.hwndFrom == _self._header)
            {
                return _self.DrawSelectAllHeader(lParam);
            }
        }

        return _listOldProcs.TryGetValue(hWnd, out IntPtr old)
            ? Native.CallWindowProcW(old, hWnd, msg, wParam, lParam)
            : Native.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    /// <summary>
    /// Paints the ⓘ glyph and relays the icon's mouse messages to its tooltip.
    ///
    /// The background fill matters as much as the glyph: it is what punches the gap in
    /// the group frame, so the separator reads as interrupted instead of running
    /// underneath the icon.
    ///
    /// A plain STATIC never passes mouse messages to its parent, so TTF_SUBCLASS has
    /// nothing to observe; TTM_RELAYEVENT is the documented way to drive a tooltip by
    /// hand.
    /// </summary>
    private static IntPtr InfoProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        const uint WM_MOUSEMOVE = 0x0200;
        const uint WM_LBUTTONDOWN = 0x0201;
        const uint WM_LBUTTONUP = 0x0202;

        if (msg == Native.WM_PAINT && _self is not null)
        {
            IntPtr hdc = Native.BeginPaint(hWnd, out var ps);

            if (hdc != IntPtr.Zero)
            {
                Native.GetClientRect(hWnd, out var rc);
                Native.FillRect(hdc, ref rc, (IntPtr)(Native.COLOR_WINDOW + 1));
                Native.SetBkMode(hdc, Native.TRANSPARENT);
                Native.SetTextColor(hdc, Native.GetSysColor(Native.COLOR_GRAYTEXT));

                IntPtr oldFont = _self._grantInfoFont != IntPtr.Zero
                    ? Native.SelectObject(hdc, _self._grantInfoFont)
                    : IntPtr.Zero;

                // Segoe Fluent Icons "Info".
                Native.DrawTextW(hdc, "\uE946", -1, ref rc,
                    Native.DT_CENTER | Native.DT_VCENTER | Native.DT_SINGLELINE);

                if (oldFont != IntPtr.Zero)
                {
                    Native.SelectObject(hdc, oldFont);
                }

                Native.EndPaint(hWnd, ref ps);
            }

            return IntPtr.Zero;
        }

        if (_self is not null && _self._grantTip != IntPtr.Zero &&
            (msg == WM_MOUSEMOVE || msg == WM_LBUTTONDOWN || msg == WM_LBUTTONUP))
        {
            var m = new Native.MSG { hwnd = hWnd, message = msg, wParam = wParam, lParam = lParam };
            Native.SendMessageW(_self._grantTip, Native.TTM_RELAYEVENT, IntPtr.Zero, ref m);
        }

        return _infoOldProc != IntPtr.Zero
            ? Native.CallWindowProcW(_infoOldProc, hWnd, msg, wParam, lParam)
            : Native.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    public event Action<string>? StatusChanged;

    /// <summary>Raised by the refresh button so the window can re-scan the desktop.</summary>
    public event Action? RefreshRequested;

    // Five rows: with several agents connected the granted table carries an extra
    // Agent column, so three rows quickly turned into a scrolling box.
    private const int GrantRowsShown = 5;

    // The pane keeps its original height; one line per MCP tool fits by scrolling
    // (the control already has ES_AUTOVSCROLL | WS_VSCROLL).
    private const int AuditLinesShown = 5;

    // ------------------------------------------------------------------ creation
    public void Create(IntPtr owner, IntPtr hInstance)
    {
        _owner = owner;

        _grpWindows = CreateGroup(hInstance, Strings.T("perm.group.windows"));
        _grpOptions = CreateGroup(hInstance, Strings.T("perm.group.options"));
        // Two ideographic spaces after the caption: BS_GROUPBOX erases the frame
        // behind its whole caption rect, so this widens that gap to exactly where the
        // ⓘ sits.
        _grpGrants = CreateGroup(hInstance, Strings.T("perm.group.grants"));
        _grpAudit = CreateGroup(hInstance, Strings.T("perm.group.audit"));

        _list = CreateChild(hInstance, "SysListView32", null,
            Native.LVS_REPORT | Native.LVS_SHOWSELALWAYS, IDC_LIST, Native.WS_EX_CLIENTEDGE);

        long exStyle = Native.LVS_EX_FULLROWSELECT | Native.LVS_EX_CHECKBOXES | Native.LVS_EX_DOUBLEBUFFER | Native.LVS_EX_LABELTIP;
        Native.SendMessageW(_list, Native.LVM_SETEXTENDEDLISTVIEWSTYLE, (IntPtr)exStyle, (IntPtr)exStyle);

        string[] windowHeaders = ColumnNames;
        AddColumn(_list, 0, windowHeaders[COL_CHECK], Ui.S(38), Native.LVCFMT_CENTER);
        AddColumn(_list, 1, windowHeaders[COL_TITLE], Ui.S(300), Native.LVCFMT_LEFT);
        AddColumn(_list, 2, windowHeaders[COL_PID], Ui.S(104), Native.LVCFMT_RIGHT);
        AddColumn(_list, 3, windowHeaders[COL_CLASS], Ui.S(220), Native.LVCFMT_LEFT);

        // The header only exists once columns are in. Subclass the list so we can see
        // the header's custom-draw notifications (see ListProc).
        _self = this;
        EnsureHeader();

        IntPtr oldListProc = Native.SetWindowLongPtrW(_list, Native.GWLP_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(ListProcRef));

        if (oldListProc != IntPtr.Zero)
        {
            _listOldProcs[_list] = oldListProc;
        }

        // Sits under the list, right-aligned, so a stale row can be cleared without
        // waiting for the three-second scan.
        _refresh = CreateChild(hInstance, "BUTTON", Strings.T("perm.field.refresh"),
            Native.BS_PUSHBUTTON, IDC_REFRESH);

        _chkRead = CreateChild(hInstance, "BUTTON", Strings.T("perm.field.read"), Native.BS_AUTOCHECKBOX, IDC_CHK_READ);
        _chkInteract = CreateChild(hInstance, "BUTTON", Strings.T("perm.field.control"), Native.BS_AUTOCHECKBOX, IDC_CHK_INTERACT);
        _ttlLabel = CreateChild(hInstance, "STATIC", Strings.T("perm.field.ttl"), 0, IDC_TTL_LABEL);

        // Which agent the next grant belongs to. One entry per connected MCP
        // server, keyed by its workspace identity.
        _agentLabel = CreateChild(hInstance, "STATIC", Strings.T("perm.field.agent"), 0, IDC_AGENT_LABEL);
        _agent = CreateChild(hInstance, "COMBOBOX", null,
            Native.CBS_DROPDOWNLIST | Native.WS_VSCROLL, IDC_AGENT);

        // The combo shows an elided name; hovering it reveals the whole thing.
        _agentTip = Native.CreateWindowExW(0, "tooltips_class32", null,
            Native.WS_POPUP | Native.TTS_ALWAYSTIP | Native.TTS_NOPREFIX,
            0, 0, 0, 0, _owner, IntPtr.Zero, hInstance, IntPtr.Zero);

        _agentTipText = Marshal.StringToHGlobalUni("");

        var agentTool = new Native.TOOLINFO
        {
            cbSize = (uint)Marshal.SizeOf<Native.TOOLINFO>(),
            uFlags = Native.TTF_IDISHWND | Native.TTF_SUBCLASS,
            hwnd = _agent,
            uId = _agent,
            lpszText = _agentTipText,
        };

        Native.SendMessageW(_agentTip, Native.TTM_ADDTOOLW, IntPtr.Zero, ref agentTool);
        Native.SendMessageW(_agentTip, Native.TTM_SETMAXTIPWIDTH, IntPtr.Zero, (IntPtr)Ui.S(520));

        _ttl = CreateChild(hInstance, "COMBOBOX", null,
            Native.CBS_DROPDOWNLIST | Native.WS_VSCROLL, IDC_TTL);
        foreach (string choice in TtlChoices)
        {
            Native.SendMessageW(_ttl, Native.CB_ADDSTRING, IntPtr.Zero, choice);
        }

        _grant = CreateChild(hInstance, "BUTTON", Strings.T("perm.field.grant"), Native.BS_PUSHBUTTON | Native.BS_DEFPUSHBUTTON, IDC_GRANT);
        _grantList = CreateChild(hInstance, "SysListView32", null,
            Native.LVS_REPORT | Native.LVS_SHOWSELALWAYS, IDC_GRANT_LIST, Native.WS_EX_CLIENTEDGE);
        Native.SendMessageW(_grantList, Native.LVM_SETEXTENDEDLISTVIEWSTYLE,
            (IntPtr)(Native.LVS_EX_FULLROWSELECT | Native.LVS_EX_DOUBLEBUFFER),
            (IntPtr)(Native.LVS_EX_FULLROWSELECT | Native.LVS_EX_DOUBLEBUFFER));

        for (int i = 0; i < GrantHeaders.Length; i++)
        {
            AddColumn(_grantList, i, GrantHeaders[i], Ui.S(i == 1 ? 300 : 120),
                i <= 2 ? Native.LVCFMT_LEFT : Native.LVCFMT_RIGHT);
        }
        // The audit log needs per-token colours, which a plain EDIT cannot do, so it uses
        // RICHEDIT50W. Msftedit.dll has to be loaded before the class can be created.
        Native.LoadLibraryW("Msftedit.dll");

        _audit = CreateChild(hInstance, Native.RichEditClass, null,
            Native.ES_MULTILINE | Native.ES_READONLY | Native.ES_AUTOVSCROLL | Native.WS_VSCROLL | Native.WS_BORDER,
            IDC_AUDIT);

        // RichEdit paints its own background; no WM_CTLCOLORSTATIC involved.
        Native.SendMessageW(_audit, Native.EM_SETBKGNDCOLOR, IntPtr.Zero, (IntPtr)AuditBackColor);

        // Long entries must stay on one row: EM_SETTARGETDEVICE(0, 0) turns word wrap
        // off, so an over-wide line scrolls horizontally instead of folding.
        Native.SendMessageW(_audit, Native.EM_SETTARGETDEVICE, IntPtr.Zero, IntPtr.Zero);

        CreateGrantInfo(hInstance);

        Native.SendMessageW(_chkRead, Native.BM_SETCHECK, (IntPtr)(int)Native.BST_CHECKED, IntPtr.Zero);
        Native.SendMessageW(_chkInteract, Native.BM_SETCHECK, (IntPtr)(int)Native.BST_CHECKED, IntPtr.Zero);
        SetTtlSelection(10);

        // Everything below mirrors live data: windows from EnumWindows, sessions from the
        // bridge, grants from the user, log lines from the servers.
        RefillList();
        RebuildAgentCombo();
        RefillWallet();
    }

    /// <summary>
    /// Replaces the agent list with the live sessions. Id is the session id — the only
    /// stable identity, since one workspace can run several sessions — while Label is the
    /// workspace shown to the user.
    /// </summary>
    public void SetAgents(IReadOnlyList<GuiBridge.SessionInfo> sessions, Func<string, string>? displayName = null)
    {
        int selected = (int)Native.SendMessageW(_agent, Native.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64();
        string? previousId = selected >= 0 && selected < _agents.Count ? _agents[selected].Id : null;

        _agents.Clear();

        foreach (GuiBridge.SessionInfo session in sessions)
        {
            string name = displayName?.Invoke(session.Sid) ?? "";
            string workspace = session.Workspace.Length > 0 ? session.Workspace : session.Sid;
            string harness = session.Harness.Length > 0 ? session.Harness : AgentsPage.FallbackHarness;

            _agents.Add(new AgentProfile
            {
                Id = session.Sid,
                Name = name.Length > 0 ? name : AgentsPage.BuildDefaultName(workspace, harness),
                Label = workspace,
                Pid = session.Pid,
            });
        }

        RebuildAgentCombo();

        // Keep the previous choice when that session is still connected.
        int restore = previousId is null ? -1 : _agents.FindIndex(a => a.Id == previousId);

        Native.SendMessageW(_agent, Native.CB_SETCURSEL,
            (IntPtr)(restore >= 0 ? restore : _agents.Count > 0 ? 0 : -1), IntPtr.Zero);

        UpdateAgentTip();

        // Grants held by disconnected sessions are useless — a dead process can never
        // ask for anything. Dropping them also keeps policy.json honest.
        var live = new HashSet<string>(StringComparer.Ordinal);

        foreach (GuiBridge.SessionInfo session in sessions)
        {
            live.Add(session.Sid);
        }

        if (_grants.RemoveAll(g => !live.Contains(g.AgentId)) > 0)
        {
            RefillList();
            RefillWallet();
            SyncPolicy();
        }
    }

    private void RebuildAgentCombo()
    {
        int previous = (int)Native.SendMessageW(_agent, Native.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64();

        Native.SendMessageW(_agent, Native.CB_RESETCONTENT, IntPtr.Zero, IntPtr.Zero);

        int widest = 0;

        foreach (AgentProfile agent in _agents)
        {
            string label = agent.Name.Length > 0 ? agent.Name : agent.Label;

            Native.SendMessageW(_agent, Native.CB_ADDSTRING, IntPtr.Zero, label);
            widest = Math.Max(widest, Ui.TextWidth(label));
        }

        if (_agents.Count > 0)
        {
            int selected = previous >= 0 && previous < _agents.Count ? previous : 0;
            Native.SendMessageW(_agent, Native.CB_SETCURSEL, (IntPtr)selected, IntPtr.Zero);
        }

        UpdateAgentTip();
    }

    /// <summary>Refreshes the hover text of the agent picker to the full name of the current pick.</summary>
    private void UpdateAgentTip()
    {
        if (_agentTip == IntPtr.Zero || _agentTipText == IntPtr.Zero)
        {
            return;
        }

        int index = (int)Native.SendMessageW(_agent, Native.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64();
        string text = index >= 0 && index < _agents.Count ? _agents[index].Name : "";

        // Allocate the new buffer first and free the old one only afterwards: the tooltip
        // is handed the pointer, so releasing it beforehand can leave it reading freed
        // memory.
        IntPtr previous = _agentTipText;
        _agentTipText = Marshal.StringToHGlobalUni(text);

        var info = new Native.TOOLINFO
        {
            cbSize = (uint)Marshal.SizeOf<Native.TOOLINFO>(),
            uFlags = Native.TTF_IDISHWND | Native.TTF_SUBCLASS,
            hwnd = _agent,
            uId = _agent,
            lpszText = _agentTipText,
        };

        Native.SendMessageW(_agentTip, Native.TTM_UPDATETIPTEXTW, IntPtr.Zero, ref info);

        if (previous != IntPtr.Zero && previous != _agentTipText)
        {
            Marshal.FreeHGlobal(previous);
        }
    }

    /// <summary>Workspace id of the agent selected in the agent picker, or null when none
    /// is connected (the grant button is then refused).</summary>
    private string? SelectedAgentId()
    {
        int index = (int)Native.SendMessageW(_agent, Native.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64();
        return index >= 0 && index < _agents.Count ? _agents[index].Id : null;
    }

    /// <summary>
    /// A small grey outline ⓘ beside the granted caption whose tooltip explains how to
    /// revoke a single grant. It is drawn from Segoe Fluent Icons rather than a
    /// Win95-era IDI_* bitmap, so it scales with the UI font and stays on the text
    /// baseline instead of overflowing the group's separator line.
    /// </summary>
    private void CreateGrantInfo(IntPtr hInstance)
    {
        int size = Ui.FontHeight;

        _grantInfo = Native.CreateWindowExW(0, "STATIC", null,
            Native.WS_CHILD | Native.WS_VISIBLE | 0x00000100 /*SS_NOTIFY*/,
            0, 0, size, size, _owner, (IntPtr)IDC_GRANT_INFO, hInstance, IntPtr.Zero);

        _controls.Add(_grantInfo);

        _infoOldProc = Native.SetWindowLongPtrW(_grantInfo, Native.GWLP_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(InfoProcRef));

        _grantInfoFont = Native.CreateFontW(-Ui.FontHeight, 0, 0, 0, 400, 0, 0, 0,
            Native.DEFAULT_CHARSET, 0, 0, 0, 0, "Segoe Fluent Icons");

        _grantTip = Native.CreateWindowExW(0, "tooltips_class32", null,
            Native.WS_POPUP | Native.TTS_ALWAYSTIP | Native.TTS_NOPREFIX,
            0, 0, 0, 0, _owner, IntPtr.Zero, hInstance, IntPtr.Zero);

        // The tooltip holds this pointer for as long as it lives, so it stays allocated.
        _grantTipText = Marshal.StringToHGlobalUni(Strings.T("perm.tip.grant_info"));

        var ti = new Native.TOOLINFO
        {
            cbSize = (uint)Marshal.SizeOf<Native.TOOLINFO>(),
            uFlags = Native.TTF_IDISHWND | Native.TTF_SUBCLASS,
            // Bind to the icon itself, not the owner: a child window's mouse
            // messages never reach the parent, so a subclass on the owner would
            // never see them.
            hwnd = _grantInfo,
            uId = _grantInfo,
            lpszText = _grantTipText,
        };

        Native.SendMessageW(_grantTip, Native.TTM_ADDTOOLW, IntPtr.Zero, ref ti);
        Native.SendMessageW(_grantTip, Native.TTM_SETMAXTIPWIDTH, IntPtr.Zero, (IntPtr)Ui.S(320));
    }

    private IntPtr CreateGroup(IntPtr hInstance, string text)
    {
        IntPtr h = Native.CreateWindowExW(0, "BUTTON", text,
            Native.WS_CHILD | Native.WS_VISIBLE | Native.BS_GROUPBOX,
            0, 0, 10, 10, _owner, IntPtr.Zero, hInstance, IntPtr.Zero);

        Ui.ApplyFont(h);
        _controls.Add(h);

        // BS_GROUPBOX paints only its frame + caption and leaves the interior
        // transparent — the parent is expected to erase behind it. With
        // WS_CLIPCHILDREN the parent skips this rectangle, so without our own
        // erase pass the previous frame's pixels survive (stale-UI ghosts).
        IntPtr old = Native.SetWindowLongPtrW(h, Native.GWLP_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(GroupBoxProcRef));

        if (old != IntPtr.Zero)
        {
            _groupOldProcs[h] = old;
        }

        return h;
    }

    private static readonly GroupWndProcDelegate GroupBoxProcRef = GroupBoxProc;
    private static readonly System.Collections.Generic.Dictionary<IntPtr, IntPtr> _groupOldProcs = new();

    private delegate IntPtr GroupWndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    private static IntPtr GroupBoxProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == Native.WM_ERASEBKGND)
        {
            Native.GetClientRect(hWnd, out var rc);
            Native.FillRect(wParam, ref rc, (IntPtr)(Native.COLOR_WINDOW + 1));
            return (IntPtr)1;
        }

        return _groupOldProcs.TryGetValue(hWnd, out IntPtr old)
            ? Native.CallWindowProcW(old, hWnd, msg, wParam, lParam)
            : Native.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private IntPtr CreateChild(IntPtr hInstance, string cls, string? text, uint style, int id, uint exStyle = 0)
    {
        IntPtr h = Native.CreateWindowExW(exStyle, cls, text,
            Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_TABSTOP | style,
            0, 0, 10, 10, _owner, (IntPtr)id, hInstance, IntPtr.Zero);

        Ui.ApplyFont(h);
        _controls.Add(h);
        return h;
    }

    private void AddColumn(IntPtr list, int index, string text, int width, int fmt)
    {
        IntPtr mem = Marshal.StringToHGlobalUni(text);

        try
        {
            var col = new Native.LVCOLUMN
            {
                mask = Native.LVCF_FMT | Native.LVCF_WIDTH | Native.LVCF_TEXT | Native.LVCF_SUBITEM,
                fmt = fmt,
                cx = width,
                pszText = mem,
                iSubItem = index,
            };

            Native.SendMessageW(list, Native.LVM_INSERTCOLUMNW, (IntPtr)index, (IntPtr)(&col));
        }
        finally
        {
            Marshal.FreeHGlobal(mem);
        }
    }

    // ------------------------------------------------------------------ metrics
    private static int OptionsHeight => Ui.GroupContentTop + Ui.ControlHeight + Ui.GroupPad;

    private static int GrantListHeight => Ui.GroupContentTop + Ui.ControlHeight + (Ui.FontHeight + Ui.S(8)) * GrantRowsShown + Ui.GroupPad;

    /// <summary>
    /// Height of exactly AuditLinesShown rows. Measuring where the *next* line starts —
    /// rather than multiplying one line height — also picks up the paragraph spacing
    /// RichEdit inserts between rows, which is what used to clip the last one.
    /// </summary>
    private int AuditBodyHeight
    {
        get
        {
            if (_audit == IntPtr.Zero || _auditLines.Length <= AuditLinesShown)
            {
                return 0;
            }

            int offset = 0;

            for (int i = 0; i < AuditLinesShown; i++)
            {
                offset += AuditLength(_auditLines[i]) + 1; // +1 for the paragraph break
            }

            long p0 = Native.SendMessageW(_audit, Native.EM_POSFROMCHAR, IntPtr.Zero, IntPtr.Zero).ToInt64();
            long pn = Native.SendMessageW(_audit, Native.EM_POSFROMCHAR, (IntPtr)offset, IntPtr.Zero).ToInt64();

            int y0 = (short)((p0 >> 16) & 0xFFFF);
            int yn = (short)((pn >> 16) & 0xFFFF);

            return yn > y0 ? yn - y0 : 0;
        }
    }

    private int AuditHeight
    {
        get
        {
            int body = AuditBodyHeight;

            if (body <= 0)
            {
                body = (Ui.FontHeight + Ui.S(6)) * AuditLinesShown;
            }

            return Ui.GroupContentTop + body + Ui.GroupPad + Ui.S(4);
        }
    }

    public int PreferredHeight(int width)
        => 2 * Ui.S(12) + Ui.S(210) + Ui.ControlHeight + OptionsHeight + GrantListHeight + AuditHeight + 3 * Ui.S(8);

    // ------------------------------------------------------------------ layout
    public void Layout(int left, int top, int width, int height)
    {
        int pad = Ui.S(12);
        int gap = Ui.S(8);
        int x = left + pad;
        int grpW = Math.Max(Ui.S(200), width - 2 * pad);

        int optsH = OptionsHeight;
        int grantsH = GrantListHeight;
        int auditH = AuditHeight;
        int fixedH = optsH + grantsH + auditH + 3 * gap;
        int winsH = Math.Max(Ui.S(140) + Ui.ControlHeight, height - 2 * pad - fixedH);

        int y = top + pad;

        Move(_grpWindows, x, y, grpW, winsH);
        LayoutInside(_grpWindows, x, y, grpW, winsH, out var cw);

        // The refresh button owns the bottom-right corner; the list takes the rest.
        int refreshH = Ui.ControlHeight;
        int refreshW = Ui.TextWidth(Strings.T("perm.field.refresh")) + Ui.S(34);
        int listH = SnapListHeight(Math.Max(Ui.S(60), cw.Height - refreshH - Ui.S(6)));

        Move(_list, cw.Left, cw.Top, cw.Width, listH);
        Move(_refresh, cw.Right - refreshW, cw.Bottom - refreshH, refreshW, refreshH);
        y += winsH + gap;

        // ---- grant options -------------------------------------------------
        Move(_grpOptions, x, y, grpW, optsH);
        LayoutInside(_grpOptions, x, y, grpW, optsH, out var oc);

        int rowH = Ui.ControlHeight;

        // Single row: agent picker · duration · read/control check boxes · grant button
        int agentLabelW = Ui.TextWidth(Strings.T("perm.field.agent")) + Ui.S(4);
        int labelW = Ui.TextWidth(Strings.T("perm.field.ttl")) + Ui.S(4);
        int comboW = Math.Max(Ui.TextWidth(Strings.T("perm.ttl.60")), Ui.TextWidth(Strings.T("perm.ttl.session"))) + Ui.S(44);
        int chkW = Math.Max(Ui.TextWidth(Strings.T("perm.field.read")), Ui.TextWidth(Strings.T("perm.field.control"))) + Ui.S(28);
        int grantW = Ui.TextWidth(Strings.T("perm.field.grant")) + Ui.S(30);

        // Right-aligned primary action.
        Move(_grant, oc.Right - grantW, oc.Top, grantW, rowH);

        int cgap = Ui.S(14);

        // Everything left of it, with the agent combo absorbing leftover space.
        int fixedLeft = agentLabelW + Ui.S(6) + cgap + labelW + Ui.S(4) + comboW + cgap + chkW + Ui.S(6) + chkW;
        int spare = oc.Right - grantW - Ui.S(12) - oc.Left - fixedLeft;

        // Size the combo from the names actually present, not from a sample path: a fixed
        // guess is either wasteful or too narrow to read a session name.
        int agentNameW = 0;

        foreach (AgentProfile agent in _agents)
        {
            string label = agent.Name.Length > 0 ? agent.Name : agent.Label;
            agentNameW = Math.Max(agentNameW, Ui.TextWidth(label));
        }

        int agentComboW = Math.Max(Ui.S(120), Math.Min(Math.Max(agentNameW + Ui.S(40), Ui.S(160)), spare));

        int cx = oc.Left;

        Move(_agentLabel, cx, oc.Top + (rowH - Ui.TextHeight) / 2, agentLabelW, Ui.TextHeight);
        cx += agentLabelW + Ui.S(6);

        Move(_agent, cx, oc.Top, agentComboW, rowH + Ui.S(220));
        cx += agentComboW + cgap;

        Move(_ttlLabel, cx, oc.Top + (rowH - Ui.TextHeight) / 2, labelW, Ui.TextHeight);
        cx += labelW + Ui.S(4);

        Move(_ttl, cx, oc.Top, comboW, rowH + Ui.S(220));
        cx += comboW + cgap;

        Move(_chkRead, cx, oc.Top, chkW, rowH);
        cx += chkW + Ui.S(6);

        Move(_chkInteract, cx, oc.Top, chkW, rowH);

        y += optsH + gap;

        // ---- granted -------------------------------------------------------
        Move(_grpGrants, x, y, grpW, grantsH);
        LayoutInside(_grpGrants, x, y, grpW, grantsH, out var gc);
        Move(_grantList, gc.Left, gc.Top, gc.Width, gc.Height);
        SizeGrantColumns(gc.Width);

        // The caption's trailing ideographic spaces already cleared the frame here, so
        // the icon only needs to sit on the text baseline, centred in that gap.
        int capW = Ui.TextWidth(Strings.T("perm.group.grants").TrimEnd('\u3000', ' '));
        int infoS = Ui.FontHeight;
        Move(_grantInfo, x + Ui.S(9) + capW + Ui.S(6), y - infoS / 2 + Ui.S(8), infoS, infoS);

        y += grantsH + gap;

        // ---- recent activity -----------------------------------------------
        Move(_grpAudit, x, y, grpW, auditH);
        LayoutInside(_grpAudit, x, y, grpW, auditH, out var ac);
        Move(_audit, ac.Left, ac.Top, ac.Width, ac.Height);

        if (!_columnsSized && cw.Width > 0)
        {
            _columnsSized = true;
            SizeWindowColumns(cw.Width);
        }
        else
        {
            int used = GetColumnWidth(_list, 0) + GetColumnWidth(_list, 2) + GetColumnWidth(_list, 3);
            SetColumnWidth(_list, 1, Math.Max(Ui.S(160), cw.Width - used - Ui.S(26)));
        }
    }

    /// <summary>
    /// Trims a list's window height down to a whole number of rows. Sans it the control
    /// ends up showing a half-cut row at the bottom, which looks like a rendering bug.
    /// </summary>
    private int SnapListHeight(int available)
    {
        int rowHeight = MeasuredRowHeight();
        int headerHeight = ListHeaderHeight();
        int chrome = 2 * Native.GetSystemMetricsForDpi(Native.SM_CYEDGE, Ui.Dpi);

        if (_list == IntPtr.Zero || rowHeight <= 0)
        {
            return available;
        }

        int usable = available - chrome - headerHeight;

        if (usable <= 0)
        {
            return available;
        }

        int rows = usable / rowHeight;

        if (rows <= 0)
        {
            return available;
        }

        // Never hand back more than the caller offered; the refresh button sits right
        // below the list and an oversized control would overlap it.
        return Math.Min(available, chrome + headerHeight + rows * rowHeight);
    }

    /// <summary>
    /// Real row pitch, taken from the item rectangles rather than from
    /// LVM_GETITEMSPACING, which reports the icon spacing and is off by a few pixels.
    /// </summary>
    private int MeasuredRowHeight()
    {
        if (ItemRect(0) is not { } first)
        {
            return 0;
        }

        if (ItemRect(1) is { } second)
        {
            return second.Top - first.Top;
        }

        return first.Height;
    }

    private Native.RECT? ItemRect(int index)
    {
        var bounds = new Native.RECT { Left = Native.LVIR_BOUNDS };

        return Native.SendMessageW(_list, Native.LVM_GETITEMRECT, (IntPtr)index, (IntPtr)(&bounds)).ToInt64() != 0
            ? bounds
            : null;
    }

    /// <summary>Height of the list's header strip, or 0 when there is none.</summary>
    private int ListHeaderHeight()
    {
        IntPtr header = Native.SendMessageW(_list, Native.LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);

        if (header == IntPtr.Zero)
        {
            return 0;
        }

        var bounds = new Native.RECT();

        return Native.SendMessageW(header, Native.HDM_GETITEMRECT, IntPtr.Zero, (IntPtr)(&bounds)).ToInt64() != 0
            ? bounds.Height
            : 0;
    }

    private static void LayoutInside(IntPtr grp, int x, int y, int w, int h, out Native.RECT content)    {
        _ = grp;
        content = new Native.RECT
        {
            Left = x + Ui.GroupContentInset,
            Top = y + Ui.GroupContentTop,
            Right = x + w - Ui.GroupContentInset,
            Bottom = y + h - Ui.GroupPad,
        };
    }

    /// <summary>Repaint is deferred to the window-level RedrawWindow so shrinking
    /// the window cannot leave stale pixels behind child controls.</summary>
    private static void Move(IntPtr h, int x, int y, int w, int hgt)
        => Native.MoveWindow(h, x, y, Math.Max(0, w), Math.Max(0, hgt), false);

    private void SizeWindowColumns(int clientW)
    {
        string[] headers = ColumnNames;

        int colCheck = Ui.S(38);
        int colPid = Math.Max(Ui.TextWidth("8888888"), Ui.TextWidth(headers[COL_PID])) + Ui.S(24);
        int colClass = Math.Max(Ui.TextWidth("Chrome_WidgetWin_1"), Ui.TextWidth(headers[COL_CLASS])) + Ui.S(24);
        int colTitle = Math.Max(Ui.S(180), clientW - colCheck - colPid - colClass - Ui.S(26));

        SetColumnWidth(_list, 0, colCheck);
        SetColumnWidth(_list, 1, colTitle);
        SetColumnWidth(_list, 2, colPid);
        SetColumnWidth(_list, 3, colClass);
    }

    private void SizeGrantColumns(int clientW)
    {
        // Each fixed column has to fit both its header text and its widest value: English
        // headers ("Remaining", "Capabilities") are much wider than the Chinese ones.
        string[] headers = GrantHeaders;

        // Column 0 shows agent names, so size it from the names actually present plus the
        // header; a hardcoded sample path is either wasteful or too narrow.
        int agentNameW = Ui.TextWidth(headers[0]);

        foreach (AgentProfile agent in _agents)
        {
            string label = agent.Name.Length > 0 ? agent.Name : agent.Label;
            agentNameW = Math.Max(agentNameW, Ui.TextWidth(label));
        }

        int c0 = Math.Min(Ui.S(280), Math.Max(Ui.S(150), agentNameW + Ui.S(28)));
        int c2 = Math.Max(Ui.TextWidth(Strings.T("perm.caps.read_control")), Ui.TextWidth(headers[2])) + Ui.S(28);
        int c3 = Math.Max(Ui.TextWidth("00:00"), Ui.TextWidth(headers[3])) + Ui.S(28);
        int c4 = Math.Max(Ui.TextWidth("00:00:00"), Ui.TextWidth(headers[4])) + Ui.S(28);
        int c1 = Math.Max(Ui.S(160), clientW - c0 - c2 - c3 - c4 - Ui.S(26));

        SetColumnWidth(_grantList, 0, c0);
        SetColumnWidth(_grantList, 1, c1);
        SetColumnWidth(_grantList, 2, c2);
        SetColumnWidth(_grantList, 3, c3);
        SetColumnWidth(_grantList, 4, c4);
    }

    private static void SetColumnWidth(IntPtr list, int index, int width)
        => Native.SendMessageW(list, Native.LVM_SETCOLUMNWIDTH, (IntPtr)index, (IntPtr)width);

    private static int GetColumnWidth(IntPtr list, int index)
        => (int)Native.SendMessageW(list, Native.LVM_GETCOLUMNWIDTH, (IntPtr)index, IntPtr.Zero).ToInt64();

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
            // The audit log keeps its own character formats (per-token colours); a
            // WM_SETFONT would flatten them back to a single colour.
            if (h == _audit)
            {
                continue;
            }

            Ui.ApplyFont(h);
        }

        _columnsSized = false;
    }

    /// <summary>The audit log uses a monospaced face so timestamps and verbs line up.</summary>
    public void SetAuditFont(IntPtr font)
    {
        Ui.ApplyFont(_audit, font);

        // WM_SETFONT resets the runs, so the colours have to be re-applied afterwards.
        SetAudit(_auditLines);
    }

    public void ResetColumnSizing() => _columnsSized = false;

    /// <summary>Display name of a session, so dialogs can name the agent that is asking.</summary>
    public string AgentDisplayName(string sid) => AgentLabel(sid);

    /// <summary>Localized label for a capability list coming off the wire.</summary>
    public static string CapsText(IReadOnlyList<string> caps)
    {
        bool read = false;
        bool control = false;

        foreach (string cap in caps)
        {
            if (cap == "read")
            {
                read = true;
            }
            else if (cap == "control")
            {
                control = true;
            }
        }

        if (!read && !control)
        {
            return Strings.T("perm.caps.read");
        }

        return read && control
            ? Strings.T("perm.caps.read_control")
            : read ? Strings.T("perm.caps.read") : Strings.T("perm.caps.control");
    }

    /// <summary>
    /// Wire form of a capability list, used in the recent activity log: the log stays English while the
    /// window and element names inside it keep whatever language they have.
    /// </summary>
    public static string WireCapsText(IReadOnlyList<string> caps)
    {
        bool read = false;
        bool control = false;

        foreach (string cap in caps)
        {
            read |= cap == "read";
            control |= cap == "control";
        }

        if (read && control)
        {
            return "read/control";
        }

        return control ? "control" : "read";
    }

    /// <summary>
    /// Records a grant the user approved in an authorization dialog, using the duration
    /// they picked there.
    /// </summary>
    public void GrantFromPrompt(string sid, string window, IReadOnlyList<string> caps, int ttlIndex)
    {
        bool read = false;
        bool control = false;

        foreach (string cap in caps)
        {
            read |= cap == "read";
            control |= cap == "control";
        }

        if (!read && !control)
        {
            read = true;
        }

        ttlIndex = Math.Clamp(ttlIndex < 0 ? 0 : ttlIndex, 0, TtlMinutes.Length - 1);

        int minutes = TtlMinutes[ttlIndex];
        string capsLabel = CapsText(caps);
        string ttlText = TtlChoices[ttlIndex];
        string until = minutes == 0 ? "-" : DateTime.Now.AddMinutes(minutes).ToString("HH:mm:ss");
        long expiresAt = minutes == 0 ? 0 : DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeSeconds();

        GrantRow? existing = _grants.Find(g => g.AgentId == sid && g.Who == window);

        if (existing is null)
        {
            _grants.Add(new GrantRow
            {
                AgentId = sid,
                Who = window,
                Caps = capsLabel,
                Left = ttlText,
                Until = until,
                Read = read,
                Control = control,
                ExpiresAt = expiresAt,
            });
        }
        else
        {
            existing.Caps = capsLabel;
            existing.Left = ttlText;
            existing.Until = until;
            existing.Read |= read;
            existing.Control |= control;
            existing.ExpiresAt = expiresAt;
        }

        WindowRow? row = _rows.Find(r => r.Title == window);

        if (row is not null)
        {
            row.Granted = true;
            row.Checked = true;
        }

        RefillList();
        RefillWallet();
        SyncPolicy();

        AppendAudit(
        [
            new AuditEvent { Kind = "grant", Sid = sid, Window = window, Caps = WireCapsText(caps) },
        ]);
    }

    /// <summary>
    /// Applies a display name edited in the Sessions page. Grants are keyed by session id, so
    /// only the label changes; the combo box entry and the granted Agent column follow.
    /// </summary>
    public void RenameAgent(string agentId, string label)
    {
        AgentProfile? agent = _agents.Find(a => a.Id == agentId);

        if (agent is null)
        {
            return;
        }

        agent.Name = label;

        int index = _agents.IndexOf(agent);
        int current = (int)Native.SendMessageW(_agent, Native.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64();

        // Rewrite just that entry so the combo keeps its selection and scroll position.
        Native.SendMessageW(_agent, Native.CB_DELETESTRING, (IntPtr)index, IntPtr.Zero);
        Native.SendMessageW(_agent, Native.CB_INSERTSTRING, (IntPtr)index, label);
        Native.SendMessageW(_agent, Native.CB_SETCURSEL, (IntPtr)(current < 0 ? index : current), IntPtr.Zero);

        UpdateAgentTip();
        RefillWallet();
    }

    // ------------------------------------------------------------------ audit palette
    private const int AuditBackColor = 0x00000000;   // black

    /// <summary>COLORREF is 0x00BBGGRR. Values follow the GitHub Dark palette so the
    /// tokens stay legible on the black log background.</summary>
    private static int Rgb(int r, int g, int b) => r | (g << 8) | (b << 16);

    private static int AuditColorRef(AuditColor color) => color switch
    {
        AuditColor.Grant => Rgb(0x3F, 0xB9, 0x50),   // green
        AuditColor.Revoke => Rgb(0xE3, 0xB3, 0x41),  // yellow
        AuditColor.Tool => Rgb(0x58, 0xA6, 0xFF),    // blue
        AuditColor.ToolName => Rgb(0xF6, 0xF7, 0x8C),// pale yellow (25% white mixed in)
        AuditColor.Cap => Rgb(0xA5, 0xD6, 0xFF),     // light blue
        AuditColor.Failed => Rgb(0xF8, 0x51, 0x49),  // red
        AuditColor.Sid => Rgb(0xBC, 0x8C, 0xFF),     // purple
        _ => Rgb(0xFF, 0xFF, 0xFF),                  // white
    };


    /// <summary>Plain text length of one log line; used to measure the real line height.</summary>
    private static int AuditLength(Tok[] line)
    {
        int length = 0;

        foreach (Tok token in line)
        {
            length += token.Text.Length;
        }

        return length;
    }

    /// <summary>
    /// Writes the log and colours each token. RichEdit is the only native control that
    /// can do this: a plain EDIT has a single text colour.
    /// </summary>
    private void SetAudit(Tok[][] lines, bool scrollToEnd = false)
    {
        _auditLines = lines;

        var text = new StringBuilder();

        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                text.Append('\r');
            }

            foreach (Tok token in lines[i])
            {
                text.Append(token.Text);
            }
        }

        Native.SetWindowTextW(_audit, text.ToString());

        // Everything starts white; the coloured tokens are then applied by range.
        var white = new Native.CHARFORMAT2W
        {
            cbSize = (uint)Marshal.SizeOf<Native.CHARFORMAT2W>(),
            dwMask = Native.CFM_COLOR,
            crTextColor = AuditColorRef(AuditColor.Normal),
        };
        Native.SendMessageW(_audit, Native.EM_SETCHARFORMAT, (IntPtr)Native.SCF_ALL, ref white);

        int position = 0;

        foreach (Tok[] line in lines)
        {
            foreach (Tok token in line)
            {
                if (token.Color != AuditColor.Normal)
                {
                    var format = new Native.CHARFORMAT2W
                    {
                        cbSize = (uint)Marshal.SizeOf<Native.CHARFORMAT2W>(),
                        dwMask = Native.CFM_COLOR,
                        crTextColor = AuditColorRef(token.Color),
                    };

                    Native.SendMessageW(_audit, Native.EM_SETSEL, (IntPtr)position, (IntPtr)(position + token.Text.Length));
                    Native.SendMessageW(_audit, Native.EM_SETCHARFORMAT, (IntPtr)Native.SCF_SELECTION, ref format);
                }

                position += token.Text.Length;
            }

            position += 1; // paragraph break
        }

        Native.SendMessageW(_audit, Native.EM_SETSEL, IntPtr.Zero, IntPtr.Zero);

        // Colouring moves the caret around; park it at the end for live entries and back
        // at the top for the initial script. EM_SCROLLCARET alone does nothing while the
        // control is not focused, so the live path scrolls with WM_VSCROLL instead.
        int caret = scrollToEnd ? text.Length : 0;
        Native.SendMessageW(_audit, Native.EM_SETSEL, (IntPtr)caret, (IntPtr)caret);

        if (scrollToEnd)
        {
            Native.SendMessageW(_audit, Native.WM_VSCROLL, (IntPtr)Native.SB_BOTTOM, IntPtr.Zero);
        }
        else
        {
            Native.SendMessageW(_audit, Native.EM_SCROLLCARET, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>Largest number of recent activity lines kept before the oldest are dropped.</summary>
    private const int AuditMaxLines = 300;

    /// <summary>
    /// Renders one bridge event as <c>hh:mm:ss [TAG] sid: payload</c>. The tool name and
    /// the clicked target share the pale-yellow highlight, the arrow stays white so the
    /// <c>window -&gt; target</c> shape reads at a glance.
    /// </summary>
    internal static Tok[] BuildAuditLine(AuditEvent entry, string agentLabel)
    {
        var line = new List<Tok> { new(DateTime.Now.ToString("HH:mm:ss") + " ") };

        switch (entry.Kind)
        {
            case "grant":
            case "revoke":
            {
                bool granted = entry.Kind == "grant";

                line.Add(new Tok(granted ? "[GRANT]" : "[REVOKE]",
                    granted ? AuditColor.Grant : AuditColor.Revoke));
                line.Add(new Tok(" "));
                line.Add(new Tok(agentLabel, AuditColor.Sid));
                line.Add(new Tok(": "));

                if (entry.Caps.Length > 0)
                {
                    line.Add(new Tok(entry.Caps, AuditColor.Cap));
                    line.Add(new Tok(" "));
                }

                line.Add(new Tok(entry.Window));
                break;
            }

            case "deny":
                line.Add(new Tok("[DENIED]", AuditColor.Failed));
                line.Add(new Tok(" "));
                line.Add(new Tok(entry.Tool, AuditColor.ToolName));
                line.Add(new Tok(" by "));
                line.Add(new Tok(agentLabel, AuditColor.Sid));
                line.Add(new Tok(": "));
                line.Add(new Tok(entry.Detail.Length > 0 ? entry.Detail : entry.Window));
                break;

            default:
                line.Add(new Tok("[TOOL CALLED]", AuditColor.Tool));
                line.Add(new Tok(" "));
                line.Add(new Tok(entry.Tool, AuditColor.ToolName));
                line.Add(new Tok(" by "));
                line.Add(new Tok(agentLabel, AuditColor.Sid));
                line.Add(new Tok(": "));

                if (entry.Window.Length > 0)
                {
                    line.Add(new Tok(entry.Window));

                    if (entry.Target.Length > 0)
                    {
                        line.Add(new Tok(" -> "));
                    }
                }

                if (entry.Target.Length > 0)
                {
                    line.Add(new Tok(entry.Target, AuditColor.ToolName));
                }

                if (entry.Detail.Length > 0)
                {
                    bool hasSubject = entry.Window.Length > 0 || entry.Target.Length > 0;
                    line.Add(new Tok((hasSubject ? "  " : string.Empty) + entry.Detail));
                }

                if (entry.Warn.Length > 0)
                {
                    line.Add(new Tok("  " + entry.Warn, AuditColor.Revoke));
                }

                if (!entry.Ok)
                {
                    line.Add(new Tok("  failed", AuditColor.Failed));
                }

                break;
        }

        return line.ToArray();
    }

    /// <summary>Appends events pushed by the MCP servers to the recent activity log.</summary>
    public void AppendAudit(IReadOnlyList<AuditEvent> entries)
    {
        if (entries.Count == 0 || _audit == IntPtr.Zero)
        {
            return;
        }

        var lines = new List<Tok[]>(_auditLines);

        foreach (AuditEvent entry in entries)
        {
            // The name is resolved once, when the line is written: a later rename changes
            // only what happens from then on, never the history.
            lines.Add(BuildAuditLine(entry, AgentLabel(entry.Sid)));
        }

        if (lines.Count > AuditMaxLines)
        {
            lines.RemoveRange(0, lines.Count - AuditMaxLines);
        }

        SetAudit(lines.ToArray(), scrollToEnd: true);
    }

    /// <summary>
    /// Replaces the available windows list with a fresh desktop scan. Rows are only rebuilt when the set of
    /// windows changed, so the three-second refresh never steals selection or flickers;
    /// check marks survive by title and marked rows follow the live grant table.
    /// </summary>
    public void RefreshWindows(IReadOnlyList<WindowSnapshot> windows)
    {
        var signature = new StringBuilder();

        foreach (WindowSnapshot window in windows)
        {
            signature.Append(window.Title).Append('\u0001').Append(window.Pid).Append('\u0002');
        }

        string current = signature.ToString();

        if (current == _windowSignature)
        {
            return;
        }

        _windowSignature = current;

        var checkedTitles = new HashSet<string>(StringComparer.Ordinal);

        foreach (WindowRow row in _rows)
        {
            if (row.Checked)
            {
                checkedTitles.Add(row.Title);
            }
        }

        _rows.Clear();

        foreach (WindowSnapshot window in windows)
        {
            _rows.Add(new WindowRow
            {
                Title = window.Title,
                Pid = window.Pid,
                ClassName = window.ClassName,
                Checked = checkedTitles.Contains(window.Title),
                Granted = _grants.Exists(g => g.Who == window.Title),
            });
        }

        RefillList();
    }

    private void RefillList()
    {
        // Rebuilding fires LVN_ITEMCHANGED for every row; syncing the checkbox model
        // mid-rebuild would let a half-populated list overwrite it.
        _refilling = true;

        try
        {
            Native.SendMessageW(_list, Native.LVM_DELETEALLITEMS, IntPtr.Zero, IntPtr.Zero);

            for (int i = 0; i < _rows.Count; i++)
            {
                WindowRow row = _rows[i];
                InsertItem(_list, i, "");
                SetItemText(_list, i, COL_TITLE, row.Title);
                SetItemText(_list, i, COL_PID, row.Pid.ToString());
                SetItemText(_list, i, COL_CLASS, row.ClassName);
                SetItemChecked(i, row.Checked);
            }
        }
        finally
        {
            _refilling = false;
        }

        UpdateSelectAllHeader();
    }

    /// <summary>Tracks the tri-state and repaints the header's check box.</summary>
    private void UpdateSelectAllHeader()
    {
        bool all = _rows.Count > 0;

        foreach (WindowRow row in _rows)
        {
            if (!row.Checked)
            {
                all = false;
                break;
            }
        }

        _allChecked = all;
        EnsureHeader();

        if (_header != IntPtr.Zero)
        {
            Native.InvalidateRect(_header, IntPtr.Zero, false);
        }
    }

    private void EnsureHeader()
    {
        if (_header == IntPtr.Zero || !Native.IsWindow(_header))
        {
            _header = Native.SendMessageW(_list, Native.LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>
    /// Custom-draws column 0 of the header as a themed check box. A real BUTTON
    /// cannot be parented to a SysHeader32 (the header paints over it), so the native
    /// look is reproduced with the same visual-style part the list view uses for the
    /// check boxes in its own rows.
    /// </summary>
    private IntPtr DrawSelectAllHeader(IntPtr lParam)
    {
        var cd = Marshal.PtrToStructure<Native.NMCUSTOMDRAW>(lParam);

        switch (cd.dwDrawStage)
        {
            case Native.CDDS_PREPAINT:
                return (IntPtr)Native.CDRF_NOTIFYITEMDRAW;

            case Native.CDDS_ITEMPREPAINT:
                return (int)cd.dwItemSpec == COL_CHECK ? (IntPtr)Native.CDRF_NOTIFYPOSTPAINT : IntPtr.Zero;

            case Native.CDDS_ITEMPOSTPAINT:
                if ((int)cd.dwItemSpec == COL_CHECK)
                {
                    DrawCheckBox(cd.hdc, cd.rc, _allChecked);
                }

                return IntPtr.Zero;        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Left-aligns the box exactly where comctl32 puts the row check boxes: it sits at
    /// the item's left edge plus a small inset, inside the state image slot. Only the
    /// slot size is queryable, so the inset is derived from the same 2-px logical
    /// margin the control uses.
    /// </summary>
    private void DrawCheckBox(IntPtr hdc, Native.RECT rc, bool isChecked)
    {
        IntPtr theme = Native.OpenThemeData(IntPtr.Zero, "Button");

        if (theme == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int state = isChecked ? Native.CBS_CHECKEDNORMAL : Native.CBS_UNCHECKEDNORMAL;
            var size = new Native.SIZE();
            Native.GetThemePartSize(theme, hdc, Native.BP_CHECKBOX, state, IntPtr.Zero, Native.TS_DRAWN, ref size);

            int w = size.cx > 0 ? size.cx : rc.Height;
            int h = size.cy > 0 ? size.cy : rc.Height;

            int slotW = 0;
            IntPtr stateList = Native.SendMessageW(_list, Native.LVM_GETIMAGELIST, (IntPtr)Native.LVSIL_STATE, IntPtr.Zero);

            if (stateList != IntPtr.Zero)
            {
                Native.ImageList_GetIconSize(stateList, out slotW, out _);
            }

            int left = rc.Left + Ui.S(2) + Math.Max(0, (slotW - w) / 2);

            var box = new Native.RECT
            {
                Left = left,
                Top = rc.Top + Math.Max(0, (rc.Height - h) / 2),
            };

            box.Right = box.Left + w;
            box.Bottom = box.Top + h;

            Native.DrawThemeBackground(theme, hdc, Native.BP_CHECKBOX, state, ref box, IntPtr.Zero);
        }
        finally
        {
            Native.CloseThemeData(theme);
        }
    }

    /// <summary>Column-0 header click: check everything, or clear everything if already all checked.</summary>
    private void ToggleSelectAll()
    {
        SyncCheckedFromList();

        bool all = _rows.Count > 0;

        foreach (WindowRow row in _rows)
        {
            if (!row.Checked)
            {
                all = false;
                break;
            }
        }

        foreach (WindowRow row in _rows)
        {
            row.Checked = !all;
        }

        RefillList();
        StatusChanged?.Invoke(all ? Strings.T("perm.status.select_none") : Strings.P("perm.status.select_all", _rows.Count, _rows.Count));
    }

    private void RefillWallet()
    {
        Native.SendMessageW(_grantList, Native.LVM_DELETEALLITEMS, IntPtr.Zero, IntPtr.Zero);

        for (int i = 0; i < _grants.Count; i++)
        {
            GrantRow g = _grants[i];
            InsertItem(_grantList, i, AgentLabel(g.AgentId));
            SetItemText(_grantList, i, 1, g.Who);
            SetItemText(_grantList, i, 2, g.Caps);
            SetItemText(_grantList, i, 3, g.Left);
            SetItemText(_grantList, i, 4, g.Until);
        }
    }

    /// <summary>Grants are keyed by session id but displayed by name, so resolve the
    /// label here; an unknown session (e.g. one that already exited) falls back to the id.</summary>
    private string AgentLabel(string agentId)
    {
        foreach (AgentProfile agent in _agents)
        {
            if (agent.Id == agentId)
            {
                return agent.Name.Length > 0 ? agent.Name : agent.Label;
            }
        }

        return agentId;
    }

    private static void InsertItem(IntPtr list, int item, string text)
    {
        IntPtr mem = Marshal.StringToHGlobalUni(text);

        try
        {
            var lv = new Native.LVITEM
            {
                mask = Native.LVIF_TEXT,
                iItem = item,
                iSubItem = 0,
                pszText = mem,
            };

            Native.SendMessageW(list, Native.LVM_INSERTITEMW, IntPtr.Zero, (IntPtr)(&lv));
        }
        finally
        {
            Marshal.FreeHGlobal(mem);
        }
    }

    private static void SetItemText(IntPtr list, int item, int subItem, string text)
    {
        IntPtr mem = Marshal.StringToHGlobalUni(text);

        try
        {
            var lv = new Native.LVITEM { iSubItem = subItem, pszText = mem };
            Native.SendMessageW(list, Native.LVM_SETITEMTEXTW, (IntPtr)item, (IntPtr)(&lv));
        }
        finally
        {
            Marshal.FreeHGlobal(mem);
        }
    }

    /// <summary>LVM_SETITEMSTATE takes an LVITEM*, not a raw state value.</summary>
    private void SetItemChecked(int index, bool isChecked)
    {
        var lv = new Native.LVITEM
        {
            mask = Native.LVIF_STATE,
            state = (uint)((isChecked ? 2 : 1) << 12),
            stateMask = (uint)Native.LVIS_STATEIMAGEMASK,
        };

        Native.SendMessageW(_list, Native.LVM_SETITEMSTATE, (IntPtr)index, (IntPtr)(&lv));
    }

    private bool IsItemChecked(int index)
    {
        uint state = (uint)Native.SendMessageW(_list, Native.LVM_GETITEMSTATE, (IntPtr)index, (IntPtr)Native.LVIS_STATEIMAGEMASK).ToInt64();
        return ((state & 0xF000) >> 12) == 2;
    }

    private void SyncCheckedFromList()
    {
        int count = (int)Native.SendMessageW(_list, Native.LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt64();
        int n = Math.Min(count, _rows.Count);

        for (int i = 0; i < n; i++)
        {
            _rows[i].Checked = IsItemChecked(i);
        }
    }

    // ------------------------------------------------------------------ actions
    private void SetTtlSelection(int minutes)
    {
        // Match on the value, not the label: the labels are localized, so comparing text
        // would silently fall back to the wrong entry in a non-Chinese UI.
        int index = Array.IndexOf(TtlMinutes, minutes);
        Native.SendMessageW(_ttl, Native.CB_SETCURSEL, (IntPtr)(index < 0 ? 1 : index), IntPtr.Zero);
    }

    private void SortByColumn(int column)
    {
        if (column <= COL_CHECK || column > COL_CLASS)
        {
            return;
        }

        if (_sortColumn == column)
        {
            _sortAscending = !_sortAscending;
        }
        else
        {
            _sortColumn = column;
            _sortAscending = true;
        }

        SyncCheckedFromList();

        Comparison<WindowRow> cmp = column switch
        {
            COL_PID => (a, b) => a.Pid.CompareTo(b.Pid),
            COL_CLASS => (a, b) => Native.CompareText(a.ClassName, b.ClassName),
            _ => (a, b) => Native.CompareText(a.Title, b.Title),
        };

        _rows.Sort((a, b) => _sortAscending ? cmp(a, b) : cmp(b, a));
        RefillList();

        // The arrow on the header already shows the sort; the window title stays put.
        UpdateSortIndicator(_list, _sortColumn, _sortAscending);
    }

    private void SortGrantByColumn(int column)
    {
        if (column < 0 || column >= GrantHeaders.Length)
        {
            return;
        }

        if (_grantSortColumn == column)
        {
            _grantAscending = !_grantAscending;
        }
        else
        {
            _grantSortColumn = column;
            _grantAscending = true;
        }

        Comparison<GrantRow> cmp = column switch
        {
            2 => (a, b) => Native.CompareText(a.Caps, b.Caps),
            3 => (a, b) => Native.CompareText(a.Left, b.Left),
            4 => (a, b) => Native.CompareText(a.Until, b.Until),
            1 => (a, b) => Native.CompareText(a.Who, b.Who),
            _ => (a, b) => Native.CompareText(AgentLabel(a.AgentId), AgentLabel(b.AgentId)),
        };

        _grants.Sort((a, b) => _grantAscending ? cmp(a, b) : cmp(b, a));
        RefillWallet();
        UpdateSortIndicator(_grantList, _grantSortColumn, _grantAscending);
    }

    /// <summary>
    /// Puts the little triangle on the active header. Comctl32 v6 draws it from
    /// HDI_FORMAT bits; the flags have to be cleared on every other column or the
    /// old arrow stays behind (the header does not do it for us).
    /// </summary>
    private static void UpdateSortIndicator(IntPtr list, int column, bool ascending)
    {
        IntPtr header = Native.SendMessageW(list, Native.LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);

        if (header == IntPtr.Zero)
        {
            return;
        }

        int count = (int)Native.SendMessageW(header, Native.HDM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt64();

        for (int i = 0; i < count; i++)
        {
            var item = new Native.HDITEM { mask = Native.HDI_FORMAT };
            Native.SendMessageW(header, Native.HDM_GETITEMW, (IntPtr)i, (IntPtr)(&item));

            int fmt = item.fmt & ~(Native.HDF_SORTUP | Native.HDF_SORTDOWN);

            if (i == column)
            {
                fmt |= ascending ? Native.HDF_SORTUP : Native.HDF_SORTDOWN;
            }

            if (fmt == item.fmt)
            {
                continue;
            }

            item.fmt = fmt;
            Native.SendMessageW(header, Native.HDM_SETITEMW, (IntPtr)i, (IntPtr)(&item));
        }
    }

    private void GrantChecked()
    {
        SyncCheckedFromList();

        string? agentId = SelectedAgentId();

        if (agentId is null)
        {
            StatusChanged?.Invoke(Strings.T("perm.status.no_agent"));
            return;
        }

        bool read = IsButtonChecked(_chkRead);
        bool interact = IsButtonChecked(_chkInteract);

        if (!read && !interact)
        {
            StatusChanged?.Invoke(Strings.T("perm.status.no_cap"));
            return;
        }

        string caps = read && interact
            ? Strings.T("perm.caps.read_control")
            : read ? Strings.T("perm.caps.read") : Strings.T("perm.caps.control");

        int ttlIndex = (int)Native.SendMessageW(_ttl, Native.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64();
        ttlIndex = Math.Clamp(ttlIndex < 0 ? 0 : ttlIndex, 0, TtlChoices.Length - 1);

        int minutes = TtlMinutes[ttlIndex];
        string ttlText = TtlChoices[ttlIndex];
        string until = minutes == 0 ? "-" : DateTime.Now.AddMinutes(minutes).ToString("HH:mm:ss");
        long expiresAt = minutes == 0 ? 0 : DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeSeconds();

        int granted = 0;

        foreach (WindowRow row in _rows)
        {
            if (!row.Checked)
            {
                continue;
            }

            row.Granted = true;
            granted++;

            GrantRow? existing = _grants.Find(g => g.AgentId == agentId && g.Who == row.Title);

            if (existing is null)
            {
                _grants.Add(new GrantRow
                {
                    AgentId = agentId,
                    Who = row.Title,
                    Caps = caps,
                    Left = ttlText,
                    Until = until,
                    Read = read,
                    Control = interact,
                    ExpiresAt = expiresAt,
                });
            }
            else
            {
                existing.Caps = caps;
                existing.Left = ttlText;
                existing.Until = until;
                existing.Read = read;
                existing.Control = interact;
                existing.ExpiresAt = expiresAt;
            }
        }

        RefillList();
        RefillWallet();
        SyncPolicy();

        StatusChanged?.Invoke(granted == 0
            ? Strings.T("perm.status.no_window")
            : Strings.P("perm.status.granted", granted, granted, AgentLabel(agentId)));
    }

    private static bool IsButtonChecked(IntPtr button)
        => (int)Native.SendMessageW(button, Native.BM_GETCHECK, IntPtr.Zero, IntPtr.Zero).ToInt64()
           == (int)Native.BST_CHECKED;

    /// <summary>Mirrors the live grants to <c>policy.json</c>.</summary>
    private void SyncPolicy()
    {
        var grants = new List<PolicyGrant>(_grants.Count);

        foreach (GrantRow row in _grants)
        {
            grants.Add(new PolicyGrant(row.AgentId, row.Who, row.Read, row.Control, row.ExpiresAt));
        }

        try
        {
            PolicyStore.Save(grants);
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke(Strings.T("perm.status.policy_failed") + ex.Message);
        }
    }

    /// <summary>Clear every grant but keep the window open (tray menu / split button).</summary>
    public void RevokeAll()
    {
        SyncCheckedFromList();

        foreach (WindowRow row in _rows)
        {
            row.Granted = false;
        }

        _grants.Clear();
        RefillList();
        RefillWallet();
        SyncPolicy();
    }

    // ------------------------------------------------------------------ messages
    public bool HandleCommand(int id, int code)
    {
        switch (id)
        {
            case IDC_GRANT when code == 0:
                GrantChecked();
                return true;

            case IDC_AGENT when code == Native.CBN_SELCHANGE:
                UpdateAgentTip();
                return true;

            case IDC_REFRESH when code == 0:
                // Drop the signature so the rescan rebuilds even when nothing changed.
                _windowSignature = "";
                RefreshRequested?.Invoke();
                return true;

            case IDM_REVOKE_SELECTED:
                RevokeSelectedGrants();
                return true;

            case IDM_REVOKE_ALL:
                RevokeAll();
                StatusChanged?.Invoke(Strings.T("perm.status.revoked_all"));
                return true;
        }

        return false;
    }

    /// <summary>
    /// Returns the value the owner should hand back to comctl32. Only header custom
    /// draw needs a real result (CDRF_*); everything else returns zero.
    /// </summary>
    public IntPtr HandleNotify(IntPtr lParam)
    {
        var hdr = Marshal.PtrToStructure<Native.NMHDR>(lParam);

        if (_header == IntPtr.Zero)
        {
            EnsureHeader();
        }

        if (hdr.hwndFrom == _list && hdr.code == Native.LVN_COLUMNCLICK)
        {
            var nv = Marshal.PtrToStructure<Native.NMLISTVIEW>(lParam);

            if (nv.iSubItem == COL_CHECK)
            {
                ToggleSelectAll();
            }
            else
            {
                SortByColumn(nv.iSubItem);
            }

            return IntPtr.Zero;
        }

        if (hdr.hwndFrom == _list && hdr.code == Native.LVN_ITEMCHANGED)
        {
            if (!_refilling)
            {
                var nv = Marshal.PtrToStructure<Native.NMLISTVIEW>(lParam);
                const uint stateMask = (uint)Native.LVIS_STATEIMAGEMASK;

                if ((nv.uChanged & Native.LVIF_STATE) != 0 && ((nv.uNewState ^ nv.uOldState) & stateMask) != 0)
                {
                    SyncCheckedFromList();
                    UpdateSelectAllHeader();
                }
            }

            return IntPtr.Zero;
        }

        if (hdr.hwndFrom != _grantList)
        {
            return IntPtr.Zero;
        }

        switch (hdr.code)
        {
            case Native.LVN_COLUMNCLICK:
            {
                var nv = Marshal.PtrToStructure<Native.NMLISTVIEW>(lParam);
                SortGrantByColumn(nv.iSubItem);
                return IntPtr.Zero;
            }

            case Native.NM_RCLICK:
            {
                var nv = Marshal.PtrToStructure<Native.NMLISTVIEW>(lParam);
                ShowGrantContextMenu(nv.iItem);
                return IntPtr.Zero;
            }

            case Native.LVN_KEYDOWN:
            {
                var kd = Marshal.PtrToStructure<Native.NMLVKEYDOWN>(lParam);

                if (kd.wVKey == Native.VK_DELETE)
                {
                    RevokeSelectedGrants();
                }

                return IntPtr.Zero;
            }
        }

        return IntPtr.Zero;
    }

    /// <summary>Right-click menu for the granted table: revoke the selected rows, or all of them.</summary>
    private void ShowGrantContextMenu(int item)
    {
        // Explorer behaviour: right-clicking a row that is not part of the current
        // selection selects it exclusively first, so the menu acts on what was clicked.
        if (item >= 0 && !IsGrantSelected(item))
        {
            SelectOnlyGrant(item);
        }

        IntPtr menu = Native.CreatePopupMenu();

        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int selected = SelectedGrantCount();

            string revokeText = selected <= 1
                ? Strings.T("perm.menu.revoke_this")
                : Strings.P("perm.menu.revoke_count", selected, selected);
            uint flags = Native.MF_STRING | (selected == 0 ? Native.MF_GRAYED : 0);
            Native.AppendMenuW(menu, flags, (IntPtr)IDM_REVOKE_SELECTED, revokeText);

            Native.AppendMenuW(menu, Native.MF_SEPARATOR, IntPtr.Zero, null);

            uint allFlags = Native.MF_STRING | (_grants.Count == 0 ? Native.MF_GRAYED : 0);
            Native.AppendMenuW(menu, allFlags, (IntPtr)IDM_REVOKE_ALL, Strings.T("perm.menu.revoke_all"));

            Native.GetCursorPos(out var pt);

            Native.SetForegroundWindow(_owner);

            Native.TrackPopupMenuEx(menu,
                Native.TPM_LEFTALIGN | Native.TPM_TOPALIGN | Native.TPM_RIGHTBUTTON,
                pt.X, pt.Y, _owner, IntPtr.Zero);

            Native.PostMessageW(_owner, 0x0000 /*WM_NULL*/, IntPtr.Zero, IntPtr.Zero);
            Native.ReleaseCapture();
        }
        finally
        {
            Native.DestroyMenu(menu);
        }
    }

    private bool IsGrantSelected(int item)
        => ((uint)Native.SendMessageW(_grantList, Native.LVM_GETITEMSTATE,
                (IntPtr)item, (IntPtr)Native.LVIS_SELECTED).ToInt64() & Native.LVIS_SELECTED) != 0;

    private int SelectedGrantCount()
        => (int)Native.SendMessageW(_grantList, Native.LVM_GETSELECTEDCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt64();

    private void SelectOnlyGrant(int item)
    {
        var clear = new Native.LVITEM { state = 0, stateMask = Native.LVIS_SELECTED };
        Native.SendMessageW(_grantList, Native.LVM_SETITEMSTATE, (IntPtr)(-1), (IntPtr)(&clear));

        var select = new Native.LVITEM { state = Native.LVIS_SELECTED, stateMask = Native.LVIS_SELECTED };
        Native.SendMessageW(_grantList, Native.LVM_SETITEMSTATE, (IntPtr)item, (IntPtr)(&select));
    }

    /// <summary>Removes the selected granted rows. Row order matches <see cref="_grants"/> order.</summary>
    private void RevokeSelectedGrants()
    {
        var rows = new List<int>();
        int index = -1;

        while ((index = (int)Native.SendMessageW(_grantList, Native.LVM_GETNEXTITEM,
                   (IntPtr)index, (IntPtr)Native.LVNI_SELECTED).ToInt64()) >= 0)
        {
            rows.Add(index);
        }

        if (rows.Count == 0)
        {
            StatusChanged?.Invoke(Strings.T("perm.status.no_window"));
            return;
        }

        // Delete from the bottom up so the earlier indices stay valid.
        rows.Sort();
        var affected = new List<string>();

        for (int i = rows.Count - 1; i >= 0; i--)
        {
            int row = rows[i];

            if (row < 0 || row >= _grants.Count)
            {
                continue;
            }

            affected.Add(_grants[row].Who);
            _grants.RemoveAt(row);
        }

        // A window stays "granted" only while at least one agent still holds it.
        foreach (string who in affected)
        {
            if (_grants.Exists(g => g.Who == who))
            {
                continue;
            }

            WindowRow? row = _rows.Find(r => r.Title == who);

            if (row is not null)
            {
                row.Granted = false;
            }
        }

        RefillWallet();
        RefillList();
        SyncPolicy();
        StatusChanged?.Invoke(Strings.P("perm.status.revoked", affected.Count, affected.Count));
    }
}
