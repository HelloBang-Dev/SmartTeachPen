using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SmartTeachPen.App;

/// <summary>
/// 开启动画：一块小横条卡片（430×150），居中、无标题栏、不进任务栏、不抢焦点。
/// 半透明 50% 深色底，左上 logo + 名字，下排白色弧线转圈 + 「海内存知己，天涯若比邻。正在启动…」，底部版本行。
/// </summary>
public sealed class SplashWindow : Window
{
    private readonly Arc _arc;
    private readonly DispatcherTimer _timer;
    private double _angle;

    public SplashWindow(string version)
    {
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        Width = 430;
        Height = 150;
        MinWidth = 430;
        MinHeight = 150;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Focusable = false;
        SizeToContent = SizeToContent.Manual;

        _arc = new Arc
        {
            Width = 20,
            Height = 20,
            StartAngle = 0,
            SweepAngle = 96,
            Stroke = Brushes.White,
            StrokeThickness = 3,
            StrokeLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative)
        };

        var spinner = new Grid
        {
            Width = 20,
            Height = 20,
            Children = { _arc }
        };

        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        try
        {
            brand.Children.Add(new Image
            {
                Source = new Bitmap(AssetLoader.Open(new Uri("avares://SmartTeachPen/Assets/logo.png"))),
                Width = 22,
                Height = 22,
                Stretch = Stretch.Uniform
            });
        }
        catch { }
        brand.Children.Add(new TextBlock
        {
            Text = "SmartTeachPen",
            FontSize = 13,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        });

        var status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
        status.Children.Add(spinner);
        status.Children.Add(new TextBlock
        {
            Text = "海内存知己，天涯若比邻。正在启动…",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#FFF2F2F2")),
            VerticalAlignment = VerticalAlignment.Center
        });

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Margin = new Thickness(18, 12, 18, 9)
        };
        root.Children.Add(brand);
        Grid.SetRow(status, 1);
        root.Children.Add(status);

        var versionLine = new TextBlock
        {
            Text = $"SmartTeachPen {version}  Puchi Romi Linda",
            FontSize = 8,
            Foreground = new SolidColorBrush(Color.Parse("#FFB9B9BE")),
            VerticalAlignment = VerticalAlignment.Bottom
        };
        Grid.SetRow(versionLine, 2);
        root.Children.Add(versionLine);

        Content = new Border
        {
            // 半透明 50%
            Background = new SolidColorBrush(Color.Parse("#80000000")),
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true,
            Child = root
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) =>
        {
            _angle = (_angle + 4.2) % 360;
            _arc.RenderTransform = new RotateTransform(_angle);
        };
        Opened += (_, _) =>
        {
            Log.Info($"开启动画窗口：{Bounds} 缩放 {Screens.Primary?.Scaling}");
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }
}
