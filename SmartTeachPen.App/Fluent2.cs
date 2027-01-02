using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>
/// Fluent 2（Windows 11 设计语言）的设计 token：圆角、间距、字号层级、控件高度都从这里取，
/// 页面里不要再写死数字。改一处就能让整个设置窗一起变。
/// </summary>
public static class Fluent2
{
    // 圆角阶梯：控件 4 · 列表项 4 · 卡片/浮层 8 · 窗口 8
    public const double RadiusControl = 4;
    public const double RadiusItem = 4;
    public const double RadiusCard = 8;
    public const double RadiusOverlay = 8;
    public const double RadiusWindow = 8;

    // 间距栅格：一律 4 的倍数
    public const double GapXS = 4;
    public const double GapS = 8;
    public const double GapM = 12;
    public const double GapL = 16;
    public const double GapXL = 24;

    public const double ContentPaddingH = 28;
    public const double ContentPaddingTop = 12;
    public const double ContentPaddingBottom = 20;

    // 字号层级（Fluent 2 typography ramp）
    public const double FontCaption = 12;
    public const double FontBody = 14;
    public const double FontSubtitle = 20;
    public const double FontTitle = 28;

    // 控件尺寸
    public const double ControlHeight = 32;
    public const double NavItemHeight = 40;
    public const double NavIndicatorWidth = 3;
    public const double NavIndicatorHeight = 16;

    /// <summary>分组标题：Caption 12、次要色，上方 16 留白。</summary>
    public static TextBlock SectionCaption(string text, IBrush brush, bool first = false) => new()
    {
        Text = text,
        FontFamily = Ui.TextFont,
        FontSize = FontCaption,
        Foreground = brush,
        Margin = new Thickness(GapM, first ? GapXS : GapL, 0, GapXS)
    };

    /// <summary>页面标题：Subtitle 20 Semibold，跟 Fluent 2 的设置页一致。</summary>
    public static TextBlock PageTitle(string text, IBrush brush) => new()
    {
        Text = text,
        FontFamily = Ui.TextFont,
        FontSize = FontSubtitle,
        FontWeight = FontWeight.SemiBold,
        Foreground = brush,
        Margin = new Thickness(0, 0, 0, GapM)
    };

    /// <summary>Fluent 2 卡片：8 圆角 + 1px 描边 + 16 内边距。</summary>
    public static Border Card(Control child, Palette p, double padding = GapL) => new()
    {
        CornerRadius = new CornerRadius(RadiusCard),
        Background = StpTheme.Brush(p.SurfaceAlt),
        BorderBrush = StpTheme.Brush(p.Border),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(padding),
        Child = child
    };

    /// <summary>选中态的左侧强调指示条（3×16 圆角 2），Fluent 2 的 NavigationView 用法。</summary>
    public static Border NavIndicator(IBrush accent) => new()
    {
        Width = NavIndicatorWidth,
        Height = NavIndicatorHeight,
        CornerRadius = new CornerRadius(2),
        Background = accent,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        Margin = new Thickness(-6, 0, 0, 0)
    };

    /// <summary>标准按钮尺寸：高 32、圆角 4、横向 12 内边距。</summary>
    public static void ApplyControl(TemplatedControl c)
    {
        c.Height = ControlHeight;
        c.Padding = new Thickness(GapM, 0, GapM, 0);
        c.FontFamily = Ui.TextFont;
        c.FontSize = FontBody;
    }
}
