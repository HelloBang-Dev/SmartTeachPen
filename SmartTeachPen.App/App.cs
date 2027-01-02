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

    /// <summary>手掌擦校准档案（手掌面积/等效半径/开关）。</summary>
    public static PalmProfile Palm { get; private set; } = PalmProfile.Load();

    /// <summary>当前屏幕每像素多少毫米（X 方向，读自 EDID）。手掌判定全靠它。</summary>
    public static double PalmMmPerPx { get; set; } = 0.264;

    /// <summary>点名名单和「这一轮抽过谁」：浮窗与 STI 顶栏两条展示渠道共用。</summary>
    public static NamePicker RollNames { get; } = new();

    /// <summary>屏幕物理尺寸标定一次，多屏切换时再调。</summary>
    public static void CalibrateScreen(Avalonia.Controls.Window? win)
    {
        try
        {
            var screens = win?.Screens;
            var scr = screens?.Primary ?? screens?.All.FirstOrDefault();
            if (scr is null) return;
            var w = (int)(scr.Bounds.Width + 0.5);
            var h = (int)(scr.Bounds.Height + 0.5);
            ScreenMm.Init(w, h);
            var mm = ScreenMm.MmPerPx(w, h);
            PalmMmPerPx = mm.X > 0 ? mm.X : 0.264;
            Log.Info($"屏幕物理尺寸 {(int)ScreenMm.WidthMm}×{(int)ScreenMm.HeightMm}mm " +
                     $"(EDID={ScreenMm.FromEdid}) → {PalmMmPerPx:0.0000} mm/px @ {w}×{h}");
        }
        catch (Exception ex)
        {
            Log.Error("屏幕物理尺寸标定失败", ex);
        }
    }

    /// <summary>对外显示的版本号（预览版带 Preview 后缀，更新页/关于页/开启动画/提示弹窗统一用它）。</summary>
    public const string VersionTag = "1.1.01 Preview";

    /// <summary>版本代号。</summary>
    public const string VersionName = "普奇罗米·琳达 Puchi Romi Linda";

    private static Mutex? _mutex;
    private static EventWaitHandle? _activate;
    private static EventWaitHandle? _shutdown;
    private static Thread? _shutdownThread;
    private static Thread? _activateThread;
    private static DispatcherTimer? _weatherTimer;
    private static SplashWindow? _splash;
    private static OobeWindow? _oobe;
    private static FluentAvalonia.Styling.FluentAvaloniaTheme? _fluent;

    /// <summary>
    /// 让用户挑一个文件（导入插件包用）。filter 取 "stpspi" 或 "cipx"；取消/失败时回调收到 null。
    /// 插件通过 IStpHost.PickFile 调进来，这里统一用主栏窗口当顶层，回调回 UI 线程。
    /// </summary>
    public static void PickFileAsync(string filter, string title, Action<string?> then)
    {
        var ext = (filter ?? "").Trim().TrimStart('.');
        if (ext.Length == 0) ext = "stpspi";
        var top = (Avalonia.Controls.TopLevel?)Capsule
                  ?? (Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (top is null)
        {
            then(null);
            return;
        }

        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                var result = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = title,
                    AllowMultiple = false,
                    FileTypeFilter = new[]
                    {
                        new Avalonia.Platform.Storage.FilePickerFileType($"SmartTeachPen 插件包（.{ext}）")
                        {
                            Patterns = new[] { "*." + ext }
                        }
                    }
                });
                then(result.Count > 0 ? result[0].Path.LocalPath : null);
            }
            catch (Exception ex)
            {
                Log.Error("选文件失败", ex);
                then(null);
            }
        });
    }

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
        // 每次启动先看数据目录：没有 data 就当成全新安装 —— 建好目录，并且强制走一遍欢迎向导
        var freshData = !Directory.Exists(AppPaths.Data);
        AppPaths.EnsureAll();
        Settings = AppSettings.Load();
        if (freshData)
        {
            Settings.OobeDone = false;
            try { Settings.Save(); } catch { }
            Log.Info("数据目录不存在：按全新安装处理，重建 data 并重走欢迎向导");
        }
        StpTheme.Apply(Settings);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 已有实例在跑，这一轮只是「第二个实例」：不初始化主栏和插件，只弹一次重启向导
            if (Program.SecondInstance)
            {
                var prompt = new RestartPromptWindow();
                desktop.MainWindow = prompt;
                prompt.Show();
                Log.Info("检测到已有实例在运行，弹出重启向导");
                base.OnFrameworkInitializationCompleted();
                return;
            }

            // 单实例由 Program.Main 的互斥量把关（第二个进程根本起不来），这里只建「叫到前面」的事件
            _activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SmartTeachPen.Avalonia.Activate");
            _activateThread = new Thread(() =>
            {
                while (_activate.WaitOne())
                    Dispatcher.UIThread.Post(() => Capsule?.OpenSettings());
            }) { IsBackground = true, Name = "stp-activate" };

            // 「重启向导」确认后，第二个实例往这个事件上打一枪，本实例收到就保存并退出
            _shutdown = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShutdownName);
            _shutdownThread = new Thread(() =>
            {
                try
                {
                    while (_shutdown.WaitOne())
                        Dispatcher.UIThread.Post(() =>
                        {
                            Log.Info("收到重启请求，退出当前实例");
                            ExitApp();
                        });
                }
                catch (Exception ex) { Log.Error("重启信号监听结束", ex); }
            }) { IsBackground = true, Name = "stp-shutdown" };

            // 首次启动：应用主体（胶囊 / 托盘 / 批注 / 插件 / 天气）全部不启动，屏幕上只露出向导。
            // 向导走完后重启整个进程，重启后才是带全部功能的正常 SmartTeachPen。
            // --no-oobe 只给调试用：跳过向导判定、不改配置，方便单独看某个窗口的造型
            if (!Settings.OobeDone && !Environment.GetCommandLineArgs().Any(a => a.Equals("--no-oobe", StringComparison.OrdinalIgnoreCase)))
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
            _shutdownThread.Start();

            // 「预览版告知」：每次开启应用都先弹这一张（不再按版本号只记一次）。
            // 点「我已知晓」或右上角关闭 → 记一笔并重启，这一轮重启带 --skip-beta，直接进主栏，
            // 不会自己又弹一次；除此之外的任何重启（设置里重启、托盘重启、向导走完）都不带这个标记，
            // 起来照样先弹一次，符合「只要应用开启就要先弹」。
            // --beta 是调试开关：强制弹一次，关掉后不写配置、不重启（截图用，绝不能污染用户配置）。
            var argv = Environment.GetCommandLineArgs();
            var forceBeta = argv.Any(a => a.Equals("--beta", StringComparison.OrdinalIgnoreCase));
            var skipBeta = argv.Any(a => a.Equals("--skip-beta", StringComparison.OrdinalIgnoreCase));
            if (forceBeta || !skipBeta)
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
                    Log.Info($"预览版提示已确认（{VersionTag}），重启后进主栏");
                    RestartApp(skipBeta: true);
                };
                desktop.MainWindow = beta;
                beta.Show();
                Log.Info($"预览版提示：{VersionTag}，等待用户确认");
                base.OnFrameworkInitializationCompleted();
                return;
            }

            Plugins = new PluginService();
            // 插件设置页一到齐就让设置窗重建导航：每个带设置界面的插件都单独一项，不用关窗重开
            Plugins.SettingsChanged += () => Dispatcher.UIThread.Post(() =>
            {
                try { Capsule?.RefreshSettingsPages(); } catch { }
            }, DispatcherPriority.Background);

            // 天气：先读缓存垫上，再按配置的间隔刷新；STI 看板读的就是这份缓存
            WeatherService.LoadCache();

            Capsule = new MainWindow(Settings);
            CalibrateScreen(Capsule);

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

            // 提醒常用句提前合成进缓存：上课提醒响的时候不用等网络
            Tts.WarmReminders();

            // 统一提醒接口的配置要先在位：插件加载时会往里登记自己的提供方
            Reminders.Instance.Load();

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

            if (Environment.GetCommandLineArgs().Any(a =>
                    a.Equals("--rollcall", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("--rollcall-demo", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("--rollcall-sti", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("--rollcall-both", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("--rollcall-window", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--rollcall 直接弹点名浮层；--rollcall-demo 用内置示例名单，不动用户配置；
                // --rollcall-sti 临时把渠道切成 STI 顶栏，看名字有没有推到那一条上
                var rcDemo = Environment.GetCommandLineArgs().Any(a => a.Equals("--rollcall-demo", StringComparison.OrdinalIgnoreCase));
                if (Environment.GetCommandLineArgs().Any(a => a.Equals("--rollcall-sti", StringComparison.OrdinalIgnoreCase)))
                    Settings.RollCallChannel = "sti";
                // --rollcall-window 只把渠道切到浮窗，看玻璃卡片本身
                if (Environment.GetCommandLineArgs().Any(a => a.Equals("--rollcall-window", StringComparison.OrdinalIgnoreCase)))
                    Settings.RollCallChannel = "window";
                // --rollcall-both 看「两者都要」：同一个人既推顶栏又弹浮窗
                if (Environment.GetCommandLineArgs().Any(a => a.Equals("--rollcall-both", StringComparison.OrdinalIgnoreCase)))
                    Settings.RollCallChannel = "both";
                var rcTries = 0;
                var stiTries = 0;
                DispatcherTimer.Run(() =>
                {
                    if ((Capsule is null || !Capsule.IsVisible) && ++rcTries < 80) return true;
                    // STI 渠道要等插件加载完（顶栏窗口在插件实例里）才点得动
                    if (Settings.RollCallChannel == "sti")
                    {
                        if (!RollCallBridge.Ready && ++rcTries < 120) return true;
                        if (++stiTries < 90) return true;   // 避开启动那一波上课提醒，约 13 秒
                    }
                    Capsule?.OpenRollCall(rcDemo);
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--drag-test", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--drag-test 程序内模拟拖动 24 步，日志里看位置有没有被拽回
                var dtTries = 0;
                DispatcherTimer.Run(() =>
                {
                    if ((Capsule is null || !Capsule.IsVisible) && ++dtTries < 80) return true;
                    Capsule?.DragSelfTest();
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--mode-cycle", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--mode-cycle 走「批注 → 橡皮 → 笔」，日志里看三态有没有切对
                var mcTries = 0;
                DispatcherTimer.Run(() =>
                {
                    if ((Capsule is null || !Capsule.IsVisible) && ++mcTries < 80) return true;
                    Capsule?.ModeCycleDebug();
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--accent-picker", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--accent-picker 直接弹出「自定义主题色」对话框，便于核对色格与 HEX 输入
                var apTries = 0;
                DispatcherTimer.Run(() =>
                {
                    if ((Capsule is null || !Capsule.IsVisible) && ++apTries < 80) return true;
                    _ = AccentPicker.Pick(Capsule!, Settings.Accent);
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--sti-ripple", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--sti-ripple 让 STI 播一次它自己的提醒强调特效，核对顶端居中 + 颜色是否跟主程序一致
                var srTries = 0;
                DispatcherTimer.Run(() =>
                {
                    var inst = Plugins.Plugins.FirstOrDefault(p =>
                        string.Equals(p.Manifest.Id, IslandBridge.PluginId, StringComparison.OrdinalIgnoreCase))?.Instance;
                    var play = inst?.GetType().Assembly.GetType("SmartTeachIsland.EffectOverlay")?.GetMethod("Play");
                    if (play is null) return ++srTries < 80;
                    play.Invoke(null, null);
                    Log.Info("STI 强调特效调试触发");
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--sti-remind", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--sti-remind 让 STI 走一遍完整提醒（波纹 + 顶栏色条 + TTS），验收提醒样式
                var rmTries = 0;
                DispatcherTimer.Run(() =>
                {
                    var asm = Plugins.Plugins.FirstOrDefault(p =>
                        string.Equals(p.Manifest.Id, IslandBridge.PluginId, StringComparison.OrdinalIgnoreCase))?.Instance?.GetType().Assembly;
                    var m = asm?.GetType("SmartTeachIsland.Reminders")?.GetMethod("Show");
                    if (m is null) return ++rmTries < 80;
                    // 等顶栏真正排好版再发（LastRect.Width > 0），否则会落到独立横幅分支，跟顶栏那条叠成两条
                    var rect = asm!.GetType("SmartTeachIsland.IslandBar")
                        ?.GetProperty("LastRect", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                        ?.GetValue(null);
                    var width = rect is Avalonia.PixelRect pr ? pr.Width : 0;
                    if (width <= 0 && ++rmTries < 80) return true;
                    var ps = m.GetParameters();
                    var argv = new object?[ps.Length];
                    argv[0] = "上课";
                    argv[1] = "";
                    if (ps.Length > 2) argv[2] = "\uE946";
                    for (var i = 3; i < ps.Length; i++) argv[i] = ps[i].DefaultValue;
                    m.Invoke(null, argv);
                    Log.Info("STI 提醒调试触发");
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--eraser-panel", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--eraser-panel 进批注 + 开橡皮 + 弹橡皮面板
                var erTries = 0;
                DispatcherTimer.Run(() =>
                {
                    if ((Capsule is null || !Capsule.IsVisible) && ++erTries < 80) return true;
                    Capsule?.EraserPanelDebug();
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--annotate", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--annotate 直接进批注模式
                Dispatcher.UIThread.Post(() => Capsule?.ToggleAnnotateDebug(), DispatcherPriority.Background);
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--drawkit", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--drawkit 直接进批注并弹形状面板（截图核对缩略图）
                DispatcherTimer.RunOnce(() => Capsule?.DrawKitDebug(), TimeSpan.FromMilliseconds(2600));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.StartsWith("--ink-erase-test", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--ink-erase-test[=笔数] 塞满板书后横扫橡皮，量擦除与重绘开销
                var rawE = Environment.GetCommandLineArgs()
                    .FirstOrDefault(a => a.StartsWith("--ink-erase-test", StringComparison.OrdinalIgnoreCase));
                var eraseCount = 300;
                if (rawE is not null && rawE.Contains('=') &&
                    int.TryParse(rawE[(rawE.IndexOf('=') + 1)..], out var parsedE)) eraseCount = parsedE;
                var eraseTries = 0;
                DispatcherTimer.Run(() =>
                {
                    if ((Capsule is null || !Capsule.IsVisible) && ++eraseTries < 80) return true;
                    Capsule?.InkEraseTestDebug(eraseCount);
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.StartsWith("--ink-stress", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--ink-stress[=笔数] 进批注并塞满板书，压测画布重绘
                var raw = Environment.GetCommandLineArgs()
                    .FirstOrDefault(a => a.StartsWith("--ink-stress", StringComparison.OrdinalIgnoreCase));
                var inkCount = 300;
                if (raw is not null && raw.Contains('=') &&
                    int.TryParse(raw[(raw.IndexOf('=') + 1)..], out var parsedInk)) inkCount = parsedInk;
                var inkTries = 0;
                DispatcherTimer.Run(() =>
                {
                    if ((Capsule is null || !Capsule.IsVisible) && ++inkTries < 80) return true;
                    Capsule?.InkStressDebug(inkCount);
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--circle-test", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--circle-test 摆好圆规并直接触发一次画圆动画
                var circleTries = 0;
                DispatcherTimer.Run(() =>
                {
                    if ((Capsule is null || !Capsule.IsVisible) && ++circleTries < 80) return true;
                    Capsule?.CircleDebug();
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a =>
                    a.StartsWith("--ruler", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--ruler=line|tri45|tri60|protractor|compass 进批注并直接把尺规摆出来
                var rawRuler = Environment.GetCommandLineArgs()
                    .FirstOrDefault(a => a.StartsWith("--ruler", StringComparison.OrdinalIgnoreCase));
                var rulerMode = "line";
                if (rawRuler is not null && rawRuler.Contains('='))
                    rulerMode = rawRuler[(rawRuler.IndexOf('=') + 1)..].Trim();
                var rulerTries = 0;
                DispatcherTimer.Run(() =>
                {
                    if ((Capsule is null || !Capsule.IsVisible) && ++rulerTries < 80) return true;
                    Capsule?.RulerDebug(rulerMode);
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--shape-select", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--shape-select 画一个矩形并切到形状选择档（截图核对主栏按钮）
                DispatcherTimer.RunOnce(() => Capsule?.ShapeSelectDebug(), TimeSpan.FromMilliseconds(2600));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--font-check", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--font-check 逐个码位验证图标字体（内嵌字体在 macOS/Linux 上必须全覆盖这 68 个）
                DispatcherTimer.RunOnce(() =>
                {
                    try
                    {
                        var tf = new Avalonia.Media.Typeface(Ui.GlyphFont);
                        if (!Avalonia.Media.FontManager.Current.TryGetGlyphTypeface(tf, out var gt))
                        {
                            Log.Warn($"字体检查：无法解析图标字体 {Ui.GlyphFont}");
                            return;
                        }
                        uint[] codes = {
                            0xE700,0xE706,0xE707,0xE708,0xE70D,0xE70E,0xE70F,0xE711,0xE713,0xE716,0xE71B,0xE71C,
                            0xE71D,0xE722,0xE72A,0xE72B,0xE72E,0xE734,0xE737,0xE738,0xE739,0xE73E,0xE74A,0xE74D,
                            0xE753,0xE75C,0xE768,0xE769,0xE76C,0xE777,0xE77B,0xE787,0xE790,0xE793,0xE7A7,0xE7C9,
                            0xE7E8,0xE7ED,0xE7EF,0xE7F4,0xE823,0xE83F,0xE895,0xE897,0xE8A1,0xE8A5,0xE8A7,0xE8AB,
                            0xE8B3,0xE8B7,0xE8D0,0xE8D2,0xE8D6,0xE8F1,0xE8FD,0xE916,0xE946,0xE9C8,0xE9CA,0xE9CB,
                            0xE9CE,0xE9CF,0xE9D0,0xE9D9,0xEA3A,0xEA86,0xEA8F,0xEDA2
                        };
                        var miss = codes.Where(c => !gt.TryGetGlyph(c, out _)).Select(c => c.ToString("X4")).ToList();
                        Log.Info($"字体检查：{gt.FamilyName} · 码位命中 {codes.Length - miss.Count}/{codes.Length}"
                               + (miss.Count == 0 ? "" : " · 缺 " + string.Join(",", miss)));
                    }
                    catch (Exception ex) { Log.Warn($"字体检查失败：{ex.Message}"); }
                }, TimeSpan.FromSeconds(3));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--settings 启动后直接打开设置窗（截图核对导航图标）
                DispatcherTimer.RunOnce(() =>
                {
                    try { Capsule?.OpenSettings(); } catch (Exception ex) { Log.Warn($"打开设置失败：{ex.Message}"); }
                }, TimeSpan.FromMilliseconds(2600));
            }

            if (Environment.GetCommandLineArgs().Any(a =>
                    a.Equals("--palm-test", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("--palm-draw", StringComparison.OrdinalIgnoreCase)))
            {
                // 调试用：--palm-test 进批注、铺几条线、模拟手掌擦一下（本机没有触控屏也能验收算法）
                // --palm-draw 只铺线不擦，用来对照「线到底画上去了没有」
                var palmErase = Environment.GetCommandLineArgs().Any(a => a.Equals("--palm-test", StringComparison.OrdinalIgnoreCase));
                var palmTries = 0;
                DispatcherTimer.Run(() =>
                {
                    if ((Capsule is null || !Capsule.IsVisible) && ++palmTries < 80) return true;
                    Capsule?.PalmSelfTest(palmErase);
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase)))            {
                // 调试用：--settings 打开设置窗，--page 组件 / 时钟 … 直接跳到某一页
                // 主栏可能还没建好，等它起来再开，不然这条命令会被直接吞掉
                var pageId = StartupPageId();
                var tries = 0;
                var waited = 0;
                DispatcherTimer.Run(() =>
                {
                    // 开启动画期间主栏是隐藏的，这时候建设置窗会被随后的重排吃掉，
                    // 等主栏真正常驻了再开
                    if ((Capsule is null || !Capsule.IsVisible) && ++tries < 60) return true;
                    // 插件在宿主起来后 ~2 秒内陆续挂载，挂载过程会重建设置窗导航（旧窗被关掉），
                    // 所以放到插件全部就位之后再开，否则开着开着就自己没了
                    waited += 150;
                    if (waited < 4000) return true;
                    if (Capsule is { IsVisible: true }) Capsule.OpenSettings(pageId);
                    return false;
                }, TimeSpan.FromMilliseconds(150));
            }

            var installIdx = Array.FindIndex(Environment.GetCommandLineArgs(), a => a.Equals("--install", StringComparison.OrdinalIgnoreCase));
            if (installIdx >= 0 && installIdx + 1 < Environment.GetCommandLineArgs().Length)
            {
                // 命令行装包：SmartTeachPen.exe --install D:\xx.stpspi（也认 .cipx）
                var pkg = Environment.GetCommandLineArgs()[installIdx + 1];
                Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        if (pkg.EndsWith(".cipx", StringComparison.OrdinalIgnoreCase))
                        {
                            var to = Plugins.InstallCiPackage(pkg);
                            Log.Info($"命令行导入 CI 包：{to}");
                        }
                        else
                        {
                            var id = Plugins.InstallPackage(pkg);
                            Log.Info($"命令行安装插件包：{id}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error("命令行安装插件包失败", ex);
                    }
                }, DispatcherPriority.Background);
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
    /// <summary>
    /// 冷重启自己。skipBeta=true 只给「预览版提示确认后」那一次用：重启起来直接进主栏；
    /// 其它场合（向导走完、设置里重启、托盘重启）一律不带，重启后照常先弹预览提示。
    /// </summary>
    private static void RestartApp(bool skipBeta = false)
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
                if (skipBeta) psi.ArgumentList.Add("--skip-beta");
                var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
                for (var i = 0; i < args.Length; i++)
                {
                    if (!args[i].Equals("--oobe-step", StringComparison.OrdinalIgnoreCase)) continue;
                    args[i] = string.Empty;
                    if (i + 1 < args.Length) args[i + 1] = string.Empty;
                }
                foreach (var a in args)
                {
                    if (string.IsNullOrWhiteSpace(a)) continue;
                    // 这三个由本次重启自己决定，不能把上一轮的抄过去（否则「重启后要弹提示」会被继承的标记吃掉）
                    if (a.Equals("--restart", StringComparison.OrdinalIgnoreCase)) continue;
                    if (a.Equals("--skip-beta", StringComparison.OrdinalIgnoreCase)) continue;
                    if (a.Equals("--beta", StringComparison.OrdinalIgnoreCase)) continue;
                    psi.ArgumentList.Add(a);
                }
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
        // 主题包里的玻璃段先读进来，下面所有窗口重画时才拿得到新的玻璃参数
        GlassTheme.Load(Settings.ThemePackPath);
        if (Current is App app)
            app.RequestedThemeVariant = Settings.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        StpTheme.Apply(Settings);
        if (_fluent != null)
            _fluent.CustomAccentColor = StpTheme.Current.Accent;
        NativeMenuTheme.Apply(Settings.Dark);
        // STI 顶栏提醒进度线、提醒波纹跟主程序同一个主题色
        IslandBridge.SyncAccent();
    }
}







