using System.Drawing.Drawing2D;
using TaskbarNote.Native;

namespace TaskbarNote.UI;

/// <summary>托盘图标与右键菜单。菜单同时供任务栏便签右键复用。</summary>
internal sealed class TrayManager : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _autoStartItem;

    public TrayManager()
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false, Font = new Font("Microsoft YaHei UI", 9f) };

        var edit = new ToolStripMenuItem("编辑便签(&E)") { Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold) };
        edit.Click += (_, _) => EditRequested?.Invoke(this, EventArgs.Empty);

        var settings = new ToolStripMenuItem("位置与外观设置(&S)…");
        settings.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);

        _autoStartItem = new ToolStripMenuItem("开机自启动(&A)") { CheckOnClick = false };
        _autoStartItem.Click += (_, _) => AutoStartToggled?.Invoke(this, !_autoStartItem.Checked);

        var exit = new ToolStripMenuItem("退出(&X)");
        exit.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(edit);
        menu.Items.Add(settings);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_autoStartItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exit);

        // 每次弹出前同步自启状态
        menu.Opening += (_, _) => _autoStartItem.Checked = TaskbarHelper.IsAutoStartEnabled();
        menu.Opened += (_, _) => MenuOpenedUtc = DateTime.UtcNow;

        Menu = menu;

        _icon = new NotifyIcon
        {
            Icon = CreateIcon(),
            Text = "TaskbarNote - 任务栏便签",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => EditRequested?.Invoke(this, EventArgs.Empty);
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                EditRequested?.Invoke(this, EventArgs.Empty);
        };
    }

    public ContextMenuStrip Menu { get; }

    public event EventHandler? EditRequested;

    public event EventHandler? SettingsRequested;

    public event EventHandler<bool>? AutoStartToggled;

    public event EventHandler? ExitRequested;

    public void SetAutoStartChecked(bool value) => _autoStartItem.Checked = value;

    /// <summary>菜单最近一次弹出的时间（用于卡死看门狗）。</summary>
    public DateTime MenuOpenedUtc { get; private set; } = DateTime.MinValue;

    public void ShowMenu(Point screenPoint)
    {
        Menu.Show(screenPoint);

        // 便签窗口是 WS_EX_NOACTIVATE 的子窗口，进程通常不是前台窗口；
        // 不把前台交给菜单，点外部时菜单不会自动关闭，会一直占着输入。
        Win32Api.SetForegroundWindow(Menu.Handle);
    }

    public void ShowInfo(string text)
    {
        _icon.BalloonTipTitle = "TaskbarNote";
        _icon.BalloonTipText = text;
        _icon.ShowBalloonTip(2000);
    }

    private static Icon CreateIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var body = new SolidBrush(Color.FromArgb(255, 250, 179, 0));
            using var path = RoundedRect(new RectangleF(3, 2, 26, 28), 5);
            g.FillPath(body, path);

            using var pen = new Pen(Color.FromArgb(200, 40, 40, 40), 2.2f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            };
            g.DrawLine(pen, 9, 11, 23, 11);
            g.DrawLine(pen, 9, 17, 23, 17);
            g.DrawLine(pen, 9, 23, 18, 23);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            Win32Api.DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        Menu.Dispose();
    }
}
