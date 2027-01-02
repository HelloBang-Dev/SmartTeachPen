using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SmartTeachPen.Sdk;

namespace SmartTeachPen.App;

/// <summary>
/// 主程序自己的提醒横幅：屏幕顶端正中一条强调色圆角块，图标 + 标题一行。
/// 只在没有插件接管渲染时出现（例如 STI 没装或被停用），保证提醒永远看得见。
/// </summary>
public sealed class ReminderBanner : Window
{
    private static ReminderBanner? _current;

    public static void Show(StpReminderEventArgs ev, bool topmost)
    {
        try
        {
            _current?.Close();
            var w = new ReminderBanner(ev, topmost);
            _current = w;
            w.Closed += (_, _) => { if (ReferenceEquals(_current, w)) _current = null; };
            w.Show();
        }
        catch (Exception ex) { Log.Error("提醒横幅弹出失败", ex); }
    }

    private readonly DispatcherTimer _timer = new();

    private ReminderBanner(StpReminderEventArgs ev, bool topmost)
    {
        Title = "提醒";
        SystemDecorations = SystemDecorations.None;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = topmost;
        CanResize = false;
        CanMinimize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        Opacity = 0;

        var accent = StpTheme.Current.Accent;
        var ink = InkOn(accent);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(ev.Glyph) ? "\uE7ED" : ev.Glyph,
            FontFamily = Ui.GlyphFont,
            FontSize = 17,
            Foreground = new SolidColorBrush(ink),
            VerticalAlignment = VerticalAlignment.Center
        });
        row.Children.Add(Ui.Label(ev.Title, 17, new SolidColorBrush(ink), FontWeight.SemiBold));

        Content = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = StpTheme.Brush(accent),
            Padding = new Thickness(28, 12),
            MinWidth = 300,
            Child = row
        };

        Transitions = new Transitions { new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(140) } };

        Opened += (_, _) =>
        {
            Place();
            Opacity = 1;

            var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd != IntPtr.Zero) NativeMethods.SetTransparentOnly(hwnd, true);

            var secs = Math.Clamp(ev.Duration <= 0 ? 5 : ev.Duration, 1, 30);
            _timer.Interval = TimeSpan.FromSeconds(secs);
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                Opacity = 0;
                DispatcherTimer.RunOnce(() => { try { Close(); } catch { } }, TimeSpan.FromMilliseconds(220));
            };
            _timer.Start();
        };
    }

    private void Place()
    {
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        if (screen is null) return;
        var area = screen.WorkingArea;
        var scale = RenderScaling <= 0 ? 1 : RenderScaling;
        var wpx = (int)(Bounds.Width * scale);
        if (wpx <= 0) wpx = 340;
        var x = area.X + (area.Width - wpx) / 2;
        var y = area.Y + (int)(72 * scale);
        Position = new PixelPoint(x, y);
    }

    /// <summary>强调色上取黑或白字，跟 CI 提醒色块一致。</summary>
    private static Color InkOn(Color bg)
    {
        var l = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255.0;
        return l > 0.5 ? Color.Parse("#FF1B1B1F") : Colors.White;
    }
}
