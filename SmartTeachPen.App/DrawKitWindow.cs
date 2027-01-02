using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace SmartTeachPen.App;

/// <summary>
/// 形状 / 函数 / 尺规 面板（对标希沃白板的这三个工具）：
/// 形状十二宫、函数表达式与预设、尺规（直尺 / 三角板 45·60 / 量角器 / 圆规）。
/// </summary>
public sealed class DrawKitWindow : Window
{
    private readonly AnnotationLayer _layer;
    private readonly AppSettings _cfg;
    private readonly StackPanel _body = new() { Spacing = 10 };
    private readonly TextBlock _tabShape;
    private readonly TextBlock _tabFunc;
    private readonly TextBlock _tabRuler;
    private readonly Border _lineShape;
    private readonly Border _lineFunc;
    private readonly Border _lineRuler;
    private readonly TextBlock _hint = new() { FontSize = 10.5, TextWrapping = TextWrapping.Wrap };
    private readonly List<(ShapeKind Kind, Border Chip)> _chips = new();

    private Palette P => StpTheme.Current;

    private static readonly string[] ShapeColors =
    {
        "#FFFF3B30", "#FFFF9500", "#FFFFCC00", "#FF34C759",
        "#FF0A84FF", "#FFBF5AF2", "#FFFFFFFF", "#FF1B1B1F"
    };

    private static readonly (string Mode, string Glyph, string Name)[] Rulers =
    {
        ("line", "\uE738", "直尺"),
        ("tri45", "\uE83F", "三角板 45°"),
        ("tri60", "\uE83F", "三角板 60°"),
        ("protractor", "\uE9D9", "量角器"),
        ("compass", "\uE8A1", "圆规"),
        ("off", "\uE711", "收起")
    };

    public DrawKitWindow(AnnotationLayer layer, AppSettings cfg,
        Action? snip = null, Action? freeze = null, Action? through = null, Action? toggleBar = null)
    {
        _layer = layer;
        _cfg = cfg;

        Title = "形状与函数";
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = 316;

        var root = new StackPanel { Spacing = 10 };
        root.Children.Add(Ui.Label("形状 · 函数 · 尺规", 13.5, StpTheme.Brush(P.Text), FontWeight.SemiBold));

        _tabShape = TabText("形状", out _lineShape);
        _tabFunc = TabText("函数", out _lineFunc);
        _tabRuler = TabText("尺规", out _lineRuler);

        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        foreach (var t in new[] { _tabShape, _tabFunc, _tabRuler })
        {
            var host = new StackPanel();
            host.Children.Add(t);
            var line = t == _tabShape ? _lineShape : t == _tabFunc ? _lineFunc : _lineRuler;
            host.Children.Add(line);
            host.Cursor = new Cursor(StandardCursorType.Hand);
            host.PointerPressed += (_, _) =>
            {
                if (t == _tabShape) ShowShape();
                else if (t == _tabFunc) ShowFunc();
                else ShowRuler();
            };
            tabs.Children.Add(host);
        }
        root.Children.Add(tabs);
        root.Children.Add(_body);

        // 小工具：一直在面板底部，跟着尺规 / 形状 / 函数一起用
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        if (freeze is not null) tools.Children.Add(SmallButton("定格", freeze));
        if (through is not null) tools.Children.Add(SmallButton("穿透", through));
        if (toggleBar is not null) tools.Children.Add(SmallButton("收纳栏", toggleBar));
        if (tools.Children.Count > 0) root.Children.Add(tools);

        root.Children.Add(_hint);
        _hint.Foreground = StpTheme.Brush(P.TextMuted);

        Content = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = StpTheme.Brush(P.Surface, 0xF2),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 14),
            Child = root
        };

        ShowShape();
        Closed += (_, _) => _layer.SetShapeKind(null);
    }

    private TextBlock TabText(string text, out Border line)
    {
        var t = new TextBlock { Text = text, FontSize = 13, Foreground = StpTheme.Brush(P.TextMuted) };
        line = new Border { Height = 2, Background = Brushes.Transparent, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 5, 0, 0) };
        return t;
    }

    private void SetTab(TextBlock active)
    {
        foreach (var t in new[] { _tabShape, _tabFunc, _tabRuler })
        {
            var on = t == active;
            t.Foreground = StpTheme.Brush(on ? P.Text : P.TextMuted);
            t.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
        }
        _lineShape.Background = active == _tabShape ? StpTheme.Brush(P.Accent) : Brushes.Transparent;
        _lineFunc.Background = active == _tabFunc ? StpTheme.Brush(P.Accent) : Brushes.Transparent;
        _lineRuler.Background = active == _tabRuler ? StpTheme.Brush(P.Accent) : Brushes.Transparent;
    }

    // ---------------- 形状 ----------------

    private void ShowShape()
    {
        SetTab(_tabShape);
        _body.Children.Clear();
        _chips.Clear();

        var grid = new UniformGrid { Columns = 3, Rows = 4 };
        foreach (var (kind, glyph, name) in ShapeKinds.All)
        {
            var chip = ShapeChip(kind, glyph, name);
            _chips.Add((kind, chip));
            grid.Children.Add(chip);
        }
        _body.Children.Add(grid);

        var fill = new ToggleSwitch { IsChecked = _layer.ShapeFill, OnContent = "填充", OffContent = "填充", FontSize = 12 };
        fill.IsCheckedChanged += (_, _) => _layer.SetShapeStyle(_layer.ShapeColor, _layer.ShapeWidth, fill.IsChecked == true);
        _body.Children.Add(fill);

        var widthHead = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        widthHead.Children.Add(Ui.Label("线条粗细", 11.5, StpTheme.Brush(P.TextMuted)));
        var widthValue = Ui.Label($"{_layer.ShapeWidth:0.#}", 11.5, StpTheme.Brush(P.Accent), FontWeight.SemiBold);
        widthHead.Children.Add(widthValue);
        Grid.SetColumn(widthValue, 1);
        _body.Children.Add(widthHead);

        var slider = new Slider { Minimum = 1, Maximum = 12, Value = _layer.ShapeWidth, TickFrequency = 0.5 };
        slider.ValueChanged += (_, e) =>
        {
            _layer.SetShapeStyle(_layer.ShapeColor, Math.Round(e.NewValue, 1), _layer.ShapeFill);
            widthValue.Text = $"{_layer.ShapeWidth:0.#}";
        };
        _body.Children.Add(slider);

        var dots = new WrapPanel { ItemWidth = 32, ItemHeight = 32 };
        foreach (var hex in ShapeColors)
        {
            var dot = new Border
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(0, 2, 8, 2),
                CornerRadius = new CornerRadius(12),
                Background = StpTheme.Brush(StpTheme.Parse(hex, Avalonia.Media.Colors.Red)),
                BorderThickness = new Thickness(2),
                BorderBrush = StpTheme.Brush(hex.Equals(_layer.ShapeColorHex, StringComparison.OrdinalIgnoreCase) ? P.Accent : P.Border),
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            var captured = hex;
            dot.PointerReleased += (_, _) =>
            {
                _layer.SetShapeStyle(StpTheme.Parse(captured, Avalonia.Media.Colors.Red), _layer.ShapeWidth, _layer.ShapeFill);
                ShowShape();
            };
            dots.Children.Add(dot);
        }
        _body.Children.Add(dots);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(SmallButton("撤销一个", () => _layer.UndoShape()));
        actions.Children.Add(SmallButton("清空图形", () => _layer.ClearShapes()));
        _body.Children.Add(actions);

        _hint.Text = "选一个形状，在屏幕上拖拉即可；不选形状时可直接拖动已画的图形。";
        RefreshChips();
    }

    private Border ShapeChip(ShapeKind kind, string glyph, string name)
    {
        var stack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        // 缩略图直接按真实画法画一遍，天然居中，不再用图标字形（字形行高会整体偏上一截）
        stack.Children.Add(new ShapeThumb
        {
            Kind = kind,
            Width = 46,
            Height = 26,
            Ink = P.Text,
            Thickness = 1.7,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        stack.Children.Add(new TextBlock { Text = name, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, Foreground = StpTheme.Brush(P.TextMuted) });

        var chip = new Border
        {
            Height = 56,
            Margin = new Thickness(3),
            CornerRadius = new CornerRadius(9),
            Background = StpTheme.Brush(P.SurfaceAlt),
            BorderThickness = new Thickness(1),
            BorderBrush = StpTheme.Brush(P.Border),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = stack
        };
        chip.PointerReleased += (_, _) =>
        {
            var next = _layer.ShapeKind == kind ? (ShapeKind?)null : kind;
            // 选了形状就是要画：先把「形状选择」那一档退掉，否则点空白照样不落笔
            if (next is not null) _layer.SetShapeSelect(false);
            _layer.SetShapeKind(next);
            RefreshChips();
        };
        return chip;
    }

    private void RefreshChips()
    {
        foreach (var (kind, chip) in _chips)
        {
            var on = _layer.ShapeKind == kind;
            chip.Background = StpTheme.Brush(on ? P.AccentSoft : P.SurfaceAlt);
            chip.BorderBrush = StpTheme.Brush(on ? P.Accent : P.Border);
        }
    }

    // ---------------- 函数 ----------------

    private void ShowFunc()
    {
        SetTab(_tabFunc);
        _body.Children.Clear();

        var expr = new TextBox
        {
            Text = "sin(x)",
            FontSize = 12.5,
            FontFamily = new FontFamily("Cascadia Mono,Consolas"),
            Watermark = "输入表达式，例如 a*sin(b*x)+1"
        };
        _body.Children.Add(Ui.Label("y =", 11.5, StpTheme.Brush(P.TextMuted)));
        _body.Children.Add(expr);

        var presets = new WrapPanel();
        foreach (var (label, text) in new (string, string)[]
                 {
                     ("sin x", "sin(x)"), ("x²", "x^2"), ("1/x", "1/x"),
                     ("√x", "sqrt(x)"), ("|x|", "abs(x)"), ("ax+b", "a*x+b")
                 })
        {
            var chip = SmallButton(label, () => expr.Text = text);
            presets.Children.Add(chip);
        }
        _body.Children.Add(presets);

        var ab = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        ab.Children.Add(Ui.Label("a", 11.5, StpTheme.Brush(P.TextMuted)));
        var aBox = new TextBox { Text = "1", Width = 60, FontSize = 12 };
        ab.Children.Add(aBox);
        ab.Children.Add(Ui.Label("b", 11.5, StpTheme.Brush(P.TextMuted)));
        var bBox = new TextBox { Text = "1", Width = 60, FontSize = 12 };
        ab.Children.Add(bBox);
        _body.Children.Add(ab);

        var dom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        dom.Children.Add(Ui.Label("定义域", 11.5, StpTheme.Brush(P.TextMuted)));
        var minBox = new TextBox { Text = "-10", Width = 64, FontSize = 12 };
        dom.Children.Add(minBox);
        dom.Children.Add(Ui.Label("~", 11.5, StpTheme.Brush(P.TextMuted)));
        var maxBox = new TextBox { Text = "10", Width = 64, FontSize = 12 };
        dom.Children.Add(maxBox);
        _body.Children.Add(dom);

        var grid = new CheckBox { Content = "显示网格", IsChecked = true, FontSize = 12 };
        _body.Children.Add(grid);

        var add = new Button { Content = "插入坐标系", FontSize = 12, Padding = new Thickness(14, 6) };
        add.Click += (_, _) =>
        {
            var plot = new FnPlot
            {
                Expr = expr.Text ?? "x",
                DomainMin = ParseDouble(minBox.Text, -10),
                DomainMax = ParseDouble(maxBox.Text, 10),
                ParamA = ParseDouble(aBox.Text, 1),
                ParamB = ParseDouble(bBox.Text, 1),
                ShowGrid = grid.IsChecked == true,
                Color = StpTheme.Current.Accent,
                Origin = new Point(_layer.Bounds.Width / 2, _layer.Bounds.Height / 2)
            };
            if (plot.DomainMax <= plot.DomainMin) plot.DomainMax = plot.DomainMin + 1;
            if (plot.Unit <= 0) plot.Unit = 44;
            if (!plot.Compile())
            {
                _hint.Text = "表达式有误：" + plot.Error;
                return;
            }
            _layer.AddFunction(plot);
            _layer.SetShapeKind(null);
            _hint.Text = "已插入：y = " + plot.Expr + "（滚轮缩放，拖原点移动）";
        };
        _body.Children.Add(add);

        var clear = SmallButton("清空图形", () => _layer.ClearShapes());
        _body.Children.Add(clear);
        _hint.Text = "支持 + - * / ^、括号、sin cos tan sqrt abs ln log，参数 a / b。";
    }

    private static double ParseDouble(string? text, double fallback) =>
        double.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    // ---------------- 尺规 ----------------

    private void ShowRuler()
    {
        SetTab(_tabRuler);
        _body.Children.Clear();

        var grid = new UniformGrid { Columns = 2, Rows = 3 };
        foreach (var (mode, glyph, name) in Rulers)
        {
            var on = _layer.RulerMode == mode;
            var stack = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"),
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = StpTheme.Brush(on ? P.Accent : P.Text)
            });
            stack.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = StpTheme.Brush(on ? P.Accent : P.TextMuted)
            });
            var chip = new Border
            {
                Height = 54,
                Margin = new Thickness(3),
                CornerRadius = new CornerRadius(9),
                Background = StpTheme.Brush(on ? P.AccentSoft : P.SurfaceAlt),
                BorderThickness = new Thickness(1),
                BorderBrush = StpTheme.Brush(on ? P.Accent : P.Border),
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = stack
            };
            var m = mode;
            chip.PointerReleased += (_, _) =>
            {
                _layer.SetRuler(m);
                _cfg.RulerMode = m;
                _cfg.Save();
                ShowRuler();
            };
            grid.Children.Add(chip);
        }
        _body.Children.Add(grid);
        _hint.Text = "拖尺子移动，滚轮转向；圆规滚轮调半径。笔碰到尺边、圆周会自动吸附。";
    }

    private static Button SmallButton(string text, Action click)
    {
        var b = new Button
        {
            Content = text,
            FontSize = 11.5,
            Padding = new Thickness(10, 4),
            Margin = new Thickness(0, 2, 6, 2)
        };
        b.Click += (_, _) => click();
        return b;
    }

    public void ShowBeside(PixelPoint capsulePos, double capsuleWidthPx, double scaling)
    {
        Show();
        // 批注层也是 Topmost，必须重新抢一次置顶组内的顺序，否则点击全被画布吃掉
        Topmost = false;
        Topmost = true;
        Activate();
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        var work = screen?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);
        var h = (int)((Bounds.Height > 0 ? Bounds.Height : 460) * scaling);
        var x = capsulePos.X - (int)(Width * scaling) - 12;
        if (x < work.X + 8) x = capsulePos.X + (int)capsuleWidthPx + 12;
        var y = Math.Min(capsulePos.Y, work.Bottom - h - 12);
        y = Math.Max(work.Y + 12, y);
        Position = new PixelPoint(x, y);
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                // 面板可能已被关掉（切工具、进形状选择都会 Close），这时候再碰窗口句柄会崩
                if (!IsVisible) return;
                var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                if (hwnd != IntPtr.Zero) NativeMethods.BringToTop(hwnd);
                Activate();
            }
            catch (Exception ex)
            {
                Log.Error("形状面板置顶失败", ex);
            }
        }, DispatcherPriority.Loaded);
    }
}






