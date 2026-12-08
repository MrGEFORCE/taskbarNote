using System.Drawing.Drawing2D;
using TaskbarNote.Native;

namespace TaskbarNote.UI;

/// <summary>
/// 无标题栏的快捷编辑浮窗：两个单行输入框分别编辑第一行 / 第二行。
/// 不接受回车（既不合并不提交），Esc 取消，点击别处自动保存关闭。
/// </summary>
internal sealed class EditorPopupForm : Form
{
    private readonly TextBox _firstLine;
    private readonly TextBox _secondLine;
    private readonly Panel _divider;
    private readonly Label _hint;
    private readonly float _scale;
    private readonly int _radius;
    private readonly int _rowHeight;
    private readonly System.Windows.Forms.Timer _focusGuard;

    private bool _finished;
    private bool _readyToDeactivate;
    private bool _layoutReady;
    private int _unfocusedTicks;

    public EditorPopupForm(string text, bool dark, int dpi, Rectangle noteScreenRect)
    {
        _scale = Math.Max(1f, dpi / 96f);
        _radius = (int)Math.Round(8 * _scale);

        Color back = dark ? Color.FromArgb(43, 43, 43) : Color.FromArgb(250, 250, 250);
        Color fore = dark ? Color.FromArgb(243, 243, 243) : Color.FromArgb(26, 26, 26);
        Color sub = dark ? Color.FromArgb(150, 150, 150) : Color.FromArgb(120, 120, 120);

        float widthLogical = Math.Max(320f, noteScreenRect.Width / _scale);
        int width = (int)Math.Round(widthLogical * _scale);

        string[] parts = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        _firstLine = CreateBox(back, fore, parts.Length > 0 ? parts[0] : string.Empty, "第一行");
        _secondLine = CreateBox(back, fore, parts.Length > 1 ? parts[1] : string.Empty, "第二行");

        // 行高取字体实际首选高度，避免输入框文字被上下裁切
        _rowHeight = Math.Max(
            _firstLine.PreferredHeight,
            _secondLine.PreferredHeight);

        int height = (int)Math.Round(24 * _scale) + _rowHeight * 2; // 上下留白 + 两行
        height = Math.Max(height, (int)Math.Round(116 * _scale));

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        // 几何尺寸已按 DPI 手工换算，禁用字体自动缩放避免二次缩放
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        MaximizeBox = false;
        MinimizeBox = false;
        KeyPreview = true;
        BackColor = back;
        ForeColor = fore;
        ClientSize = new Size(width, height);

        int x = noteScreenRect.Left;
        int y = noteScreenRect.Top - height - (int)Math.Round(8 * _scale);

        Rectangle working = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        if (x + width > working.Right)
            x = Math.Max(working.Left, working.Right - width);
        if (y < working.Top)
            y = working.Top;

        Location = new Point(x, y);

        _divider = new Panel { BackColor = dark ? Color.FromArgb(64, 64, 64) : Color.FromArgb(222, 222, 222) };

        _hint = new Label
        {
            Text = "Esc 取消 · 点击空白处保存",
            ForeColor = sub,
            BackColor = Color.Transparent,
            Font = new Font("Microsoft YaHei UI", 7.5f * _scale, FontStyle.Regular, GraphicsUnit.Point),
            TextAlign = ContentAlignment.MiddleRight,
            AutoSize = false,
        };

        Controls.Add(_firstLine);
        Controls.Add(_divider);
        Controls.Add(_secondLine);
        Controls.Add(_hint);

        // ClientSize 赋值时会先触发一次 OnResize，那时子控件还不存在
        _layoutReady = true;
        LayoutRows();
        ApplyRoundedRegion();

        // 兜底：万一窗口没能取得焦点，Deactivate 不会触发，浮窗会一直挂在最前。
        // 连续 3 秒无焦点即自行关闭（不保存），避免留下僵尸窗口。
        _focusGuard = new System.Windows.Forms.Timer { Interval = 1000 };
        _focusGuard.Tick += (_, _) =>
        {
            if (_finished || !_readyToDeactivate)
                return;

            if (ContainsFocus)
            {
                _unfocusedTicks = 0;
                return;
            }

            if (++_unfocusedTicks >= 3)
                CancelAndClose();
        };
        _focusGuard.Start();
    }

    /// <summary>保存时的文本（最多两行）。</summary>
    public string ResultText { get; private set; } = string.Empty;

    /// <summary>true = 保存，false = 取消。</summary>
    public bool Saved { get; private set; }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);

        _firstLine.Focus();
        _firstLine.SelectionStart = _firstLine.TextLength;
        _firstLine.SelectionLength = 0;

        Win32Api.ForceForeground(Handle);
        _firstLine.Focus();

        // 首次激活前可能触发一次 Deactivate，忽略
        BeginInvoke(new Action(() => _readyToDeactivate = true));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (!_layoutReady)
            return;

        LayoutRows();
        ApplyRoundedRegion();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!_readyToDeactivate || _finished)
            return;

        // 失焦自动保存并关闭
        SaveAndClose();
    }

    private TextBox CreateBox(Color back, Color fore, string text, string placeholder)
    {
        var box = new TextBox
        {
            Multiline = false,
            BorderStyle = BorderStyle.None,
            BackColor = back,
            ForeColor = fore,
            Font = new Font("Microsoft YaHei UI", 10.5f * _scale, FontStyle.Regular, GraphicsUnit.Point),
            Text = text,
            PlaceholderText = placeholder,
            MaxLength = 512,
        };

        // 回车不接受：既不当换行也不当提交，直接吞掉（同时避免系统提示音）
        box.KeyDown += SuppressEnter;
        return box;
    }

    private void LayoutRows()
    {
        int padX = (int)Math.Round(10 * _scale);
        int lineThickness = Math.Max(1, (int)Math.Round(_scale));
        int gap = (int)Math.Round(6 * _scale);
        int hintHeight = (int)Math.Round(16 * _scale);

        int innerWidth = Math.Max(20, ClientSize.Width - padX * 2);

        int content = _rowHeight * 2 + lineThickness + gap * 2;
        int avail = ClientSize.Height - hintHeight - (int)Math.Round(4 * _scale);
        int padTop = Math.Max((int)Math.Round(8 * _scale), (avail - content) / 2);

        _firstLine.SetBounds(padX, padTop, innerWidth, _rowHeight);
        _divider.SetBounds(padX, padTop + _rowHeight + gap, innerWidth, lineThickness);
        _secondLine.SetBounds(padX, padTop + _rowHeight + gap + lineThickness + gap, innerWidth, _rowHeight);

        _hint.SetBounds(padX, ClientSize.Height - hintHeight - (int)Math.Round(2 * _scale),
            innerWidth, hintHeight);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.KeyCode == Keys.Escape)
        {
            e.SuppressKeyPress = true;
            e.Handled = true;
            CancelAndClose();
        }
    }

    private void SuppressEnter(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Return)
        {
            e.SuppressKeyPress = true;
            e.Handled = true;
        }
    }

    private void SaveAndClose()
    {
        if (_finished)
            return;
        _finished = true;
        _focusGuard.Stop();

        string first = (_firstLine.Text ?? string.Empty).TrimEnd();
        string second = (_secondLine.Text ?? string.Empty).TrimEnd();

        Saved = true;
        ResultText = string.IsNullOrEmpty(second)
            ? first
            : string.IsNullOrEmpty(first) ? second : first + "\r\n" + second;

        Close();
    }

    private void CancelAndClose()
    {
        if (_finished)
            return;
        _finished = true;
        _focusGuard.Stop();
        Saved = false;
        Close();
    }

    private void ApplyRoundedRegion()
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
            return;

        using var path = new GraphicsPath();
        float d = Math.Min(_radius * 2f, Math.Min(ClientSize.Width, ClientSize.Height));
        if (d <= 1)
        {
            Region?.Dispose();
            Region = null;
            return;
        }

        var rect = new RectangleF(0, 0, ClientSize.Width, ClientSize.Height);
        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();

        Region? old = Region;
        Region = new Region(path);
        old?.Dispose();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        bool dark = BackColor.GetBrightness() < 0.5f;
        using var pen = new Pen(dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(38, 0, 0, 0), 1f);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }
}
