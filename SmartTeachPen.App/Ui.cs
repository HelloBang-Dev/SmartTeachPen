using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace SmartTeachPen.App;

public static class Ui
{
    /// <summary>
    /// 图标字体：Windows 直接用系统的 Segoe Fluent Icons；macOS / Linux 上没有这个字体，
    /// 换成内嵌的 StpIcons.ttf —— 它是 FluentSystemIcons(MIT) 的子集，码位做成与 Segoe 完全相同，
    /// 所以三十多个文件里的 "\uE713" 这类写法一个都不用改。
    /// 设 STP_FORCE_EMBEDDED_ICONS=1 可让 Windows 也走内嵌字体，用来验证这套字体本身。
    /// </summary>
    private static readonly bool UseEmbeddedIcons =
        !PlatformBridge.IsWindows || Environment.GetEnvironmentVariable("STP_FORCE_EMBEDDED_ICONS") == "1";

    public static readonly FontFamily GlyphFont = new(UseEmbeddedIcons
        ? "avares://SmartTeachPen/Assets/StpIcons.ttf#STP Icons,Noto Sans Symbols 2,DejaVu Sans,Symbola"
        : "Segoe Fluent Icons,Segoe MDL2 Assets,Microsoft YaHei UI");

    public static readonly FontFamily TextFont = new(PlatformBridge.IsWindows
        ? "Microsoft YaHei UI,Microsoft YaHei,Segoe UI"
        : "PingFang SC,Hiragino Sans GB,Noto Sans CJK SC,Source Han Sans SC,WenQuanYi Micro Hei,Inter,Helvetica Neue");

    /// <summary>
    /// 判断这次按下算不算「按下了」：鼠标看左键，触摸和笔一律算按下。
    /// 大屏上手指/触控笔按下时 IsLeftButtonPressed 是 false，只判左键会导致整屏点不动。
    /// </summary>
    /// <summary>长按出菜单后，手指抬起时压制按钮的单击，避免顺手触发别的功能。</summary>
    public static DateTime SuppressClicksUntil;

    /// <summary>主栏按钮下方是否显示短标题（Inkeys 那种图标 + 文字）。</summary>
    public static bool ShowCaptions;

    public static string ShortForTip(string tip) => ShortTip(tip);

    private static string ShortTip(string tip)
    {
        if (tip.Contains("选择")) return "选择";
        if (tip.Contains("拖动")) return "移动";
        if (tip.Contains("点名")) return "点名";
        if (tip.Contains("天气")) return "天气";
        if (tip.Contains("拦截")) return "拦截";
        if (tip.Contains("黑板")) return "黑板贴";
        if (tip.Contains("工具")) return "工具";
        if (tip.Contains("橡皮")) return "橡皮";
        if (tip.Contains("批注")) return "批注";
        if (tip.Contains("清屏")) return "清屏";
        if (tip.Contains("撤销")) return "撤销";
        if (tip.Contains("恢复")) return "恢复";
        if (tip.Contains("尺规")) return "尺规";
        if (tip.Contains("截图")) return "截图";
        if (tip.Contains("定格")) return "定格";
        if (tip.Contains("穿透")) return "穿透";
        if (tip.Contains("更多")) return "更多";
        if (tip.Contains("工具")) return "工具";
        var cut = tip.Split('（', '(')[0].Trim();
        return cut.Length <= 3 ? cut : cut[..3];
    }

    public static bool ClickBlocked => DateTime.UtcNow < SuppressClicksUntil;

    public static bool IsPress(PointerPressedEventArgs e, Visual v) =>
        e.Pointer.Type is PointerType.Touch or PointerType.Pen ||
        e.GetCurrentPoint(v).Properties.IsLeftButtonPressed;

    public static TextBlock Glyph(string glyph, double size, IBrush brush, string? tip = null)
    {
        var tb = new TextBlock
        {
            Text = glyph,
            FontFamily = GlyphFont,
            FontSize = size,
            Foreground = brush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (tip is not null) ToolTip.SetTip(tb, tip);
        return tb;
    }

    public static TextBlock Label(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new()
        {
            Text = text,
            FontFamily = TextFont,
            FontSize = size,
            FontWeight = weight,
            Foreground = brush,
            VerticalAlignment = VerticalAlignment.Center
        };

    public static Border Card(Control child, double radius, Palette p, double padding = 16) =>
        new()
        {
            CornerRadius = new CornerRadius(radius),
            Background = StpTheme.Brush(p.SurfaceAlt),
            BorderBrush = StpTheme.Brush(p.Border),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(padding),
            Child = child
        };

    /// <summary>画得跟主栏按钮一样，但用 Border 自己实现，避免 Fluent 的 Button 模板干扰视觉。</summary>
    public sealed class CapButton : Border
    {
        private readonly Palette _palette;
        private readonly Action _click;
        private readonly bool _accentWhenActive;
        private readonly IBrush _normalGlyph;
        private bool _active;
        private bool _pressed;

        public string Text { get; }

        public CapButton(string glyph, string tip, Action click, double s, Palette palette, bool accentWhenActive = false, string? caption = null)
        {
            if (caption is null && ShowCaptions) caption = ShortTip(tip);
            _palette = palette;
            _click = click;
            _accentWhenActive = accentWhenActive;
            Text = tip;

            Width = 64 * s;
            Height = (caption is null ? 46 : 60) * s;
            CornerRadius = new CornerRadius(14 * s);
            Background = Brushes.Transparent;
            HorizontalAlignment = HorizontalAlignment.Center;
            Cursor = new Cursor(StandardCursorType.Hand);
            _normalGlyph = StpTheme.Brush(palette.Text);

            var glyphBlock = new TextBlock
            {
                Text = glyph,
                FontFamily = GlyphFont,
                FontSize = (caption is null ? 18 : 16) * s,
                Foreground = _normalGlyph,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (caption is null)
            {
                Child = glyphBlock;
            }
            else
            {
                Child = new StackPanel
                {
                    Spacing = 1 * s,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        glyphBlock,
                        new TextBlock
                        {
                            Text = caption,
                            FontFamily = TextFont,
                            FontSize = 9.5 * s,
                            Foreground = StpTheme.Brush(palette.TextMuted),
                            HorizontalAlignment = HorizontalAlignment.Center
                        }
                    }
                };
            }

            PointerEntered += (_, _) => { if (!_active) Background = StpTheme.Brush(palette.SurfaceHover); };
            // 手指/鼠标按下后稍微挪出按钮是很常见的，这里不能清掉按下标记，
            // 否则松手就不触发点击（触屏上表现为「点半天没反应」）
            PointerExited += (_, _) => { if (!_active) Background = Brushes.Transparent; };
            PointerCaptureLost += (_, _) =>
            {
                _pressed = false;
                if (!_active) Background = Brushes.Transparent;
            };
            PointerPressed += (_, e) =>
            {
                _pressed = IsPress(e, this);
                if (!_pressed) return;
                // 标记已处理：标题栏那层「按住拖窗」就不会再把这次按下吃掉
                e.Handled = true;
                e.Pointer.Capture(this);
                if (!_active) Background = StpTheme.Brush(palette.SurfaceHover);
            };
            PointerReleased += (_, e) =>
            {
                if (!_pressed) return;
                _pressed = false;
                e.Handled = true;
                e.Pointer.Capture(null);
                if (!_active) Background = Brushes.Transparent;
                if (ClickBlocked) return;
                _click();
            };
        }

        public bool Active
        {
            get => _active;
            set
            {
                _active = value;
                Background = value && _accentWhenActive ? StpTheme.Brush(_palette.AccentSoft) : Brushes.Transparent;
                if (Child is TextBlock tb)
                    tb.Foreground = value && _accentWhenActive ? StpTheme.Brush(_palette.Accent) : _normalGlyph;
                else if (Child is StackPanel sp && sp.Children.Count > 0 && sp.Children[0] is TextBlock g)
                    g.Foreground = value && _accentWhenActive ? StpTheme.Brush(_palette.Accent) : _normalGlyph;
            }
        }
    }
}


