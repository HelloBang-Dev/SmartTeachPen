using Avalonia;

namespace SmartTeachPen.App;

internal static class Program
{
    /// <summary>全机唯一的 SmartTeachPen：第二个进程只把已运行的那个叫到前面，然后自己退出。</summary>
    private const string MutexName = @"Local\SmartTeachPen.Avalonia";
    private const string ActivateName = @"Local\SmartTeachPen.Avalonia.Activate";

    private static Mutex? _single;

    [STAThread]
    public static void Main(string[] args)
    {
        var restarting = args.Any(a => a.Equals("--restart", StringComparison.OrdinalIgnoreCase));
        _single = new Mutex(true, MutexName, out var first);
        if (!first)
        {
            // 「重启」是新拉起的自己：等旧进程把互斥量让出来再接班
            if (restarting)
            {
                for (var i = 0; i < 40 && !first; i++)
                {
                    Thread.Sleep(150);
                    try { first = _single.WaitOne(0); }
                    catch (AbandonedMutexException) { first = true; }
                }
            }

            if (!first)
            {
                try
                {
                    using var ev = EventWaitHandle.OpenExisting(ActivateName);
                    ev.Set();
                }
                catch { /* 已在跑的那个还没建好事件，直接退 */ }
                return;
            }
        }

        NativeMenuTheme.Apply(true);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        GC.KeepAlive(_single);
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
