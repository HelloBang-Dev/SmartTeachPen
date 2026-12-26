using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SmartTeachPen.CiHost;

/// <summary>
/// CI 插件宿主界面：左边是插件自己的设置页（Frame 承载 WPF Page/UserControl），
/// 右边是可收起的运行时日志。整体跟 STP 其它窗口一套视觉（Md 资源）。
/// </summary>
internal sealed class CiHostView : UserControl
{
    private readonly string _profileDir;
    private readonly string _pluginDir;

    private readonly Frame _stage = new()
    {
        NavigationUIVisibility = System.Windows.Navigation.NavigationUIVisibility.Hidden,
        Background = Brushes.Transparent
    };

    private readonly TextBox _log = new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        BorderThickness = new Thickness(0),
        Padding = new Thickness(12),
        FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI"),
        FontSize = 12,
        Background = Brushes.Transparent,
        Foreground = Res("MdOnSurfaceVariant", Color.FromRgb(0xA9, 0xB0, 0xBC))
    };

    private Border _logPane = null!;
    private TextBlock _status = null!;
    private readonly CiPluginRuntime _runtime;

    public CiHostView(string profileDir, string pluginDir)
    {
        _profileDir = profileDir;
        _pluginDir = pluginDir;
        _runtime = new CiPluginRuntime(profileDir, pluginDir, Append);

        Background = Res("MdSurface", Color.FromRgb(0x14, 0x16, 0x1B));
        Content = Build();
        Loaded += (_, _) => Boot();
    }

    // ---------- 布局 ----------
    private UIElement Build()
    {
        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 16) };

        var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 10) };

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = "CI 运行时",
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Res("MdOnSurface", Colors.White)
        });
        left.Children.Add(new Border
        {
            Background = Res("MdPrimaryContainer", Color.FromRgb(0x2A, 0x3A, 0x55)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(9, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "CI 1.x · 内置 · 不需要安装 ClassIsland",
                FontSize = 11,
                Foreground = Res("MdOnPrimaryContainer", Color.FromRgb(0xC9, 0xDC, 0xFF))
            }
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        buttons.Children.Add(Small("重载插件", Boot));
        buttons.Children.Add(Small("日志", ToggleLog));

        head.Children.Add(left);
        DockPanel.SetDock(left, Dock.Left);
        head.Children.Add(buttons);
        DockPanel.SetDock(buttons, Dock.Right);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        _status = new TextBlock
        {
            Text = "正在初始化…",
            FontSize = 12,
            Margin = new Thickness(2, 0, 0, 10),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Res("MdOnSurfaceVariant", Color.FromRgb(0xA9, 0xB0, 0xBC))
        };
        DockPanel.SetDock(_status, Dock.Top);
        root.Children.Add(_status);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var stageBorder = new Border
        {
            Child = _stage,
            Background = Res("MdSurfaceContainer", Color.FromRgb(0x1E, 0x21, 0x28)),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16)
        };
        Grid.SetColumn(stageBorder, 0);
        body.Children.Add(stageBorder);

        _logPane = new Border
        {
            Child = _log,
            Width = 360,
            Margin = new Thickness(12, 0, 0, 0),
            Visibility = Visibility.Collapsed,
            Background = Res("MdSurfaceContainer", Color.FromRgb(0x1E, 0x21, 0x28)),
            CornerRadius = new CornerRadius(14)
        };
        Grid.SetColumn(_logPane, 1);
        body.Children.Add(_logPane);

        root.Children.Add(body);
        return root;
    }

    private Button Small(string text, Action onClick)
    {
        var b = new Button
        {
            Content = text,
            FontSize = 12,
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(8, 0, 0, 0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    // ---------- 运行 ----------
    private void Boot()
    {
        _log.Clear();
        _stage.Content = null;
        _status.Text = "正在加载 " + Path.GetFileName(_pluginDir) + " …";

        FrameworkElement? page = null;
        string report = "";
        try
        {
            page = _runtime.Execute(out report);
        }
        catch (Exception ex)
        {
            Append("宿主异常：" + ex);
        }

        if (page is Page p)
        {
            _stage.Navigate(p);   // 插件的设置页是 WPF Page 时得交给 Frame
        }
        else if (page is not null)
        {
            _stage.Content = page;
        }
        else
        {
            _stage.Content = new TextBlock
            {
                Text = "这个插件没有可显示的设置页。\n运行时已经就绪，它的服务/后台逻辑照常工作；" +
                       "CI 2.x 的插件（apiVersion 2.x）要用另一套 Avalonia 运行时，这里会显示原因。",
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 22,
                Foreground = Res("MdOnSurfaceVariant", Color.FromRgb(0xA9, 0xB0, 0xBC))
            };
        }

        var okLine = report.Split('\n').FirstOrDefault(l => l.Contains("Initialize 完成"));
        _status.Text = page is not null
            ? "已就绪 · " + (okLine ?? "插件已初始化") + " · 内置 CI 1.7 运行时"
            : "插件没起来，原因见日志：初始化失败通常缺依赖，或者它是 CI 2.x 一代（要 Avalonia 运行时）。";
        _status.Foreground = page is not null
            ? Res("MdPrimary", Color.FromRgb(0x8F, 0xC2, 0xFF))
            : Res("MdError", Color.FromRgb(0xE8, 0x8B, 0x8B));
    }

    private void ToggleLog()
        => _logPane.Visibility = _logPane.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void Append(string line)
    {
        _log.AppendText(line + Environment.NewLine);
        _log.ScrollToEnd();
    }

    private static Brush Res(string key, Color fallback)
    {
        try
        {
            if (Application.Current?.TryFindResource(key) is Brush b) return b;
        }
        catch { }
        return new SolidColorBrush(fallback);
    }
}
