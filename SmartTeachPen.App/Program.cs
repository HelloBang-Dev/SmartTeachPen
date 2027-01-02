using System.Diagnostics;
using Avalonia;

namespace SmartTeachPen.App;

internal static class Program
{
    /// <summary>单实例 + 进程间打招呼，Windows 走命名 Mutex/Event，Unix 走锁文件与 socket。</summary>
    public static readonly InstanceSignals Signals = new();

    /// <summary>这次启动是第二个实例：不初始化主栏与插件，只弹一次「重启向导」。</summary>
    public static bool SecondInstance { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        var restarting = args.Any(a => a.Equals("--restart", StringComparison.OrdinalIgnoreCase));

        if (!Signals.Claim(restarting))
        {
            if (restarting)
            {
                // 旧实例迟迟不让位：叫它出来，自己退出，别两个进程抢同一个数据目录
                Signals.NotifyActivate();
                return;
            }

            // 普通启动但已经有一个在跑：这一轮只弹「重启向导」，由用户决定要不要重启
            SecondInstance = true;
        }

        NativeMenuTheme.Apply(true);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        Signals.Release();
    }

    /// <summary>
    /// 重启向导点「重启」时调用：先请求正在跑的实例退出，再拉起一个带 --restart 的新实例。
    /// 新实例会等单实例让出来再接班，所以这里只负责发信号和起进程。
    /// </summary>
    public static void RestartRunningInstance()
    {
        Signals.NotifyShutdown();

        // 给旧实例一点收尾时间（保存配置、关窗），新实例自己还会再等最多 6 秒
        try { Thread.Sleep(1200); } catch { }

        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Arguments = "--restart"
            });
        }
        catch { /* 起不来就只退出，用户还能手动再开 */ }
    }

    /// <summary>重启前放掉单实例权，让新进程立刻能接上。</summary>
    public static void ReleaseSingle() => Signals.Release();

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
