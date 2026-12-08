using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace TaskbarNote.Native;

/// <summary>
/// 用 GDI 单色（NONANTIALIASED）渲染文本，产出纯二值 alpha 掩码。
/// 任务栏输入法指示器的“中/拼”就是这种渲染：1px 硬边、无灰阶过渡，因此小字号下依然锐利。
/// </summary>
internal static class GdiText
{
    private const int DefaultCharset = 1;
    // GDI 质量常量：0=默认, 1=草稿, 2=校样, 3=非抗锯齿, 4=抗锯齿, 5=ClearType
    private const int NonAntialiasedQuality = 3;
    private const int AntialiasedQuality = 4;
    private const int TransparentBkMode = 1;

    private const uint DtTop = 0x0000;
    private const uint DtLeft = 0x0000;
    private const uint DtSingleLine = 0x0020;
    private const uint DtNoPrefix = 0x0800;
    private const uint DtEndEllipsis = 0x8000;

    /// <summary>一行已渲染文本：掩码 + 墨迹尺寸。掩码仅含文字像素的包围盒。</summary>
    internal sealed class Glyph
    {
        public byte[] Mask = Array.Empty<byte>();
        public int Width;
        public int Height;
        public bool Truncated;
    }

    /// <summary>
    /// 按 em 高度渲染一行文本，宽度超出 maxWidth 时用省略号截断。
    /// antialias 为 null 时按字高自动决定：小字号用单色硬边（保清晰），大字号用灰度（保字形完整）。
    /// </summary>
    public static Glyph? Render(string text, string family, int emPx, int maxWidth, bool? antialias = null, int weight = 400)
    {
        if (string.IsNullOrEmpty(text) || emPx < 4 || maxWidth < 4)
            return null;

        bool useAa = antialias ?? emPx >= 17;
        int quality = useAa ? AntialiasedQuality : NonAntialiasedQuality;

        int canvasW = maxWidth;
        int canvasH = (int)Math.Ceiling(emPx * 1.9) + 4;

        Bitmap? bmp = null;
        try
        {
            bmp = new Bitmap(canvasW, canvasH, PixelFormat.Format32bppRgb);
            bool truncated;

            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Black);
                IntPtr hdc = g.GetHdc();
                IntPtr hFont = IntPtr.Zero;
                IntPtr oldFont = IntPtr.Zero;
                try
                {
                    // lfHeight 取负数表示字符高度（em）
                    hFont = CreateFontW(-emPx, 0, 0, 0, Math.Clamp(weight, 100, 900), 0, 0, 0,
                        DefaultCharset, 0, 0, (uint)quality, 0, family);
                    if (hFont == IntPtr.Zero)
                        return null;

                    oldFont = SelectObject(hdc, hFont);
                    SetBkMode(hdc, TransparentBkMode);
                    SetTextColor(hdc, 0x00FFFFFF);

                    GetTextExtentPoint32W(hdc, text, text.Length, out SIZE sz);
                    truncated = sz.cx > maxWidth;

                    var rc = new RECT { left = 0, top = 0, right = canvasW, bottom = canvasH };
                    DrawTextW(hdc, text, text.Length, ref rc,
                        DtSingleLine | DtTop | DtLeft | DtNoPrefix | DtEndEllipsis);
                }
                finally
                {
                    if (oldFont != IntPtr.Zero && hFont != IntPtr.Zero)
                        SelectObject(hdc, oldFont);
                    if (hFont != IntPtr.Zero)
                        DeleteObject(hFont);
                    g.ReleaseHdc(hdc);
                }
            }

            return ExtractMask(bmp, truncated);
        }
        catch
        {
            return null;
        }
        finally
        {
            bmp?.Dispose();
        }
    }

    /// <summary>读取位图，裁到墨迹包围盒，二值化成 alpha 掩码。</summary>
    private static Glyph? ExtractMask(Bitmap bmp, bool truncated)
    {
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            int stride = data.Stride;
            byte[] raw = new byte[stride * bmp.Height];
            Marshal.Copy(data.Scan0, raw, 0, raw.Length);

            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            for (int y = 0; y < bmp.Height; y++)
            {
                int row = y * stride;
                for (int x = 0; x < bmp.Width; x++)
                {
                    if (raw[row + x * 4 + 1] > 40)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            if (maxX < 0)
                return new Glyph { Truncated = truncated };

            int w = maxX - minX + 1;
            int h = maxY - minY + 1;
            byte[] mask = new byte[w * h];

            for (int y = 0; y < h; y++)
            {
                int row = (minY + y) * stride;
                for (int x = 0; x < w; x++)
                    mask[y * w + x] = raw[row + (minX + x) * 4 + 1];
            }

            return new Glyph { Mask = mask, Width = w, Height = h, Truncated = truncated };
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFontW(int cHeight, int cWidth, int cEscapement, int cOrientation,
        int cWeight, uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet,
        uint iOutPrecision, uint iClipPrecision, uint iQuality, uint iPitchAndFamily, string pszFaceName);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern int SetBkMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern uint SetTextColor(IntPtr hdc, uint color);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetTextExtentPoint32W(IntPtr hdc, string lpString, int c, out SIZE lpSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DrawTextW(IntPtr hdc, string lpchText, int cchText, ref RECT lprc, uint dwDTFormat);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left, top, right, bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx, cy;
    }
}
