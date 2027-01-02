using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace SmartTeachPen.App;

/// <summary>
/// 自绘的主题化对话框。
/// FluentAvalonia 的 FAContentDialog 卡片底色写死为浅色，深色模式下正文会整片看不清，
/// 这里直接用 StpTheme 的调色板搭，深/浅两套模式都保证正文与按钮可读。
/// </summary>
public static class StpDialog
{
    public static async Task<bool> Confirm(Window owner, string title, string message, string primary, string secondary = "取消")
        => await Show(owner, title, new TextBlock
        {
            Text = message,
            FontFamily = Ui.TextFont,
            FontSize = 13.5,
            LineHeight = 23,
            TextWrapping = TextWrapping.Wrap,
            Foreground = StpTheme.Brush(StpTheme.Current.Text)
        }, primary, secondary).ConfigureAwait(true);

    public static async Task Info(Window owner, string title, Control body, string primary = "我知道了")
        => await Show(owner, title, body, primary, null).ConfigureAwait(true);

    private static async Task<bool> Show(Window owner, string title, Control body, string primary, string? secondary)
        => await Show(owner, title, body, primary, secondary, 548).ConfigureAwait(true);

    /// <summary>带自定义正文的对话框：确定返回 true。centerScreen 用于别贴着屏幕边缘的浮条窗口。</summary>
    public static async Task<bool> Show(Window owner, string title, Control body, string primary, string? secondary,
        double width, bool centerScreen = false)
    {
        var p = StpTheme.Current;
        var result = false;
        var close = false;

        var win = new Window
        {
            Title = title,
            Width = width,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = centerScreen ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Background = StpTheme.Brush(p.Surface),
            Icon = AppIcons.Window,
            RequestedThemeVariant = p.Dark ? ThemeVariant.Dark : ThemeVariant.Light
        };

        var primaryButton = FlatButton(primary, p.Accent, p.Dark ? ContrastOn(p.Accent) : ContrastOn(p.Accent), accent: true, () =>
        {
            result = true;
            win.Close();
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        if (secondary is not null)
        {
            buttons.Children.Add(FlatButton(secondary, p.SurfaceAlt, p.Text, accent: false, () => win.Close()));
            primaryButton.Margin = new Thickness(0);
        }
        buttons.Children.Add(primaryButton);

        var scroll = new ScrollViewer
        {
            MaxHeight = 420,
            Content = body
        };

        win.Content = new StackPanel
        {
            Margin = new Thickness(24),
            Children = { scroll, buttons }
        };

        win.Closing += (_, _) =>
        {
            if (close) return;
            close = true;
        };
        win.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                win.Close();
                e.Handled = true;
            }
        };

        if (owner.IsVisible) await win.ShowDialog(owner);
        else win.Show();
        return result;
    }

    /// <summary>压在强调色上的前景色：纯白与纯黑里挑对比度更大的那个，不做灰色折中。</summary>
    private static Color ContrastOn(Color background)
    {
        var white = Color.Parse("#FFFFFFFF");
        var black = Color.Parse("#FF111114");
        return StpTheme.Contrast(white, background) >= StpTheme.Contrast(black, background) ? white : black;
    }

    private static Button FlatButton(string text, Color background, Color foreground, bool accent, Action click)
    {
        var button = new Button
        {
            Content = Ui.Label(text, 13, StpTheme.Brush(foreground), FontWeight.SemiBold),
            Background = StpTheme.Brush(background),
            Foreground = StpTheme.Brush(foreground),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(18, 8),
            Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        if (accent) button.Classes.Add("accent");
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>把一段带网址的正文排成可点击的段落：网址用图标青色（超链接色）单独成按钮，其余走正文色。</summary>
    public static Control Paragraphs(string body)
    {
        var p = StpTheme.Current;
        var panel = new StackPanel { Spacing = 2 };
        foreach (var raw in body.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                panel.Children.Add(new TextBlock { Text = "", Height = 8 });
                continue;
            }

            var at = line.IndexOf("http", StringComparison.Ordinal);
            if (at < 0)
            {
                panel.Children.Add(Line(line, p));
                continue;
            }

            var head = line[..at];
            var rest = line[at..];
            var cut = rest.IndexOfAny(new[] { ' ', '）', ')', '。', '，', ',' });
            var url = cut < 0 ? rest : rest[..cut];
            var tail = cut < 0 ? string.Empty : rest[cut..];

            var row = new WrapPanel { Orientation = Orientation.Horizontal };
            if (head.Length > 0) row.Children.Add(Line(head, p));
            row.Children.Add(Link(url, p));
            if (tail.Length > 0) row.Children.Add(Line(tail, p));
            panel.Children.Add(row);
        }
        return panel;
    }

    private static TextBlock Line(string text, Palette p) => new()
    {
        Text = text,
        FontFamily = Ui.TextFont,
        FontSize = 13,
        LineHeight = 22,
        TextWrapping = TextWrapping.Wrap,
        Foreground = StpTheme.Brush(p.Text),
        VerticalAlignment = VerticalAlignment.Center
    };

    private static HyperlinkButton Link(string url, Palette p)
    {
        var link = new HyperlinkButton
        {
            Content = url,
            Padding = new Thickness(2, 0),
            Foreground = StpTheme.Brush(p.Link),
            FontFamily = Ui.TextFont,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        };
        link.Click += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Error("打开链接失败", ex); }
        };
        return link;
    }
}
