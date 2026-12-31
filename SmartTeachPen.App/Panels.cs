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
