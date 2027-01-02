using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace SmartTeachPen.App;

/// <summary>
/// 「已在运行」重启向导：按 ClassIsland 那张 RestartDialog 排 ——
/// 系统标题栏、客户区 480×170、40 的圆形应用头像 + 22 号标题、一行说明，
/// 底部 32 高的浅灰条里靠右一颗主色「重启」和一颗浅色「取消」。
/// 点「重启」会让正在跑的实例退出，再拉起一个新实例。
/// </summary>
public sealed class RestartPromptWindow : Window
{
    private static readonly IBrush PageBg = Brushes.White;
    private static readonly IBrush BarBg = new SolidColorBrush(Color.Parse("#FFF3F3F3"));
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#FF1A1A1A"));
    private static readonly IBrush Sub = new SolidColorBrush(Color.Parse("#FF6B6B6B"));
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#FF0078D4"));
    private static readonly IBrush CancelBg = new SolidColorBrush(Color.Parse("#FFE5E5E5"));

    private bool _restarting;

    public RestartPromptWindow()
    {
        Title = "SmartTeachPen";
        SizeToContent = SizeToContent.Manual;
        ClientSize = new Size(480, 170);
        CanResize = false;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = PageBg;
        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI Variable Text, Segoe UI");
        try
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://SmartTeachPen/Assets/AppLogo.ico")));
        }
        catch { }

        var logo = new Image { Stretch = Stretch.Uniform };
        try { logo.Source = new Bitmap(AssetLoader.Open(new Uri("avares://SmartTeachPen/Assets/logo.png"))); }
        catch { }

        var avatar = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(20),
            ClipToBounds = true,
            Background = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
            Child = logo
        };

        var heading = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children =
            {
                avatar,
                new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "SmartTeachPen 正在运行",
                            FontSize = 22,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = Ink
                        },
                        new TextBlock
                        {
                            Text = $"当前版本 {App.VersionTag}",
                            FontSize = 12.5,
                            Foreground = Sub,
                            Margin = new Thickness(0, 2, 0, 0)
                        }
                    }
                }
            }
        };

        var body = new TextBlock
        {
            Text = "重启会先关闭当前实例，再启动一个新的实例。",
            FontSize = 13.5,
            Foreground = Ink,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 24,
            Margin = new Thickness(0, 14, 0, 0)
        };

        var content = new StackPanel
        {
            Margin = new Thickness(22, 22, 22, 0),
            Children = { heading, body }
        };

        var cancel = new Button
        {
            Content = new TextBlock { Text = "取消", FontSize = 13.5, Foreground = Ink },
            Background = CancelBg,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Width = 112,
            Height = 24,
            Margin = new Thickness(0, 0, 8, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        cancel.Click += (_, _) => Close();

        var restart = new Button
        {
            Content = new TextBlock { Text = "重启", FontSize = 13.5, Foreground = Brushes.White },
            Background = Accent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Width = 112,
            Height = 24,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        restart.Click += async (_, _) =>
        {
            if (_restarting) return;
            _restarting = true;
            restart.IsEnabled = false;
            cancel.IsEnabled = false;
            Log.Info("重启向导：请求重启已有实例");
            // 发信号 + 起新进程要等旧实例退，别把 UI 线程堵住
            await System.Threading.Tasks.Task.Run(Program.RestartRunningInstance);
            Close();
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 20, 0),
            Children = { cancel, restart }
        };

        var footer = new Border
        {
            Background = BarBg,
            Height = 32,
            Child = new Grid { Children = { buttons } }
        };

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Children = { content, footer }
        };
        Grid.SetRow(content, 0);
        Grid.SetRow(footer, 1);
        Content = root;

        Opened += (_, _) => Log.Info("重启向导窗口已打开");
    }
}
