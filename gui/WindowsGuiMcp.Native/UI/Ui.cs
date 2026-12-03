using System.Runtime.InteropServices;

namespace WindowsGuiMcp.Native;

/// <summary>Shared geometry helpers. All page code goes through here so DPI and
/// the user's real font metrics are respected everywhere.</summary>
internal static class Ui
{
    public static uint Dpi = 96;
    public static IntPtr Font;

    /// <summary>Character cell height (lfHeight). Enough for CJK, which has no descender.</summary>
    public static int FontHeight = 16;

    /// <summary>
    /// Real line height (TEXTMETRIC.tmHeight), i.e. ascent + descent + leading.
    /// Label controls must be at least this tall: sizing them to FontHeight clips the
    /// descenders of g / y / j in Latin text.
    /// </summary>
    public static int TextHeight = 18;

    /// <summary>
    /// Standard single-line control height, measured from a real button via
    /// BCM_GETIDEALSIZE — never hand-computed, so it matches every other native
    /// control on the system regardless of the user's text-scaling settings.
    /// </summary>
    public static int ControlHeight = 23;

    private static IntPtr _measure;

    public static double Scale => Dpi / 96.0;
    public static int S(int logical) => (int)Math.Round(logical * Scale);

    /// <summary>Vertical gap between form rows.</summary>
    public static int RowGap => S(10);

    /// <summary>Vertical space a group box spends on its caption.</summary>
    public static int GroupCaption => FontHeight + S(8);

    /// <summary>Inner padding of a group box.</summary>
    public static int GroupPad => S(8);

    /// <summary>Distance from a group box's top edge to its content area.</summary>
    public static int GroupContentTop => GroupCaption + S(2);

    /// <summary>Distance from a group box's edge to its content area.</summary>
    public static int GroupContentInset => GroupPad;

    public static void Attach(IntPtr hwnd, IntPtr font, int fontHeight, uint dpi)
    {
        _measure = hwnd;
        Font = font;
        FontHeight = fontHeight;
        Dpi = dpi;
        TextHeight = MeasureTextHeight(font);
    }

    private static int MeasureTextHeight(IntPtr font)
    {
        if (font == IntPtr.Zero || _measure == IntPtr.Zero)
        {
            return FontHeight;
        }

        IntPtr dc = Native.GetDC(_measure);

        if (dc == IntPtr.Zero)
        {
            return FontHeight;
        }

        try
        {
            IntPtr old = Native.SelectObject(dc, font);
            bool ok = Native.GetTextMetricsW(dc, out var tm);
            Native.SelectObject(dc, old);

            return ok && tm.tmHeight > 0 ? tm.tmHeight : FontHeight;
        }
        finally
        {
            Native.ReleaseDC(_measure, dc);
        }
    }

    public static int TextWidth(string text)
    {
        if (Font == IntPtr.Zero || _measure == IntPtr.Zero || string.IsNullOrEmpty(text))
        {
            return S(60);
        }

        IntPtr dc = Native.GetDC(_measure);
        if (dc == IntPtr.Zero)
        {
            return S(60);
        }

        IntPtr old = Native.SelectObject(dc, Font);
        Native.GetTextExtentPoint32W(dc, text, text.Length, out var sz);
        Native.SelectObject(dc, old);
        Native.ReleaseDC(_measure, dc);
        return sz.cx;
    }

    public static void ApplyFont(IntPtr h) => ApplyFont(h, Font);

    public static void ApplyFont(IntPtr h, IntPtr font)
    {
        if (h != IntPtr.Zero && font != IntPtr.Zero)
        {
            Native.SendMessageW(h, Native.WM_SETFONT, font, (IntPtr)1);
        }
    }

    /// <summary>
    /// Opt a control into per-window alpha so page fades can drive it. Must be called
    /// once at creation: a layered window with no attributes set is fully transparent,
    /// so we immediately pin it to opaque.
    /// </summary>
    public static void MakeLayered(IntPtr h)
    {
        if (h == IntPtr.Zero)
        {
            return;
        }

        IntPtr ex = Native.GetWindowLongPtrW(h, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtrW(h, Native.GWL_EXSTYLE, (IntPtr)(ex.ToInt64() | Native.WS_EX_LAYERED));
        Native.SetLayeredWindowAttributes(h, 0, 255, Native.LWA_ALPHA);
    }

    public static void SetAlpha(IntPtr h, byte alpha)
    {
        if (h != IntPtr.Zero)
        {
            Native.SetLayeredWindowAttributes(h, 0, alpha, Native.LWA_ALPHA);
        }
    }
}
