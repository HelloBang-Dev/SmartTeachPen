using System.Net.Http;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>主栏旁边的工具面板：笔宽、橡皮大小。跟着主栏走，不进任务栏。</summary>
public sealed class ToolPopupWindow : Window
{
    private readonly AppSettings _cfg;

    private Palette P => StpTheme.Current;

    public ToolPopupWindow(AppSettings cfg)
    {
        _cfg = cfg;
        Title = "笔迹参数";
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var panel = new StackPanel { Spacing = 8 };

        panel.Children.Add(Ui.Label("笔宽", 11, StpTheme.Brush(P.TextMuted)));
        var pen = new Slider { Minimum = 1, Maximum = 16, Value = _cfg.PenWidth, Width = 190, TickFrequency = 0.2 };
        var penValue = Ui.Label($"{_cfg.PenWidth:0.0}", 11, StpTheme.Brush(P.Accent));
        pen.ValueChanged += (_, e) =>
        {
            _cfg.PenWidth = Math.Round(e.NewValue, 1);
            _cfg.Save();
            penValue.Text = $"{_cfg.PenWidth:0.0}";
        };
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { pen, penValue }
        });

        panel.Children.Add(Ui.Label("橡皮大小（面积擦半径）", 11, StpTheme.Brush(P.TextMuted)));
        var eraser = new Slider { Minimum = 8, Maximum = 120, Value = _cfg.EraserRadius, Width = 190, TickFrequency = 2 };
        var eraserValue = Ui.Label($"{_cfg.EraserRadius:0}", 11, StpTheme.Brush(P.Accent));
        eraser.ValueChanged += (_, e) =>
        {
            _cfg.EraserRadius = Math.Round(e.NewValue);
            _cfg.Save();
            eraserValue.Text = $"{_cfg.EraserRadius:0}";
        };
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { eraser, eraserValue }
        });

        var tip = Ui.Label("鼠标没压力，触摸笔才有压感变宽；两个值都是即时生效。", 10.5, StpTheme.Brush(P.TextMuted));
        tip.TextWrapping = TextWrapping.Wrap;
        tip.MaxWidth = 210;
        panel.Children.Add(tip);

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

    /// <summary>贴着主栏左侧弹出。</summary>
    public void ShowBeside(PixelPoint capsulePos, double capsuleWidthPx, double scaling)
    {
        Show();
        var w = (int)(Bounds.Width * scaling);
        Position = new PixelPoint(Math.Max(8, capsulePos.X - w - (int)(10 * scaling)), capsulePos.Y);
    }
}

/// <summary>检查更新：读 GitHub 最新 release 的 tag，跟本地版本比。</summary>
public static class UpdateCheck
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    public record Result(bool HasNew, string Latest, string Url, string? Error);

    public static async Task<Result> CheckAsync(string repo = "HelloBang-Dev/SmartTeachPen")
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
            req.Headers.Add("User-Agent", "SmartTeachPen");
            req.Headers.Add("Accept", "application/vnd.github+json");
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode)
                return new Result(false, App.Version, "", $"GitHub 返回 {(int)res.StatusCode}");

            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var tag = doc.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var url = doc.RootElement.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "";
            var latest = tag.TrimStart('v', 'V');
            return new Result(Compare(latest, App.Version) > 0, latest, url, null);
        }
        catch (Exception ex)
        {
            Log.Error("检查更新失败", ex);
            return new Result(false, App.Version, "", ex.Message);
        }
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
