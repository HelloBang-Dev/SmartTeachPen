using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace SmartTeachPen.App;

public sealed class App : Application
{
    public static AppSettings Settings { get; private set; } = new();
    public static MainWindow? Capsule { get; private set; }
    public static TrayHost? Tray { get; private set; }
    public static PluginService Plugins { get; private set; } = null!;

    /// <summary>对外显示的版本号（预览版带 BETA 后缀，更新页/关于页/开启动画/提示弹窗统一用它）。</summary>
    public const string VersionTag = "1.1.01BETA";

    /// <summary>版本代号。</summary>
    public const string VersionName = "普奇罗米·琳达 Puchi Romi Linda";

    private static Mutex? _mutex;
    private static EventWaitHandle? _activate;
    private static Thread? _activateThread;
    private static DispatcherTimer? _weatherTimer;
    private static SplashWindow? _splash;
    private static OobeWindow? _oobe;
    private static FluentAvalonia.Styling.FluentAvaloniaTheme? _fluent;

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Light;
        // 用 FluentAvalonia 接管控件主题（影子、圆角、强调色都和 Win11/ClassIsland 一路），
        // 自绘的胶囊和批注画布仍然走 StpTheme 的调色板。
        _fluent = new FluentAvalonia.Styling.FluentAvaloniaTheme
        {
            PreferSystemTheme = false,
            PreferUserAccentColor = false,
            UseSystemFontOnWindows = false
        };
        Styles.Add(_fluent);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        AppPaths.EnsureAll();
        Settings = AppSettings.Load();
        StpTheme.Apply(Settings);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 单实例由 Program.Main 的互斥量把关（第二个进程根本起不来），这里只建「叫到前面」的事件
            _activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SmartTeachPen.Avalonia.Activate");
            _activateThread = new Thread(() =>
            {
                while (_activate.WaitOne())
                    Dispatcher.UIThread.Post(() => Capsule?.OpenSettings());
            }) { IsBackground = true, Name = "stp-activate" };

            // 首次启动：应用主体（胶囊 / 托盘 / 批注 / 插件 / 天气）全部不启动，屏幕上只露出向导。
            // 向导走完后重启整个进程，重启后才是带全部功能的正常 SmartTeachPen。
            if (!Settings.OobeDone)
            {
                _oobe = new OobeWindow(Settings, OobeStartPage());
                _oobe.Closed += (_, _) =>
                {
                    _oobe = null;
                    if (RestartAfterOobe)
                    {
                        RestartAfterOobe = false;
                        RestartApp();
                    }
                    else
                    {
                        try { Settings.Save(); } catch { }
                        ExitApp();
                    }
                };
                desktop.MainWindow = _oobe;
                _oobe.Show();
                Log.Info("首次启动：只打开欢迎向导，应用其余功能在完成向导后重启启动");
                base.OnFrameworkInitializationCompleted();
                return;
            }

            _activateThread.Start();

            // 预览版提示：这张弹窗没点过（或换了个版本号）就先弹，确认/关闭后记下来再重启进程。
            // 版式照 ClassIsland 的「欢迎使用 xx Preview」，无最小化/最大化，只有右上一个入口和「我已知晓」。
            // --beta 是调试开关：强制弹一次，关掉后不写配置、不重启（截图用，绝不能污染用户配置）。
            var forceBeta = Environment.GetCommandLineArgs().Any(a => a.Equals("--beta", StringComparison.OrdinalIgnoreCase));
            if (forceBeta || !string.Equals(Settings.BetaNoticeAccepted, VersionTag, StringComparison.Ordinal))
            {
                var beta = new BetaNoticeWindow();
                beta.Closed += (_, _) =>
                {
                    if (forceBeta)
                    {
                        Log.Info("预览版提示调试：--beta 关闭，不写配置、不重启");
                        ExitApp();
                        return;
                    }
                    Settings.BetaNoticeAccepted = VersionTag;
                    try { Settings.Save(); } catch { }
                    Log.Info($"预览版提示已确认（{VersionTag}），重启后正常启动");
                    RestartApp();
                };
                desktop.MainWindow = beta;
                beta.Show();
                Log.Info($"预览版提示：{VersionTag}，等待用户确认");
                base.OnFrameworkInitializationCompleted();
                return;
            }

            Plugins = new PluginService();

            // 天气：先读缓存垫上，再按配置的间隔刷新；STI 看板读的就是这份缓存
            WeatherService.LoadCache();

            Capsule = new MainWindow(Settings);

            // 开启动画：这段期间屏幕上只许有 splash，主栏要等动画走完才 Show
            try
            {
                _splash = new SplashWindow($"{VersionTag} {VersionName}");
                desktop.MainWindow = _splash;
                _splash.Show();
                if (Environment.GetCommandLineArgs().Any(a => a.Equals("--splash", StringComparison.OrdinalIgnoreCase)))
                {
                    // 调试用：--splash 让开启动画保持显示，不自动关闭
                    Log.Info("开启动画调试：--splash 保持显示");
                }
                else
                DispatcherTimer.RunOnce(() =>
                {
                    // 先给主栏 Show 并接管 MainWindow，再关 splash，免得关窗触发「最后一个窗口」退出
                    Capsule.Show();
                    desktop.MainWindow = Capsule;
                    Capsule.Activate();
                    _splash?.Close();
                    _splash = null;
                    // 插件（含 STI 顶栏、各插件浮层）等开启动画走完再拉起，动画期间屏幕上只有一张卡片
                    Dispatcher.UIThread.Post(() =>
                    {
                        try
                        {
                            Plugins.LoadAll();
                            // 插件加载完再重排一次主栏：用户手工加过插件入口的，按钮这时才补上
                            Capsule?.RefreshLayout();
                        }
                        catch (Exception ex) { Log.Error("插件加载失败", ex); }
                    }, DispatcherPriority.Background);
                }, TimeSpan.FromMilliseconds(3500));
            }
            catch (Exception ex) { Log.Error("开启动画失败", ex); }

            Tray = new TrayHost(Capsule);

            // 「开机时自动检查更新」：启动 6 秒后静默查一次，结果和时间写回配置（更新页就看这份）
            if (Settings.CheckUpdateOnStart)
                DispatcherTimer.RunOnce(() => _ = SilentUpdateCheck(), TimeSpan.FromSeconds(6));

            if (Settings.WeatherEnabled)
            {
                _ = WeatherService.RefreshAsync(Settings.WeatherCity);
                _weatherTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(Settings.WeatherRefreshMinutes) };
                _weatherTimer.Tick += (_, _) =>
                {
                    if (Settings.WeatherEnabled) _ = WeatherService.RefreshAsync(Settings.WeatherCity);
                };
                _weatherTimer.Start();
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--annotate", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--annotate 直接进批注模式
                Dispatcher.UIThread.Post(() => Capsule?.ToggleAnnotateDebug(), DispatcherPriority.Background);
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase)))            {
                // 调试用：--settings 打开设置窗，--page 组件 / 时钟 … 直接跳到某一页
                // 主栏可能还没建好，等它起来再开，不然这条命令会被直接吞掉
                var pageId = StartupPageId();
                var tries = 0;
                DispatcherTimer.Run(() =>
                {
                    if (Capsule is null && ++tries < 40) return true;
                    if (Capsule is not null) Capsule.OpenSettings(pageId);
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--tray-menu", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--tray-menu 直接把托盘的自绘菜单弹出来
                var n = 0;
                DispatcherTimer.Run(() =>
                {
                    if (Capsule is null && ++n < 40) return true;
                    Log.Info($"托盘菜单调试：Capsule={(Capsule is null ? "null" : "ok")} Tray={(Tray is null ? "null" : "ok")}");
                    Tray?.ShowMenu(keepOpen: true);
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--editor", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--editor 直接开「编辑主界面」（组件库 + 组件 + 预览）
                Dispatcher.UIThread.Post(() => new IslandEditor(Settings).Show(), DispatcherPriority.Background);
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--kit", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--kit 进批注并直接拉开「形状 · 函数 · 尺规」面板
                var args = Environment.GetCommandLineArgs();
                var tries = 0;
                DispatcherTimer.Run(() =>
                {
                    if (Capsule is null && ++tries < 40) return true;
                    if (Capsule is not null)
                    {
                        Capsule.ToggleAnnotateDebug();
                        DispatcherTimer.RunOnce(() =>
                        {
                            Capsule?.OpenDrawKitDebug();
                            Capsule?.CloseToolsDebug();
                            var fnIdx = Array.FindIndex(args, x => x.Equals("--fn", StringComparison.OrdinalIgnoreCase));
                            if (fnIdx >= 0 && fnIdx + 1 < args.Length)
                                Capsule?.AddFunctionDebug(args[fnIdx + 1]);
                            if (args.Any(x => x.Equals("--demo", StringComparison.OrdinalIgnoreCase)))
                                Capsule?.AddShapeDemo();
                        }, TimeSpan.FromMilliseconds(400));
                    }
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            var sayArgs = Environment.GetCommandLineArgs();
            for (var i = 0; i < sayArgs.Length - 1; i++)
            {
                if (!sayArgs[i].Equals("--say", StringComparison.OrdinalIgnoreCase)) continue;
                // 调试用：--say 后面跟一句话，直接试 TTS（验证 Edge 语音通不通）
                var text = sayArgs[i + 1];
                Dispatcher.UIThread.Post(() =>
                {
                    Log.Info($"TTS 试听（{Tts.Engine()}）：{text}");
                    Tts.Speak(text, (int)Settings.TtsRate, Settings.TtsVoice);
                }, DispatcherPriority.Background);
                break;
            }
            desktop.Exit += (_, _) =>
            {
                Settings.Save();
                Plugins.Shutdown();
            };

            Log.Info($"SmartTeachPen {Version} 启动 · 插件 {Plugins.Plugins.Count} 个 · {(Settings.Dark ? "深色" : "浅色")}");
        }

        base.OnFrameworkInitializationCompleted();
    }

    public static string Version => VersionTag;

    /// <summary>开机静默检查更新：结果写回配置，有新版本只在主栏弹一行提示。</summary>
    private static async Task SilentUpdateCheck()
    {
        var r = await UpdateCheck.CheckAsync();
        Settings.LastUpdateCheck = r.Error is not null ? "error:" + r.Error
            : r.HasNew ? "new:" + r.Latest
            : "none";
        Settings.LastUpdateTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        Settings.Save();
        if (r.Error is null && r.HasNew)
            Capsule?.ShowToast($"有新版本 v{r.Latest}，设置 → 更新 里可查看");
    }

    /// <summary>调试用：--page 后面跟页面 id 或页标题，返回要直接打开的设置页。</summary>
    private static string? StartupPageId()
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i < args.Length - 1; i++)
            if (args[i].Equals("--page", StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }

    public static void ExitApp()
    {
        try { Settings.Save(); } catch { }
        if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }

    /// <summary>向导走完时置为 true：关闭向导后不是退出，而是重启一个带全部功能的 SmartTeachPen。</summary>
    public static bool RestartAfterOobe { get; set; }

    /// <summary>
    /// 重启自身：先放掉单实例互斥量，再把当前进程以同样的参数（去掉 --oobe-step）拉起来，最后关掉自己。
    /// 欢迎向导走完、预览版提示确认都走这里。
    /// </summary>
    private static void RestartApp()
    {
        var exe = Environment.ProcessPath;
        try { Settings.Save(); } catch { }
        try
        {
            if (_mutex is not null)
            {
                try { _mutex.ReleaseMutex(); } catch { /* 不是持有线程就算了 */ }
                _mutex.Dispose();
                _mutex = null;
            }
            Program.ReleaseSingle();
            _activate?.Dispose();
            _activate = null;
        }
        catch (Exception ex) { Log.Error("释放单实例句柄失败", ex); }

        try
        {
            if (!string.IsNullOrEmpty(exe))
            {
                var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
                psi.ArgumentList.Add("--restart");
                var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
                for (var i = 0; i < args.Length; i++)
                {
                    if (!args[i].Equals("--oobe-step", StringComparison.OrdinalIgnoreCase)) continue;
                    args[i] = string.Empty;
                    if (i + 1 < args.Length) args[i + 1] = string.Empty;
                }
                foreach (var a in args)
                    if (!string.IsNullOrWhiteSpace(a)) psi.ArgumentList.Add(a);
                System.Diagnostics.Process.Start(psi);
                Log.Info("向导已完成，正在重启 SmartTeachPen");
            }
        }
        catch (Exception ex) { Log.Error("重启失败，改为直接退出", ex); }

        ExitApp();
    }

    /// <summary>改配置后统一走这里：刷新调色板 + Fluent 变体 + 通知窗口重建。</summary>
    /// <summary>调试用：--oobe-step N 直接从第 N 页开始（1 基）。</summary>
    private static int OobeStartPage()
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i < args.Length - 1; i++)
            if (args[i].Equals("--oobe-step", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[i + 1], out var n))
                return Math.Max(0, n - 1);
        return 0;
    }

    public static void ApplyTheme()
    {
        if (Current is App app)
            app.RequestedThemeVariant = Settings.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        StpTheme.Apply(Settings);
        if (_fluent != null)
            _fluent.CustomAccentColor = StpTheme.Current.Accent;
        NativeMenuTheme.Apply(Settings.Dark);
    }
}







