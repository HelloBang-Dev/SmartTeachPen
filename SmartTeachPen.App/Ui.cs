using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace SmartTeachPen.App;

public static class Ui
{
    public static readonly FontFamily GlyphFont = new("Segoe Fluent Icons,Segoe MDL2 Assets,Microsoft YaHei UI");
    public static readonly FontFamily TextFont = new("Microsoft YaHei UI,Microsoft YaHei,Segoe UI");

    /// <summary>
    /// 判断这次按下算不算「按下了」：鼠标看左键，触摸和笔一律算按下。
    /// 大屏上手指/触控笔按下时 IsLeftButtonPressed 是 false，只判左键会导致整屏点不动。
    /// </summary>
    /// <summary>长按出菜单后，手指抬起时压制按钮的单击，避免顺手触发别的功能。</summary>
    public static DateTime SuppressClicksUntil;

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

    public static Border Card(Control child, double radius, Palette p, double padding = 14) =>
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

        public CapButton(string glyph, string tip, Action click, double s, Palette palette, bool accentWhenActive = false)
        {
            _palette = palette;
            _click = click;
            _accentWhenActive = accentWhenActive;
            Text = tip;

            Width = 64 * s;
            Height = 46 * s;
            CornerRadius = new CornerRadius(14 * s);
            Background = Brushes.Transparent;
            HorizontalAlignment = HorizontalAlignment.Center;
            ToolTip.SetTip(this, tip);
            Cursor = new Cursor(StandardCursorType.Hand);
            _normalGlyph = StpTheme.Brush(palette.Text);

            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = GlyphFont,
                FontSize = 18 * s,
                Foreground = _normalGlyph,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            PointerEntered += (_, _) => { if (!_active) Background = StpTheme.Brush(palette.SurfaceHover); };
            PointerExited += (_, _) => { if (!_active) Background = Brushes.Transparent; if (_pressed) _pressed = false; };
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
            }
        }
    }
}

