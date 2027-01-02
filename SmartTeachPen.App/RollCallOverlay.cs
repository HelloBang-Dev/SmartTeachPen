using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace SmartTeachPen.App;

/// <summary>
/// 点名浮层：点主栏「点名」就立刻蹦出来并当场抽第一位，不再需要先在窗口里点「开始抽取」。
/// 造型按设计稿：白（黑）底长条卡片、左侧线描小人 + 巨大的姓名、左下角小字「SmartTeachPen随机点名」、右上角关闭。
/// 名单、语音、前后文这些配置都在「设置 → 提醒」里，浮层只做一件事：抽人。
/// </summary>
public sealed class RollCallOverlay : Window
{
    private readonly AppSettings _cfg;
    private NamePicker Book => App.RollNames;
    private readonly TextBlock _name = new();
    private readonly TextBlock _foot = new();
    private readonly TextBlock _counter = new();
    private readonly Control _emptyRow;
    private DispatcherTimer? _timer;
    private DispatcherTimer? _autoClose;
    private bool _rolling;
    /// <summary>「两者都要」时由外面先抽好人，浮窗直接显示这个姓名，不再自己抽一次。</summary>
    private string? _preset;

    private Palette P => StpTheme.Current;

    public RollCallOverlay(AppSettings cfg, string[]? demo = null, string? preset = null)
    {
        _cfg = cfg;
        _preset = preset;
        Title = "随机点名";
        Icon = AppIcons.Window;
        SystemDecorations = SystemDecorations.None;
        // 只做完全透明：Blur/Acrylic 在无边框窗口上要么不渲染、要么把圆角外糊成黑块，
        // 玻璃质感全部由 LiquidGlass 自绘（半透明底 + 顶部光斑 + 折射描边 + 投影）
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Width = 900;
        Height = 300;
        CanResize = false;
        Topmost = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        LoadNames();
        // 调试用示例名单：只存在内存里，不写进配置
        if (demo is { Length: > 0 }) Book.Set(demo);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Margin = new Thickness(42, 26, 42, 18)
        };

        // ---- 主体：小人 + 姓名 ----
        var body = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 34,
            VerticalAlignment = VerticalAlignment.Center
        };
        body.Children.Add(PersonIcon());

        _name.FontSize = 96;
        _name.FontWeight = FontWeight.Bold;
        _name.Foreground = StpTheme.Brush(P.Text);
        _name.VerticalAlignment = VerticalAlignment.Center;
        body.Children.Add(_name);

        _counter.FontSize = 15;
        _counter.Foreground = StpTheme.Brush(P.TextMuted);
        _counter.VerticalAlignment = VerticalAlignment.Bottom;
        _counter.Margin = new Thickness(14, 0, 0, 26);
        body.Children.Add(_counter);

        root.Children.Add(body);

        // ---- 页脚：小字 + 没名单时的导入入口 ----
        var footRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        _foot.Text = "SmartTeachPen随机点名";
        _foot.FontSize = 15;
        _foot.Foreground = StpTheme.Brush(P.TextMuted);
        _foot.VerticalAlignment = VerticalAlignment.Center;
        footRow.Children.Add(_foot);

        _emptyRow = ImportButton();
        footRow.Children.Add(_emptyRow);
        Grid.SetColumn(_emptyRow, 1);

        root.Children.Add(footRow);
        Grid.SetRow(footRow, 1);

        var close = CloseButton();

        // Liquid Glass 卡片：半透明玻璃底 + 顶部光斑 + 折射描边 + 柔和投影
        var card = LiquidGlass.Card(root, P);

        var layer = new Grid();
        layer.Children.Add(card);
        layer.Children.Add(close);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Top;

        Content = layer;

        // 点卡片任意处 / 空格 = 再抽一位
        card.PointerPressed += (_, e) =>
        {
            if (!Ui.IsPress(e, this)) return;
            Draw();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key is Key.Space or Key.Enter) Draw();
        };
        Opened += (_, _) =>
        {
            RefreshEmpty();
            Focus();
            Draw();          // 一点就出：打开就抽
            ArmAutoClose();  // 抽完停几秒就自己收起来
        };

        // 鼠标压在卡片上时不收，手一移开重新计时，免得想点「再抽一位」却被抢关
        PointerEntered += (_, _) => _autoClose?.Stop();
        PointerExited += (_, _) => ArmAutoClose();

        Closed += (_, _) =>
        {
            _timer?.Stop();
            _autoClose?.Stop();
            _autoClose = null;
        };
    }

    // ---------------- 显示时长 ----------------

    /// <summary>按设置里的秒数安排自动收起；抽取动画没跑完不排，免得半路把卡片关掉。</summary>
    private void ArmAutoClose()
    {
        _autoClose?.Stop();
        _autoClose = null;
        var sec = _cfg.RollCallSeconds;
        if (sec <= 0 || _rolling || !IsVisible) return;
        _autoClose = new DispatcherTimer { Interval = TimeSpan.FromSeconds(sec) };
        _autoClose.Tick += (_, _) =>
        {
            _autoClose?.Stop();
            _autoClose = null;
            Log.Info($"点名浮窗显示 {sec} 秒到，自动收起");
            Close();
        };
        _autoClose.Start();
    }

    // ---------------- 造型 ----------------

    /// <summary>线描小人（圆头 + 肩弧），跟设计稿一致。</summary>
    private Control PersonIcon()
    {
        var brush = StpTheme.Brush(P.Text);
        var canvas = new Canvas { Width = 92, Height = 120, VerticalAlignment = VerticalAlignment.Center };

        var head = new Avalonia.Controls.Shapes.Ellipse
        {
            Width = 38,
            Height = 38,
            Stroke = brush,
            StrokeThickness = 3
        };
        Canvas.SetLeft(head, 27);
        Canvas.SetTop(head, 14);
        canvas.Children.Add(head);

        // 肩：从左侧抬到右侧的半圆（屏幕坐标里 sweep=1 才是往上鼓）
        var shoulder = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M12,106 A34,34 0 0,1 80,106"),
            Stroke = brush,
            StrokeThickness = 3,
            StrokeLineCap = PenLineCap.Round
        };
        canvas.Children.Add(shoulder);

        return canvas;
    }

    private Control CloseButton()
    {
        // 玻璃圆钮：hover 时整体提亮，不做方角底
        var box = LiquidGlass.Pill(Ui.Glyph("\uE711", 14, StpTheme.Brush(P.Text), "关闭"), P, 20, 0, 0);
        box.Width = 44;
        box.Height = 40;
        box.Margin = new Thickness(0, 12, 12, 0);
        var normal = box.Background;
        var hot = new SolidColorBrush(P.Dark ? Color.Parse("#40FFFFFF") : Colors.White);
        box.PointerEntered += (_, _) => box.Background = hot;
        box.PointerExited += (_, _) => box.Background = normal;
        box.PointerPressed += (_, e) => { e.Handled = true; };
        box.PointerReleased += (_, e) =>
        {
            e.Handled = true;
            Close();
        };
        return box;
    }

    private Control ImportButton()
    {
        var text = Ui.Label("导入名单", 13, StpTheme.Brush(P.Accent), FontWeight.SemiBold);
        var btn = LiquidGlass.Pill(text, P, 10, 12, 5);
        btn.PointerPressed += (_, e) => e.Handled = true;
        btn.PointerReleased += async (_, e) =>
        {
            e.Handled = true;
            await ImportAsync();
        };
        return btn;
    }

    // ---------------- 名单 ----------------

    private void LoadNames()
    {
        try { Book.EnsureLoaded(_cfg.RollCallListPath); }
        catch (Exception ex) { Log.Error("读取名单失败", ex); }
    }

    private void ParseNames(string text)
    {
        Book.Add(text);
    }

    private async Task ImportAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "选择名单（txt / csv）",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new Avalonia.Platform.Storage.FilePickerFileType("文本名单") { Patterns = new[] { "*.txt", "*.csv" } }
                }
            });
            var file = files.FirstOrDefault();
            var path = file is null ? null : Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(file);
            if (string.IsNullOrEmpty(path)) return;

            ParseNames(await File.ReadAllTextAsync(path));
            _cfg.RollCallListPath = path;
            _cfg.Save();
            RefreshEmpty();
            Draw();
        }
        catch (Exception ex)
        {
            Log.Error("导入名单失败", ex);
            _name.Text = "导入失败";
        }
    }

    private void RefreshEmpty() => _emptyRow.IsVisible = Book.All.Count == 0;

    // ---------------- 抽取 ----------------

    private void Draw()
    {
        if (_rolling) return;
        var book = Book;

        if (book.All.Count == 0)
        {
            _name.Text = "先导入名单";
            _name.FontSize = 64;
            _counter.Text = "";
            RefreshEmpty();
            ArmAutoClose();
            return;
        }

        if (_cfg.RollCallNoRepeat && book.Used.Count >= book.All.Count)
        {
            _name.Text = "全班已抽完";
            _name.FontSize = 64;
            _counter.Text = $"{book.All.Count} 人";
            Speak("全班都抽完了");
            ArmAutoClose();
            return;
        }

        _rolling = true;
        _emptyRow.IsVisible = false;

        var tick = 0;
        _timer?.Stop();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
        _timer.Tick += (_, _) =>
        {
            tick++;
            var pool = _cfg.RollCallNoRepeat ? book.All.Where(n => !book.Used.Contains(n)).ToList() : book.All;
            if (pool.Count == 0) pool = book.All;
            ShowName(pool[Random.Shared.Next(pool.Count)]);
            if (tick < 18) return;

            _timer?.Stop();
            // 「两者都要」：外面已经抽好并推到顶栏了，这里只负责把这个名字亮出来
            var picked = _preset ?? Book.Pick(_cfg.RollCallNoRepeat) ?? _name.Text ?? "";
            _preset = null;
            ShowName(picked);
            _rolling = false;
            UpdateCounter();
            Speak(picked);
            Log.Info($"点名：{picked}（{book.Used.Count}/{book.All.Count}）");
            ArmAutoClose();
        };
        _timer.Start();
    }

    /// <summary>字少就放大，四个字也不挤。</summary>
    private void ShowName(string name)
    {
        _name.Text = name;
        _name.FontSize = name.Length switch
        {
            <= 2 => 132,
            3 => 108,
            4 => 92,
            _ => 76
        };
    }

    private void UpdateCounter() =>
        _counter.Text = Book.All.Count == 0 ? "" : $"{Book.Used.Count} / {Book.All.Count}";

    private void Speak(string name)
    {
        if (!_cfg.TtsEnabled) return;
        Tts.Speak($"{_cfg.TtsPrefix}{name}{_cfg.TtsSuffix}", (int)_cfg.TtsRate, _cfg.TtsVoice);
    }
}

