using System.Text.Json;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>
/// 主题包（.stptm）里的「液态玻璃」段。包里有 glass 对象就按它画玻璃卡片，
/// 没有就是默认值——主题包只换强调色时行为跟以前完全一致。
/// </summary>
public sealed class GlassTheme
{
    public string Name { get; private set; } = "液态玻璃";
    public double Radius { get; private set; } = 30;
    public double Sheen { get; private set; } = 0.75;

    public Color TintTopLight { get; private set; } = Color.Parse("#FAFFFFFF");
    public Color TintBottomLight { get; private set; } = Color.Parse("#F0FFFFFF");
    public Color TintTopDark { get; private set; } = Color.Parse("#F21C1C20");
    public Color TintBottomDark { get; private set; } = Color.Parse("#E01A1A1E");

    public Color EdgeLightStart { get; private set; } = Color.Parse("#F2FFFFFF");
    public Color EdgeLightMid { get; private set; } = Color.Parse("#4DFFFFFF");
    public Color EdgeLightEnd { get; private set; } = Color.Parse("#99FFFFFF");
    public Color EdgeDarkStart { get; private set; } = Color.Parse("#59FFFFFF");
    public Color EdgeDarkMid { get; private set; } = Color.Parse("#1AFFFFFF");
    public Color EdgeDarkEnd { get; private set; } = Color.Parse("#33FFFFFF");

    public Color SheenLight { get; private set; } = Color.Parse("#80FFFFFF");

    public static GlassTheme Current { get; private set; } = new();

    /// <summary>读主题包里的 glass 段；路径为空或文件不在就回到默认值。</summary>
    public static void Load(string? path)
    {
        var t = new GlassTheme();
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;

                if (root.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                    t.Name = name;

                if (root.TryGetProperty("glass", out var g) && g.ValueKind == JsonValueKind.Object)
                {
                    t.Radius = Num(g, "radius", t.Radius);
                    t.Sheen = Num(g, "sheen", t.Sheen);
                    t.TintTopLight = Col(g, "tintTopLight", t.TintTopLight);
                    t.TintBottomLight = Col(g, "tintBottomLight", t.TintBottomLight);
                    t.TintTopDark = Col(g, "tintTopDark", t.TintTopDark);
                    t.TintBottomDark = Col(g, "tintBottomDark", t.TintBottomDark);
                    t.EdgeLightStart = Col(g, "edgeLightStart", t.EdgeLightStart);
                    t.EdgeLightMid = Col(g, "edgeLightMid", t.EdgeLightMid);
                    t.EdgeLightEnd = Col(g, "edgeLightEnd", t.EdgeLightEnd);
                    t.EdgeDarkStart = Col(g, "edgeDarkStart", t.EdgeDarkStart);
                    t.EdgeDarkMid = Col(g, "edgeDarkMid", t.EdgeDarkMid);
                    t.EdgeDarkEnd = Col(g, "edgeDarkEnd", t.EdgeDarkEnd);
                    t.SheenLight = Col(g, "sheenLight", t.SheenLight);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("主题包玻璃段解析失败，用默认值", ex);
        }
        Current = t;
    }

    private static double Num(JsonElement e, string key, double fallback)
    {
        if (!e.TryGetProperty(key, out var v)) return fallback;
        return v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;
    }

    private static Color Col(JsonElement e, string key, Color fallback)
    {
        if (!e.TryGetProperty(key, out var v)) return fallback;
        var s = v.GetString();
        if (string.IsNullOrWhiteSpace(s)) return fallback;
        try { return Color.Parse(s); }
        catch { return fallback; }
    }
}
