using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>
/// 一套配色的全部色值。深/浅两套调色板，切换时把整套刷子换掉，
/// 界面通过 StpTheme.Changed 重建（避免运行时资源字典的时序坑）。
/// </summary>
public sealed class Palette
{
    public required bool Dark { get; init; }
    public required Color Surface { get; init; }
    public required Color SurfaceAlt { get; init; }
    public required Color SurfaceHover { get; init; }
    public required Color Border { get; init; }
    public required Color Text { get; init; }
    public required Color TextMuted { get; init; }
    public required Color Accent { get; init; }
    public required Color AccentSoft { get; init; }
    public required Color Shadow { get; init; }

    /// <summary>超链接色：取自应用图标（logo）的青色，再按当前背景做对比度校正，深/浅两种模式下都看得清。</summary>
    public required Color Link { get; init; }
}

public static class StpTheme
{
    public static event Action? Changed;

    public static Palette Current { get; private set; } = Build(dark: false, "#4C8DFF");

    public static void Apply(AppSettings cfg)
    {
        Current = Build(cfg.Dark, cfg.Accent);
        Changed?.Invoke();
    }

    public static void RaiseChanged() => Changed?.Invoke();

    public static Palette Build(bool dark, string accentHex)
    {
        var accent = Parse(accentHex, Color.Parse("#4C8DFF"));
        // 品牌青：直接取自 Assets/logo.png 的板身主色，超链接统一用它
        var brandLink = Color.Parse("#21CCE9");
        var surface = dark ? Color.Parse("#F21B1B1F") : Color.Parse("#F7FFFFFF");
        var link = EnsureContrast(brandLink, surface, 4.6);
        return dark
            ? new Palette
            {
                Dark = true,
                Surface = surface,
                SurfaceAlt = Color.Parse("#FF26262C"),
                SurfaceHover = Color.Parse("#FF323239"),
                Border = Color.Parse("#33FFFFFF"),
                Text = Color.Parse("#FFF2F2F5"),
                TextMuted = Color.Parse("#99FFFFFF"),
                Accent = accent,
                AccentSoft = WithAlpha(accent, 0x3D),
                Shadow = Color.Parse("#66000000"),
                Link = link
            }
            : new Palette
            {
                Dark = false,
                Surface = surface,
                SurfaceAlt = Color.Parse("#FFF3F4F8"),
                SurfaceHover = Color.Parse("#FFE8EAF0"),
                Border = Color.Parse("#1A000000"),
                Text = Color.Parse("#FF1B1B1F"),
                TextMuted = Color.Parse("#8A000000"),
                Accent = accent,
                AccentSoft = WithAlpha(accent, 0x24),
                Shadow = Color.Parse("#33000000"),
                Link = link
            };
    }

    /// <summary>把颜色朝黑或朝白推，直到与背景的对比度够用（默认按 WCAG AA 正文字号取 4.6）。</summary>
    public static Color EnsureContrast(Color color, Color background, double target)
    {
        if (Contrast(color, background) >= target) return color;
        var toward = Luminance(background) > 0.35 ? Color.Parse("#000000") : Color.Parse("#FFFFFF");
        var c = color;
        for (var i = 0; i < 30; i++)
        {
            c = Mix(c, toward, 0.12);
            if (Contrast(c, background) >= target) break;
        }
        return c;
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        a.A,
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    public static double Contrast(Color a, Color b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var hi = Math.Max(la, lb);
        var lo = Math.Min(la, lb);
        return (hi + 0.05) / (lo + 0.05);
    }

    private static double Luminance(Color c)
    {
        static double Ch(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
    }

    public static Color Parse(string hex, Color fallback)
    {
        try { return Color.Parse(hex); } catch { return fallback; }
    }

    public static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    public static IBrush Brush(Color c) => new SolidColorBrush(c);
    public static IBrush Brush(Color c, byte alpha) => new SolidColorBrush(WithAlpha(c, alpha));

    public static readonly string[] AccentPresets =
    {
        "#4C8DFF", // 蓝
        "#7C5CFF", // 紫
        "#F76B8A", // 粉
        "#F2994A", // 橙
        "#2EC4A6", // 青
        "#5CB85C"  // 绿
    };
}

