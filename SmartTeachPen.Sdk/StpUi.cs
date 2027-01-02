using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace SmartTeachPen.Sdk;

/// <summary>
/// 插件页面的统一外观：和宿主设置窗里那些行一模一样（图标 + 粗标题 + 灰说明 + 右侧控件），
/// 这样插件提供的提醒提供方设置页看起来就是 STP 自己的一页，不会一眼看出是插件画的。
/// 颜色由宿主在开设置窗时用 SetTheme 灌进来；没灌过就用深色兜底。
/// </summary>
public static class StpUi
{
    public static Color Text { get; private set; } = Color.Parse("#F2F2F2");
    public static Color Muted { get; private set; } = Color.Parse("#9AA0A6");
    public static Color Surface { get; private set; } = Color.Parse("#2B2B2B");
    public static Color SurfaceHover { get; private set; } = Color.Parse("#3A3A3A");
    public static Color Border { get; private set; } = Color.Parse("#3A3A3A");
    public static Color Accent { get; private set; } = Color.Parse("#2EC4A6");

    public static string GlyphFont { get; private set; } = "Segoe Fluent Icons";

    /// <summary>截图核对用：为 true 时展开器一上来就是展开的。正常运行保持 false。</summary>
    public static bool ExpandAllForScreenshot { get; set; }

    public static void SetTheme(Color text, Color muted, Color surface, Color surfaceHover, Color border, Color accent)
    {
        Text = text; Muted = muted; Surface = surface; SurfaceHover = surfaceHover; Border = border; Accent = accent;
    }

    public static IBrush Brush(Color c) => new SolidColorBrush(c);
    public static IBrush Brush(Color c, byte alpha) => new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));

    public static TextBlock Label(string text, double size, Color color, FontWeight weight = FontWeight.Normal) =>
        new() { Text = text, FontSize = size, Foreground = Brush(color), FontWeight = weight, TextWrapping = TextWrapping.Wrap };

    public static TextBlock Glyph(string glyph, double size, Color color) => new()
    {
        Text = glyph,
        FontFamily = new FontFamily(GlyphFont),
        FontSize = size,
        Foreground = Brush(color),
        VerticalAlignment = VerticalAlignment.Center
    };

    /// <summary>一行设置：不要图标就给空串。</summary>
    public static Control Row(string title, string desc, Control trailing, string glyph = "")
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Margin = new Thickness(16, 12)
        };

        var icon = Glyph(string.IsNullOrEmpty(glyph) ? "\uE9D9" : glyph, 15, Muted);
        icon.Width = 26;
        grid.Children.Add(icon);

        var left = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Label(title, 14, Text, FontWeight.SemiBold));
        if (!string.IsNullOrWhiteSpace(desc)) left.Children.Add(Label(desc, 11.5, Muted));
        Grid.SetColumn(left, 1);
        grid.Children.Add(left);

        trailing.VerticalAlignment = VerticalAlignment.Center;
        trailing.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(trailing, 2);
        grid.Children.Add(trailing);

        return grid;
    }

    /// <summary>可展开的一行：开关 + 说明 + 右侧箭头，展开区里继续放 Field。</summary>
    public static Control Expander(string glyph, string title, string desc, bool value,
        Action<bool> onChange, out StackPanel body)
    {
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(16, 12, 16, 12) };

        var icon = Glyph(glyph, 17, Muted);
        icon.Width = 26;
        head.Children.Add(icon);

        var text = new StackPanel { Spacing = 3, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Label(title, 14, Text, FontWeight.SemiBold));
        if (!string.IsNullOrWhiteSpace(desc)) text.Children.Add(Label(desc, 11.5, Muted));
        Grid.SetColumn(text, 1);
        head.Children.Add(text);

        var sw = new ToggleSwitch
        {
            IsChecked = value,
            OnContent = "开",
            OffContent = "关",
            FontSize = 12,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        sw.IsCheckedChanged += (_, _) => onChange(sw.IsChecked == true);
        Grid.SetColumn(sw, 2);
        head.Children.Add(sw);

        var chevron = Glyph("\uE70D", 11, Muted);
        var chevHost = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = chevron
        };
        chevron.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(chevHost, 3);
        head.Children.Add(chevHost);

        var panel = new StackPanel
        {
            Spacing = 7,
            Margin = new Thickness(50, 10, 16, 14),
            IsVisible = ExpandAllForScreenshot
        };
        body = panel;
        if (ExpandAllForScreenshot) chevron.Text = "\uE70E";

        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(panel);

        chevHost.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != Avalonia.Input.MouseButton.Left) return;
            panel.IsVisible = !panel.IsVisible;
            chevron.Text = panel.IsVisible ? "\uE70E" : "\uE70D";
        };

        var card = Card(stack);
        card.Margin = new Thickness(0, 0, 0, 8);
        return card;
    }

    /// <summary>一张卡：底色 SurfaceAlt 感的浅底 + 1px 边 + 8 圆角。</summary>
    public static Border Card(Control child, Thickness? padding = null) => new()
    {
        CornerRadius = new CornerRadius(8),
        Background = Brush(Surface, 0x33),
        BorderBrush = Brush(Border, 0x66),
        BorderThickness = new Thickness(1),
        Padding = padding ?? new Thickness(0),
        Child = child
    };

    /// <summary>卡里的一条带标题的输入项。</summary>
    public static Control Field(string label, Control field)
    {
        var stack = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 10) };
        stack.Children.Add(Label(label, 12.5, Text));
        stack.Children.Add(field);
        return stack;
    }

    /// <summary>一行小标题（分组用）。</summary>
    public static Control Caption(string text) => new Border
    {
        Margin = new Thickness(2, 6, 0, 8),
        Child = Label(text, 12.5, Muted, FontWeight.SemiBold)
    };

    public static Control Separator() => new Border { Height = 1, Background = Brush(Border, 0x66) };
}
