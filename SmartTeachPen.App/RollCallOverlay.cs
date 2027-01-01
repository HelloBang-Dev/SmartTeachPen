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
    private bool _rolling;

    private Palette P => StpTheme.Current;

    public RollCallOverlay(AppSettings cfg, string[]? demo = null)
    {
        _cfg = cfg;
        Title = "随机点名";
        Icon = AppIcons.Window;
        SystemDecorations = SystemDecorations.None;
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
            Margin = new Thickness(48, 30, 48, 22)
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

        var card = new Border
        {
            CornerRadius = new CornerRadius(22),
            // 实心不透明：点名要让全班一眼看清，不能透出底下的课件
            Background = new SolidColorBrush(P.Dark ? Color.Parse("#FF1B1B1F") : Colors.White),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 14, Blur = 40, Color = P.Shadow }),
            ClipToBounds = true,
            Child = root
        };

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
        };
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
        var box = new Border
        {
            Width = 46,
            Height = 42,
            Margin = new Thickness(0, 10, 10, 0),
            CornerRadius = new CornerRadius(10),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = Ui.Glyph("\uE711", 14, StpTheme.Brush(P.TextMuted), "关闭")
        };
        box.PointerEntered += (_, _) => box.Background = StpTheme.Brush(P.SurfaceHover);
        box.PointerExited += (_, _) => box.Background = Brushes.Transparent;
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
        var btn = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 5),
            Background = StpTheme.Brush(P.AccentSoft),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = text
        };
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
            return;
        }

        if (_cfg.RollCallNoRepeat && book.Used.Count >= book.All.Count)
        {
            _name.Text = "全班已抽完";
            _name.FontSize = 64;
            _counter.Text = $"{book.All.Count} 人";
            Speak("全班都抽完了");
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
            var picked = Book.Pick(_cfg.RollCallNoRepeat) ?? _name.Text ?? "";
            ShowName(picked);
            _rolling = false;
            UpdateCounter();
            Speak(picked);
            Log.Info($"点名：{picked}（{book.Used.Count}/{book.All.Count}）");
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

