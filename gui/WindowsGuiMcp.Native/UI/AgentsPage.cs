using System.Runtime.InteropServices;

namespace WindowsGuiMcp.Native;

/// <summary>
/// Sessions tab: the lookup table between an agent's display name, its workspace path and its
/// session id.
///
/// The GUI keys every grant by session id — that is the only stable identity, because one
/// workspace may run several sessions — but a human recognises the workspace path. This
/// page is where the two are tied together, so the opaque id in the activity log can be resolved.
/// </summary>
internal sealed unsafe class AgentsPage
{
    // Control / command ids live in their own range: 2001-2003 collided with FooterBar's
    // quit command (2001) and PermissionsPage's revoke-selected (2002), which silently
    // ate the rename command.
    private const int IDC_AGENT_LIST = 2101;    private const int IDM_RENAME = 2102;
    private const int IDC_AGENT_INFO = 2103;

    private static string[] Headers =>
    [
        Strings.T("agents.col.name"),
        Strings.T("agents.col.path"),
        Strings.T("agents.col.sid"),
        Strings.T("agents.col.pid"),
    ];

    /// <summary>Shown until a server reports its client name in the MCP handshake.</summary>
    internal const string FallbackHarness = "MCP Server";

    private sealed class AgentRow
    {
        public string Name = "";

        /// <summary>Last name this row was given automatically. A row whose Name differs
        /// has been renamed by the user and must keep that name.</summary>
        public string AutoName = "";

        public string Path = "";
        public string Sid = "";
        public int Pid;
    }

    private readonly List<AgentRow> _rows = new();
    private readonly List<IntPtr> _controls = new();
    private readonly Dictionary<IntPtr, IntPtr> _groupOldProcs = new();

    private IntPtr _owner;
    private IntPtr _group;
    private IntPtr _list;
    private IntPtr _oldListProc;
    private IntPtr _info;
    private IntPtr _infoFont;
    private IntPtr _infoTip;
    private IntPtr _infoTipText;
    private static IntPtr _infoOldProc;

    // Where the last left click landed. With LVS_EX_FULLROWSELECT comctl32 treats the
    // whole row as the label hit area, so the click position is the only way to tell
    // "clicked the name" from "clicked somewhere else in the row".
    private bool _blockEdit;

    private int _pendingEditItem = -1;
    private string? _pendingEditText;

    private int _sortColumn = -1;
    private bool _sortAscending = true;

    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_KEYDOWN = 0x0100;

    /// <summary>Raised after a rename is accepted: (session id, new display name).</summary>
    public event Action<string, string>? NameChanged;

    /// <summary>Posted to the owner to re-open a rejected edit (see HandleNotify).</summary>
    public const uint WmReopenEdit = Native.WM_APP + 40;

    /// <summary>Re-opens the in-place editor on the given row.</summary>
    public void ReopenEdit(int index)
    {
        if (index < 0 || index >= _rows.Count)
        {
            return;
        }

        Native.SetFocus(_list);
        Native.SendMessageW(_list, Native.LVM_EDITLABELW, (IntPtr)index, IntPtr.Zero);
    }

    // ------------------------------------------------------------------ creation
    public void Create(IntPtr owner, IntPtr hInstance)
    {
        _owner = owner;
        _current = this;

        _group = CreateGroup(hInstance, Strings.T("agents.group.active"));
        // LVS_EDITLABELS gives Explorer-style renaming for free: F2, or a second click
        // on an already-selected first-column label, opens comctl32's edit box.
        _list = CreateChild(hInstance, "SysListView32", null,
            Native.LVS_REPORT | Native.LVS_SHOWSELALWAYS | Native.LVS_EDITLABELS,
            IDC_AGENT_LIST, Native.WS_EX_CLIENTEDGE);

        long exStyle = Native.LVS_EX_FULLROWSELECT | Native.LVS_EX_DOUBLEBUFFER;
        Native.SendMessageW(_list, Native.LVM_SETEXTENDEDLISTVIEWSTYLE, (IntPtr)exStyle, (IntPtr)exStyle);

        // Subclass so we can remember where each click landed (see HandleNotify).
        IntPtr oldProc = Native.SetWindowLongPtrW(_list, Native.GWLP_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(ListProcRef));

        if (oldProc != IntPtr.Zero)
        {
            _oldListProc = oldProc;
        }

        for (int i = 0; i < Headers.Length; i++)
        {
            AddColumn(_list, i, Headers[i], Ui.S(160),
                i == 3 ? Native.LVCFMT_RIGHT : Native.LVCFMT_LEFT);
        }

        Refill();
        CreateInfo(hInstance);
    }

    /// <summary>
/// A small grey outline ⓘ beside the connected-agent caption, drawn from Segoe Fluent
/// Icons and riding the group frame the same way as the granted one. The trailing
    /// ideographic spaces in the caption already cleared the frame there, so the glyph
    /// only has to sit on the text baseline.
    /// </summary>
    private void CreateInfo(IntPtr hInstance)
    {
        int size = Ui.FontHeight;

        _info = Native.CreateWindowExW(0, "STATIC", null,
            Native.WS_CHILD | Native.WS_VISIBLE | 0x00000100 /*SS_NOTIFY*/,
            0, 0, size, size, _owner, (IntPtr)IDC_AGENT_INFO, hInstance, IntPtr.Zero);

        _controls.Add(_info);

        _infoOldProc = Native.SetWindowLongPtrW(_info, Native.GWLP_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(InfoProcRef));

        _infoFont = Native.CreateFontW(-Ui.FontHeight, 0, 0, 0, 400, 0, 0, 0,
            Native.DEFAULT_CHARSET, 0, 0, 0, 0, "Segoe Fluent Icons");

        _infoTip = Native.CreateWindowExW(0, "tooltips_class32", null,
            Native.WS_POPUP | Native.TTS_ALWAYSTIP | Native.TTS_NOPREFIX,
            0, 0, 0, 0, _owner, IntPtr.Zero, hInstance, IntPtr.Zero);

        // The tooltip holds this pointer for as long as it lives, so it stays allocated.
        _infoTipText = Marshal.StringToHGlobalUni(Strings.T("agents.tip.rename"));

        var ti = new Native.TOOLINFO
        {
            cbSize = (uint)Marshal.SizeOf<Native.TOOLINFO>(),
            uFlags = Native.TTF_IDISHWND | Native.TTF_SUBCLASS,
            hwnd = _info,
            uId = _info,
            lpszText = _infoTipText,
        };

        Native.SendMessageW(_infoTip, Native.TTM_ADDTOOLW, IntPtr.Zero, ref ti);
        Native.SendMessageW(_infoTip, Native.TTM_SETMAXTIPWIDTH, IntPtr.Zero, (IntPtr)Ui.S(320));
    }

    private static readonly WndProcDelegate InfoProcRef = InfoProc;

    /// <summary>Paints the ⓘ glyph and relays the icon's mouse messages to its tooltip.</summary>
    private static IntPtr InfoProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        const uint WM_MOUSEMOVE = 0x0200;
        const uint WM_LBUTTONDOWN = 0x0201;
        const uint WM_LBUTTONUP = 0x0202;

        AgentsPage? self = _current;

        if (msg == Native.WM_PAINT && self is not null)
        {
            IntPtr hdc = Native.BeginPaint(hWnd, out var ps);

            if (hdc != IntPtr.Zero)
            {
                Native.GetClientRect(hWnd, out var rc);
                Native.FillRect(hdc, ref rc, (IntPtr)(Native.COLOR_WINDOW + 1));
                Native.SetBkMode(hdc, Native.TRANSPARENT);
                Native.SetTextColor(hdc, Native.GetSysColor(Native.COLOR_GRAYTEXT));

                IntPtr oldFont = self._infoFont != IntPtr.Zero
                    ? Native.SelectObject(hdc, self._infoFont)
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

        if (self is not null && self._infoTip != IntPtr.Zero &&
            (msg == WM_MOUSEMOVE || msg == WM_LBUTTONDOWN || msg == WM_LBUTTONUP))
        {
            var m = new Native.MSG { hwnd = hWnd, message = msg, wParam = wParam, lParam = lParam };
            Native.SendMessageW(self._infoTip, Native.TTM_RELAYEVENT, IntPtr.Zero, ref m);
        }

        return _infoOldProc != IntPtr.Zero
            ? Native.CallWindowProcW(_infoOldProc, hWnd, msg, wParam, lParam)
            : Native.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    /// <summary>
    /// Replaces the table with the live session list. Renames the user already made are
    /// kept: they are matched by session id, the only stable identity.
    /// Returns true when the set of sessions changed (callers re-run layout for that).
    /// </summary>
    public bool SetSessions(List<GuiBridge.SessionInfo> sessions)
    {
        var previous = new Dictionary<string, (string Name, string AutoName)>(StringComparer.Ordinal);

        foreach (AgentRow row in _rows)
        {
            previous[row.Sid] = (row.Name, row.AutoName);
        }

        var next = new List<AgentRow>(sessions.Count);

        foreach (GuiBridge.SessionInfo session in sessions)
        {
            string path = session.Workspace.Length > 0 ? session.Workspace : "unknown";
            string harness = session.Harness.Length > 0 ? session.Harness : FallbackHarness;
            string auto = DefaultName(path, harness);
            string name = auto;

            // A server reports its real workspace only after the MCP handshake, so the
            // automatic name can change after the row appeared. A name the user typed
            // must survive that; an automatic one must not.
            if (previous.TryGetValue(session.Sid, out var kept) && kept.Name != kept.AutoName)
            {
                name = kept.Name;
            }

            next.Add(new AgentRow
            {
                Name = name,
                AutoName = auto,
                Path = path,
                Sid = session.Sid,
                Pid = session.Pid,
            });
        }

        bool changed = !_rows.Select(r => r.Sid).SequenceEqual(next.Select(r => r.Sid));

        _rows.Clear();
        _rows.AddRange(next);
        ApplySort();
        Refill();

        return changed;
    }

    /// <summary>Header click: sort by that column, toggling direction on repeats.</summary>
    private void SortByColumn(int column)
    {
        if (column < 0 || column >= Headers.Length)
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

        ApplySort();
        Refill();
    }

    /// <summary>
    /// Re-applies the current sort without changing its direction — used after the session
    /// list is rebuilt, which would otherwise fall back to the order the servers reported.
    /// </summary>
    private void ApplySort()
    {
        if (_sortColumn < 0)
        {
            return;
        }

        Comparison<AgentRow> cmp = _sortColumn switch
        {
            1 => (a, b) => Native.CompareText(a.Path, b.Path),
            2 => (a, b) => Native.CompareText(a.Sid, b.Sid),
            3 => (a, b) => a.Pid.CompareTo(b.Pid),
            _ => (a, b) => Native.CompareText(a.Name, b.Name),
        };

        _rows.Sort(_sortAscending ? cmp : (a, b) => cmp(b, a));
        UpdateSortIndicator(_list, _sortColumn, _sortAscending);
    }

    /// <summary>
    /// Puts the little triangle on the active header. Comctl32 v6 draws it from
    /// HDI_FORMAT bits; the flags have to be cleared on every other column or the old
    /// arrow stays behind.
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

    /// <summary>
    /// Display name the user gave a session, so the permissions tab can label grants the same way.
    /// Empty when the session is unknown (the caller then falls back to the workspace).
    /// </summary>
    public string DisplayNameFor(string sid)
    {
        foreach (AgentRow row in _rows)
        {
            if (string.Equals(row.Sid, sid, StringComparison.Ordinal))
            {
                return row.Name;
            }
        }

        return "";
    }

    /// <summary>
    /// Default display name: "&lt;last folder of the path&gt; - &lt;harness name&gt;".
    /// The full path is in its own column, so the folder is enough to tell two agents
    /// apart; the harness part answers "which client is this session from".
    /// </summary>
    private static string DefaultName(string path, string harness)
    {
        return BuildDefaultName(path, harness);
    }

    /// <summary>Shared with the permissions tab so both derive the same default label.</summary>
    internal static string BuildDefaultName(string path, string harness)
    {
        string trimmed = path.TrimEnd('\\', '/');
        int cut = trimmed.LastIndexOfAny(['\\', '/']);
        string folder = cut >= 0 && cut + 1 < trimmed.Length ? trimmed[(cut + 1)..] : trimmed;

        return string.IsNullOrEmpty(folder) ? harness : $"{folder} - {harness}";
    }

    private void Refill()
    {
        Native.SendMessageW(_list, Native.LVM_DELETEALLITEMS, IntPtr.Zero, IntPtr.Zero);

        for (int i = 0; i < _rows.Count; i++)
        {
            AgentRow row = _rows[i];
            InsertItem(_list, i, row.Name);
            SetItemText(_list, i, 1, row.Path);
            SetItemText(_list, i, 2, row.Sid);
            SetItemText(_list, i, 3, row.Pid.ToString());
        }
    }

    // ------------------------------------------------------------------ metrics
    private int RowsShown => Math.Max(3, _rows.Count);

    private static int RowHeight => Ui.FontHeight + Ui.S(8);

    public int PreferredHeight(int width)
    {
        _ = width;
        return Ui.S(24) + Ui.GroupContentTop + Ui.ControlHeight + RowHeight * RowsShown + Ui.GroupPad;
    }

    // ------------------------------------------------------------------ layout
    public void Layout(int left, int top, int width, int height)
    {
        _ = height;

        int pad = Ui.S(12);
        int groupW = Math.Max(Ui.S(200), width - 2 * pad);
        int groupH = PreferredHeight(width);
        int x = left + pad;
        int y = top + pad;

        Move(_group, x, y, groupW, groupH);

        var content = new Native.RECT
        {
            Left = x + Ui.GroupContentInset,
            Top = y + Ui.GroupContentTop,
            Right = x + groupW - Ui.GroupContentInset,
            Bottom = y + groupH - Ui.GroupPad,
        };

        Move(_list, content.Left, content.Top, content.Width, content.Height);

        // Caption's trailing ideographic spaces already cleared the frame here, so the
        // icon only needs to sit on the text baseline, centred in that gap.
        int capW = Ui.TextWidth(Strings.T("agents.group.active").TrimEnd('\u3000', ' '));
        int infoS = Ui.FontHeight;
        Move(_info, x + Ui.S(9) + capW + Ui.S(6), y - infoS / 2 + Ui.S(8), infoS, infoS);

        if (content.Width > 0)
        {
            SizeColumns(content.Width);
        }
    }

    private void SizeColumns(int clientW)
    {
        int colPid = Ui.TextWidth("8888888") + Ui.S(24);
        int colSid = Ui.TextWidth("88888888") + Ui.S(24);
        int rest = Math.Max(Ui.S(220), clientW - colPid - colSid - Ui.S(26));
        int colName = rest * 44 / 100;

        SetColumnWidth(_list, 0, colName);
        SetColumnWidth(_list, 1, rest - colName);
        SetColumnWidth(_list, 2, colSid);
        SetColumnWidth(_list, 3, colPid);
    }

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

    public bool HandleCommand(int id, int code)
    {
        if (id != IDM_RENAME)
        {
            return false;
        }

        int target = SelectedItem;

        if (target < 0)
        {
            // The menu can be opened on empty space, where there is nothing to rename.
            Native.MessageBoxW(_owner, Strings.T("agents.dlg.no_selection"), Strings.T("agents.dlg.rename_title"),
                Native.MB_OK | Native.MB_ICONINFORMATION);
            return true;
        }

        Native.SendMessageW(_list, Native.LVM_EDITLABELW, (IntPtr)target, IntPtr.Zero);
        return true;
    }

    private int SelectedItem
        => (int)Native.SendMessageW(_list, Native.LVM_GETNEXTITEM, (IntPtr)(-1), (IntPtr)Native.LVNI_SELECTED).ToInt64();

    /// <summary>
    /// Right-click anywhere on a row, Explorer style: the row is selected first, then a
    /// one-item menu opens. "\tF2" puts the accelerator in the right-aligned column that
    /// Win32 menus reserve for it.
    /// </summary>
    private void ShowContextMenu(int item)
    {
        // Right-clicking a row selects it exclusively first (Explorer behaviour). A click
        // on empty space opens the menu too, but leaves the selection alone — that is how
        // the "no item selected" case is reached.
        if (item >= 0 && item < _rows.Count && !IsRowSelected(item))
        {
            SelectOnly(item);
        }

        IntPtr menu = Native.CreatePopupMenu();

        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)IDM_RENAME, Strings.T("agents.menu.rename"));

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

    private bool IsRowSelected(int item)
        => ((uint)Native.SendMessageW(_list, Native.LVM_GETITEMSTATE,
                (IntPtr)item, (IntPtr)Native.LVIS_SELECTED).ToInt64() & Native.LVIS_SELECTED) != 0;

    private void SelectOnly(int item)
    {
        var clear = new Native.LVITEM { state = 0, stateMask = Native.LVIS_SELECTED };
        Native.SendMessageW(_list, Native.LVM_SETITEMSTATE, (IntPtr)(-1), (IntPtr)(&clear));

        var select = new Native.LVITEM { state = Native.LVIS_SELECTED, stateMask = Native.LVIS_SELECTED };
        Native.SendMessageW(_list, Native.LVM_SETITEMSTATE, (IntPtr)item, (IntPtr)(&select));
    }

    /// <summary>
    /// In-place rename. Only the first column carries LVS_EDITLABELS behaviour, which is
    /// exactly the display-name column; path / sid / pid stay read-only.
    /// </summary>
    public IntPtr HandleNotify(IntPtr lParam)
    {
        var hdr = Marshal.PtrToStructure<Native.NMHDR>(lParam);

        if (hdr.hwndFrom != _list)
        {
            return IntPtr.Zero;
        }

        if (hdr.code == Native.NM_RCLICK)
        {
            var nv = Marshal.PtrToStructure<Native.NMLISTVIEW>(lParam);
            ShowContextMenu(nv.iItem);
            return IntPtr.Zero;
        }

        if (hdr.code == Native.LVN_COLUMNCLICK)
        {
            var nv = Marshal.PtrToStructure<Native.NMLISTVIEW>(lParam);
            SortByColumn(nv.iSubItem);
            return IntPtr.Zero;
        }

        if (hdr.code == Native.LVN_BEGINLABELEDITW)
        {
            // LVS_EX_FULLROWSELECT makes comctl32 start editing from any point in the
            // row, so a click that landed outside the name column is rejected here.
            // _blockEdit is consumed on every attempt, so F2 (which never sets it)
            // always gets through.
            bool blocked = _blockEdit;
            _blockEdit = false;

            if (blocked)
            {
                return (IntPtr)1;
            }

            var begin = Marshal.PtrToStructure<Native.NMLVDISPINFOW>(lParam);
            RestorePendingEdit(begin.item.iItem);

            return IntPtr.Zero;
        }

        if (hdr.code != Native.LVN_ENDLABELEDITW)
        {
            return IntPtr.Zero;
        }

        var info = Marshal.PtrToStructure<Native.NMLVDISPINFOW>(lParam);
        int index = info.item.iItem;

        // pszText is null when the user pressed Esc.
        if (index < 0 || index >= _rows.Count || info.item.pszText == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        string name = (Marshal.PtrToStringUni(info.item.pszText) ?? string.Empty).Trim();

        // An empty name would leave a blank row with nothing to grab for renaming again.
        if (name.Length == 0)
        {
            return IntPtr.Zero;
        }

        if (IsDuplicateName(index, name))
        {
            Native.MessageBoxW(_owner, Strings.T("agents.dlg.duplicate"), Strings.T("agents.dlg.rename_title"),
                Native.MB_OK | Native.MB_ICONINFORMATION);

            // Re-open the editor on the same row and put the rejected text back, so the
            // user can fix it instead of retyping from scratch. The request is posted to
            // the owner: comctl32 is still tearing down this edit control while we are
            // inside LVN_ENDLABELEDIT, so re-opening from here would be ignored.
            _pendingEditItem = index;
            _pendingEditText = name;
            Native.PostMessageW(_owner, WmReopenEdit, (IntPtr)index, IntPtr.Zero);

            return IntPtr.Zero; // reject this edit
        }

        _rows[index].Name = name;
        NameChanged?.Invoke(_rows[index].Sid, name);

        return (IntPtr)1; // accept, so the control repaints the row with the new text
    }

    private bool IsDuplicateName(int index, string name)
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            if (i != index && string.Equals(_rows[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Puts the rejected text back into the freshly re-opened edit box.</summary>
    private void RestorePendingEdit(int index)
    {
        if (index != _pendingEditItem || _pendingEditText is null)
        {
            return;
        }

        IntPtr edit = (IntPtr)Native.SendMessageW(_list, Native.LVM_GETEDITCONTROL, IntPtr.Zero, IntPtr.Zero);

        if (edit != IntPtr.Zero)
        {
            Native.SetWindowTextW(edit, _pendingEditText);
            Native.SendMessageW(edit, Native.EM_SETSEL, IntPtr.Zero, (IntPtr)(-1));
        }

        _pendingEditItem = -1;
        _pendingEditText = null;
    }

    private int NameColumnWidth
        => (int)Native.SendMessageW(_list, Native.LVM_GETCOLUMNWIDTH, IntPtr.Zero, IntPtr.Zero).ToInt64();

    private static readonly WndProcDelegate ListProcRef = ListProc;
    private static AgentsPage? _current;

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static IntPtr ListProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        AgentsPage? self = _current;

        if (self is not null && msg == WM_LBUTTONDOWN)
        {
            int x = unchecked((short)(lParam.ToInt64() & 0xFFFF));
            self._blockEdit = x >= self.NameColumnWidth;
        }
        else if (self is not null && msg == WM_KEYDOWN && (int)wParam.ToInt64() == Native.VK_F2)
        {
            // Belt and braces: F2 does not always reach comctl32's own handler once the
            // list is subclassed, so start the edit ourselves.
            int item = (int)Native.SendMessageW(hWnd, Native.LVM_GETNEXTITEM, (IntPtr)(-1), (IntPtr)Native.LVNI_SELECTED).ToInt64();

            if (item >= 0)
            {
                Native.SendMessageW(hWnd, Native.LVM_EDITLABELW, (IntPtr)item, IntPtr.Zero);
                return IntPtr.Zero;
            }
        }

        return self is not null && self._oldListProc != IntPtr.Zero
            ? Native.CallWindowProcW(self._oldListProc, hWnd, msg, wParam, lParam)
            : Native.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    // ------------------------------------------------------------------ helpers
    /// <summary>Repaint is deferred to the window-level RedrawWindow so shrinking the
    /// window cannot leave stale pixels behind child controls.</summary>
    private static void Move(IntPtr h, int x, int y, int w, int hgt)
        => Native.MoveWindow(h, x, y, Math.Max(0, w), Math.Max(0, hgt), false);

    private IntPtr CreateGroup(IntPtr hInstance, string text)
    {
        IntPtr h = Native.CreateWindowExW(0, "BUTTON", text,
            Native.WS_CHILD | Native.WS_VISIBLE | Native.BS_GROUPBOX,
            0, 0, 10, 10, _owner, IntPtr.Zero, hInstance, IntPtr.Zero);

        Ui.ApplyFont(h);
        _controls.Add(h);

        // BS_GROUPBOX leaves its interior transparent; with WS_CLIPCHILDREN the parent
        // never erases behind it, so the previous page's pixels would survive.
        IntPtr old = Native.SetWindowLongPtrW(h, Native.GWLP_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(GroupBoxProcRef));

        if (old != IntPtr.Zero)
        {
            _groupOldProcs[h] = old;
        }

        return h;
    }

    private static readonly GroupWndProcDelegate GroupBoxProcRef = GroupBoxProc;

    private delegate IntPtr GroupWndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static IntPtr GroupBoxProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == Native.WM_ERASEBKGND)
        {
            Native.GetClientRect(hWnd, out var rc);
            Native.FillRect(wParam, ref rc, (IntPtr)(Native.COLOR_WINDOW + 1));
            return (IntPtr)1;
        }

        return _current is not null && _current._groupOldProcs.TryGetValue(hWnd, out IntPtr old)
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

    private static void SetColumnWidth(IntPtr list, int index, int width)
        => Native.SendMessageW(list, Native.LVM_SETCOLUMNWIDTH, (IntPtr)index, (IntPtr)Math.Max(0, width));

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
}
