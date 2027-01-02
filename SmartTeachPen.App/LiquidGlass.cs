using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>
/// Liquid Glass 造型：半透明玻璃底 + 顶部折射高光 + 渐变描边 + 柔和外阴影。
/// 所有色值、圆角、光泽都来自当前主题包的 glass 段（见 <see cref="GlassTheme"/>），
/// 换个 .stptm 就能换一套玻璃手感，不需要改代码。
/// </summary>
public static class LiquidGlass
{
    private static GlassTheme G => GlassTheme.Current;

    /// <summary>整块玻璃卡片：内容叠在高光层之上，圆角裁剪。</summary>
    public static Border Card(Control child, Palette p, double? radius = null)
    {
        var layer = new Grid();
        layer.Children.Add(Sheen(p));
        layer.Children.Add(child);

        return new Border
        {
            CornerRadius = new CornerRadius(radius ?? G.Radius),
            Background = Tint(p),
            BorderBrush = Edge(p),
            BorderThickness = new Thickness(1.2),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 18, Blur = 48, Color = p.Shadow }),
            ClipToBounds = true,
            Child = layer
        };
    }

    /// <summary>玻璃胶囊：卡片里的小按钮用它，避免 Fluent 按钮模板把玻璃底盖掉。</summary>
    public static Border Pill(Control child, Palette p, double radius = 12, double paddingX = 14, double paddingY = 6) => new()
    {
        CornerRadius = new CornerRadius(radius),
        Padding = new Thickness(paddingX, paddingY),
        Background = new SolidColorBrush(p.Dark ? Color.Parse("#22FFFFFF") : Color.Parse("#B3FFFFFF")),
        BorderBrush = new SolidColorBrush(p.Dark ? Color.Parse("#2EFFFFFF") : Color.Parse("#66FFFFFF")),
        BorderThickness = new Thickness(1),
        Cursor = new Cursor(StandardCursorType.Hand),
        Child = child
    };

    /// <summary>玻璃底色：斜向渐变，上亮下沉，模拟厚度。</summary>
    private static IBrush Tint(Palette p) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0.2, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0.8, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(p.Dark ? G.TintTopDark : G.TintTopLight, 0),
            new GradientStop(p.Dark ? G.TintBottomDark : G.TintBottomLight, 1)
        }
    };

    /// <summary>折射描边：左上最亮、中段隐去、右下再回一点光。</summary>
    private static IBrush Edge(Palette p) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(p.Dark ? G.EdgeDarkStart : G.EdgeLightStart, 0),
            new GradientStop(p.Dark ? G.EdgeDarkMid : G.EdgeLightMid, 0.55),
            new GradientStop(p.Dark ? G.EdgeDarkEnd : G.EdgeLightEnd, 1)
        }
    };

    /// <summary>顶部光斑：一层从上到下的白光，让平面看起来像有弧度的玻璃。</summary>
    private static Control Sheen(Palette p)
    {
        var strength = G.SheenLight;
        return new Border
        {
            Opacity = p.Dark ? G.Sheen * 0.6 : G.Sheen,
            IsHitTestVisible = false,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(strength, 0),
                    new GradientStop(Color.FromArgb(0, strength.R, strength.G, strength.B), 0.42),
                    new GradientStop(Color.FromArgb(0x1A, strength.R, strength.G, strength.B), 0.86),
                    new GradientStop(Color.FromArgb(0x33, strength.R, strength.G, strength.B), 1)
                }
            }
        };
    }
}
