using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>
/// 自定义主题色：12 个色相 × 3 档深浅的色格 + 可手输 HEX，选中即时预览，应用后写进配置。
/// 不做取色轮盘：色格 + 手输已经能覆盖课堂屏上所有想要的颜色，还不用管复杂的拖拽手感。
/// </summary>
public static class AccentPicker
{
    public static async Task<string?> Pick(Window owner, string current)
    {
        var p = StpTheme.Current;
        var start = StpTheme.Parse(string.IsNullOrWhiteSpace(current) ? "#4C8DFF" : current, Color.Parse("#4C8DFF"));
        var chosen = ToHex(start);

        var preview = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(23),
            Background = StpTheme.Brush(start),
            BorderThickness = new Thickness(2),
            BorderBrush = StpTheme.Brush(StpTheme.WithAlpha(p.Text, 0x22))
        };

        var hexBox = new TextBox
        {
            Text = chosen,
            Width = 132,
            FontSize = 13,
            FontFamily = Ui.TextFont,
            VerticalContentAlignment = VerticalAlignment.Center,
            Watermark = "#2EC4A6"
        };

        void Apply(string hex, bool fromBox)
        {
            var c = StpTheme.Parse(hex, StpTheme.Parse(chosen, start));
            chosen = ToHex(c);
            preview.Background = StpTheme.Brush(c);
            if (!fromBox) hexBox.Text = chosen;
        }

        hexBox.TextChanged += (_, _) => Apply(hexBox.Text ?? "", true);

        var grid = new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = 12 * 40 };
        Border? selected = null;
        for (var row = 0; row < 3; row++)
        {
            double s = row switch { 0 => 0.86, 1 => 0.72, _ => 0.55 };
            double l = row switch { 0 => 0.38, 1 => 0.53, _ => 0.70 };
            for (var i = 0; i < 12; i++)
            {
                var color = FromHsl(i * 30, s, l);
                var hex = ToHex(color);
                var cell = new Border
                {
                    Width = 34,
                    Height = 34,
                    Margin = new Thickness(3),
                    CornerRadius = new CornerRadius(8),
                    Background = StpTheme.Brush(color),
                    BorderThickness = new Thickness(hex.Equals(chosen, StringComparison.OrdinalIgnoreCase) ? 2.5 : 0),
                    BorderBrush = StpTheme.Brush(p.Text),
                    Cursor = new Cursor(StandardCursorType.Hand)
                };
                ToolTip.SetTip(cell, hex);
                cell.PointerReleased += (_, _) =>
                {
                    if (selected is not null) selected.BorderThickness = new Thickness(0);
                    selected = cell;
                    cell.BorderThickness = new Thickness(2.5);
                    Apply(hex, false);
                };
                if (hex.Equals(chosen, StringComparison.OrdinalIgnoreCase)) selected = cell;
                grid.Children.Add(cell);
            }
        }

        var head = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Children = { preview, hexBox }
        };

        var body = new StackPanel
        {
            Spacing = 14,
            Children =
            {
                head,
                grid,
                new TextBlock
                {
                    Text = "点色格直接选；也可以在上面输入任意 HEX（带 # 或不带都行）。",
                    FontFamily = Ui.TextFont,
                    FontSize = 12.5,
                    Foreground = StpTheme.Brush(p.TextMuted),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };

        var ok = await StpDialog.Show(owner, "自定义主题色", body, "应用", "取消", 560, true);
        if (!ok) return null;
        return ToHex(StpTheme.Parse(chosen, start));
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Color FromHsl(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360 / 360.0;
        double r, g, b;
        if (s <= 0) { r = g = b = l; }
        else
        {
            var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            var pp = 2 * l - q;
            r = Ch(pp, q, h + 1.0 / 3);
            g = Ch(pp, q, h);
            b = Ch(pp, q, h - 1.0 / 3);
        }
        return Color.FromArgb(255, (byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));

        static double Ch(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 1.0 / 2) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }
    }
}
