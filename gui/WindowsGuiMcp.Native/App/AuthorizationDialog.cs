using System.Runtime.InteropServices;

namespace WindowsGuiMcp.Native;

/// <summary>Content and result of one authorization prompt.</summary>
internal sealed class AskPromptData
{
    /// <summary>Display name of the agent that is asking.</summary>
    public string Agent = "";

    /// <summary>Exact window title the request applies to.</summary>
    public string Window = "";

    /// <summary>MCP tool that triggered the request.</summary>
    public string Tool = "";

    /// <summary>Localized capability label, e.g. the read/control text.</summary>
    public string Caps = "";

    /// <summary>Index into the duration list that should be preselected.</summary>
    public int DefaultTtlIndex;

    /// <summary>Index the user ended up with; -1 when the dialog was dismissed.</summary>
    public int SelectedTtlIndex = -1;
}

/// <summary>
/// The authorization prompt. A plain MessageBox cannot host a combo box, so the dialog is
/// built at runtime from an in-memory DLGTEMPLATE. Every control is a stock Win32 class
/// (STATIC / COMBOBOX / BUTTON) — nothing is owner-drawn.
/// </summary>
internal static class AuthorizationDialog
{
    private const int IdBody = 1000;
    private const int IdCaps = 1001;
    private const int IdTtlLabel = 1002;
    private const int IdTtl = 1003;
    private const int IdQuestion = 1004;
    private const int IdIcon = 1005;
    private const int IdAllow = 1;   // IDOK  — Enter
    private const int IdDeny = 2;    // IDCANCEL — Esc

    // Dialog styles: modal frame, centred, with the font taken from the template so
    // Windows scales every DLU with the user's DPI.
    private const uint DS_SETFONT = 0x00000040;
    private const uint DS_CENTER = 0x00000800;
    private const uint WindowStyle = Native.WS_POPUP | Native.WS_CAPTION | Native.WS_SYSMENU;
    private const uint DialogStyle = DS_SETFONT | DS_CENTER | WindowStyle;
    private const uint DialogExStyle = Native.WS_EX_DLGMODALFRAME;

    private const uint WS_CHILD_VISIBLE = Native.WS_CHILD | Native.WS_VISIBLE;
    private const uint StaticStyle = WS_CHILD_VISIBLE | 0x00000000;              // SS_LEFT
    private const uint ButtonStyle = WS_CHILD_VISIBLE | Native.WS_TABSTOP | 0x00000000;
    private const uint DefaultButtonStyle = WS_CHILD_VISIBLE | Native.WS_TABSTOP | 0x00000001; // BS_DEFPUSHBUTTON
    private const uint ComboStyle = WS_CHILD_VISIBLE | Native.WS_TABSTOP |
                                    Native.WS_VSCROLL | 0x00000003;              // CBS_DROPDOWNLIST

    // Template geometry in dialog units. The real layout is recomputed in pixels once
    // the dialog exists (see Relayout), so these only need to be big enough.
    private const short TemplateWidth = 300;
    private const short TemplateHeight = 170;

    private static readonly string[] TtlLabels = PermissionsPage.TtlLabels;
    private static readonly int[] TtlMinutes = PermissionsPage.TtlValues;

    private static readonly Native.DlgProcDelegate Proc = DialogProc;

    /// <summary>
    /// Handle of the prompt currently on screen, or 0. The timeout uses it because
    /// GetLastActivePopup cannot find a popup whose owner is hidden in the tray.
    /// </summary>
    public static IntPtr Active { get; private set; }

    /// <summary>
    /// Shows the prompt. Returns 1 for allow, 2 for an explicit refusal and 0 when the
    /// dialog was closed without an answer.
    /// </summary>
    public static int Show(IntPtr owner, AskPromptData data)
    {
        IntPtr template = BuildTemplate(Strings.T("perm.ask.title"));

        if (template == IntPtr.Zero)
        {
            return 0;
        }

        GCHandle handle = GCHandle.Alloc(data);

        try
        {
            IntPtr result = Native.DialogBoxIndirectParamW(
                Native.GetModuleHandleW(null), template, owner, Proc, GCHandle.ToIntPtr(handle));

            return (int)result.ToInt64();
        }
        finally
        {
            Active = IntPtr.Zero;
            handle.Free();
            Marshal.FreeHGlobal(template);
        }
    }

    // ------------------------------------------------------------------ template
    private static IntPtr BuildTemplate(string title)
    {
        var buffer = new List<byte>();

        void U16(int value)
        {
            buffer.Add((byte)(value & 0xFF));
            buffer.Add((byte)((value >> 8) & 0xFF));
        }

        void U32(uint value)
        {
            U16((int)(value & 0xFFFF));
            U16((int)((value >> 16) & 0xFFFF));
        }

        void Text(string value)
        {
            foreach (char c in value)
            {
                U16(c);
            }

            U16(0);
        }

        void Align()
        {
            while (buffer.Count % 4 != 0)
            {
                buffer.Add(0);
            }
        }

        // ---- DLGTEMPLATEEX header
        U16(1);              // dlgVer
        U16(0xFFFF);         // signature
        U32(0);              // helpID
        U32(DialogExStyle);  // exStyle
        U32(DialogStyle);
        U16(8);              // cDlgItems — must match the Item() calls below exactly
        U16(0);              // x
        U16(0);              // y
        U16(TemplateWidth);
        U16(TemplateHeight);
        U16(0);              // menu
        U16(0);              // windowClass
        Text(title);
        U16(9);              // point size
        Text("Microsoft YaHei UI");

        void Item(short classAtom, uint style, short x, short y, short cx, short cy, int id, string text)
        {
            Align();
            U32(0);                 // helpID
            U32(0);                 // exStyle
            U32(style);
            U16(x);
            U16(y);
            U16(cx);
            U16(cy);
            U32((uint)id);
            U16(0xFFFF);            // ordinal class follows
            U16(classAtom);
            Text(text);
            U16(0);                 // extraCount
        }

        const short clsButton = 0x0080;
        const short clsStatic = 0x0082;
        const short clsCombo = 0x0085;

        Item(clsStatic, StaticStyle | Native.SS_ICON | Native.SS_CENTERIMAGE, 10, 7, 20, 20, IdIcon, "");
        Item(clsStatic, StaticStyle, 10, 7, 280, 60, IdBody, "");
        Item(clsStatic, StaticStyle, 10, 70, 280, 10, IdCaps, "");
        Item(clsStatic, StaticStyle, 10, 86, 40, 10, IdTtlLabel, "");
        Item(clsCombo, ComboStyle, 52, 84, 110, 90, IdTtl, "");
        Item(clsStatic, StaticStyle, 10, 102, 280, 10, IdQuestion, "");
        Item(clsButton, ButtonStyle, 148, 120, 66, 15, IdDeny, "");
        Item(clsButton, DefaultButtonStyle, 220, 120, 70, 15, IdAllow, "");

        Align();

        IntPtr memory = Marshal.AllocHGlobal(buffer.Count);
        Marshal.Copy(buffer.ToArray(), 0, memory, buffer.Count);
        return memory;
    }

    // ------------------------------------------------------------------ dialog proc
    private static IntPtr DialogProc(IntPtr hDlg, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case Native.WM_INITDIALOG:
            {
                AskPromptData? data = GCHandle.FromIntPtr(lParam).Target as AskPromptData;

                if (data is null)
                {
                    return IntPtr.Zero;
                }

                // Stash the init pointer so WM_COMMAND can read the answer back into it.
                Native.SetWindowLongPtrW(hDlg, Native.GWLP_USER, lParam);

                Active = hDlg;

                Native.SetDlgItemTextW(hDlg, IdBody, Strings.F("perm.ask.body", data.Agent, data.Window, data.Tool));
                Native.SetDlgItemTextW(hDlg, IdCaps, Strings.F("perm.ask.caps", data.Caps));
                Native.SetDlgItemTextW(hDlg, IdTtlLabel, Strings.T("perm.ask.ttl"));
                Native.SetDlgItemTextW(hDlg, IdQuestion, Strings.T("perm.ask.question"));
                Native.SetDlgItemTextW(hDlg, IdDeny, Strings.T("perm.ask.deny"));
                Native.SetDlgItemTextW(hDlg, IdAllow, Strings.T("perm.ask.allow"));

                for (int i = 0; i < TtlLabels.Length; i++)
                {
                    Native.SendDlgItemMessageW(hDlg, IdTtl, Native.CB_ADDSTRING, IntPtr.Zero, TtlLabels[i]);
                }

                int preset = Math.Clamp(data.DefaultTtlIndex, 0, Math.Max(0, TtlLabels.Length - 1));
                Native.SendDlgItemMessageW(hDlg, IdTtl, Native.CB_SETCURSEL, (IntPtr)preset, null);

                Relayout(hDlg);

                // Bring the prompt forward by itself: its owner may well be hidden in the
                // tray, and Windows refuses a plain SetForegroundWindow from a background
                // process. A topmost round-trip lifts it above everything without leaving
                // the dialog permanently pinned on top.
                Native.SetWindowPos(hDlg, Native.HwndTopMost, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                Native.SetWindowPos(hDlg, Native.HwndNotTopMost, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE);
                Native.SetForegroundWindow(hDlg);

                return (IntPtr)1;
            }

            case Native.WM_COMMAND:
            {
                int id = (int)(wParam.ToInt64() & 0xFFFF);

                if (id != IdAllow && id != IdDeny)
                {
                    break;
                }

                IntPtr handle = Native.GetWindowLongPtrW(hDlg, Native.GWLP_USER);

                if (handle != IntPtr.Zero && GCHandle.FromIntPtr(handle).Target is AskPromptData data)
                {
                    data.SelectedTtlIndex = id == IdAllow
                        ? (int)Native.SendDlgItemMessageW(hDlg, IdTtl, Native.CB_GETCURSEL, IntPtr.Zero, null).ToInt64()
                        : -1;
                }

                Native.EndDialog(hDlg, (IntPtr)(id == IdAllow ? 1 : 2));
                return (IntPtr)1;
            }

            // The prompt timed out (or the user hit X); that is not a refusal.
            case Native.WM_CLOSE:
                Native.EndDialog(hDlg, IntPtr.Zero);
                return (IntPtr)1;
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Re-lays the dialog in pixels: the template cannot know how wide the agent name or
    /// window title will be, and a STATIC does not grow on its own.
    /// </summary>
    private static void Relayout(IntPtr hDlg)
    {
        int margin = Ui.S(14);
        int gap = Ui.S(8);

        IntPtr icon = Native.GetDlgItem(hDlg, IdIcon);
        IntPtr body = Native.GetDlgItem(hDlg, IdBody);
        IntPtr caps = Native.GetDlgItem(hDlg, IdCaps);
        IntPtr ttlLabel = Native.GetDlgItem(hDlg, IdTtlLabel);
        IntPtr ttl = Native.GetDlgItem(hDlg, IdTtl);
        IntPtr question = Native.GetDlgItem(hDlg, IdQuestion);
        IntPtr allow = Native.GetDlgItem(hDlg, IdAllow);
        IntPtr deny = Native.GetDlgItem(hDlg, IdDeny);

        // Apply the app font before measuring: the ideal button size depends on it.
        foreach (IntPtr control in new[] { body, caps, ttlLabel, ttl, question, allow, deny })
        {
            Ui.ApplyFont(control);
        }

        string bodyText = ReadText(body);
        string capsText = ReadText(caps);

        int iconSize = Native.GetSystemMetricsForDpi((int)Native.SM_CXICON, Ui.Dpi);
        int textX = margin + iconSize + gap;

        // Wide enough for the longest single line, but never wider than most of the screen.
        int maxLine = Math.Max(Ui.TextWidth(bodyText), Ui.TextWidth(capsText));
        int screen = Native.GetSystemMetricsForDpi((int)Native.SM_CXSCREEN, Ui.Dpi);
        int width = Math.Clamp(textX + maxLine + margin, Ui.S(420), Math.Max(Ui.S(420), screen * 3 / 4));

        int textWidth = width - margin - textX;

        // STATIC wraps at the given width, so measure with the real wrap box.
        int bodyHeight = MeasureWrapped(body, bodyText, textWidth);
        int capsHeight = MeasureWrapped(caps, capsText, textWidth);

        // Native button metrics, i.e. exactly what MessageBox would have used.
        var allowSize = IdealSize(allow);
        var denySize = IdealSize(deny);

        // BCM_GETIDEALSIZE has no minimum: a message box button is wider and taller than
        // the bare text fit, so keep the classic 50x14 dialog-unit proportions as a floor.
        int buttonH = Math.Max(Math.Max(allowSize.cy, denySize.cy), Ui.S(23));
        allowSize.cx = Math.Max(allowSize.cx, Ui.S(78));
        denySize.cx = Math.Max(denySize.cx, Ui.S(78));
        int rowH = buttonH;

        int y = margin;

        Native.MoveWindow(body, textX, y, textWidth, bodyHeight, true);
        y += bodyHeight + gap;

        Native.MoveWindow(caps, textX, y, textWidth, capsHeight, true);
        y += capsHeight + gap;

        int labelW = Ui.TextWidth(Strings.T("perm.ask.ttl")) + Ui.S(8);
        int comboW = Math.Max(Ui.S(160), TtlComboWidth());

        Native.MoveWindow(ttlLabel, textX, y + (rowH - Ui.TextHeight) / 2, labelW, Ui.TextHeight, true);
        Native.MoveWindow(ttl, textX + labelW, y, comboW, rowH + Ui.S(200), true);
        y += rowH + gap;

        Native.MoveWindow(question, textX, y, textWidth, Ui.TextHeight, true);

        Native.MoveWindow(icon, margin, margin, iconSize, iconSize, true);

        y += Ui.TextHeight + gap;

        Native.MoveWindow(deny, width - margin - denySize.cx, y, denySize.cx, rowH, true);
        Native.MoveWindow(allow, width - margin - denySize.cx - gap - allowSize.cx, y, allowSize.cx, rowH, true);
        y += rowH + margin;

        // Icon last: the button has its final size, and the dialog is about to be shown.
        IntPtr questionIcon;

        if (Native.LoadIconWithScaleDown(IntPtr.Zero, (IntPtr)Native.IDI_QUESTION, iconSize, iconSize,
                out questionIcon) != 0 || questionIcon == IntPtr.Zero)
        {
            questionIcon = Native.LoadImageW(IntPtr.Zero, (IntPtr)Native.IDI_QUESTION, Native.IMAGE_ICON,
                iconSize, iconSize, Native.LR_SHARED);
        }

        Native.SendMessageW(icon, Native.STM_SETICON, questionIcon, IntPtr.Zero);
        Native.InvalidateRect(icon, IntPtr.Zero, true);

        // y is measured in client coordinates; the frame has to be added on top or the
        // buttons end up clipped by the caption bar.
        var frame = new Native.RECT { Left = 0, Top = 0, Right = width, Bottom = y };
        Native.AdjustWindowRectExForDpi(ref frame, WindowStyle, false, DialogExStyle, Ui.Dpi);

        Native.SetWindowPos(hDlg, IntPtr.Zero, 0, 0, frame.Width, frame.Height,
            Native.SWP_NOMOVE | Native.SWP_NOZORDER);

        // DS_CENTER only centres the template size; resizing afterwards would leave the
        // dialog hanging off the right edge, so it is re-centred here.
        CenterOnWorkArea(hDlg, frame.Width, frame.Height);
    }

    private static void CenterOnWorkArea(IntPtr hDlg, int width, int height)
    {
        IntPtr monitor = IntPtr.Zero;
        IntPtr owner = Native.GetWindow(hDlg, Native.GW_OWNER);

        if (owner != IntPtr.Zero && !Native.IsWindowVisible(owner))
        {
            // Tray mode: the hidden main window keeps whatever monitor it was last on, which
            // is often not the one the user is looking at, so the prompt could open on a
            // screen nobody sees. The mouse pointer is the better guess.
            if (Native.GetCursorPos(out Native.POINT cursor))
            {
                monitor = Native.MonitorFromPoint(cursor, Native.MONITOR_DEFAULTTOPRIMARY);
            }
        }

        if (monitor == IntPtr.Zero)
        {
            monitor = Native.MonitorFromWindow(hDlg, Native.MONITOR_DEFAULTTONEAREST);
        }

        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };

        if (!Native.GetMonitorInfoW(monitor, ref info))
        {
            return;
        }

        var work = info.rcWork;
        int x = work.Left + Math.Max(0, (work.Width - width) / 2);
        int y = work.Top + Math.Max(0, (work.Height - height) / 2);

        Native.SetWindowPos(hDlg, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER);
    }

    /// <summary>Size a button asks for at the current font — the same metric MessageBox uses.</summary>
    private static Native.SIZE IdealSize(IntPtr button)
    {
        var size = new Native.SIZE();
        Native.SendMessageW(button, Native.BCM_GETIDEALSIZE, IntPtr.Zero, ref size);

        if (size.cx <= 0)
        {
            size.cx = Ui.S(96);
        }

        if (size.cy <= 0)
        {
            size.cy = Ui.ControlHeight;
        }

        return size;
    }

    private static int TtlComboWidth()
    {
        int widest = 0;

        foreach (string label in TtlLabels)
        {
            widest = Math.Max(widest, Ui.TextWidth(label));
        }

        return widest + Ui.S(44);
    }

    private static string ReadText(IntPtr control)
    {
        if (control == IntPtr.Zero)
        {
            return "";
        }

        int length = Native.GetWindowTextLengthW(control);

        if (length <= 0)
        {
            return "";
        }

        var buffer = new char[length + 1];
        int copied = Native.GetWindowTextW(control, buffer, buffer.Length);
        return copied > 0 ? new string(buffer, 0, copied) : "";
    }

    /// <summary>Height a STATIC needs when its text is wrapped to <paramref name="width"/>.</summary>
    private static int MeasureWrapped(IntPtr control, string text, int width)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Ui.TextHeight;
        }

        IntPtr dc = Native.GetDC(control);

        if (dc == IntPtr.Zero)
        {
            return Ui.TextHeight * 3;
        }

        try
        {
            IntPtr old = Native.SelectObject(dc, Ui.Font);
            var rect = new Native.RECT { Left = 0, Top = 0, Right = width, Bottom = 0 };
            Native.DrawTextW(dc, text, text.Length, ref rect, Native.DT_CALCRECT | Native.DT_WORDBREAK);
            Native.SelectObject(dc, old);
            return Math.Max(rect.Height, Ui.TextHeight);
        }
        finally
        {
            Native.ReleaseDC(control, dc);
        }
    }

    /// <summary>Keeps the TTL minutes for an index; used by the caller to record the grant.</summary>
    public static int MinutesFor(int index)
        => index >= 0 && index < TtlMinutes.Length ? TtlMinutes[index] : TtlMinutes[0];
}
