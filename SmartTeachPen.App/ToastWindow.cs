using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>主栏下面弹出来的一条小提示，2.4 秒自动消失，不抢焦点。</summary>
public sealed class ToastWindow : Window
{
    private readonly TextBlock _text;
    private readonly Border _pill;

    public ToastWindow()
    {
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        Icon = AppIcons.Window;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;

        _text = new TextBlock
        {
            FontFamily = Ui.TextFont,
            FontSize = 13,
            Foreground = StpTheme.Brush(StpTheme.Current.Text),
            MaxWidth = 420,
            TextWrapping = TextWrapping.Wrap
        };

        _pill = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = StpTheme.Brush(StpTheme.Current.Surface),
            BorderBrush = StpTheme.Brush(StpTheme.Current.Border),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 9),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 6, Blur = 18, Color = StpTheme.Current.Shadow }),
            Child = _text
        };

        Content = _pill;
    }

    public void ShowMessage(string message, MainWindow owner)
    {
        _text.Text = message;
        _text.Foreground = StpTheme.Brush(StpTheme.Current.Text);
        _pill.Background = StpTheme.Brush(StpTheme.Current.Surface);
        _pill.BorderBrush = StpTheme.Brush(StpTheme.Current.Border);

        if (!IsVisible) Show();

        // 贴在主栏左下角外侧
        var pos = owner.Position;
        var scale = owner.RenderScaling <= 0 ? 1 : owner.RenderScaling;
        Position = new PixelPoint(
            Math.Max(0, pos.X - (int)(Width * scale) - 12),
            pos.Y + (int)(owner.Bounds.Height * 0.5));
        Activate();
    }
}


