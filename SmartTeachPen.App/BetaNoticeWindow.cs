using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace SmartTeachPen.App;

/// <summary>
/// 预览版提示：启动时先弹这一张，版式照 ClassIsland 的「欢迎使用 xx Preview」。
/// 没有系统标题栏（自绘一条），不能最大/最小化，只有右上关闭和「我已知晓」两个出口，
/// 两个出口都先记下「已确认这个版本」，再由 App 重启进程。
/// </summary>
public sealed class BetaNoticeWindow : Window
{
    private static readonly IBrush BarBg = new SolidColorBrush(Color.Parse("#FFF3F3F3"));
    private static readonly IBrush PageBg = Brushes.White;
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#FF1A1A1A"));
    private static readonly IBrush InkSoft = new SolidColorBrush(Color.Parse("#FF444444"));
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#FF0078D4"));

    private Point _dragFrom;

    public BetaNoticeWindow()
    {
        Width = 720;
        Height = 250;
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = BarBg;
        Title = "SmartTeachPen";

        var titleBar = new Grid
        {
            Height = 32,
            Background = BarBg,
            ColumnDefinitions = new ColumnDefinitions("*,Auto")
        };
        titleBar.Children.Add(new TextBlock
        {
            Text = "SmartTeachPen",
            FontSize = 11.5,
            Foreground = InkSoft,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        });
        var close = new Button
        {
            Content = new TextBlock { Text = "\u2715", FontSize = 11, Foreground = InkSoft },
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Width = 46,
            Height = 32,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        close.Click += (_, _) => Close();
        Grid.SetColumn(close, 1);
        titleBar.Children.Add(close);
        titleBar.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _dragFrom = e.GetPosition(this);
            BeginMoveDrag(e);
        };

        var logo = new Image
        {
            Width = 34,
            Height = 34,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center
        };
        try
        {
            logo.Source = new Bitmap(AssetLoader.Open(new Uri("avares://SmartTeachPen/Assets/logo.png")));
        }
        catch { }

        var heading = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children =
            {
                logo,
                new TextBlock
                {
                    Text = $"欢迎使用 {App.VersionTag}-普奇罗米·琳达",
                    FontSize = 22,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Ink,
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };

        var body = new TextBlock
        {
            Text = "此版本仅供早期预览，功能与稳定性仍在打磨，不适用于生产环境或日常教学。如果您在使用过程中遇到问题，欢迎前往 GitHub Issues 上提交 issue！",
            FontSize = 13.5,
            Foreground = Ink,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 24,
            Margin = new Thickness(0, 16, 0, 0)
        };

        var content = new Border
        {
            Background = PageBg,
            Child = new StackPanel
            {
                Margin = new Thickness(24, 14, 24, 0),
                Children = { heading, body }
            }
        };

        var ok = new Button
        {
            Content = new TextBlock { Text = "我已知晓", FontSize = 15, Foreground = Brushes.White },
            Background = Accent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Height = 38,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24, 9, 24, 9),
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        ok.Click += (_, _) => Close();

        var footer = new Grid { Background = BarBg, Children = { ok } };

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Children = { titleBar, content, footer }
        };
        Grid.SetRow(titleBar, 0);
        Grid.SetRow(content, 1);
        Grid.SetRow(footer, 2);

        Content = new Border
        {
            Background = BarBg,
            BorderBrush = new SolidColorBrush(Color.Parse("#FFD6D6D6")),
            BorderThickness = new Thickness(1),
            Child = root
        };
    }
}
