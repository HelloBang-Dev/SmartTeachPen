using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace SmartTeachPen.App;

/// <summary>
/// 预览版提示：照 ClassIsland 的「欢迎使用 xx Preview」那张窗做。
/// 用系统标题栏（左上写应用名、右上就一个关闭），并在 Opened 里把最小化/最大化按钮和对应系统菜单项都关掉；
/// 界面只留一个「我已知晓」。关窗和点按钮都算确认，由 App 记版本号后重启进程。
/// </summary>
public sealed class BetaNoticeWindow : Window
{
    private const int GwlStyle = -16;
    private const int WsMinimizeBox = 0x00020000;
    private const int WsMaximizeBox = 0x00010000;
    private const uint ScSize = 0xF000;
    private const uint ScMinimize = 0xF020;
    private const uint ScMaximize = 0xF030;
    private const uint MfByCommand = 0x00000000;
    private const uint MfGrayed = 0x00000001;

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int index, int value);
    [DllImport("user32.dll")] private static extern IntPtr GetSystemMenu(IntPtr hWnd, bool revert);
    [DllImport("user32.dll")] private static extern bool EnableMenuItem(IntPtr hMenu, uint item, uint enable);
    [DllImport("user32.dll")] private static extern bool DrawMenuBar(IntPtr hWnd);

    private static readonly IBrush PageBg = Brushes.White;
    private static readonly IBrush BarBg = new SolidColorBrush(Color.Parse("#FFF3F3F3"));
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#FF1A1A1A"));
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#FF0078D4"));

    public BetaNoticeWindow()
    {
        Title = "SmartTeachPen";
        SizeToContent = SizeToContent.Manual;
        ClientSize = new Size(720, 250);
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = PageBg;
        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI Variable Text, Segoe UI");
        try
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://SmartTeachPen/Assets/AppLogo.ico")));
        }
        catch { }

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

        var content = new StackPanel
        {
            Margin = new Thickness(24, 14, 24, 0),
            Children = { heading, body }
        };

        var ok = new Button
        {
            Content = new TextBlock { Text = "我已知晓", FontSize = 15, Foreground = Brushes.White },
            Background = Accent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Height = 34,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        ok.Click += (_, _) => Close();

        var footer = new Border
        {
            Background = BarBg,
            Padding = new Thickness(24, 10, 24, 10),
            Child = ok
        };

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Children = { content, footer }
        };
        Grid.SetRow(content, 0);
        Grid.SetRow(footer, 1);
        Content = root;

        Opened += (_, _) =>
        {
            LockChrome();
            Log.Info("预览版提示窗口已打开");
        };
    }

    /// <summary>去掉最小化/最大化：标题栏只留关闭，系统菜单里对应三项也灰掉。</summary>
    private void LockChrome()
    {
        var h = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (h == IntPtr.Zero) return;
        try
        {
            var style = GetWindowLong(h, GwlStyle);
            SetWindowLong(h, GwlStyle, style & ~(WsMinimizeBox | WsMaximizeBox));
            var menu = GetSystemMenu(h, false);
            if (menu != IntPtr.Zero)
            {
                EnableMenuItem(menu, ScMinimize, MfByCommand | MfGrayed);
                EnableMenuItem(menu, ScMaximize, MfByCommand | MfGrayed);
                EnableMenuItem(menu, ScSize, MfByCommand | MfGrayed);
                DrawMenuBar(h);
            }
        }
        catch { }
    }
}
