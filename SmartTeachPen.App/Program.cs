using System.Diagnostics;
using Avalonia;

namespace SmartTeachPen.App;

internal static class Program
{
    /// <summary>全机唯一的 SmartTeachPen：第二个进程不再直接退出，而是弹一次「重启向导」。</summary>
    /// <remarks>Windows 用 Local\ 前缀做会话隔离；Unix 上 .NET 的 Mutex/Event 名不允许反斜杠，所以留空。</remarks>
    private static readonly string MutexName = PlatformBridge.Scope + "SmartTeachPen.Avalonia";
    private static readonly string ActivateName = PlatformBridge.Scope + "SmartTeachPen.Avalonia.Activate";

    /// <summary>「请重启」信号：重启向导确认后打到这个事件上，正在跑的实例收到就自己退。</summary>
    public static readonly string ShutdownName = PlatformBridge.Scope + "SmartTeachPen.Avalonia.Shutdown";

    private static Mutex? _single;

    /// <summary>这次启动是第二个实例：不初始化主栏与插件，只弹一次「重启向导」。</summary>
    public static bool SecondInstance { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        var restarting = args.Any(a => a.Equals("--restart", StringComparison.OrdinalIgnoreCase));
        _single = new Mutex(true, MutexName, out var first);
        if (!first)
        {
            if (restarting)
            {
                // 「重启」是新拉起的自己：等旧进程把互斥量让出来再接班
                for (var i = 0; i < 40 && !first; i++)
                {
                    Thread.Sleep(150);
                    try { first = _single.WaitOne(0); }
                    catch (AbandonedMutexException) { first = true; }
                }
            }

            if (!first)
            {
                if (restarting)
                {
                    // 旧实例迟迟不让位：叫它出来，自己退出，别两个进程抢同一个数据目录
                    try
                    {
                        using var ev = EventWaitHandle.OpenExisting(ActivateName);
                        ev.Set();
                    }
                    catch { /* 已在跑的那个还没建好事件，直接退 */ }
                    return;
                }

                // 普通启动但已经有一个在跑：这一轮只弹「重启向导」，由用户决定要不要重启
                SecondInstance = true;
            }
        }

        NativeMenuTheme.Apply(true);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        GC.KeepAlive(_single);
    }

    /// <summary>
    /// 重启向导点「重启」时调用：先请求正在跑的实例退出，再拉起一个带 --restart 的新实例。
    /// 新实例会等互斥量让出来再接班，所以这里只负责发信号和起进程。
    /// </summary>
    public static void RestartRunningInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ShutdownName, out var ev))
            {
                using (ev) ev.Set();
            }
        }
        catch { /* 对方没建事件就算了，下面的新实例照样能接班 */ }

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

    /// <summary>重启前放掉互斥量，让新进程立刻能接上。</summary>
    public static void ReleaseSingle()
    {
        if (_single is null) return;
        try { _single.ReleaseMutex(); } catch { }
        _single.Dispose();
        _single = null;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
