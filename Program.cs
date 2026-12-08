namespace TaskbarNote;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // 单实例：已有实例在跑则直接退出
        using var mutex = new Mutex(initiallyOwned: true, @"Local\TaskbarNote.SingleInstance", out bool createdNew);
        if (!createdNew)
            return;

        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => System.Diagnostics.Debug.WriteLine($"UI 线程异常: {e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => System.Diagnostics.Debug.WriteLine($"未处理异常: {e.ExceptionObject}");

        Application.Run(new AppController());
    }
}
