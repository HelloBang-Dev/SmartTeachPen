using System.Windows;
using System.Windows.Controls;
using SmartTeachPen.Controls;
using SmartTeachPen.Services;

namespace SmartTeachPen;

public partial class SettingsWindow : Window
{
    private bool _loaded;
    private bool _init;

    public SettingsWindow(string startPage = "basic")
    {
        InitializeComponent();
        SyncThemeRadios();   // _loaded 仍为 false，避免回写主题覆盖启动参数
        _loaded = true;
        LoadRemindPage();
        LoadOtherSettings();
        RefreshCacheSize();
        RefreshStatsText();
        foreach (var rb in new[] { Nav1, Nav2, Nav3, Nav4, Nav5, Nav6, Nav7, Nav8, Nav10, Nav9 })
            if (rb.Tag as string == startPage) rb.IsChecked = true;
        ShowPage(startPage);
    }

    private void SyncThemeRadios()
    {
        switch (ThemeManager.Mode)
        {
            case ThemeMode.Light: ThemeLight.IsChecked = true; break;
            case ThemeMode.Dark: ThemeDark.IsChecked = true; break;
            default: ThemeSystem.IsChecked = true; break;
        }
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        if (sender is RadioButton rb && rb.Tag is string tag) ShowPage(tag);
    }

    private void ShowPage(string tag)
    {
        var pages = new (string Tag, FrameworkElement Page)[]
        {
            ("basic", PageBasic),
            ("storage", PageStorage),
            ("privacy", PagePrivacy),
            ("appearance", PageAppearance),
            ("component", PageComponent),
            ("weather", PageWeather),
            ("update", PageUpdate),
            ("theme", PageTheme),
            ("remind", PageRemind),
            ("about", PageAbout)
        };

        foreach (var (t, page) in pages)
            page.Visibility = t == tag ? Visibility.Visible : Visibility.Collapsed;

        if (tag == "weather" && _loaded)
            _ = LoadWeatherAsync();
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (Enum.TryParse<ThemeMode>(tag, true, out var mode))
        {
            ThemeManager.Apply(mode);
            ApplyPack(AppSettings.Current.WeatherIconPack);   // 图标描边跟随主题重绘
        }
    }

    // ================= 基本 / 存储 / 隐私 / 外观 / 组件 / 天气 / 更新 =================

    private static void SaveAndApply(bool applyToWindows = true)
    {
        AppSettings.Current.Save();
        if (applyToWindows) AppEvents.RaiseSettingsChanged();
    }

    private void LoadOtherSettings()
    {
        _init = true;
        var cfg = AppSettings.Current;

        // 基本
        AutoStartSwitch.IsChecked = AutoStartService.IsEnabled();   // 以注册表实际状态为准
        cfg.AutoStart = AutoStartSwitch.IsChecked == true;
        StartTraySwitch.IsChecked = cfg.StartInTray;
        CloseTraySwitch.IsChecked = cfg.CloseToTray;

        // 存储
        CachePathBox.Text = CacheService.CachePathDisplay;
        LogKeep7.IsChecked = cfg.LogRetentionDays == 7;
        LogKeep30.IsChecked = cfg.LogRetentionDays == 30;
        LogKeepForever.IsChecked = cfg.LogRetentionDays == 0;
        if (LogKeep7.IsChecked != true && LogKeep30.IsChecked != true && LogKeepForever.IsChecked != true)
            LogKeep30.IsChecked = true;

        // 隐私
        StatsSwitch.IsChecked = cfg.UsageStats;
        CrashSwitch.IsChecked = cfg.CrashReport;

        // 外观
        SizeSmall.IsChecked = cfg.CapsuleSize == "small";
        SizeStandard.IsChecked = cfg.CapsuleSize == "standard";
        SizeLarge.IsChecked = cfg.CapsuleSize == "large";
        if (SizeSmall.IsChecked != true && SizeStandard.IsChecked != true && SizeLarge.IsChecked != true)
            SizeStandard.IsChecked = true;
        AnimSwitch.IsChecked = cfg.Animations;

        // 组件
        CapsuleSwitch.IsChecked = cfg.ShowCapsule;
        RollCallSwitch.IsChecked = cfg.ShowRollCall;
        ToolsSwitch.IsChecked = cfg.ShowTools;
        WeatherSwitch.IsChecked = cfg.ShowWeather;
        WeatherSwitch.IsEnabled = false;

        // 天气
        CityBox.Text = cfg.WeatherCity;
        TempC.IsChecked = cfg.TempUnit == "C";
        TempF.IsChecked = cfg.TempUnit == "F";
        Refresh30.IsChecked = cfg.WeatherRefreshMinutes == 30;
        Refresh60.IsChecked = cfg.WeatherRefreshMinutes == 60;
        Refresh180.IsChecked = cfg.WeatherRefreshMinutes == 180;
        if (Refresh30.IsChecked != true && Refresh60.IsChecked != true && Refresh180.IsChecked != true)
            Refresh60.IsChecked = true;
        HideInClassSwitch.IsChecked = cfg.WeatherHideInClass;
        AutoLocateSwitch.IsChecked = cfg.WeatherAutoLocate;

        // 天气图标包
        var pack = WeatherGlyph.Normalize(cfg.WeatherIconPack);
        PackLucide.IsChecked = pack == "lucide";
        PackFluent.IsChecked = pack == "fluent";
        PackSf.IsChecked = pack == "sf";
        PackText.IsChecked = pack == "text";
        if (PackLucide.IsChecked != true && PackFluent.IsChecked != true
            && PackSf.IsChecked != true && PackText.IsChecked != true)
            PackLucide.IsChecked = true;
        BuildPackPreview();
        ApplyPack(pack);

        // 更新
        AutoUpdateSwitch.IsChecked = cfg.AutoCheckUpdate;
        ChannelStable.IsChecked = cfg.UpdateChannel == "stable";
        ChannelPreview.IsChecked = cfg.UpdateChannel == "preview";
        if (ChannelStable.IsChecked != true && ChannelPreview.IsChecked != true)
            ChannelPreview.IsChecked = true;

        _init = false;
    }

    private void AutoStart_Toggled(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        var on = AutoStartSwitch.IsChecked == true;
        var ok = AutoStartService.Set(on);
        if (!ok)
        {
            AutoStartSwitch.IsChecked = !on;
            Toast("写入开机启动项失败（可能被安全软件拦截）");
            return;
        }
        AppSettings.Current.AutoStart = on;
        SaveAndApply(applyToWindows: false);
        Toast(on ? "已开启开机自动启动" : "已关闭开机自动启动");
    }

    private void StartTray_Toggled(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        AppSettings.Current.StartInTray = StartTraySwitch.IsChecked == true;
        SaveAndApply(applyToWindows: false);
    }

    private void CloseTray_Toggled(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        AppSettings.Current.CloseToTray = CloseTraySwitch.IsChecked == true;
        SaveAndApply(applyToWindows: false);
    }

    private void LogKeep_Checked(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        if (sender is not RadioButton rb || rb.Tag is not string s || !int.TryParse(s, out var days)) return;
        AppSettings.Current.LogRetentionDays = days;
        SaveAndApply(applyToWindows: false);
        var removed = CacheService.PruneLogs(days);
        RefreshCacheSize();
        Toast(days == 0 ? "日志改为永久保留" : $"日志保留 {days} 天，已清理 {removed} 个过期文件");
    }

    private void OpenCache_Click(object sender, RoutedEventArgs e) => CacheService.OpenCacheFolder();

    private void RefreshCacheSize()
    {
        if (CacheSizeText is null) return;
        var bytes = CacheService.GetSize();
        CacheSizeText.Text = $"当前占用：{CacheService.FormatSize(bytes)}（日志保留 {ActiveLogDays()}）";
    }

    private static string ActiveLogDays()
    {
        var days = AppSettings.Current.LogRetentionDays;
        return days <= 0 ? "永久" : days + " 天";
    }

    private void CleanCache_Click(object sender, RoutedEventArgs e)
    {
        var (files, bytes) = CacheService.Clean();
        RefreshCacheSize();
        Toast(files == 0 ? "缓存已经是空的" : $"已清理 {files} 个文件，释放 {CacheService.FormatSize(bytes)}");
    }

    private void Stats_Toggled(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        var cfg = AppSettings.Current;
        cfg.UsageStats = StatsSwitch.IsChecked == true;
        if (!cfg.UsageStats) { cfg.RollCallCount = 0; cfg.AnnotateCount = 0; }
        SaveAndApply(applyToWindows: false);
        RefreshStatsText();
    }

    private void Crash_Toggled(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        AppSettings.Current.CrashReport = CrashSwitch.IsChecked == true;
        SaveAndApply(applyToWindows: false);
        Toast(CrashSwitch.IsChecked == true ? "崩溃日志已开启（写入本地日志目录）" : "崩溃日志已关闭，不再落盘");
    }

    private void ClearStats_Click(object sender, RoutedEventArgs e)
    {
        var cfg = AppSettings.Current;
        cfg.RollCallCount = 0;
        cfg.AnnotateCount = 0;
        SaveAndApply(applyToWindows: false);
        RefreshStatsText();
        Toast("本地统计已清零");
    }

    private void RefreshStatsText()
    {
        if (StatsText is null) return;
        var cfg = AppSettings.Current;
        StatsText.Text = cfg.UsageStats
            ? $"本地统计：点名 {cfg.RollCallCount} 次 · 批注 {cfg.AnnotateCount} 次（仅本机，不上传）"
            : "本地统计已关闭（关闭状态下不累计，也不保留历史计数）";
    }

    private void CapsuleSize_Checked(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        if (sender is not RadioButton rb || rb.Tag is not string size) return;
        AppSettings.Current.CapsuleSize = size;
        SaveAndApply();
        Toast(size switch { "small" => "主栏尺寸：小", "large" => "主栏尺寸：大", _ => "主栏尺寸：标准" });
    }

    private void Anim_Toggled(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        AppSettings.Current.Animations = AnimSwitch.IsChecked == true;
        SaveAndApply(applyToWindows: false);
        Toast(AnimSwitch.IsChecked == true ? "已开启动画" : "已关闭动画（低配更顺）");
    }

    private void Component_Toggled(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        var cfg = AppSettings.Current;
        cfg.ShowCapsule = CapsuleSwitch.IsChecked == true;
        cfg.ShowRollCall = RollCallSwitch.IsChecked == true;
        cfg.ShowTools = ToolsSwitch.IsChecked == true;
        cfg.ShowWeather = WeatherSwitch.IsChecked == true;
        SaveAndApply();
    }

    // ---------- 天气数据 ----------

    private async void WeatherRefresh_Click(object sender, RoutedEventArgs e) => await LoadWeatherAsync(force: true);

    public async Task LoadWeatherAsync(bool force = false)
    {
        var city = AppSettings.Current.WeatherCity;
        WeatherStatus.Text = "正在向小米天气请求…";
        PageWeatherIcon.Pack = AppSettings.Current.WeatherIconPack;
        var (data, err) = await WeatherService.FetchAsync(city);
        if (data is null)
        {
            WeatherStatus.Text = err;
            PageWeatherCond.Text = "—";
            return;
        }

        PageWeatherIcon.Condition = data.Code;
        PageWeatherTemp.Text = WeatherService.TempText(data.Temp);
        PageWeatherCond.Text = $"{data.City} · {data.Text}";
        PageWeatherExtra.Text = $"体感 {WeatherService.TempText(data.Feels)} · 湿度 {data.Humidity}%" +
                                (data.Aqi > 0 ? $" · 空气{WeatherService.AirQualityText(data.Aqi)}" : "");
        WeatherStatus.Text = $"数据来自小米天气，更新于 {data.UpdateTime:MM-dd HH:mm}";

        PageWeatherDays.Children.Clear();
        foreach (var d in data.Days.Skip(1).Take(4))
        {
            var cell = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            var day = new TextBlock
            {
                Text = d.Date.ToString("M/d"), FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            day.SetResourceReference(TextBlock.ForegroundProperty, "MdOnSurfaceVariant");
            cell.Children.Add(day);
            cell.Children.Add(new WeatherIcon
            {
                Condition = d.Code, Pack = AppSettings.Current.WeatherIconPack,
                Width = 22, Height = 22, Margin = new Thickness(0, 2, 0, 0)
            });
            var t = new TextBlock
            {
                Text = $"{d.Low}°/{d.High}°", FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0)
            };
            t.SetResourceReference(TextBlock.ForegroundProperty, "MdOnSurface");
            cell.Children.Add(t);
            PageWeatherDays.Children.Add(cell);
        }
    }

    private void Weather_Changed(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        var cfg = AppSettings.Current;
        cfg.WeatherCity = CityBox.Text.Trim();
        cfg.TempUnit = TempF.IsChecked == true ? "F" : "C";
        cfg.WeatherRefreshMinutes = Refresh30.IsChecked == true ? 30 : Refresh180.IsChecked == true ? 180 : 60;
        cfg.WeatherHideInClass = HideInClassSwitch.IsChecked == true;
        SaveAndApply(applyToWindows: false);
    }

    // ---------- 天气图标包 ----------

    private static readonly string[] PreviewConditions = { "clear", "partly", "cloudy", "rain", "thunder", "snow" };

    private void BuildPackPreview()
    {
        if (PackPreview.Children.Count > 0) return;
        foreach (var key in PreviewConditions)
        {
            var cell = new StackPanel { Margin = new Thickness(12, 0, 12, 0) };
            cell.Children.Add(new WeatherIcon
            {
                Condition = key,
                Width = 38,
                Height = 38,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            cell.Children.Add(new TextBlock
            {
                Text = WeatherGlyph.LabelOf(key),
                Style = (Style)FindResource("RowHint"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            });
            PackPreview.Children.Add(cell);
        }
    }

    private static string PackDisplay(string pack) => WeatherGlyph.Normalize(pack) switch
    {
        "fluent" => "Fluent Design",
        "sf" => "SF Symbols",
        "text" => "纯文本",
        _ => "Lucide（默认）"
    };

    private void ApplyPack(string pack)
    {
        pack = WeatherGlyph.Normalize(pack);
        var isText = pack == "text";
        foreach (var cell in PackPreview.Children.OfType<StackPanel>())
        {
            foreach (var icon in cell.Children.OfType<WeatherIcon>())
            {
                icon.Pack = pack;
                icon.InvalidateVisual();
            }
            foreach (var caption in cell.Children.OfType<TextBlock>())
                caption.Visibility = isText ? Visibility.Collapsed : Visibility.Visible;
        }
        PackHint.Text = $"当前：{PackDisplay(pack)} · " + (pack == "text"
            ? "纯文本用「晴 / 多云」等字样代替图形"
            : "接入天气后主栏与天气卡片都使用这套图标");
    }

    private void Pack_Checked(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        if (sender is not RadioButton rb || rb.Tag is not string pack) return;
        AppSettings.Current.WeatherIconPack = WeatherGlyph.Normalize(pack);
        ApplyPack(pack);
        SaveAndApply(applyToWindows: false);
    }

    private void AutoUpdate_Toggled(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        AppSettings.Current.AutoCheckUpdate = AutoUpdateSwitch.IsChecked == true;
        SaveAndApply(applyToWindows: false);
    }

    private void Channel_Checked(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        if (sender is not RadioButton rb || rb.Tag is not string ch) return;
        AppSettings.Current.UpdateChannel = ch;
        SaveAndApply(applyToWindows: false);
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        UpdateStatus.Text = "正在检查 GitHub Releases…";
        var channel = AppSettings.Current.UpdateChannel;
        var r = await UpdateService.CheckAsync(channel);

        if (r.Error is not null)
        {
            UpdateStatus.Text = $"检查失败：{r.Error}";
            return;
        }

        UpdateStatus.Text = r.HasUpdate
            ? $"发现新版本 {r.Latest} · {DateTime.Now:HH:mm}（{LangCh(channel)}）"
            : $"当前已是最新{ LangCh(channel)}（{UpdateService.CurrentVersion}）· {DateTime.Now:HH:mm}";

        if (r.HasUpdate)
        {
            Toast($"发现新版本 {r.Latest}");
            var box = MessageBox.Show($"发现新版本 {r.Latest}，是否打开下载页面？", "检查更新",
                MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (box == MessageBoxResult.Yes) OpenUrl(r.Url);
        }
    }

    private static string LangCh(string channel) => channel == "stable" ? "稳定版" : "预览版";

    // ================= 提醒：点名语音 + 名单 =================

    private void LoadRemindPage()
    {
        _init = true;
        var cfg = AppSettings.Current;

        TtsSwitch.IsChecked = cfg.TtsEnabled;

        EngineAuto.IsChecked = cfg.TtsEngine == "auto";
        EngineEdge.IsChecked = cfg.TtsEngine == "edge";
        EngineSystem.IsChecked = cfg.TtsEngine == "system";
        if (EngineAuto.IsChecked != true && EngineEdge.IsChecked != true && EngineSystem.IsChecked != true)
            EngineAuto.IsChecked = true;

        var voice = cfg.TtsVoice;
        VoiceXiaoxiao.IsChecked = voice == "zh-CN-XiaoxiaoNeural";
        VoiceYunxi.IsChecked = voice == "zh-CN-YunxiNeural";
        VoiceXiaoyi.IsChecked = voice == "zh-CN-XiaoyiNeural";
        VoiceYunjian.IsChecked = voice == "zh-CN-YunjianNeural";
        if (VoiceXiaoxiao.IsChecked != true && VoiceYunxi.IsChecked != true &&
            VoiceXiaoyi.IsChecked != true && VoiceYunjian.IsChecked != true)
            VoiceXiaoxiao.IsChecked = true;

        RateSlow.IsChecked = Math.Abs(cfg.TtsRate - 0.8) < 0.01;
        RateNormal.IsChecked = Math.Abs(cfg.TtsRate - 1.0) < 0.01;
        RateFast.IsChecked = Math.Abs(cfg.TtsRate - 1.2) < 0.01;
        if (RateNormal.IsChecked != true && RateSlow.IsChecked != true && RateFast.IsChecked != true)
            RateNormal.IsChecked = true;

        Sec2.IsChecked = cfg.RollCallSeconds == 2;
        Sec3.IsChecked = cfg.RollCallSeconds == 3;
        Sec5.IsChecked = cfg.RollCallSeconds == 5;
        if (Sec3.IsChecked != true && Sec2.IsChecked != true && Sec5.IsChecked != true)
            Sec3.IsChecked = true;

        PrefixBox.Text = cfg.PrefixText;
        SuffixBox.Text = cfg.SuffixText;
        RelayBox.Text = cfg.TtsRelayUrl;
        RelayStatus.Text = string.IsNullOrWhiteSpace(cfg.TtsRelayUrl)
            ? "未配置中转，将直连微软（本机时钟异常时会失败并退系统 TTS）"
            : "点「测试中转」检查网关与合成是否可用";
        UpdateExample();

        RosterBox.Text = string.Join(Environment.NewLine, RosterService.Load());
        RosterStatus.Text = $"名单文件：{RosterService.FilePath}（{RosterService.Load().Length} 人）";
        TtsStatus.Text = "点「试听」会用当前引擎念一遍「张三」";

        _init = false;
    }

    private void Tts_Toggled(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        AppSettings.Current.TtsEnabled = TtsSwitch.IsChecked == true;
        AppSettings.Current.Save();
    }

    private void Engine_Checked(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        if (sender is not RadioButton rb || rb.Tag is not string engine) return;
        AppSettings.Current.TtsEngine = engine;
        AppSettings.Current.Save();
    }

    private void Relay_Changed(object sender, TextChangedEventArgs e)
    {
        if (_init) return;
        AppSettings.Current.TtsRelayUrl = RelayBox.Text.Trim();
        AppSettings.Current.Save();
    }

    private async void RelayTest_Click(object sender, RoutedEventArgs e)
    {
        RelayStatus.Text = "正在检查中转服务…";
        var result = await EdgeTts.CheckRelayAsync(RelayBox.Text.Trim());
        RelayStatus.Text = result;
        Toast(result);
    }

    private void FrontBack_Changed(object sender, TextChangedEventArgs e)
    {
        if (_init) return;
        AppSettings.Current.PrefixText = PrefixBox.Text;
        AppSettings.Current.SuffixText = SuffixBox.Text;
        AppSettings.Current.Save();
        UpdateExample();
    }

    private void UpdateExample()
    {
        if (ExampleText is null) return;
        ExampleText.Text = PrefixBox.Text + "{学生姓名}" + SuffixBox.Text;
    }

    private void Voice_Checked(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        if (sender is not RadioButton rb || rb.Tag is not string id) return;
        AppSettings.Current.TtsVoice = id;
        AppSettings.Current.Save();
    }

    private void Rate_Checked(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        if (sender is not RadioButton rb || rb.Tag is not string s) return;
        if (double.TryParse(s, out var rate))
        {
            AppSettings.Current.TtsRate = rate;
            AppSettings.Current.Save();
        }
    }

    private void Sec_Checked(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        if (sender is not RadioButton rb || rb.Tag is not string s) return;
        if (int.TryParse(s, out var sec))
        {
            AppSettings.Current.RollCallSeconds = sec;
            AppSettings.Current.Save();
        }
    }

    private async void TtsTest_Click(object sender, RoutedEventArgs e)
    {
        TtsStatus.Text = "正在合成试听…";
        var cfg = AppSettings.Current;
        var sample = cfg.PrefixText + "张三" + cfg.SuffixText;
        var ok = await EdgeTts.SpeakAsync(sample, cfg.TtsVoice, cfg.TtsRate, cfg.TtsEngine);
        TtsStatus.Text = ok
            ? $"试听完成（{EngineName(cfg.TtsEngine)}）"
            : "试听失败：当前引擎不可用，可切换引擎再试";
    }

    private static string EngineName(string engine) => engine switch
    {
        "edge" => "Edge TTS",
        "system" => "系统 TTS",
        _ => "自动"
    };

    private void RosterSave_Click(object sender, RoutedEventArgs e)
    {
        var names = RosterService.Parse(RosterBox.Text);
        if (names.Length == 0) { RosterStatus.Text = "名单为空，未保存"; return; }

        if (RosterService.Save(names))
        {
            RosterBox.Text = string.Join(Environment.NewLine, names);
            RosterStatus.Text = $"已保存 {names.Length} 人 · {DateTime.Now:HH:mm:ss}";
            Toast($"名单已保存（{names.Length} 人）");
        }
        else RosterStatus.Text = "保存失败：无法写入名单文件";
    }

    private void RosterReset_Click(object sender, RoutedEventArgs e)
    {
        RosterBox.Text = string.Join(Environment.NewLine, RosterService.Fallback);
        RosterStatus.Text = "已填入内置默认名单，点「保存名单」生效";
    }

    // ================= 关于页：超链接与离线信息窗 =================

    private void Link_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        e.Handled = true;
        OpenUrl(e.Uri?.AbsoluteUri);
    }

    private static void OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url!) { UseShellExecute = true });
        }
        catch
        {
            // 没有默认浏览器时静默失败
        }
    }

    private void License_Click(object sender, RoutedEventArgs e)
    {
        var win = new InfoWindow("开源许可 · GNU GPL-3.0", InfoWindow.LoadLicense(), monospaced: true) { Owner = this };
        win.ShowDialog();
    }

    private void Credits_Click(object sender, RoutedEventArgs e)
    {
        const string body =
            "HelloBang-Dev\n\n" +
            "项目发起 · 产品与界面设计 · 交互实现 · 批注内核移植 · 自研功能开发\n\n" +
            "GitHub：https://github.com/HelloBang-Dev/SmartTeachPen";
        new InfoWindow("贡献人员", body) { Owner = this }.ShowDialog();
    }

    private void ThirdParty_Click(object sender, RoutedEventArgs e)
    {
        const string body =
            "暂无。\n\n" +
            "本版本未直接引入第三方开源库；运行所依赖的 .NET 与 Windows 组件遵循其各自的许可条款。\n" +
            "后续引入的第三方库会在此逐项列出名称、版本与许可。";
        new InfoWindow("第三方库", body) { Owner = this }.ShowDialog();
    }

    private static void Toast(string message)
    {
        if (App.Current.TrayIcon is not null)
            App.Current.TrayIcon.ToolTipText = "SmartTeachPen - " + message;
    }
}


