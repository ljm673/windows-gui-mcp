using System.Runtime.InteropServices;

namespace WindowsGuiMcp.Native;

/// <summary>Win32 interop for a pure native (comctl32 v6) control-based UI.</summary>
internal static class Native
{
    // ---------------------------------------------------------------- window styles
    public const uint WS_CHILD = 0x40000000;
    public const uint WS_VISIBLE = 0x10000000;
    public const uint WS_CLIPSIBLINGS = 0x04000000;
    public const uint WS_TABSTOP = 0x00010000;
    public const uint WS_BORDER = 0x00800000;
    public const uint WS_CAPTION = 0x00C00000;
    public const uint WS_SYSMENU = 0x00080000;
    public const uint WS_THICKFRAME = 0x00040000;
    public const uint WS_VSCROLL = 0x00200000;
    public const uint WS_MINIMIZEBOX = 0x00020000;
    public const uint WS_MAXIMIZEBOX = 0x00010000;
    public const uint WS_OVERLAPPEDWINDOW = WS_CAPTION | WS_SYSMENU | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX;

    public const uint WS_EX_CLIENTEDGE = 0x00000200;
    public const uint WS_EX_APPWINDOW = 0x00040000;

    /// <summary>Double-buffers the window and all its children (kills erase flicker).</summary>
    public const uint WS_EX_COMPOSITED = 0x02000000;

    /// <summary>Per-window alpha (Windows 8+ supports this on child windows too).</summary>
    public const uint WS_EX_LAYERED = 0x00080000;

    public const int GWL_EXSTYLE = -20;
    public const uint LWA_ALPHA = 0x00000002;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    // ---------------------------------------------------------------- messages
    public const uint WM_SETICON = 0x0080;
    public const int ICON_SMALL = 0;
    public const int ICON_BIG = 1;

    public const uint WM_DESTROY = 0x0002;
    public const uint WM_SIZE = 0x0005;
    public const uint WM_COMMAND = 0x0111;
    public const uint WM_NOTIFY = 0x004E;
    public const uint WM_SETFONT = 0x0030;
    public const uint WM_DPICHANGED = 0x02E0;
    public const uint WM_CLOSE = 0x0010;
    public const uint WM_SYSCOMMAND = 0x0112;
    public const uint WM_LBUTTONUP = 0x0202;
    public const uint WM_CONTEXTMENU = 0x007B;
    public const uint WM_APP = 0x8000;
    public const uint WM_TRAY = WM_APP + 1;

    public const int SC_MINIMIZE = 0xF020;
    public const int SC_CLOSE = 0xF060;
    public const int SC_RESTORE = 0xF120;

    // ---------------------------------------------------------------- show / position
    public const int SW_HIDE = 0;
    public const int SW_SHOWNORMAL = 1;
    public const int SW_SHOWMINIMIZED = 2;
    public const int SW_SHOWNOACTIVATE = 4;
    public const int SW_SHOW = 5;
    public const int SW_RESTORE = 9;
    public const int SW_MINIMIZE = 6;

    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;

    public const int GWLP_WNDPROC = -4;
    public const int GWLP_USERDATA = -21;

    // ---------------------------------------------------------------- common controls
    public const uint ICC_LISTVIEW_CLASSES = 0x00000001;
    public const uint ICC_BAR_CLASSES = 0x00000004;
    public const uint ICC_STANDARD_CLASSES = 0x00004000;

    // ---------------------------------------------------------------- button styles
    public const uint BS_AUTOCHECKBOX = 0x00000003;
    public const uint BS_PUSHBUTTON = 0x00000000;
    public const uint BS_SPLITBUTTON = 0x0000000C;
    public const uint BS_DEFPUSHBUTTON = 0x00000001;
    public const uint BS_GROUPBOX = 0x00000007;
    public const uint BST_CHECKED = 0x0001;

    /// <summary>BCM_GETIDEALSIZE — ask the button how big it wants to be.</summary>
    public const uint BCM_GETIDEALSIZE = 0x1601;

    public const uint BM_SETCHECK = 0x00F1;
    public const uint BM_GETCHECK = 0x00F0;
    public const uint BM_SETSTATE = 0x00F3;

    // ---------------------------------------------------------------- combobox
    public const uint CBS_DROPDOWNLIST = 0x0003;
    public const uint CBS_HASSTRINGS = 0x0200;
    public const uint CB_ADDSTRING = 0x0143;
    public const uint CB_SETCURSEL = 0x014E;
    public const uint CB_GETCURSEL = 0x0147;
    public const uint CB_DELETESTRING = 0x0144;
    public const uint CB_INSERTSTRING = 0x014A;
    public const uint CB_RESETCONTENT = 0x014B;
    public const uint CB_GETLBTEXT = 0x0148;
    public const uint CB_SETDROPPEDWIDTH = 0x0160;
    public const uint CB_GETDROPPEDWIDTH = 0x015F;

    // ---------------------------------------------------------------- listview
    public const uint LVM_FIRST = 0x1000;
    public const uint LVM_GETITEMCOUNT = LVM_FIRST + 4;
    public const uint LVM_DELETEALLITEMS = LVM_FIRST + 9;
    public const uint LVM_GETNEXTITEM = LVM_FIRST + 12;
    public const uint LVM_EDITLABELW = LVM_FIRST + 23;
    public const uint LVM_SETITEMSTATE = LVM_FIRST + 43;
    public const uint LVM_GETITEMSTATE = LVM_FIRST + 44;
    public const uint LVM_GETSELECTEDCOUNT = LVM_FIRST + 50;
    public const uint LVM_SETEXTENDEDLISTVIEWSTYLE = LVM_FIRST + 54;
    public const uint LVM_GETEXTENDEDLISTVIEWSTYLE = LVM_FIRST + 55;
    public const uint LVM_INSERTITEMW = LVM_FIRST + 77;
    public const uint LVM_SETITEMTEXTW = LVM_FIRST + 116;
    public const uint LVM_INSERTCOLUMNW = LVM_FIRST + 97;
    public const uint LVM_SETCOLUMNWIDTH = LVM_FIRST + 30;
    public const uint LVM_GETCOLUMNWIDTH = LVM_FIRST + 29;

    public const uint LVIF_TEXT = 0x0001;
    public const uint LVIF_STATE = 0x0008;

    public const uint LVIS_FOCUSED = 0x0001;
    public const uint LVIS_SELECTED = 0x0002;
    public const int LVIS_STATEIMAGEMASK = unchecked((int)0x0000F000);

    public const uint LVNI_SELECTED = 0x0002;
    public const int LVNI_FIRST = 0;

    public const uint LVCF_FMT = 0x0001;
    public const uint LVCF_WIDTH = 0x0002;
    public const uint LVCF_TEXT = 0x0004;
    public const uint LVCF_SUBITEM = 0x0008;

    public const int LVCFMT_LEFT = 0x0000;
    public const int LVCFMT_RIGHT = 0x0001;
    public const int LVCFMT_CENTER = 0x0002;

    public const uint LVS_REPORT = 0x0001;
    public const uint LVS_SHOWSELALWAYS = 0x0008;
    public const uint LVS_EDITLABELS = 0x0200;
    public const long LVS_EX_CHECKBOXES = 0x00000004;
    public const long LVS_EX_FULLROWSELECT = 0x00000020;
    public const long LVS_EX_LABELTIP = 0x00004000;
    public const long LVS_EX_DOUBLEBUFFER = 0x00010000;

    public const uint LVM_GETHEADER = 0x1000 + 31;   // LVM_FIRST + 31
    public const uint LVM_GETIMAGELIST = 0x1000 + 2; // LVM_FIRST + 2
    public const uint LVM_GETITEMSPACING = 0x1000 + 51; // LVM_FIRST + 51
    public const uint LVM_GETITEMRECT = 0x1000 + 14;    // LVM_FIRST + 14 (+4 is GETITEMCOUNT)
    public const int LVIR_BOUNDS = 0;

    // EM_POSFROMCHAR = WM_USER + 38: client coords of a character index, used to measure
    // the real line height of the monospaced audit EDIT.
    public const uint EM_POSFROMCHAR = 0x00D6;

    // LVSIL_NORMAL=0, LVSIL_SMALL=1, LVSIL_STATE=2, LVSIL_GROUPHEADER=3
    public const int LVSIL_STATE = 2;

    [DllImport("comctl32.dll")]
    public static extern bool ImageList_GetIconSize(IntPtr himl, out int cx, out int cy);

    // ------------------------------------------------------------ header control
    // Sort arrows live in the header's HDI_FORMAT flags. Comctl32 v6 draws them
    // for us; using LVS_SORTASCENDING instead would give no direction feedback
    // and could not handle the numeric PID column.
    public const uint HDM_GETITEMCOUNT = 0x1200;      // HDM_FIRST + 0
    public const uint HDM_GETITEMRECT = 0x1200 + 7;   // HDM_FIRST + 7

    // Width of one client-edge border; a list with WS_EX_CLIENTEDGE spends two of them.
    public const int SM_CYEDGE = 46;
    public const uint HDM_GETITEMW = 0x1200 + 11;
    public const uint HDM_SETITEMW = 0x1200 + 12;
    public const uint HDI_FORMAT = 0x0004;
    public const uint HDI_TEXT = 0x0002;
    // HDF_SORTUP is 0x0400, but HDF_SORTDOWN is 0x0200 — 0x0800 is HDF_IMAGE, which
    // silently made the header expect an image list instead of drawing a downwards
    // arrow (only the ascending triangle ever appeared).
    public const int HDF_SORTUP = 0x0400;
    public const int HDF_SORTDOWN = 0x0200;

    // notification codes
    public const uint LVN_FIRST = unchecked((uint)-100);
    // LVN_COLUMNCLICK is LVN_FIRST-8 (0xFFFFFF94). It was previously written as
    // LVN_FIRST-108, which silently sent every column click into the void.
    public const uint LVN_COLUMNCLICK = unchecked((uint)-108);
    public const uint LVN_ITEMCHANGED = unchecked((uint)-101);

    // In-place label editing: the second click on an already-selected row (or F2) opens
    // the edit box, exactly like renaming a file in Explorer.
    public const uint LVN_BEGINLABELEDITW = unchecked((uint)-175); // LVN_FIRST - 75
    public const uint LVN_ENDLABELEDITW = unchecked((uint)-176);   // LVN_FIRST - 76
    public const int VK_F2 = 0x71;
    public const uint NM_CUSTOMDRAW = unchecked((uint)-12);
    public const uint NM_RCLICK = unchecked((uint)-5);
    public const uint LVN_KEYDOWN = unchecked((uint)-155);   // LVN_FIRST - 55
    public const int VK_DELETE = 0x2E;

    // Measured on Windows 11 + comctl32 v6: the split-button arrow reports
    // 0xFFFFFB21 (-1247). Deriving it as (BCN_FIRST - 2) from the header's
    // (0U-1250U) gives 0xFFFFFB1C, which never matches — hence the literal.
    public const uint BCN_DROPDOWN = unchecked((uint)-1247);

    // custom draw
    public const uint CDDS_PREPAINT = 0x00000001;
    // CDDS_ITEM(0x10000) | CDDS_POSTPAINT(0x02)
    public const uint CDDS_ITEMPREPAINT = 0x00010001;
    public const uint CDDS_ITEMPOSTPAINT = 0x00010002;
    public const uint CDDS_SUBITEM = 0x00020000;
    public const uint CDRF_DODEFAULT = 0x00000000;
    public const uint CDRF_NOTIFYPOSTPAINT = 0x00000010;
    public const uint CDRF_NOTIFYITEMDRAW = 0x00000020;

    // ---------------------------------------------------------------- visual styles
    // Drawing the select-all box with the theme API makes it identical to the
    // check boxes the list view already renders in its own rows.
    public const int BP_CHECKBOX = 3;
    public const int BP_GROUPBOX = 4;
    public const int CBS_UNCHECKEDNORMAL = 1;
    public const int CBS_CHECKEDNORMAL = 5;
    public const int TS_MIN = 0;
    public const int TS_TRUE = 1;
    public const int TS_DRAWN = 2;

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr OpenThemeData(IntPtr hWnd, string pszClassList);

    [DllImport("uxtheme.dll")]
    public static extern int CloseThemeData(IntPtr hTheme);

    [DllImport("uxtheme.dll")]
    public static extern int DrawThemeBackground(IntPtr hTheme, IntPtr hdc, int iPartId, int iStateId, ref RECT pRect, IntPtr pClipRect);

    [DllImport("uxtheme.dll")]
    public static extern int GetThemePartSize(IntPtr hTheme, IntPtr hdc, int iPartId, int iStateId, IntPtr prc, int eSize, ref SIZE psz);

    // ---------------------------------------------------------------- tray icon
    public const uint NIM_ADD = 0;
    public const uint NIM_MODIFY = 1;
    public const uint NIM_DELETE = 2;
    public const uint NIF_MESSAGE = 0x01;
    public const uint NIF_ICON = 0x02;
    public const uint NIF_TIP = 0x04;
    public const uint NIF_INFO = 0x10;
    public const uint NIIF_INFO = 0x01;
    public const uint NIIF_USER = 0x04;
    public const uint NIIF_LARGE_ICON = 0x20;

    public const uint MF_STRING = 0x0000;
    public const uint MF_SEPARATOR = 0x0800;
    public const uint MF_GRAYED = 0x0001;
    public const uint TPM_RIGHTBUTTON = 0x0002;
    public const uint TPM_LEFTALIGN = 0x0000;
    public const uint TPM_TOPALIGN = 0x0000;
    public const uint TPM_RETURNCMD = 0x0100;
    public const uint TPM_NONOTIFY = 0x0080;

    // ---------------------------------------------------------------- fonts / system
    public const uint SPI_GETNONCLIENTMETRICS = 0x0029;
    public const int DEFAULT_GUI_FONT = 17;
    public const int IDC_ARROW = 32512;
    public const int IDI_APPLICATION = 32512;

    public const uint SM_CXSCREEN = 0;
    public const uint SM_CYSCREEN = 1;
    public const int SM_CXVSCROLL = 2;
    public const int SM_CXHSCROLL = 21;

    public const int COLOR_WINDOW = 5;
    public const uint DT_LEFT = 0x0000;
    public const uint DT_SINGLELINE = 0x0020;
    public const uint DT_VCENTER = 0x0004;

    // ---------------------------------------------------------------- structs
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE { public int cx; public int cy; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NMHDR
    {
        public IntPtr hwndFrom;
        public IntPtr idFrom;
        public uint code;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NMLISTVIEW
    {
        public NMHDR hdr;
        public int iItem;
        public int iSubItem;
        public uint uNewState;
        public uint uOldState;
        public uint uChanged;
        public POINT ptAction;
        public IntPtr lParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HDITEM
    {
        public uint mask;
        public int cxy;
        public IntPtr pszText;
        public IntPtr hbm;
        public int cchTextMax;
        public int fmt;
        public IntPtr lParam;
        public int iImage;
        public int iOrder;
        public uint type;
        public IntPtr pvFilter;
        public uint state;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NMLVKEYDOWN
    {
        public NMHDR hdr;
        public ushort wVKey;
        public uint flags;
    }

    /// <summary>LVN_BEGINLABELEDITW / LVN_ENDLABELEDITW payload.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct NMLVDISPINFOW
    {
        public NMHDR hdr;
        public LVITEM item;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NMCUSTOMDRAW
    {
        public NMHDR hdr;
        public uint dwDrawStage;
        public IntPtr hdc;
        public RECT rc;
        public IntPtr dwItemSpec;
        public uint uItemState;
        public IntPtr lItemlParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NMLVCUSTOMDRAW
    {
        public NMCUSTOMDRAW nmcd;
        public uint clrText;
        public uint clrTextBk;
        public int iSubItem;
        public uint dwItemType;
        public uint clrFace;
        public int iIconEffect;
        public int iIconPhase;
        public int iPartId;
        public int iStateId;
        public RECT rcText;
        public uint uAlign;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct LVCOLUMN
    {
        public uint mask;
        public int fmt;
        public int cx;
        public IntPtr pszText;
        public int cchTextMax;
        public int iSubItem;
        public int iImage;
        public int iOrder;
        public int cxMin;
        public int cxDefault;
        public int cxIdeal;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct LVITEM
    {
        public uint mask;
        public int iItem;
        public int iSubItem;
        public uint state;
        public uint stateMask;
        public IntPtr pszText;
        public int cchTextMax;
        public int iImage;
        public IntPtr lParam;
        public int iIndent;
        public int iGroupId;
        public uint cColumns;
        public IntPtr puColumns;
        public IntPtr piColFmt;
        public int iGroup;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct LOGFONT
    {
        public int lfHeight;
        public int lfWidth;
        public int lfEscapement;
        public int lfOrientation;
        public int lfWeight;
        public byte lfItalic;
        public byte lfUnderline;
        public byte lfStrikeOut;
        public byte lfCharSet;
        public byte lfOutPrecision;
        public byte lfClipPrecision;
        public byte lfQuality;
        public byte lfPitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string lfFaceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NONCLIENTMETRICS
    {
        public int cbSize;
        public int iBorderWidth;
        public int iScrollWidth;
        public int iScrollHeight;
        public int iCaptionWidth;
        public int iCaptionHeight;
        public LOGFONT lfCaptionFont;
        public int iSmCaptionWidth;
        public int iSmCaptionHeight;
        public LOGFONT lfSmCaptionFont;
        public int iMenuWidth;
        public int iMenuHeight;
        public LOGFONT lfMenuFont;
        public LOGFONT lfStatusFont;
        public LOGFONT lfMessageFont;
        public int iPaddedBorderWidth;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    // ---------------------------------------------------------------- imports
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr LoadLibraryW(string lpLibFileName);

    // ---------------------------------------------------------------- rich edit (audit log)
    // The audit pane needs coloured tokens, and a plain EDIT only has one text colour.
    // RICHEDIT50W (shipped as Msftedit.dll) is the native control for this — no custom
    // painting involved.
    public const string RichEditClass = "RICHEDIT50W";

    public const uint EM_SETBKGNDCOLOR = 0x0443;   // WM_USER + 67
    public const uint EM_SETCHARFORMAT = 0x0444;   // WM_USER + 68
    // EM_SETTARGETDEVICE(0, 0) turns off word wrap, so a long audit line stays on one
    // row and the control grows a horizontal scroll bar instead of folding.
    public const uint EM_SETTARGETDEVICE = 0x0448; // WM_USER + 72
    public const uint EM_SCROLLCARET = 0x00B7;
    public const uint LVM_GETEDITCONTROL = LVM_FIRST + 24;
    public const uint EM_SETMARGINS = 0x00D3;

    public const uint WM_VSCROLL = 0x0115;
    public const int SB_BOTTOM = 7;

    public const int SCF_SELECTION = 0x0001;
    public const int SCF_ALL = 0x0004;

    public const uint CFM_COLOR = 0x40000000;
    public const uint CFM_BACKCOLOR = 0x04000000;
    public const uint CFE_AUTOCOLOR = 0x40000000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct CHARFORMAT2W
    {
        public uint cbSize;
        public uint dwMask;
        public uint dwEffects;
        public int yHeight;
        public int yOffset;
        public int crTextColor;
        public byte bCharSet;
        public byte bPitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szFaceName;
        public ushort wWeight;
        public short sSpacing;
        public int crBackColor;
        public int lcid;
        public uint dwReserved;
        public short sStyle;
        public ushort wKerning;
        public byte bUnderlineType;
        public byte bAnimation;
        public byte bRevAuthor;
        public byte bUnderlineColor;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, ref CHARFORMAT2W lParam);

    // ---------------------------------------------------------------- sorting
    // This build runs with InvariantGlobalization, so CultureInfo carries no collation
    // tables: CJK titles would be ordered by code point instead of by pinyin. Going
    // through the OS NLS tables fixes that and gives the same order Explorer uses.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CompareStringEx(
        IntPtr lpLocaleName,
        uint dwCmpFlags,
        string lpString1,
        int cchCount1,
        string lpString2,
        int cchCount2,
        IntPtr lpVersionInformation,
        IntPtr lpReserved,
        IntPtr lParam);

    public const uint NORM_IGNORECASE = 0x00000001;
    public const uint NORM_IGNOREKANATYPE = 0x00010000;
    public const uint NORM_IGNOREWIDTH = 0x00020000;

    /// <summary>
    /// Collates with the current user's locale (pinyin for zh-CN), ignoring case,
    /// full/half width and katakana type. The sign matches <see cref="string.Compare(string,string)"/>.
    /// </summary>
    public static int CompareText(string? a, string? b)
    {
        a ??= string.Empty;
        b ??= string.Empty;

        // cchCount = -1 means "null terminated". CompareStringEx returns 1/2/3 for
        // less-than/equal/greater-than, or 0 on failure.
        int result = CompareStringEx(
            IntPtr.Zero,   // LOCALE_NAME_USER_DEFAULT
            NORM_IGNORECASE | NORM_IGNOREWIDTH | NORM_IGNOREKANATYPE,
            a, -1,
            b, -1,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

        // Should the OS call fail, fall back to something deterministic rather than
        // reporting every pair as "equal" (which would scramble the list).
        return result == 0 ? string.CompareOrdinal(a, b) : result - 2;
    }

    [DllImport("kernel32.dll")]
    public static extern IntPtr GetConsoleWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern ushort RegisterClassExW(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string? lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);

    public const uint MB_OK = 0x00000000;
    public const uint MB_ICONINFORMATION = 0x00000040;

    // Authorization prompt: a plain yes/no question that stays above the window it asks
    // about, defaulting to "yes" so Enter is the fast path.
    public const uint MB_YESNO = 0x00000004;
    public const uint MB_ICONQUESTION = 0x00000020;
    public const uint MB_ICONWARNING = 0x00000030;
    public const uint MB_DEFBUTTON1 = 0x00000000;
    public const uint MB_TOPMOST = 0x00040000;
    public const int IDYES = 6;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr CallWindowProcW(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    public static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    public static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern bool UpdateWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    public static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);

    [DllImport("user32.dll")]
    public static extern bool EnableWindow(IntPtr hWnd, bool bEnable);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern IntPtr GetFocus();

    [DllImport("user32.dll")]
    public static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr SetCapture(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    public static extern int GetDlgCtrlID(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetLastActivePopup(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, string lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassNameW(IntPtr hWnd, [Out] char[] lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextW(IntPtr hWnd, [Out] char[] lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")]
    public static extern int GetWindowTextSb(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
    [DllImport("user32.dll")]
    public static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll")]
    public static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll")]
    public static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern IntPtr SetTimer(IntPtr hWnd, IntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);

    [DllImport("user32.dll")]
    public static extern bool KillTimer(IntPtr hWnd, IntPtr uIDEvent);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    public static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);

    public const int SM_CXICON = 11;
    public const int SM_CYICON = 12;
    public const int SM_CXSMICON = 49;
    public const int SM_CYSMICON = 50;

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    public static extern bool AdjustWindowRectExForDpi(ref RECT lpRect, uint dwStyle, bool bMenu, uint dwExStyle, uint dpi);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    public static extern IntPtr GetSystemMenu(IntPtr hWnd, bool bRevert);

    [DllImport("user32.dll")]
    public static extern int EnableMenuItem(IntPtr hMenu, uint uIDEnableItem, uint uEnable);

    [DllImport("user32.dll")]
    public static extern IntPtr LoadCursorW(IntPtr hInstance, IntPtr lpCursorName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    public static extern IntPtr LoadImageW(IntPtr hInst, [MarshalAs(UnmanagedType.LPWStr)] string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    public static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    public static extern int TrackPopupMenuEx(IntPtr hMenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    public static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("user32.dll")]
    public static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

    public const uint RDW_INVALIDATE = 0x0001;
    public const uint RDW_ERASE = 0x0004;
    public const uint RDW_FRAME = 0x0400;
    public const uint RDW_ALLCHILDREN = 0x0080;
    public const uint RDW_UPDATENOW = 0x0100;

    [DllImport("user32.dll")]
    public static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    public const uint WM_ERASEBKGND = 0x0014;

    [DllImport("user32.dll")]
    public static extern int FillRect(IntPtr hDC, ref RECT lprc, IntPtr hbr);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    public const uint GW_OWNER = 4;

    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool SetWindowTextW(IntPtr hWnd, string lpString);

    [DllImport("user32.dll")]
    public static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    public const uint MONITOR_DEFAULTTONEAREST = 2;

    public const uint MONITOR_DEFAULTTOPRIMARY = 1;

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    /// <summary>HWND_TOPMOST for SetWindowPos; -1 as a pseudo handle.</summary>
    public static readonly IntPtr HwndTopMost = (IntPtr)(-1);

    /// <summary>HWND_NOTOPMOST for SetWindowPos.</summary>
    public static readonly IntPtr HwndNotTopMost = (IntPtr)(-2);

    [DllImport("user32.dll")]
    public static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr CreateFontIndirectW(ref LOGFONT lplf);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr CreateFontW(int cHeight, int cWidth, int cEscapement, int cOrientation,
        int cWeight, uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet,
        uint iOutPrecision, uint iClipPrecision, uint iQuality, uint iPitchAndFamily, string pszFaceName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int DrawTextW(IntPtr hdc, string lpchText, int cchText, ref RECT lprc, uint format);

    [DllImport("user32.dll")]
    public static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT lpPaint);

    [DllImport("user32.dll")]
    public static extern uint GetMessageTime();

    [DllImport("user32.dll")]
    public static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

    public const uint WM_PAINT = 0x000F;
    public const uint DT_CENTER = 0x0001;
    public const uint DT_TOP = 0x0000;
    public const uint DEFAULT_CHARSET = 1;

    [StructLayout(LayoutKind.Sequential)]
    public struct PAINTSTRUCT
    {
        public IntPtr hdc;
        public int fErase;
        public RECT rcPaint;
        public int fRestore;
        public int fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
    }

    [DllImport("gdi32.dll")]
    public static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll")]
    public static extern IntPtr GetStockObject(int i);

    public const int NULL_BRUSH = 5;
    public const uint PS_SOLID = 0;

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreatePen(uint fnPenStyle, int nWidth, uint crColor);

    [DllImport("gdi32.dll")]
    public static extern bool RoundRect(IntPtr hdc, int left, int top, int right, int bottom, int width, int height);

    [DllImport("gdi32.dll")]
    public static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    public static extern bool GetTextExtentPoint32W(IntPtr hdc, string lpString, int c, out SIZE psizl);

    [DllImport("comctl32.dll")]
    public static extern bool InitCommonControlsEx(ref INITCOMMONCONTROLSEX icc);

    [StructLayout(LayoutKind.Sequential)]
    public struct INITCOMMONCONTROLSEX
    {
        public int dwSize;
        public uint dwICC;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("shell32.dll")]
    public static extern int DragAcceptFiles(IntPtr hWnd, bool fAccept);

    [DllImport("shcore.dll")]
    public static extern int SetProcessDpiAwarenessContext(IntPtr value);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateMutexW(IntPtr lpMutexAttributes, bool bInitialOwner, string lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint GetLastError();

    public const int ERROR_ALREADY_EXISTS = 183;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, ref NONCLIENTMETRICS pvParam, uint fWinIni);

    // ---------------------------------------------------------------- helpers
    public const int IMAGE_ICON = 1;
    public const int IDI_INFORMATION = 32516;
    public const uint LR_SHARED = 0x8000;
    public const uint SS_ICON = 0x00000003;
    public const uint STM_SETICON = 0x0170;
    public const uint WS_POPUP = 0x80000000;

    // ---------------------------------------------------------------- tooltips
    public const uint WM_USER = 0x0400;
    public const uint TTM_SETMAXTIPWIDTH = WM_USER + 24;
    public const uint TTM_ADDTOOLW = WM_USER + 50;
    public const uint TTM_TRACKPOSITION = WM_USER + 18;
    public const uint TTM_POPUP = WM_USER + 23;
    public const uint TTM_RELAYEVENT = WM_USER + 13;
    // TTM_UPDATETIPTEXT is TTM_FIRST + 57 (not +12, which is a different tooltip message).
    public const uint TTM_UPDATETIPTEXTW = WM_USER + 57;

    /// <summary>CBN_SELCHANGE — the user picked a different combo box entry.</summary>
    public const int CBN_SELCHANGE = 1;
    public const uint TTS_ALWAYSTIP = 0x01;
    public const uint TTS_NOPREFIX = 0x02;
    public const uint TTF_IDISHWND = 0x0001;
    public const uint TTF_SUBCLASS = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    public struct TOOLINFO
    {
        public uint cbSize;
        public uint uFlags;
        public IntPtr hwnd;
        public IntPtr uId;
        public RECT rect;
        public IntPtr hinst;
        public IntPtr lpszText;
        public IntPtr lParam;
        public IntPtr lpReserved;
    }

    /// <summary>Loads a system icon (MAKEINTRESOURCE) rather than a named resource.</summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadImageW", SetLastError = true)]
    public static extern IntPtr LoadImageRes(IntPtr hInst, IntPtr name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, ref TOOLINFO lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, ref MSG lParam);

    public const uint LR_LOADFROMFILE = 0x00000010;
    public const uint LR_DEFAULTSIZE = 0x00000040;

    public static IntPtr MakeIntResource(int id) => (IntPtr)id;

    // ---------------------------------------------------------------- tab control
    public const uint WS_CLIPCHILDREN = 0x02000000;

    public const uint ICC_TAB_CLASSES = 0x00000008;
    public const uint ICC_UPDOWN_CLASS = 0x00000010;

    public const uint TCM_FIRST = 0x1300;
    public const uint TCM_GETCURSEL = TCM_FIRST + 11;
    public const uint TCM_SETCURSEL = TCM_FIRST + 12;
    public const uint TCM_ADJUSTRECT = TCM_FIRST + 40;
    public const uint TCM_INSERTITEMW = TCM_FIRST + 62;

    public const uint TCIF_TEXT = 0x0001;
    public const uint TCN_FIRST = unchecked((uint)-550);
    public const uint TCN_SELCHANGE = TCN_FIRST - 1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct TCITEM
    {
        public uint mask;
        public uint dwState;
        public uint dwStateMask;
        public IntPtr pszText;
        public int cchTextMax;
        public int iImage;
        public IntPtr lParam;
    }

    // ---------------------------------------------------------------- edit / updown
    public const uint ES_LEFT = 0x0000;
    public const uint ES_NUMBER = 0x2000;
    public const uint ES_AUTOHSCROLL = 0x0080;
    public const uint ES_RIGHT = 0x0002;
    public const uint ES_MULTILINE = 0x0004;
    public const uint ES_AUTOVSCROLL = 0x0040;
    public const uint ES_READONLY = 0x0800;
    public const uint EM_SETLIMITTEXT = 0x00C5;
    public const uint EM_SETSEL = 0x00B1;

    public const uint UDS_SETBUDDYINT = 0x0002;
    public const uint UDS_ALIGNRIGHT = 0x0004;
    public const uint UDS_ARROWKEYS = 0x0020;
    public const uint UDS_NOTHOUSANDS = 0x0080;
    public const uint UDM_FIRST = 0x0400;
    public const uint UDM_SETRANGE32 = UDM_FIRST + 30;
    public const uint UDM_SETPOS32 = UDM_FIRST + 33;
    public const uint UDM_SETBUDDY = 0x0468;

    // ---------------------------------------------------------------- static text colour
    public const uint WM_CTLCOLORSTATIC = 0x0138;
    public const int TRANSPARENT = 1;
    public const int OPAQUE = 2;
    public const int COLOR_WINDOWTEXT = 8;
    public const int COLOR_GRAYTEXT = 17;

    [DllImport("gdi32.dll")]
    public static extern int SetBkMode(IntPtr hdc, int mode);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct TEXTMETRICW
    {
        public int tmHeight;
        public int tmAscent;
        public int tmDescent;
        public int tmInternalLeading;
        public int tmExternalLeading;
        public int tmAveCharWidth;
        public int tmMaxCharWidth;
        public int tmWeight;
        public int tmOverhang;
        public int tmDigitizedAspectX;
        public int tmDigitizedAspectY;
        public char tmFirstChar;
        public char tmLastChar;
        public char tmDefaultChar;
        public char tmBreakChar;
        public byte tmItalic;
        public byte tmUnderlined;
        public byte tmStruckOut;
        public byte tmPitchAndFamily;
        public byte tmCharSet;
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    public static extern bool GetTextMetricsW(IntPtr hdc, out TEXTMETRICW lptm);

    [DllImport("gdi32.dll")]
    public static extern uint SetBkColor(IntPtr hdc, uint color);

    [DllImport("gdi32.dll")]
    public static extern uint SetTextColor(IntPtr hdc, uint color);

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateSolidBrush(uint color);

    [DllImport("user32.dll")]
    public static extern uint GetSysColor(int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, ref TCITEM lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, ref RECT lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, ref SIZE lParam);

    // ---------------------------------------------------------------- dialogs
    // The authorization prompt is built from an in-memory DLGTEMPLATE so it can carry a
    // combo box; every control inside it is a stock class, nothing is owner-drawn.
    public delegate IntPtr DlgProcDelegate(IntPtr hDlg, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr DialogBoxIndirectParamW(IntPtr hInstance, IntPtr hDialogTemplate,
        IntPtr hWndParent, DlgProcDelegate lpDialogFunc, IntPtr dwInitParam);

    public const uint WS_EX_DLGMODALFRAME = 0x00000001;

    [DllImport("user32.dll")]
    public static extern bool EndDialog(IntPtr hDlg, IntPtr nResult);

    [DllImport("user32.dll")]
    public static extern IntPtr GetDlgItem(IntPtr hDlg, int nIDDlgItem);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool SetDlgItemTextW(IntPtr hDlg, int nIDDlgItem, string lpString);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendDlgItemMessageW(IntPtr hDlg, int nIDDlgItem, uint msg,
        IntPtr wParam, string? lParam);

    public const uint WM_INITDIALOG = 0x0110;
    public const int GWLP_USER = -21;

    // The prompt reuses the blue question mark a message box would show.
    public const int IDI_QUESTION = 32514;
    public const uint SS_CENTERIMAGE = 0x00000200;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr LoadImageW(IntPtr hInst, IntPtr name, uint type,
        int cx, int cy, uint fuLoad);

    /// <summary>
    /// comctl32's stock-icon loader: it picks the closest available size and downsamples
    /// it instead of stretching a 32px bitmap, which is what made the question mark look
    /// dated at high DPI.
    /// </summary>
    [DllImport("comctl32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int LoadIconWithScaleDown(IntPtr hinst, IntPtr pszName, int cx, int cy,
        out IntPtr phico);

    public const uint DT_CALCRECT = 0x00000400;
    public const uint DT_WORDBREAK = 0x00000010;
    public const uint DT_NOPREFIX = 0x00000800;
}
