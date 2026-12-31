using System.Net.Http;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>主栏的右键菜单：自绘一个小窗，能跟着置顶组一起压过批注画布（系统菜单会被画布挡住点不到）。</summary>
public sealed class MenuPopupWindow : Window
{
    private Palette P => StpTheme.Current;

    public MenuPopupWindow(IEnumerable<(string Text, Action Act)> items, bool separatorAfterFirst = true)
    {
        Title = "SmartTeachPen 菜单";
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = 172;

        var list = new StackPanel { Spacing = 0 };
        var index = 0;
        foreach (var (text, act) in items)
        {
            if (separatorAfterFirst && index == 2)
                list.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(8, 4),
                    Background = StpTheme.Brush(P.Border)
                });

            var row = new Border
            {
                Padding = new Thickness(12, 8),
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = Ui.Label(text, 12.5, StpTheme.Brush(P.Text))
            };
            row.PointerEntered += (_, _) => row.Background = StpTheme.Brush(P.SurfaceHover);
            row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
            row.PointerReleased += (_, _) =>
            {
                Close();
                act();
            };
            list.Children.Add(row);
            index++;
        }

        Content = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = StpTheme.Brush(P.Surface),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 6, Blur = 20, Color = P.Shadow }),
            Child = list
        };

        // 不跟着失焦自动关：批注画布一抢焦点它就瞬间消失，反而更难点
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
    }

    public void ShowAt(PixelPoint point)
    {
        Show();
        Position = point;
    }
}

/// <summary>主栏左边的「批注笔」收纳栏：笔迹预览 + 笔类型 + 粗细 + 颜色。跟着主栏走，不进任务栏。</summary>
public sealed class ToolPopupWindow : Window
{
    private readonly AppSettings _cfg;
    private readonly Avalonia.Controls.Shapes.Path _preview;
    private readonly TextBlock _penValue;
    private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly WrapPanel _dots = new() { ItemWidth = 34, ItemHeight = 34, Width = 204 };

    private Palette P => StpTheme.Current;

    private static readonly (string Id, string Name)[] PenTypes =
    {
        ("hard", "硬笔"), ("soft", "软笔"), ("highlighter", "荧光笔"), ("brush", "刷子")
    };

    private static readonly string[] PenColors =
    {
        "#FFFFFFFF", "#FFFF9500", "#FFFFCC00", "#FF34C759", "#FF32ADE6", "#FFFF2D55",
        "#FF1B1B1F", "#FF1E3A8A", "#FFFF3B30", "#FF7ED321", "#FF0A84FF", "#FFBF5AF2"
    };

    public ToolPopupWindow(AppSettings cfg)
    {
        _cfg = cfg;
        Title = "批注笔";
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = 300;

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Ui.Label("批注笔", 13.5, StpTheme.Brush(P.Text), FontWeight.SemiBold));

        // 笔迹预览：一条正弦笔迹，颜色 / 粗细 / 笔类型都跟着改
        _preview = new Avalonia.Controls.Shapes.Path
        {
            Stroke = StpTheme.Brush(StpTheme.Parse(_cfg.PenColor, Color.Parse("#FFFF3B30"))),
            StrokeThickness = _cfg.PenWidth,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Data = Wave()
        };
        panel.Children.Add(new Border
        {
            Height = 86,
            CornerRadius = new CornerRadius(10),
            Background = StpTheme.Brush(P.SurfaceAlt),
            Padding = new Thickness(10, 4),
            Child = new Viewbox { Stretch = Stretch.Uniform, Child = _preview }
        });

        // 笔类型
        panel.Children.Add(Ui.Label("笔类型", 11.5, StpTheme.Brush(P.TextMuted)));
        foreach (var (id, name) in PenTypes)
        {
            var chip = Chip(name, _cfg.PenType == id, () =>
            {
                _cfg.PenType = id;
                _cfg.Save();
                RefreshChips();
                RefreshPreview();
            });
            chip.Tag = id;
            _chips.Children.Add(chip);
        }
        panel.Children.Add(_chips);

        // 粗细
        var widthHead = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        widthHead.Children.Add(Ui.Label("粗细", 11.5, StpTheme.Brush(P.TextMuted)));
        _penValue = Ui.Label($"{_cfg.PenWidth:0.0}", 11.5, StpTheme.Brush(P.Accent), FontWeight.SemiBold);
        widthHead.Children.Add(_penValue);
        Grid.SetColumn(_penValue, 1);
        panel.Children.Add(widthHead);

        var widthSlider = new Slider { Minimum = 1, Maximum = 16, Value = _cfg.PenWidth, TickFrequency = 0.2 };
        widthSlider.ValueChanged += (_, e) =>
        {
            _cfg.PenWidth = Math.Round(e.NewValue, 1);
            _cfg.Save();
            _penValue.Text = $"{_cfg.PenWidth:0.0}";
            RefreshPreview();
        };
        panel.Children.Add(widthSlider);

        // 颜色
        panel.Children.Add(Ui.Label("颜色", 11.5, StpTheme.Brush(P.TextMuted)));
        foreach (var hex in PenColors)
        {
            var dot = new Border
            {
                Width = 26,
                Height = 26,
                Margin = new Thickness(0, 2, 8, 2),
                CornerRadius = new CornerRadius(13),
                Background = StpTheme.Brush(StpTheme.Parse(hex, Colors.Red)),
                BorderThickness = new Thickness(2),
                BorderBrush = StpTheme.Brush(hex.Equals(_cfg.PenColor, StringComparison.OrdinalIgnoreCase) ? P.Accent : P.Border),
                Cursor = new Cursor(StandardCursorType.Hand),
                Tag = hex
            };
            ToolTip.SetTip(dot, "选这个颜色");
            dot.PointerReleased += (_, _) =>
            {
                _cfg.PenColor = hex;
                _cfg.Save();
                RefreshDots();
                RefreshPreview();
            };
            _dots.Children.Add(dot);
        }
        panel.Children.Add(_dots);

        panel.Children.Add(Ui.Label("橡皮、撤销、清屏在右侧主栏，退出批注模式自动收回。", 10.5, StpTheme.Brush(P.TextMuted)));

        Content = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = StpTheme.Brush(P.Surface),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 8, Blur = 24, Color = P.Shadow }),
            Child = panel
        };
    }

    /// <summary>预览用的正弦笔迹。</summary>
    private static Geometry Wave()
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(10, 62), false);
            ctx.CubicBezierTo(new Point(60, 6), new Point(105, 6), new Point(128, 42));
            ctx.CubicBezierTo(new Point(152, 80), new Point(205, 78), new Point(250, 26));
            ctx.EndFigure(false);
        }
        return g;
    }

    private void RefreshPreview()
    {
        var color = StpTheme.Parse(_cfg.PenColor, Color.Parse("#FFFF3B30"));
        if (_cfg.PenType == "highlighter") color = Color.FromArgb(120, color.R, color.G, color.B);
        _preview.Stroke = new SolidColorBrush(color);
        _preview.StrokeThickness = _cfg.PenType switch
        {
            "soft" => _cfg.PenWidth * 1.25,
            "highlighter" => _cfg.PenWidth * 3.2,
            "brush" => _cfg.PenWidth * 1.7,
            _ => _cfg.PenWidth
        };
    }

    private void RefreshChips()
    {
        foreach (var chip in _chips.Children.OfType<Border>())
        {
            var on = (string?)chip.Tag == _cfg.PenType;
            chip.Background = StpTheme.Brush(on ? P.AccentSoft : Colors.Transparent);
            chip.BorderBrush = StpTheme.Brush(on ? P.Accent : P.Border);
            if (chip.Child is TextBlock tb) tb.Foreground = StpTheme.Brush(on ? P.Accent : P.Text);
        }
    }

    private void RefreshDots()
    {
        foreach (var dot in _dots.Children.OfType<Border>())
        {
            var on = ((string?)dot.Tag ?? "").Equals(_cfg.PenColor, StringComparison.OrdinalIgnoreCase);
            dot.BorderBrush = StpTheme.Brush(on ? P.Accent : P.Border);
        }
    }

    private Border Chip(string text, bool on, Action click)
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(12, 5),
            Background = StpTheme.Brush(on ? P.AccentSoft : Colors.Transparent),
            BorderBrush = StpTheme.Brush(on ? P.Accent : P.Border),
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = Ui.Label(text, 12, StpTheme.Brush(on ? P.Accent : P.Text))
        };
        border.PointerReleased += (_, _) => click();
        return border;
    }

    /// <summary>贴着主栏左侧弹出。</summary>
    public void ShowBeside(PixelPoint capsulePos, double capsuleWidthPx, double scaling)
    {
        Show();
        var w = (int)(Bounds.Width * scaling);
        Position = new PixelPoint(Math.Max(8, capsulePos.X - w - (int)(10 * scaling)), capsulePos.Y);
    }
}

/// <summary>检查更新：读 GitHub 最新的 release（含预发布），跟本地版本比。</summary>
public static class UpdateCheck
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    public record Result(bool HasNew, string Latest, string Url, string? Error);

    public static async Task<Result> CheckAsync(string repo = "HelloBang-Dev/SmartTeachPen")
    {
        try
        {
            // 用列表接口而不是 /releases/latest：latest 会跳过预发布，STP 现在发的都是 pre-release，会一直 404
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases?per_page=5");
            req.Headers.Add("User-Agent", "SmartTeachPen");
            req.Headers.Add("Accept", "application/vnd.github+json");
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode)
            {
                // 仓库一个 release 都没有：退回读 tag 列表，别把「没发 release」当成检查失败
                if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return await FromTags(repo);
                return new Result(false, App.Version, "", $"GitHub 返回 {(int)res.StatusCode}");
            }

            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                return await FromTags(repo);

            var best = "";
            var bestUrl = "";
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var tag = item.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
                var v = tag.TrimStart('v', 'V');
                if (string.IsNullOrWhiteSpace(v)) continue;
                if (best.Length == 0 || Compare(v, best) > 0)
                {
                    best = v;
                    bestUrl = item.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "";
                }
            }

            if (best.Length == 0) return await FromTags(repo);
            return new Result(Compare(best, App.Version) > 0, best, bestUrl, null);
        }
        catch (Exception ex)
        {
            Log.Error("检查更新失败", ex);
            return new Result(false, App.Version, "", ex.Message);
        }
    }

    /// <summary>没有 release 时用最新 tag 当版本号。</summary>
    private static async Task<Result> FromTags(string repo)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/tags?per_page=1");
        req.Headers.Add("User-Agent", "SmartTeachPen");
        req.Headers.Add("Accept", "application/vnd.github+json");
        using var res = await Http.SendAsync(req);
        if (!res.IsSuccessStatusCode)
            return new Result(false, App.Version, "", $"GitHub 返回 {(int)res.StatusCode}");

        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            return new Result(false, App.Version, "", null);

        var tag = doc.RootElement[0].TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
        var latest = tag.TrimStart('v', 'V');
        if (string.IsNullOrWhiteSpace(latest)) return new Result(false, App.Version, "", null);
        return new Result(Compare(latest, App.Version) > 0, latest, $"https://github.com/{repo}/releases", null);
    }

    private static int Compare(string a, string b)
    {
        static int[] Parts(string s) => s.Split('.', '-')
            .Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        var pa = Parts(a);
        var pb = Parts(b);
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var x = i < pa.Length ? pa[i] : 0;
            var y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x.CompareTo(y);
        }
        return 0;
    }
}
