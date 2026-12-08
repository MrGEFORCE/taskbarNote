using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using TaskbarNote.Models;
using TaskbarNote.Native;

namespace TaskbarNote.UI;

/// <summary>
/// 挂载到 Shell_TrayWnd 下的 WS_CHILD + WS_EX_LAYERED 便签窗口。
/// 使用 UpdateLayeredWindow + 32bppPArgb 位图实现抗锯齿透明渲染。
/// </summary>
internal sealed class TaskbarNoteWindow : NativeWindow, IDisposable
{
    private const string PlaceholderText = "点击添加便签...";

    // 字号默认值（em 像素，96dpi 基准）。双行 15px 是逐像素比对结果：
    // 竖笔画恰好 1px、横笔画恰好 1 行，与任务栏输入法指示器“中/拼”一致。
    // 实际取值可由配置覆盖，见 SetTextOptions。
    private const int DefaultSingleEm = 19;
    private const int DefaultTwoEm = 15;

    private static readonly string DefaultFontFamily = ResolveFontFamily();

    private readonly AppConfig _config;
    private readonly ToolTip _toolTip = new()
    {
        InitialDelay = 700,
        ReshowDelay = 200,
        AutoPopDelay = 12000,
        ShowAlways = true,
    };

    private IntPtr _hTaskbar = IntPtr.Zero;
    private bool _attached;
    private bool _dark;
    private int _dpi = 96;

    private bool _hover;
    private bool _trackingLeave;
    private bool _truncated;
    private bool _toolTipVisible;
    private DateTime _lastClickUtc = DateTime.MinValue;

    private int _width;
    private int _height;

    // 文字微调（来自配置或设置窗口的实时预览）
    private int _verticalOffsetPx;
    private bool _crispText;
    private string _fontFamily = DefaultFontFamily;
    private int _sizeSingle = DefaultSingleEm;
    private int _sizeTwo = DefaultTwoEm;
    private int _fontWeight = 400;

    public TaskbarNoteWindow(AppConfig config)
    {
        _config = config;
    }

    /// <summary>请求进入编辑态（左键单击/双击）。</summary>
    public event EventHandler? EditRequested;

    /// <summary>请求弹出右键菜单。</summary>
    public event EventHandler? ContextMenuRequested;

    public IntPtr TaskbarHandle => _hTaskbar;

    public bool IsAttached => _attached && Handle != IntPtr.Zero && Win32Api.IsWindow(Handle);

    public int CurrentWidth => _width;

    public int CurrentHeight => _height;

    public bool IsDark => _dark;

    // ------------------------------------------------------------ 挂载/卸载

    /// <summary>创建子窗口并挂到任务栏下。失败返回 false。</summary>
    public bool Attach(IntPtr hTaskbar)
    {
        Detach();

        if (hTaskbar == IntPtr.Zero || !Win32Api.IsWindow(hTaskbar))
            return false;

        var cp = new CreateParams
        {
            Caption = "TaskbarNote",
            Style = Win32Api.WS_CHILD | Win32Api.WS_VISIBLE | Win32Api.WS_CLIPSIBLINGS,
            ExStyle = Win32Api.WS_EX_LAYERED | Win32Api.WS_EX_TOOLWINDOW | Win32Api.WS_EX_NOACTIVATE,
            Parent = hTaskbar,
            X = 0,
            Y = 0,
            Width = 8,
            Height = 8,
        };

        try
        {
            CreateHandle(cp);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"创建便签窗口失败: {ex.Message}");
            return false;
        }

        if (Handle == IntPtr.Zero)
            return false;

        // 保险起见再显式 SetParent 一次（部分场景 CreateParams.Parent 不足以生效）
        Win32Api.SetParent(Handle, hTaskbar);

        _hTaskbar = hTaskbar;
        _attached = true;
        return true;
    }

    public void Detach()
    {
        _hover = false;
        _trackingLeave = false;
        _truncated = false;
        HideToolTip();

        if (Handle != IntPtr.Zero)
        {
            try
            {
                DestroyHandle();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"销毁便签窗口失败: {ex.Message}");
            }
        }

        _attached = false;
        _hTaskbar = IntPtr.Zero;
        _width = 0;
        _height = 0;
    }

    public void SetDark(bool dark)
    {
        if (_dark == dark)
            return;
        _dark = dark;
        Render();
    }

    public void SetDpi(int dpi)
    {
        if (dpi <= 0)
            dpi = 96;
        if (_dpi == dpi)
            return;
        _dpi = dpi;
        Render();
    }

    /// <summary>设置字体、字号、字重、垂直偏移与渲染风格（点阵硬边 / 平滑）。</summary>
    public void SetTextOptions(string fontFamily, int sizeSingle, int sizeTwo, int fontWeight,
        int verticalOffsetDip, bool crisp)
    {
        string family = string.IsNullOrWhiteSpace(fontFamily) ? DefaultFontFamily : fontFamily.Trim();
        int single = Math.Clamp(sizeSingle, 8, 32);
        int two = Math.Clamp(sizeTwo, 8, 32);
        int weight = Math.Clamp(fontWeight, 100, 900);
        int offsetPx = (int)Math.Round(verticalOffsetDip * (_dpi / 96f));

        if (_fontFamily == family && _sizeSingle == single && _sizeTwo == two
            && _fontWeight == weight && _verticalOffsetPx == offsetPx && _crispText == crisp)
            return;

        _fontFamily = family;
        _sizeSingle = single;
        _sizeTwo = two;
        _fontWeight = weight;
        _verticalOffsetPx = offsetPx;
        _crispText = crisp;
        Render();
    }

    /// <summary>设置窗口位置尺寸（父窗口客户区坐标，物理像素）。</summary>
    public void SetGeometry(int x, int y, int width, int height)
    {
        if (!IsAttached)
            return;

        width = Math.Max(8, width);
        height = Math.Max(8, height);

        _width = width;
        _height = height;

        Win32Api.SetWindowPos(Handle, Win32Api.HWND_TOP, x, y, width, height,
            Win32Api.SWP_NOACTIVATE | Win32Api.SWP_SHOWWINDOW);

        Render();
    }

    /// <summary>把窗口提到任务栏子窗口队列的最前（对抗 Win11 XAML 层重排）。</summary>
    public void BringToTop()
    {
        if (!IsAttached)
            return;

        // 已经在最前就不动，避免每秒无意义地重排任务栏 Z 序
        if (Win32Api.GetWindow(Handle, Win32Api.GW_HWNDPREV) == IntPtr.Zero)
            return;

        Win32Api.SetWindowPos(Handle, Win32Api.HWND_TOP, 0, 0, 0, 0,
            Win32Api.SWP_NOMOVE | Win32Api.SWP_NOSIZE | Win32Api.SWP_NOACTIVATE);
    }

    public void Refresh() => Render();

    // ------------------------------------------------------------ 渲染

    private void Render()
    {
        if (!IsAttached || _width <= 0 || _height <= 0)
            return;

        try
        {
            using var bmp = new Bitmap(_width, _height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);

                DrawBackground(g);
            }

            // 文字改用 GDI 单色掩码合成：透明底上 ClearType 会出彩色边，灰度抗锯齿又会糊成一团
            CompositeText(bmp);

            PushLayered(bmp);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"渲染失败: {ex.Message}");
        }
    }

    private void DrawBackground(Graphics g)
    {
        // 极低透明度底色：保证像素 alpha > 0，鼠标可命中
        using (var hit = new SolidBrush(Color.FromArgb(1, 0, 0, 0)))
            g.FillRectangle(hit, 0, 0, _width, _height);

        if (!_hover)
            return;

        float scale = _dpi / 96f;
        int radius = (int)Math.Round(5 * scale);
        Color bg = _dark
            ? Color.FromArgb(28, 255, 255, 255)
            : Color.FromArgb(20, 0, 0, 0);

        using var path = CreateRoundedPath(new RectangleF(0, 0, _width, _height), radius);
        using var brush = new SolidBrush(bg);
        g.FillPath(brush, path);
    }

    private void CompositeText(Bitmap bmp)
    {
        float scale = _dpi / 96f;
        Color color = _config.ResolveTextColor(_dark);

        string normalized = (_config.Text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
        var allLines = normalized.Split('\n').Select(l => l.TrimEnd()).ToList();
        var lines = allLines.Where(l => l.Length > 0).Take(2).ToList();

        bool placeholder = lines.Count == 0;
        if (placeholder)
        {
            lines.Add(PlaceholderText);
            color = Color.FromArgb(150, color);
        }

        int em = (int)Math.Round((lines.Count >= 2 ? _sizeTwo : _sizeSingle) * scale);
        int padX = (int)Math.Round(6 * scale);
        int innerWidth = Math.Max(8, _width - padX * 2);

        // 超过两行时第二行补省略号提示
        if (lines.Count == 2 && allLines.Count > 2)
            lines[1] += " …";

        var glyphs = new List<GdiText.Glyph?>(lines.Count);
        _truncated = false;
        foreach (string line in lines)
        {
            // 点阵硬边时强制不抗锯齿；平滑模式下小字号也走灰度，字形更接近系统 UI 字体
            GdiText.Glyph? g = GdiText.Render(line, _fontFamily, em, innerWidth, antialias: !_crispText, weight: _fontWeight);
            if (g != null && g.Truncated)
                _truncated = true;
            glyphs.Add(g);
        }

        int count = glyphs.Count;
        int total = count * em;

        // 垂直严格等间距：上空隙 = 行间空隙 = 下空隙 = (总高 - 行高×行数) / (行数 + 1)
        double gap = Math.Max(0, (_height - (double)total) / (count + 1));
        bool single = count == 1;

        var placements = new List<(GdiText.Glyph Glyph, int X, int Y)>(count);
        for (int i = 0; i < count; i++)
        {
            GdiText.Glyph? g = glyphs[i];
            if (g == null || g.Width <= 0 || g.Height <= 0)
                continue;

            int slotTop = single ? (int)Math.Round(gap) : (int)Math.Round(gap + i * (em + gap));
            int y = slotTop + Math.Max(0, (em - g.Height) / 2) + _verticalOffsetPx;

            // 单双行均左对齐（与任务栏文字左边缘基线习惯一致）
            int x = padX;
            x = Math.Clamp(x, 0, Math.Max(0, _width - g.Width));
            y = Math.Clamp(y, 0, Math.Max(0, _height - g.Height));

            placements.Add((g, x, y));
        }

        if (placements.Count == 0)
        {
            if (placeholder)
                _truncated = false;
            return;
        }

        Blit(bmp, placements, color);

        if (placeholder)
            _truncated = false;
    }

    /// <summary>把二值掩码按文字颜色合成为预乘 alpha 像素。</summary>
    private static void Blit(Bitmap bmp, List<(GdiText.Glyph Glyph, int X, int Y)> items, Color color)
    {
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
            ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
        try
        {
            int stride = data.Stride;
            IntPtr scan0 = data.Scan0;

            foreach ((GdiText.Glyph g, int ox, int oy) in items)
            {
                for (int y = 0; y < g.Height; y++)
                {
                    int dy = oy + y;
                    if (dy < 0 || dy >= bmp.Height)
                        continue;

                    int row = dy * stride;
                    int srcRow = y * g.Width;

                    for (int x = 0; x < g.Width; x++)
                    {
                        byte mask = g.Mask[srcRow + x];
                        if (mask == 0)
                            continue;

                        int dx = ox + x;
                        if (dx < 0 || dx >= bmp.Width)
                            continue;

                        // 掩码是二值的（0/255），此处仍按一般情况合成，便于将来加边缘软化
                        int a = mask * color.A / 255;
                        if (a == 0)
                            continue;

                        int idx = row + dx * 4;
                        byte pr = (byte)(color.R * a / 255);
                        byte pg = (byte)(color.G * a / 255);
                        byte pb = (byte)(color.B * a / 255);

                        Marshal.WriteByte(scan0, idx, pb);
                        Marshal.WriteByte(scan0, idx + 1, pg);
                        Marshal.WriteByte(scan0, idx + 2, pr);
                        Marshal.WriteByte(scan0, idx + 3, (byte)a);
                    }
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private void PushLayered(Bitmap bmp)
    {
        IntPtr screenDc = Win32Api.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            return;

        IntPtr memDc = Win32Api.CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;

        try
        {
            hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
            oldBitmap = Win32Api.SelectObject(memDc, hBitmap);

            var size = new Win32Api.SIZE(bmp.Width, bmp.Height);
            var srcOrigin = new Win32Api.POINT(0, 0);
            var blend = new Win32Api.BLENDFUNCTION
            {
                BlendOp = Win32Api.AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = Win32Api.AC_SRC_ALPHA,
            };

            // pptDst 传 NULL：保持当前位置（子窗口用父客户区坐标定位，交给 SetWindowPos）
            bool ok = Win32Api.UpdateLayeredWindow(
                Handle, screenDc, IntPtr.Zero, ref size, memDc, ref srcOrigin, 0, ref blend, Win32Api.ULW_ALPHA);

            if (!ok)
                System.Diagnostics.Debug.WriteLine($"UpdateLayeredWindow 失败: {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}");
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero)
                Win32Api.SelectObject(memDc, oldBitmap);
            if (hBitmap != IntPtr.Zero)
                Win32Api.DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero)
                Win32Api.DeleteDC(memDc);
            Win32Api.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static GraphicsPath CreateRoundedPath(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (d <= 1)
        {
            path.AddRectangle(rect);
            return path;
        }

        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static string ResolveFontFamily()
    {
        foreach (string name in new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI" })
        {
            try
            {
                using var family = new FontFamily(name);
                return name;
            }
            catch
            {
                // 尝试下一个
            }
        }

        return FontFamily.GenericSansSerif.Name;
    }

    // ------------------------------------------------------------ 鼠标交互

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case Win32Api.WM_MOUSEMOVE:
                if (!_trackingLeave)
                    StartTrackLeave();
                if (!_hover)
                {
                    _hover = true;
                    Render();
                }
                UpdateToolTip();
                break;

            case Win32Api.WM_MOUSELEAVE:
                _trackingLeave = false;
                HideToolTip();
                if (_hover)
                {
                    _hover = false;
                    Render();
                }
                break;

            case Win32Api.WM_LBUTTONUP:
                HandleClick();
                break;

            case Win32Api.WM_RBUTTONUP:
                HideToolTip();
                ContextMenuRequested?.Invoke(this, EventArgs.Empty);
                break;

            case Win32Api.WM_ERASEBKGND:
                m.Result = (IntPtr)1;
                return;
        }

        base.WndProc(ref m);
    }

    private void HandleClick()
    {
        DateTime now = DateTime.UtcNow;
        double sinceLast = (now - _lastClickUtc).TotalMilliseconds;
        bool isDoubleClick = sinceLast <= SystemInformation.DoubleClickTime;
        _lastClickUtc = now;

        if (_config.ClickToEdit)
        {
            EditRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (isDoubleClick)
        {
            EditRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void StartTrackLeave()
    {
        var tme = new Win32Api.TRACKMOUSEEVENT
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Win32Api.TRACKMOUSEEVENT>(),
            dwFlags = Win32Api.TME_LEAVE,
            hwndTrack = Handle,
            dwHoverTime = 0,
        };
        _trackingLeave = Win32Api.TrackMouseEvent(ref tme);
    }

    private void UpdateToolTip()
    {
        if (!_truncated || string.IsNullOrWhiteSpace(_config.Text))
        {
            HideToolTip();
            return;
        }

        if (_toolTipVisible)
            return;

        _toolTipVisible = true;
        try
        {
            _toolTip.Show(_config.Text, new WindowHandleWrapper(Handle), new Point(4, _height + 2), 12000);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"显示 Tooltip 失败: {ex.Message}");
            _toolTipVisible = false;
        }
    }

    private void HideToolTip()
    {
        if (!_toolTipVisible)
            return;

        _toolTipVisible = false;
        try
        {
            if (Handle != IntPtr.Zero)
                _toolTip.Hide(new WindowHandleWrapper(Handle));
        }
        catch
        {
            // 窗口可能已销毁
        }
    }

    public void Dispose()
    {
        HideToolTip();
        _toolTip.Dispose();
        Detach();
    }

    private sealed class WindowHandleWrapper : IWin32Window
    {
        public WindowHandleWrapper(IntPtr handle) => Handle = handle;

        public IntPtr Handle { get; }
    }
}
