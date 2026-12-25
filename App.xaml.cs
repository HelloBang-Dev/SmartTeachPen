using System.Windows.Media;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using SmartTeachPen.Services;

namespace SmartTeachPen;

public partial class App : Application
{
    public static new App Current => (App)Application.Current;

    public TaskbarIcon? TrayIcon { get; private set; }

    public App()
    {
        DispatcherUnhandledException += (_, e) => LogCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception);
    }

    private static void LogCrash(Exception? ex)
    {
        if (!AppSettings.Current.CrashReport) return;
        CacheService.WriteCrashLog(ex?.ToString() ?? "unknown error");
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ThemeManager.Initialize();

        // 直接获取资源字典里的托盘
        TrayIcon = (TaskbarIcon)FindResource("TrayIcon");

        // 调试入口：--rollcall / --settings 直接打开对应窗口；--shot <路径> 离屏渲染导出 PNG
        if (e.Args.Contains("--infowin"))
        {
            if (e.Args.Contains("--dark")) ThemeManager.Apply(ThemeMode.Dark, persist: false);
            else if (e.Args.Contains("--light")) ThemeManager.Apply(ThemeMode.Light, persist: false);

            var kind = e.Args.SkipWhile(x => x != "--infowin").Skip(1).FirstOrDefault() ?? "license";
            var shotPath = e.Args.SkipWhile(x => x != "--shot").Skip(1).FirstOrDefault();

            InfoWindow win = kind switch
            {
                "credits" => new InfoWindow("贡献人员", "HelloBang-Dev\n\n项目发起 · 产品与界面设计 · 交互实现 · 批注内核移植 · 自研功能开发"),
                "thirdparty" => new InfoWindow("第三方库与数据来源",
                    "小米天气开放接口（weatherapi.market.xiaomi.com）\n提供实时天气、未来 7 天预报、空气质量与预警数据；版权归小米所有，本项目仅作课堂展示用途。\n\nHarmonyOS Sans（华为）\n应用界面字体，遵循华为公布的免费商用授权条款。\n\nHardcodet.NotifyIcon.Wpf · WPF-UI · System.Speech\n托盘、控件与离线语音合成依赖，均遵循各自开源许可。"),
                _ => new InfoWindow("开源许可 · GNU GPL-3.0", InfoWindow.LoadLicense(), monospaced: true)
            };
            win.Left = -4000;
            win.Top = -4000;
            win.Show();
            win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            win.UpdateLayout();
            if (shotPath is not null) Shot(win, shotPath);
            Shutdown();
            return;
        }

        if (e.Args.Contains("--iconsheet"))
        {
            if (e.Args.Contains("--light")) ThemeManager.Apply(ThemeMode.Light, persist: false);
            else ThemeManager.Apply(ThemeMode.Dark, persist: false);

            var sheetPath = e.Args.SkipWhile(x => x != "--shot").Skip(1).FirstOrDefault();
            var root = new Grid { Width = 1010, Height = 560 };
            root.SetResourceReference(Panel.BackgroundProperty, "MdSurface");

            var rows = new StackPanel { Margin = new Thickness(24, 18, 24, 18) };
            foreach (var (key, name) in new[]
                     {
                         ("lucide", "Lucide（默认）"), ("fluent", "Fluent Design"),
                         ("sf", "SF Symbols"), ("text", "纯文本")
                     })
            {
                var head = new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 6, 0, 6) };
                head.SetResourceReference(TextBlock.ForegroundProperty, "MdOnSurface");
                rows.Children.Add(head);

                var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                foreach (var (cond, label) in Controls.WeatherGlyph.Catalog)
                {
                    var cell = new StackPanel { Width = 104, Margin = new Thickness(0, 0, 6, 0) };
                    cell.Children.Add(new Controls.WeatherIcon
                    {
                        Condition = cond,
                        Pack = key,
                        Width = 72,
                        Height = 72,
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                    var caption = new TextBlock
                    {
                        Text = label,
                        FontSize = 11,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 2, 0, 0)
                    };
                    caption.SetResourceReference(TextBlock.ForegroundProperty, "MdOnSurfaceVariant");
                    caption.Visibility = key == "text" ? Visibility.Collapsed : Visibility.Visible;
                    cell.Children.Add(caption);
                    line.Children.Add(cell);
                }
                rows.Children.Add(line);
            }

            root.Children.Add(rows);
            var sheet = new Window
            {
                Width = 1010, Height = 560, Content = root,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                Left = -4000, Top = -4000, ShowInTaskbar = false
            };
            sheet.Show();
            sheet.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            sheet.UpdateLayout();
            if (sheetPath is not null) Shot(sheet, sheetPath);
            Shutdown();
            return;
        }

        if (e.Args.Contains("--weatherwin"))
        {
            if (e.Args.Contains("--light")) ThemeManager.Apply(ThemeMode.Light, persist: false);
            else ThemeManager.Apply(ThemeMode.Dark, persist: false);

            var wShot = e.Args.SkipWhile(x => x != "--shot").Skip(1).FirstOrDefault();
            var wx = new WeatherWindow { Left = -4000, Top = -4000, ShowInTaskbar = false };
            wx.Show();
            var frame = new System.Windows.Threading.DispatcherFrame();
            wx.ReadyTask.ContinueWith(_ => frame.Continue = false,
                System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            wx.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            wx.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            wx.UpdateLayout();
            if (wShot is not null) Shot(wx, wShot);
            Shutdown();
            return;
        }

        if (e.Args.Contains("--weather"))
        {
            var log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stp_weather.txt");
            System.IO.File.WriteAllText(log, "running");
            var city = e.Args.SkipWhile(x => x != "--city").Skip(1).FirstOrDefault()
                       ?? AppSettings.Current.WeatherCity;
            _ = Task.Run(async () =>
            {
                var (d, err) = await WeatherService.FetchAsync(city);
                System.IO.File.WriteAllText(log, d is null
                    ? "err=" + err
                    : $"city={d.City};text={d.Text};code={d.Code};temp={d.Temp};feels={d.Feels};" +
                      $"hum={d.Humidity};aqi={d.Aqi};days={d.Days.Count};upd={d.UpdateTime:HH:mm}");
            }).ContinueWith(_ => Dispatcher.Invoke(Shutdown));
            return;
        }

        if (e.Args.Contains("--ttslocal"))
        {
            var log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stp_tts_local.txt");
            System.IO.File.WriteAllText(log, "running");
            _ = Task.Run(async () =>
            {
                var ok = await Services.EdgeTts.SpeakLocalAsync("请 HelloBang 回答", "zh-CN-XiaoxiaoNeural", 1.0);
                System.IO.File.WriteAllText(log, "ok=" + ok);
            }).ContinueWith(_ => Dispatcher.Invoke(Shutdown));
            return;
        }
        if (e.Args.Contains("--updatecheck"))
        {
            var log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stp_update.txt");
            System.IO.File.WriteAllText(log, "running");
            _ = Task.Run(async () =>
            {
                var r = await UpdateService.CheckAsync(AppSettings.Current.UpdateChannel);
                System.IO.File.WriteAllText(log, $"hasUpdate={r.HasUpdate}; latest={r.Latest}; err={r.Error}");
            }).ContinueWith(_ => Dispatcher.Invoke(Shutdown));
            return;
        }

        if (e.Args.Contains("--ttstest"))
        {
            var log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stp_tts.txt");
            System.IO.File.WriteAllText(log, "running");
            _ = Task.Run(async () =>
            {
                var r = await Services.EdgeTts.SelfTestAsync();
                System.IO.File.WriteAllText(log, r);
            }).ContinueWith(_ => Dispatcher.Invoke(Shutdown));
            return;
        }

        if (e.Args.Contains("--rollcall"))
        {
            if (e.Args.Contains("--dark")) ThemeManager.Apply(ThemeMode.Dark, persist: false);
            else if (e.Args.Contains("--light")) ThemeManager.Apply(ThemeMode.Light, persist: false);
            var shotR = e.Args.SkipWhile(x => x != "--shot").Skip(1).FirstOrDefault();
            var roll = new RollCallWindow();
            if (shotR is not null)
            {
                roll.PreviewName("HelloBang");
                roll.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                roll.UpdateLayout();
                Shot(roll, shotR);
                Shutdown();
            }
            return;
        }

        if (e.Args.Contains("--shotwin"))
        {
            var shotPath = e.Args.SkipWhile(x => x != "--shot").Skip(1).FirstOrDefault();
            if (e.Args.Contains("--dark")) ThemeManager.Apply(ThemeMode.Dark, persist: false);
            else if (e.Args.Contains("--light")) ThemeManager.Apply(ThemeMode.Light, persist: false);

            var main = new MainWindow();
            var kind = e.Args.SkipWhile(x => x != "--flyout").Skip(1).FirstOrDefault();
            main.Show();
            main.ApplyPreferences();
            if (e.Args.Contains("--collapsed")) main.ToggleCollapse();
            if (kind is not null) main.OpenFlyoutForShot(kind);
            var tool = e.Args.SkipWhile(x => x != "--tool").Skip(1).FirstOrDefault();
            if (tool is not null) main.OpenToolForShot(tool);
            if (AppSettings.Current.ShowWeather && !e.Args.Contains("--collapsed"))
            {
                // 等首帧天气数据，避免截图里主栏温度停在 --°
                var tcs = main.WeatherReady;
                var end = DateTime.UtcNow.AddSeconds(8);
                while (!tcs.IsCompleted && DateTime.UtcNow < end)
                {
                    main.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                    System.Threading.Thread.Sleep(60);
                }
            }
            main.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            main.UpdateLayout();
            if (shotPath is not null) Shot(main, shotPath);
            Shutdown();
            return;
        }

        if (e.Args.Contains("--settings"))
        {
            var page = e.Args.SkipWhile(x => x != "--page").Skip(1).FirstOrDefault() ?? "basic";
            var win = new SettingsWindow(page);

            var shot = e.Args.SkipWhile(x => x != "--shot").Skip(1).FirstOrDefault();
            if (shot is not null)
            {
                if (e.Args.Contains("--light")) ThemeManager.Apply(ThemeMode.Light, persist: false);
                else if (e.Args.Contains("--dark") || page == "about") ThemeManager.Apply(ThemeMode.Dark, persist: false);
                win.Left = -4000;
                win.Top = -4000;
                if (e.Args.Contains("--tall")) win.Height = 1180;   // 调试：整页出图
                win.Show();
                win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                win.UpdateLayout();
                Shot(win, shot);
                Shutdown();
                return;
            }

            win.Show();
        }

        // 调试入口：--rulerwin <ruler|triangle|protractor> [--angle N] [--light|--dark] --shot <png>
        if (e.Args.Contains("--rulerwin"))
        {
            if (e.Args.Contains("--dark")) ThemeManager.Apply(ThemeMode.Dark, persist: false);
            else ThemeManager.Apply(ThemeMode.Light, persist: false);

            var pick = e.Args.SkipWhile(x => x != "--rulerwin").Skip(1).FirstOrDefault() ?? "ruler";
            var kind2 = pick switch
            {
                "triangle" => Controls.RulerKind.Triangle,
                "protractor" => Controls.RulerKind.Protractor,
                _ => Controls.RulerKind.Straight
            };
            double.TryParse(e.Args.SkipWhile(x => x != "--angle").Skip(1).FirstOrDefault(), out var ang);

            var rw = new RulerWindow(kind2);
            if (ang != 0) rw.ApplyAngle(ang);
            rw.Left = -4000;
            rw.Top = -4000;
            rw.Show();
            rw.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            rw.UpdateLayout();
            var shotPath3 = e.Args.SkipWhile(x => x != "--shot").Skip(1).FirstOrDefault();
            if (shotPath3 is not null) Shot(rw, shotPath3);
            rw.Close();
            Shutdown();
            return;
        }

        // 调试入口：--ruleshot <ruler|triangle|protractor> --shot <png> 离屏导出尺规外观
        if (e.Args.Contains("--ruleshot"))
        {
            if (e.Args.Contains("--dark")) ThemeManager.Apply(ThemeMode.Dark, persist: false);
            else ThemeManager.Apply(ThemeMode.Light, persist: false);

            var which = e.Args.SkipWhile(x => x != "--ruleshot").Skip(1).FirstOrDefault() ?? "ruler";
            var kind = which switch
            {
                "triangle" => Controls.RulerKind.Triangle,
                "protractor" => Controls.RulerKind.Protractor,
                _ => Controls.RulerKind.Straight
            };
            var size = Controls.RulerVisual.SizeOf(kind);
            var visual = new Controls.RulerVisual { Kind = kind, Width = size.Width, Height = size.Height };

            var host = new Border
            {
                Background = (System.Windows.Media.Brush)FindResource("MdSurfaceContainerLow"),
                Padding = new Thickness(28),
                Child = visual
            };
            var win = new Window
            {
                Content = host, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
                Width = size.Width + 56, Height = size.Height + 56,
                Left = -4000, Top = -4000
            };
            win.Show();
            win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            win.UpdateLayout();
            var shotPath2 = e.Args.SkipWhile(x => x != "--shot").Skip(1).FirstOrDefault();
            if (shotPath2 is not null) Shot(win, shotPath2);
            Shutdown();
            return;
        }

        // ===== 正常启动：应用设置、裁剪日志、自启同步、静默检查更新 =====
        var cfg = AppSettings.Current;
        CacheService.PruneLogs(cfg.LogRetentionDays);
        if (cfg.AutoStart && !AutoStartService.IsEnabled()) AutoStartService.Set(true);

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (MainWindow is MainWindow mw)
            {
                mw.ApplyPreferences();
                if (cfg.StartInTray || !cfg.ShowCapsule) mw.Hide();
            }

            if (cfg.AutoCheckUpdate) _ = AutoCheckUpdateAsync();

            // 名单语音预热：把名字提前合成进缓存，点名时立刻出声
            if (cfg.TtsEnabled && cfg.TtsEngine != "system")
            {
                _ = Task.Run(() => EdgeTts.PrewarmAsync(RosterService.Load(), cfg.TtsVoice, cfg.TtsRate, cfg.TtsEngine));
            }
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private async Task AutoCheckUpdateAsync()
    {
        var result = await UpdateService.CheckAsync(AppSettings.Current.UpdateChannel);
        if (!result.HasUpdate || TrayIcon is null) return;

        TrayIcon.ToolTipText = $"SmartTeachPen - 发现新版本 {result.Latest}";
        try
        {
            TrayIcon.ShowBalloonTip("发现新版本",
                $"SmartTeachPen {result.Latest} 已发布，可在「设置 → 更新」中查看。", BalloonIcon.Info);
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        TrayIcon?.Dispose();
        base.OnExit(e);
    }

    private static void Shot(Window win, string path)
    {
        try
        {
            win.UpdateLayout();
            var w = (int)Math.Ceiling(win.ActualWidth);
            var h = (int)Math.Ceiling(win.ActualHeight);
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render((Visual)win.Content);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var fs = File.Create(path);
            enc.Save(fs);
        }
        catch (Exception ex)
        {
            LogCrash(ex);
        }
    }

    private void TrayMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        SyncThemeChecks(menu.Items);

    }

    private static void SyncThemeChecks(ItemCollection items)
    {
        foreach (var item in items.OfType<MenuItem>())
        {
            if (item.Tag is string tag && (tag == "System" || tag == "Light" || tag == "Dark"))
                item.IsChecked = tag == ThemeManager.Mode.ToString();
            if (item.Items.Count > 0) SyncThemeChecks(item.Items);
        }
    }

    private void TrayShowMain_Click(object sender, RoutedEventArgs e)
    {
        if (MainWindow is null) return;
        MainWindow.Show();
        MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    private void TrayToggleCapsule_Click(object sender, RoutedEventArgs e)
    {
        if (MainWindow is not MainWindow mw) return;
        mw.Show();
        mw.Activate();
        mw.ToggleCollapse();
    }

    private void TrayTheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item || item.Tag is not string tag) return;

        // 单选框行为：只保留当前项勾选
        if (item.Parent is ItemsControl parent)
        {
            foreach (var other in parent.Items.OfType<MenuItem>())
                if (!ReferenceEquals(other, item)) other.IsChecked = false;
        }
        item.IsChecked = true;

        if (Enum.TryParse<ThemeMode>(tag, true, out var mode))
            ThemeManager.Apply(mode);
    }

    private void TraySettings_Click(object sender, RoutedEventArgs e)
    {
        var win = new SettingsWindow();
        if (MainWindow is { IsVisible: true }) win.Owner = MainWindow;
        win.ShowDialog();
    }

    private void TrayRollCall_Click(object sender, RoutedEventArgs e) => new RollCallWindow();

    private void TrayRoster_Click(object sender, RoutedEventArgs e)
    {
        var win = new SettingsWindow("remind");
        win.Show();
        win.Activate();
    }

    private void TrayExit_Click(object sender, RoutedEventArgs e)
    {
        (MainWindow as MainWindow)?.RequestRealExit();
        TrayIcon?.Dispose();
        Shutdown();
    }
}
