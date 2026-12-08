using TaskbarNote.Native;

namespace TaskbarNote.UI;

/// <summary>
/// 隐藏的顶层消息宿主窗口。
/// TaskbarCreated 是广播消息，只会投递给顶层窗口（HWND_MESSAGE 消息窗口收不到），
/// 因此这里创建的是一个不可见的 WS_POPUP 顶层窗口。
/// </summary>
internal sealed class MessageHost : NativeWindow, IDisposable
{
    private readonly uint _wmTaskbarCreated;

    public MessageHost()
    {
        var cp = new CreateParams
        {
            Caption = "TaskbarNoteMessageHost",
            Style = Win32Api.WS_POPUP,
            ExStyle = Win32Api.WS_EX_TOOLWINDOW,
            Parent = IntPtr.Zero,
            X = 0,
            Y = 0,
            Width = 0,
            Height = 0,
        };

        CreateHandle(cp);

        _wmTaskbarCreated = Win32Api.RegisterWindowMessage("TaskbarCreated");
    }

    /// <summary>Explorer 重启后触发。</summary>
    public event EventHandler? TaskbarCreated;

    /// <summary>系统设置变化（主题/DPI/显示）后触发，参数为变化区域名。</summary>
    public event EventHandler<string?>? SystemSettingsChanged;

    protected override void WndProc(ref Message m)
    {
        if (_wmTaskbarCreated != 0 && (uint)m.Msg == _wmTaskbarCreated)
        {
            TaskbarCreated?.Invoke(this, EventArgs.Empty);
            return;
        }

        switch (m.Msg)
        {
            case Win32Api.WM_SETTINGCHANGE:
            {
                string? area = m.LParam == IntPtr.Zero ? null : System.Runtime.InteropServices.Marshal.PtrToStringUni(m.LParam);
                SystemSettingsChanged?.Invoke(this, area);
                break;
            }

            case Win32Api.WM_THEMECHANGED:
            case Win32Api.WM_DISPLAYCHANGE:
                SystemSettingsChanged?.Invoke(this, null);
                break;
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (Handle != IntPtr.Zero)
        {
            try
            {
                DestroyHandle();
            }
            catch
            {
                // 忽略
            }
        }
    }
}
