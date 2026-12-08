using Microsoft.Win32;

namespace TaskbarNote.Native;

/// <summary>任务栏 / 主题 / 开机自启相关的辅助方法。</summary>
internal static class TaskbarHelper
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "TaskbarNote";

    /// <summary>系统主任务栏（Shell_TrayWnd）。找不到返回 IntPtr.Zero。</summary>
    public static IntPtr FindPrimaryTaskbar()
    {
        IntPtr h = Win32Api.FindWindow("Shell_TrayWnd", null);
        if (h == IntPtr.Zero)
            h = Win32Api.FindWindow("Shell_TrayWnd", string.Empty);
        return h;
    }

    /// <summary>任务栏当前是否为浅色主题。</summary>
    public static bool IsLightTaskbar()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            object? value = key?.GetValue("SystemUsesLightTheme");
            return value switch
            {
                int i => i != 0,
                long l => l != 0,
                _ => false,
            };
        }
        catch
        {
            return false;
        }
    }

    /// <summary>任务栏窗口 DPI（缩放到 96 为基准）。</summary>
    public static int GetDpi(IntPtr hwnd)
    {
        try
        {
            uint dpi = Win32Api.GetDpiForWindow(hwnd);
            return dpi is >= 72 and <= 480 ? (int)dpi : 96;
        }
        catch
        {
            return 96;
        }
    }

    /// <summary>任务栏客户区尺寸（物理像素）。</summary>
    public static bool TryGetTaskbarClientSize(IntPtr hTaskbar, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (hTaskbar == IntPtr.Zero || !Win32Api.GetClientRect(hTaskbar, out Win32Api.RECT rc))
            return false;
        if (rc.Width <= 0 || rc.Height <= 0)
            return false;
        width = rc.Width;
        height = rc.Height;
        return true;
    }

    /// <summary>任务栏在屏幕上的矩形（物理像素），用于定位编辑浮窗。</summary>
    public static Rectangle GetTaskbarScreenRect(IntPtr hTaskbar)
    {
        if (hTaskbar != IntPtr.Zero && Win32Api.GetWindowRect(hTaskbar, out Win32Api.RECT rc))
            return rc.ToRectangle();
        return Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
    }

    // ------------------------------------------------------------ 开机自启

    public static string? GetExecutablePath()
    {
        // 单文件发布时 ProcessPath 指向 exe 本体；不要用 Assembly.Location（单文件下为空）
        string? path = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
            return path;

        string? dir = AppContext.BaseDirectory;
        if (string.IsNullOrEmpty(dir))
            return null;

        foreach (string candidate in Directory.EnumerateFiles(dir, "TaskbarNote.exe", SearchOption.TopDirectoryOnly))
            return candidate;

        return null;
    }

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValueName) is string s && s.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public static void SetAutoStart(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled)
            {
                string? exe = GetExecutablePath();
                if (string.IsNullOrEmpty(exe))
                    return;
                key.SetValue(RunValueName, $"\"{exe}\"");
            }
            else if (key.GetValue(RunValueName) is not null)
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"设置开机自启失败: {ex.Message}");
        }
    }
}
