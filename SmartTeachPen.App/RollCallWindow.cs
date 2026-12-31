using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace SmartTeachPen.App;

/// <summary>点名：名单导入（txt / csv）、随机抽取、TTS 念名字，前后文与语音都在这里配。</summary>
public sealed class RollCallWindow : Window
{
    private readonly AppSettings _cfg;
    private readonly List<string> _all = new();
    private readonly HashSet<string> _used = new();
    private readonly TextBlock _name = new();
    private readonly TextBlock _counter = new();
    private readonly TextBlock _listInfo = new();
    private readonly Button _drawBtn = new();
    private DispatcherTimer? _rollTimer;

    private Palette P => StpTheme.Current;

    public RollCallWindow(AppSettings cfg)
    {
        _cfg = cfg;
        Title = "点名 · SmartTeachPen";
        Icon = AppIcons.Window;
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Width = 620;
        Height = 640;
        CanResize = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        LoadNames();
        Content = Build();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            if (e.Key == Key.Space) Draw();
        };
    }

    private Control Build()
    {
        var root = new StackPanel { Spacing = 12, Margin = new Thickness(20) };

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                Ui.Label("随机点名", 20, StpTheme.Brush(P.Text), FontWeight.SemiBold),
                Ui.Label("空格也能抽；默认只念姓名，前后文在这里改。", 11.5, StpTheme.Brush(P.TextMuted))
            }
        });
        var close = new Border
        {
            Width = 42,
            Height = 38,
            CornerRadius = new CornerRadius(9),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = Ui.Glyph("\uE711", 14, StpTheme.Brush(P.TextMuted), "关闭")
        };
        close.PointerEntered += (_, _) => close.Background = StpTheme.Brush(P.SurfaceHover);
        close.PointerExited += (_, _) => close.Background = Brushes.Transparent;
        close.PointerPressed += (_, e) =>
        {
            if (!Ui.IsPress(e, close)) return;
            // 吃掉这次按下，标题栏就不会顺手把窗口拖起来，松手才能正常点到关闭
            e.Handled = true;
            e.Pointer.Capture(close);
            close.Background = StpTheme.Brush(P.SurfaceHover);
        };
        close.PointerReleased += (_, e) =>
        {
            e.Handled = true;
            e.Pointer.Capture(null);
            Close();
        };
        header.Children.Add(close);
        Grid.SetColumn(close, 1);
        header.PointerPressed += (_, e) => { if (Ui.IsPress(e, header)) BeginMoveDrag(e); };
        root.Children.Add(header);

        _name.Text = "准备";
        _name.FontSize = 64;
        _name.FontWeight = FontWeight.Bold;
        _name.Foreground = StpTheme.Brush(P.Accent);
        _name.HorizontalAlignment = HorizontalAlignment.Center;
        _name.VerticalAlignment = VerticalAlignment.Center;

        _counter.FontSize = 12;
        _counter.Foreground = StpTheme.Brush(P.TextMuted);
        _counter.HorizontalAlignment = HorizontalAlignment.Center;

        var stage = new Border
        {
            Height = 190,
            CornerRadius = new CornerRadius(16),
            Background = StpTheme.Brush(P.SurfaceAlt),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 6,
                Children = { _name, _counter }
            }
        };
        root.Children.Add(stage);

        _drawBtn.Content = "开始抽取";
        _drawBtn.FontSize = 15;
        _drawBtn.FontWeight = FontWeight.SemiBold;
        _drawBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        _drawBtn.Height = 44;
        _drawBtn.Background = StpTheme.Brush(P.Accent);
        _drawBtn.Foreground = Brushes.White;
        _drawBtn.Click += (_, _) => Draw();
        root.Children.Add(_drawBtn);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(Action("导入名单", Import));
        row.Children.Add(Action("清空名单", () =>
        {
            _all.Clear();
            _used.Clear();
            UpdateCounter();
            _name.Text = "准备";
        }));
        row.Children.Add(Action("重置已抽", () =>
        {
            _used.Clear();
            UpdateCounter();
        }));
        row.Children.Add(Action("TTS 试听", () => Speak("测试一下声音")));
        root.Children.Add(row);

        _listInfo.Text = DescribeList();
        _listInfo.FontSize = 11.5;
        _listInfo.Foreground = StpTheme.Brush(P.TextMuted);
        _listInfo.TextWrapping = TextWrapping.Wrap;
        root.Children.Add(_listInfo);

        // ---- 播报设置 ----
        var ttsCard = new StackPanel { Spacing = 8 };
        ttsCard.Children.Add(Ui.Label("播报", 13, StpTheme.Brush(P.Text), FontWeight.SemiBold));

        var enable = new CheckBox { Content = "抽到后念名字", IsChecked = _cfg.TtsEnabled };
        enable.IsCheckedChanged += (_, _) => { _cfg.TtsEnabled = enable.IsChecked == true; _cfg.Save(); };
        ttsCard.Children.Add(enable);

        var voices = new ComboBox { Width = 260, ItemsSource = Tts.Voices(), SelectedIndex = 0 };
        var currentVoice = Tts.Voices().IndexOf(_cfg.TtsVoice);
        if (currentVoice >= 0) voices.SelectedIndex = currentVoice;
        voices.SelectionChanged += (_, _) =>
        {
            if (voices.SelectedItem is string v) { _cfg.TtsVoice = v; _cfg.Save(); }
        };
        ttsCard.Children.Add(Labeled("语音", voices));

        var prefix = new TextBox { Text = _cfg.TtsPrefix, Width = 160, PlaceholderText = "请" };
        prefix.TextChanged += (_, _) => { _cfg.TtsPrefix = prefix.Text ?? ""; _cfg.Save(); };
        var suffix = new TextBox { Text = _cfg.TtsSuffix, Width = 200, PlaceholderText = "同学回答" };
        suffix.TextChanged += (_, _) => { _cfg.TtsSuffix = suffix.Text ?? ""; _cfg.Save(); };
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        line.Children.Add(Labeled("前缀", prefix));
        line.Children.Add(Labeled("后缀", suffix));
        ttsCard.Children.Add(line);

        var rate = new Slider { Minimum = -6, Maximum = 6, Value = _cfg.TtsRate, Width = 220, TickFrequency = 1, IsSnapToTickEnabled = true };
        rate.ValueChanged += (_, e) => { _cfg.TtsRate = Math.Round(e.NewValue); _cfg.Save(); };
        ttsCard.Children.Add(Labeled("语速", rate));

        var noRepeat = new CheckBox { Content = "一轮内不重复（抽完提示）", IsChecked = _cfg.RollCallNoRepeat };
        noRepeat.IsCheckedChanged += (_, _) => { _cfg.RollCallNoRepeat = noRepeat.IsChecked == true; _cfg.Save(); };
        ttsCard.Children.Add(noRepeat);

        root.Children.Add(Ui.Card(ttsCard, 12, P, 12));
        UpdateCounter();

        return new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = StpTheme.Brush(P.Surface),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 10, Blur = 34, Color = P.Shadow }),
            Child = new ScrollViewer { Content = root }
        };
    }

    private Control Labeled(string title, Control control) => new StackPanel
    {
        Spacing = 2,
        Children = { Ui.Label(title, 11, StpTheme.Brush(P.TextMuted)), control }
    };

    private Control Action(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 5) };
        b.Click += (_, _) => click();
        return b;
    }

    private void LoadNames()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(_cfg.RollCallListPath) && File.Exists(_cfg.RollCallListPath))
                ParseNames(File.ReadAllText(_cfg.RollCallListPath));
        }
        catch (Exception ex) { Log.Error("读取名单失败", ex); }
    }

    private void ParseNames(string text)
    {
        var parts = text.Split(new[] { '\r', '\n', ',', '，', ';', '；', '\t', ' ' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _all.Clear();
        _all.AddRange(parts.Distinct());
        _used.Clear();
    }

    private async void Import()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择名单（txt / csv）",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("文本名单") { Patterns = new[] { "*.txt", "*.csv" } }
                }
            });
            var file = files.FirstOrDefault();
            if (file is null) return;
            var path = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(path)) return;

            ParseNames(await File.ReadAllTextAsync(path));
            _cfg.RollCallListPath = path;
            _cfg.Save();
            _listInfo.Text = DescribeList();
            UpdateCounter();
        }
        catch (Exception ex)
        {
            Log.Error("导入名单失败", ex);
            _name.Text = "导入失败";
        }
    }

    private string DescribeList() => _all.Count == 0
        ? "还没有名单：点「导入名单」选 txt / csv（一行一个名字），或直接把名字粘进去。"
        : $"已载入 {_all.Count} 人：" + string.Join("、", _all.Take(12)) + (_all.Count > 12 ? " …" : "");

    private void UpdateCounter()
    {
        if (_all.Count == 0)
        {
            _counter.Text = "名单为空";
            return;
        }
        _counter.Text = $"已抽 {_used.Count} / {_all.Count}";
    }

    private void Draw()
    {
        if (_all.Count == 0) { _name.Text = "先导入名单"; return; }
        if (_cfg.RollCallNoRepeat && _used.Count >= _all.Count)
        {
            _name.Text = "全班已抽完";
            Speak("全班都抽完了");
            return;
        }

        _drawBtn.IsEnabled = false;
        var tick = 0;
        _rollTimer?.Stop();
        _rollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
        _rollTimer.Tick += (_, _) =>
        {
            tick++;
            var pool = _cfg.RollCallNoRepeat ? _all.Where(n => !_used.Contains(n)).ToList() : _all;
            if (pool.Count == 0) pool = _all;
            _name.Text = pool[Random.Shared.Next(pool.Count)];
            if (tick < 18) return;

            _rollTimer?.Stop();
            var picked = _name.Text!;
            _used.Add(picked);
            _name.Text = picked;
            _drawBtn.IsEnabled = true;
            UpdateCounter();
            Speak(picked);
            Log.Info($"点名：{picked}");
        };
        _rollTimer.Start();
    }

    private void Speak(string name)
    {
        if (!_cfg.TtsEnabled) return;
        var text = $"{_cfg.TtsPrefix}{name}{_cfg.TtsSuffix}";
        Tts.Speak(text, (int)_cfg.TtsRate, _cfg.TtsVoice);
    }
}


