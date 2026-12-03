using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace WindowsGuiMcp.Native;

/// <summary>
/// Draws the app icon at runtime from one vector description:
/// a rounded blue window with a darker title bar, three caption dots and a white
/// content frame. Rendering on demand means every size (16 px tray through 256 px
/// Alt-Tab) gets clean anti-aliased edges instead of a stretched bitmap.
/// </summary>
internal static class IconFactory
{
    // All geometry below is expressed against the original 64x64 design.
    private const float DesignSize = 64f;

    private static readonly Color BodyColor = ColorTranslator.FromHtml("#1c7ed6");
    private static readonly Color TitleColor = ColorTranslator.FromHtml("#0b5aa5");

    public static IntPtr Create(int size)
    {
        size = Math.Clamp(size, 8, 512);

        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);

        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            float s = size / DesignSize;

            // Below ~24 px the three caption dots average out into a white smear and a
            // hairline frame disappears into anti-aliasing, so drop the dots and beef
            // the frame up. Keep this in sync with tools/make-icon.ps1.
            bool compact = size < 24;

            using GraphicsPath body = RoundedRect(3 * s, 8 * s, 58 * s, 48 * s, 9 * s);

            using (var brush = new SolidBrush(BodyColor))
            {
                g.FillPath(brush, body);
            }

            // Title bar is clipped to the body so its top corners stay rounded.
            GraphicsState state = g.Save();
            g.SetClip(body);

            using (var brush = new SolidBrush(TitleColor))
            {
                g.FillRectangle(brush, 3 * s, 8 * s, 58 * s, 13 * s);
            }

            g.Restore(state);

            if (!compact)
            {
                using var white = new SolidBrush(Color.White);
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float x = (12 + i * 9) * s;
                        g.FillEllipse(white, x, 12 * s, 6 * s, 6 * s);
                    }
                }
            }

            float stroke = Math.Max(3 * s, 1.4f);
            float frameTop = compact ? 29 * s : 30 * s;
            float frameHeight = compact ? 21 * s : 17 * s;

            using var pen = new Pen(Color.White, stroke);
            using GraphicsPath inner = RoundedRect(14 * s, frameTop, 36 * s, frameHeight, 3 * s);
            g.DrawPath(pen, inner);
        }

        // GetHicon hands back an owning handle; callers must DestroyIcon it.
        return bmp.GetHicon();
    }

    private static GraphicsPath RoundedRect(float x, float y, float w, float h, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;

        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
