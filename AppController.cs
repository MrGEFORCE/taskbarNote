using TaskbarNote.Models;
using TaskbarNote.Native;
using TaskbarNote.UI;

namespace TaskbarNote;

/// <summary>应用编排：挂载、守护、编辑、设置、托盘。</summary>
internal sealed class AppController : ApplicationContext
{
    private readonly AppConfig _config;
    private readonly TaskbarNoteWindow _note;
    private readonly MessageHost _host;
    private readonly TrayManager _tray;
    private readonly System.Windows.Forms.Timer _guardTimer;

    private IntPtr _hTaskbar = IntPtr.Zero;
    private int _dpi = 96;
    private bool _dark;
    private Rectangle _lastRect = Rectangle.Empty;
    /// <summary>设置窗口拖动/切换时的临时配置，优先于已保存配置。</summary>
    private AppConfig? _preview;
    private DateTime _lastMountAttemptUtc = DateTime.MinValue;
    private EditorPopupForm? _editor;
    private bool _disposed;

    public AppController()
    {
        _config = AppConfig.Load();

        _note = new TaskbarNoteWindow(_config);
        _note.EditRequested += (_, _) => ShowEditor();
        _note.ContextMenuRequested += (_, _) => ShowMenu(Cursor.Position);

        _tray = new TrayManager();
        _tray.EditRequested += (_, _) => ShowEditor();
        _tray.SettingsRequested += (_, _) => ShowSettings();
        _tray.AutoStartToggled += (_, enabled) => ToggleAutoStart(enabled);
        _tray.ExitRequested += (_, _) => ExitApplication();

        _host = new MessageHost();
        _host.TaskbarCreated += (_, _) => OnTaskbarCreated();
        _host.SystemSettingsChanged += (_, _) => _ = SafeSyncAsync();

        _guardTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _guardTimer.Tick += (_, _) => SafeSync();
        _guardTimer.Start();

        TryMount();
    }

    // ------------------------------------------------------------ 挂载

    private bool TryMount()
    {
        _lastMountAttemptUtc = DateTime.UtcNow;

        IntPtr hTaskbar = TaskbarHelper.FindPrimaryTaskbar();
        if (hTaskbar == IntPtr.Zero)
            return false;

        _hTaskbar = hTaskbar;
        _dpi = TaskbarHelper.GetDpi(hTaskbar);
        _dark = !TaskbarHelper.IsLightTaskbar();

        if (!_note.Attach(hTaskbar))
            return false;

        _note.SetDpi(_dpi);
        _note.SetDark(_dark);
        _lastRect = Rectangle.Empty;
        ApplyTextOptions();
        ApplyGeometry();
        _note.BringToTop();
        return true;
    }

    private void Remount()
    {
        _note.Detach();
        _hTaskbar = IntPtr.Zero;
        _lastRect = Rectangle.Empty;
        TryMount();
    }

    private void OnTaskbarCreated()
    {
        // Explorer 重启：稍等任务栏窗口重建后再挂载
        _note.Detach();
        _hTaskbar = IntPtr.Zero;
        _lastRect = Rectangle.Empty;
        _lastMountAttemptUtc = DateTime.MinValue - TimeSpan.FromSeconds(5);
        TryMount();
    }

    /// <summary>守护定时器：句柄有效性、父子关系、几何、主题、DPI、Z 序。</summary>
    private void SafeSync()
    {
        if (_disposed)
            return;

        try
        {
            DoSync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"守护 Tick 异常: {ex.Message}");
            Remount();
        }
    }

    private Task SafeSyncAsync()
    {
        SafeSync();
        return Task.CompletedTask;
    }

    private void DoSync()
    {
        IntPtr hTaskbar = TaskbarHelper.FindPrimaryTaskbar();

        // 任务栏不存在，或便签窗口已被随父窗口销毁 → 重建
        if (hTaskbar == IntPtr.Zero || !_note.IsAttached || hTaskbar != _hTaskbar)
        {
            if ((DateTime.UtcNow - _lastMountAttemptUtc).TotalMilliseconds < 1200)
                return;
            Remount();
            return;
        }

        // 父子关系被破坏（XAML 层重建等）→ 重新 SetParent
        if (Win32Api.GetParent(_note.Handle) != hTaskbar)
        {
            Win32Api.SetParent(_note.Handle, hTaskbar);
            _lastRect = Rectangle.Empty;
        }

        int dpi = TaskbarHelper.GetDpi(hTaskbar);
        if (dpi != _dpi)
        {
            _dpi = dpi;
            _note.SetDpi(dpi);
            _lastRect = Rectangle.Empty;
        }

        bool dark = !TaskbarHelper.IsLightTaskbar();
        if (dark != _dark)
        {
            _dark = dark;
            _note.SetDark(dark);
        }

        ApplyGeometry();
        _note.BringToTop();
        WatchStuckMenu();
    }

    /// <summary>
    /// 看门狗：右键菜单若因前台权限问题没能自动关闭，会一直占着鼠标输入（表现为任务栏点不动）。
    /// 菜单不是前台窗口且已弹出超过 5 秒时强制关闭。
    /// </summary>
    private void WatchStuckMenu()
    {
        if (!_tray.Menu.Visible)
            return;

        if ((DateTime.UtcNow - _tray.MenuOpenedUtc).TotalSeconds < 5)
            return;

        if (Win32Api.GetForegroundWindow() == _tray.Menu.Handle)
            return;

        try
        {
            _tray.Menu.Close(ToolStripDropDownCloseReason.AppFocusChange);
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>按任务栏客户区计算便签矩形并应用（仅变化时）。</summary>
    private void ApplyGeometry()
    {
        if (!_note.IsAttached)
            return;

        if (!TaskbarHelper.TryGetTaskbarClientSize(_hTaskbar, out int clientWidth, out int clientHeight))
            return;

        float scale = _dpi / 96f;

        // 竖直方向留白压缩到 2px：双行等间距排版需要尽量多的可用高度
        int margin = (int)Math.Round(2 * scale);
        int height = Math.Max(10, clientHeight - margin * 2);

        // 设置窗口拖动时的实时预览优先于配置文件
        int startDip = _preview?.OffsetX ?? _config.OffsetX;
        int widthDip = _preview?.Width ?? _config.Width;

        int limitPx = GetHorizontalLimitPx();
        int minWidthPx = (int)Math.Round(AppConfig.MinWidth * scale);

        int width = Math.Max(minWidthPx, (int)Math.Round(widthDip * scale));
        width = Math.Min(width, Math.Max(minWidthPx, limitPx));

        // 硬约束：右边缘不得越过屏幕宽度的 1/3
        int x = Math.Max(0, (int)Math.Round(startDip * scale));
        if (x + width > limitPx)
            x = Math.Max(0, limitPx - width);
        x = Math.Clamp(x, 0, Math.Max(0, clientWidth - width));

        int y = margin;

        var rect = new Rectangle(x, y, width, height);
        if (rect == _lastRect)
            return;

        _lastRect = rect;
        _note.SetGeometry(rect.X, rect.Y, rect.Width, rect.Height);
    }

    /// <summary>横向可用范围（物理像素）：屏幕宽度的 1/3。</summary>
    private int GetHorizontalLimitPx()
    {
        Rectangle screen = _hTaskbar != IntPtr.Zero
            ? Screen.FromHandle(_hTaskbar).Bounds
            : Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);

        return Math.Max(120, (int)Math.Round(screen.Width * AppConfig.HorizontalLimitRatio));
    }

    /// <summary>设置窗口内改动时的实时预览，预览配置优先于已保存配置。</summary>
    private void PreviewFrom(AppConfig cfg)
    {
        _preview = cfg;
        ApplyTextOptions();
        ApplyGeometry();
    }

    /// <summary>把字体、字号、字重、垂直偏移、渲染风格同步到便签（预览值优先）。</summary>
    private void ApplyTextOptions()
    {
        AppConfig cfg = _preview ?? _config;
        _note.SetTextOptions(cfg.FontFamily, cfg.FontSizeSingle, cfg.FontSizeTwo,
            cfg.FontWeight, cfg.VerticalOffset, cfg.CrispText);
    }

    // ------------------------------------------------------------ 交互

    private void ShowEditor()
    {
        if (_editor is { Visible: true })
        {
            _editor.Activate();
            return;
        }

        if (_hTaskbar == IntPtr.Zero)
            return;

        Rectangle taskbarRect = TaskbarHelper.GetTaskbarScreenRect(_hTaskbar);
        Rectangle noteRect = new(_lastRect.X, _lastRect.Y, _lastRect.Width, _lastRect.Height);

        // 便签在屏幕上的实际位置：任务栏客户区左上角 + 相对坐标
        Point origin = ClientOriginOnScreen();
        noteRect = new Rectangle(origin.X + _lastRect.X, origin.Y + _lastRect.Y, _lastRect.Width, _lastRect.Height);
        if (noteRect.Width <= 0)
            noteRect = new Rectangle(taskbarRect.Left + 160, taskbarRect.Top, 320, 40);

        var editor = new EditorPopupForm(_config.Text, _dark, _dpi, noteRect);
        _editor = editor;

        editor.FormClosed += (_, _) =>
        {
            _editor = null;
            if (editor.Saved && editor.ResultText != _config.Text)
            {
                _config.Text = editor.ResultText;
                _config.Save();
                _note.Refresh();
            }
            editor.Dispose();
        };

        editor.Show();
        editor.Activate();
    }

    /// <summary>任务栏客户区 (0,0) 对应的屏幕坐标。</summary>
    private Point ClientOriginOnScreen()
    {
        Rectangle window = TaskbarHelper.GetTaskbarScreenRect(_hTaskbar);
        if (!Win32Api.GetClientRect(_hTaskbar, out Win32Api.RECT client))
            return new Point(window.Left, window.Top);

        int borderX = (window.Width - client.Width) / 2;
        int borderY = window.Height - client.Height - borderX;
        return new Point(window.Left + Math.Max(0, borderX), window.Top + Math.Max(0, borderY));
    }

    private void ShowMenu(Point screenPoint)
    {
        _tray.SetAutoStartChecked(TaskbarHelper.IsAutoStartEnabled());
        _tray.ShowMenu(screenPoint);
    }

    private void ShowSettings()
    {
        float scale = _dpi / 96f;
        int limitDip = Math.Max(AppConfig.MinWidth, (int)Math.Round(GetHorizontalLimitPx() / scale));

        using var dialog = new SettingsForm(_config, limitDip);
        dialog.PreviewChanged += PreviewFrom;

        DialogResult result = dialog.ShowDialog();

        // 关闭后撤销预览，回到真实配置（取消也走这条路径）
        _preview = null;
        _lastRect = Rectangle.Empty;

        if (result == DialogResult.OK)
        {
            AppConfig updated = dialog.BuildConfig(_config);
            _config.OffsetX = updated.OffsetX;
            _config.Width = updated.Width;
            _config.VerticalOffset = updated.VerticalOffset;
            _config.CrispText = updated.CrispText;
            _config.FontFamily = updated.FontFamily;
            _config.FontSizeSingle = updated.FontSizeSingle;
            _config.FontSizeTwo = updated.FontSizeTwo;
            _config.FontWeight = updated.FontWeight;
            _config.FollowSystemTheme = updated.FollowSystemTheme;
            _config.CustomTextColor = updated.CustomTextColor;
            _config.ClickToEdit = updated.ClickToEdit;
            _config.Save();
        }

        ApplyTextOptions();
        ApplyGeometry();
        _note.Refresh();

        ToggleAutoStart(dialog.AutoStartChecked, silent: true);
    }

    private void ToggleAutoStart(bool enabled, bool silent = false)
    {
        TaskbarHelper.SetAutoStart(enabled);
        _tray.SetAutoStartChecked(enabled);
        if (!silent)
            _tray.ShowInfo(enabled ? "已设置为开机自启动" : "已取消开机自启动");
    }

    private void ExitApplication()
    {
        _disposed = true;
        _guardTimer.Stop();
        ExitThread();
    }

    protected override void ExitThreadCore()
    {
        _disposed = true;
        try
        {
            _guardTimer.Stop();
            _guardTimer.Dispose();
            _editor?.Close();
            _note.Dispose();
            _host.Dispose();
            _tray.Dispose();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"退出清理异常: {ex.Message}");
        }

        base.ExitThreadCore();
    }
}
