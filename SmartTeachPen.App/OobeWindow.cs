using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;

namespace SmartTeachPen.App;

/// <summary>
/// 首次启动向导。按 ClassIsland 2.x 的 WelcomeWindow 复刻：
/// 一屏一页居中摆放（Logo/标题/一列设置项 + 底部圆形前进按钮），
/// 最后是「完成」页；右上角关闭即退出向导，关闭前弹出确认，且关闭不写完成标记，
/// 下次启动仍然要求走完（和 ClassIsland 一致）。
/// </summary>
public sealed class OobeWindow : Window
{
    private readonly AppSettings _cfg;
    private readonly TransitioningContentControl _stage = new()
    {
        PageTransition = new CrossFade(TimeSpan.FromMilliseconds(220))
    };
    private readonly Button _prev;
    private readonly Button _next;
    private readonly Button _finish;
    private readonly TextBlock _counter = new();
    private int _index;
    private bool _licenseAccepted;
    private bool _policyAccepted;

    private static readonly (string Title, string Desc)[] Pages =
    {
        ("同意协议", "请阅读并同意以下两份协议。"),
        ("基本", "配置 SmartTeachPen 的基本设置。"),
        ("颜色主题", "选一个顺眼的强调色和深浅模式。"),
        ("外观", "主栏大小和笔迹手感。"),
        ("系统", "开机自启、快捷方式与更新。")
    };

    private Palette P => StpTheme.Current;

    public OobeWindow(AppSettings cfg, int startPage = 0)
    {
        _cfg = cfg;
        _index = Math.Clamp(startPage, 0, Pages.Length - 1);
        Title = "SmartTeachPen 欢迎向导";
        Icon = AppIcons.Window;
        Width = 800;
        Height = 600;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        // 用不透明底色：浅色模式用 #F7FFFFFF 会让桌面壁纸透上来，向导整页发花
        Background = StpTheme.Brush(cfg.Dark ? Color.Parse("#FF1B1B1F") : Color.Parse("#FFFFFFFF"));
        // 向导自己也要跟着深浅模式走，否则深色下 Fluent 控件仍是浅色卡片、文字会糊成一片
        RequestedThemeVariant = cfg.Dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;

        _prev = RoundButton("\uE72B", "上一步", () => Go(_index - 1));
        _next = RoundButton("\uE72A", "下一步", () => Go(_index + 1), accent: true);
        _finish = RoundButton("\uE73E", "完成", Finish, accent: true);

        _counter.FontSize = 12;
        _counter.Foreground = StpTheme.Brush(P.TextMuted);
        _counter.VerticalAlignment = VerticalAlignment.Center;
        _counter.Margin = new Thickness(12, 0, 0, 0);

        var nav = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 28),
            Children = { _prev, _next, _finish, _counter }
        };

        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        root.Children.Add(_stage);
        root.Children.Add(nav);
        Grid.SetRow(nav, 1);
        Content = root;

        Closing += OnClosing;
        Render();
        KeyDown += OnKeyDown;
    }

    /// <summary>和 CI 一样的方向键翻页：← 上一步，→ 下一步，Enter 下一步/完成。</summary>
    private void OnKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Avalonia.Input.Key.Left:
                Go(_index - 1);
                e.Handled = true;
                break;
            case Avalonia.Input.Key.Right:
                if (_index < Pages.Length - 1) Go(_index + 1);
                e.Handled = true;
                break;
            case Avalonia.Input.Key.Enter:
                if (_index < Pages.Length - 1)
                {
                    if (_next.IsEnabled) Go(_index + 1);
                }
                else Finish();
                e.Handled = true;
                break;
        }
    }

    // ── 页面骨架 ────────────────────────────────────────────────

    private void Go(int index)
    {
        _index = Math.Clamp(index, 0, Pages.Length - 1);
        Render();
    }

    private void Render()
    {
        var title = Pages[_index].Title;
        var desc = Pages[_index].Desc;

        _stage.Content = _index switch
        {
            0 => LicensePage(),
            1 => BasicPage(),
            2 => ThemePage(),
            3 => AppearancePage(),
            _ => SystemPage()
        };

        _prev.IsVisible = _index > 0;
        _next.IsVisible = _index < Pages.Length - 1;
        _finish.IsVisible = _index == Pages.Length - 1;
        _counter.Text = $"{title} · {_index + 1} / {Pages.Length}";
        _next.IsEnabled = _index != 0 || (_licenseAccepted && _policyAccepted);
    }

    /// <summary>CI 同款：标题 + 一句说明 + 一列设置项，整体居中、最宽 600。</summary>
    private StackPanel Page(string title, string desc)
    {
        var panel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 600,
            Spacing = 10
        };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 28,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = StpTheme.Brush(P.Text)
        });
        panel.Children.Add(new TextBlock
        {
            Text = desc,
            FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Foreground = StpTheme.Brush(P.TextMuted)
        });
        return panel;
    }

    // ── 01 同意协议（开场 logo 演绎 + 两份协议） ───────────────

    private Control LicensePage()
    {
        // 开场：logo 演绎先铺满整个内容区，画完缩成 96 见方落回原位，协议内容随后淡入
        var intro = new LogoIntro
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var content = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 10,
            MaxWidth = 640,
            Opacity = 0
        };
        content.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = OpacityProperty,
                Duration = TimeSpan.FromMilliseconds(420),
                Delay = TimeSpan.FromMilliseconds(120)
            }
        };

        content.Children.Add(new TextBlock
        {
            Text = "同意协议",
            FontSize = 26,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = StpTheme.Brush(P.Text)
        });
        content.Children.Add(new TextBlock
        {
            Text = "阅读并同意以下两份协议即可开始使用 SmartTeachPen。",
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Foreground = StpTheme.Brush(P.TextMuted)
        });

        content.Children.Add(AgreementCard(
            "\uE8A5", "SmartTeachPen 开源许可",
            "GPL-3.0：可自由使用、修改与再发布，不提供任何担保。",
            LicenseText, _licenseAccepted,
            v => { _licenseAccepted = v; SyncNext(); }));

        content.Children.Add(AgreementCard(
            "\uE72E", "SmartTeachPen 用户政策",
            "数据只留在本机；插件与课堂记录由你自行管理。",
            PolicyText, _policyAccepted,
            v => { _policyAccepted = v; SyncNext(); }));

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        root.Children.Add(intro);
        Grid.SetRow(content, 1);
        root.Children.Add(content);

        // 首帧铺满：量出页面可用区域后把 logo 撑到这么大；缩回后整块（图 + 协议）居中
        var sized = false;
        var replay = !_introPlayed;
        _introPlayed = true;
        if (!replay)
        {
            // 从后面几页退回来时不再重播整段演绎，直接是成品状态
            sized = true;
            intro.Width = 96;
            intro.Height = 96;
            content.Opacity = 1;
        }
        root.LayoutUpdated += (_, _) =>
        {
            if (sized) return;
            var host = _stage.Bounds;
            if (host.Width < 320 || host.Height < 260) return;
            sized = true;
            intro.Width = host.Width;
            intro.Height = host.Height * 0.95;
            intro.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = WidthProperty,
                    Duration = TimeSpan.FromMilliseconds(560),
                    Easing = new CubicEaseOut()
                },
                new DoubleTransition
                {
                    Property = HeightProperty,
                    Duration = TimeSpan.FromMilliseconds(560),
                    Easing = new CubicEaseOut()
                }
            };
        };

        intro.Finished += () =>
        {
            intro.Width = 96;
            intro.Height = 96;
            content.Opacity = 1;
        };

        return root;
    }

    private bool _introPlayed;

    private void SyncNext() => _next.IsEnabled = _licenseAccepted && _policyAccepted;

    /// <summary>CI 同款协议行：图标 + 标题说明 + 「查看」 + 「我已阅读并同意」勾选。</summary>
    private Control AgreementCard(string glyph, string title, string summary, string body,
        bool initial, Action<bool> onChange)
    {
        var icon = Ui.Glyph(glyph, 18, StpTheme.Brush(P.Accent));
        icon.Margin = new Thickness(0, 1, 0, 0);

        var texts = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Label(title, 14, StpTheme.Brush(P.Text), FontWeight.SemiBold));
        texts.Children.Add(new TextBlock
        {
            Text = summary,
            FontFamily = Ui.TextFont,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = StpTheme.Brush(P.TextMuted)
        });

        var view = new Button { Content = "查看", Padding = new Thickness(12, 3), FontSize = 12 };
        view.Click += async (_, _) => await ShowAgreement(title, body);

        var check = new CheckBox
        {
            Content = "我已阅读并同意",
            IsChecked = initial,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        check.IsCheckedChanged += (_, _) => onChange(check.IsChecked == true);

        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        right.Children.Add(view);
        right.Children.Add(check);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Margin = new Thickness(14, 12)
        };
        grid.Children.Add(icon);
        Grid.SetColumn(texts, 1);
        texts.Margin = new Thickness(12, 0, 12, 0);
        grid.Children.Add(texts);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        return new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = StpTheme.Brush(P.SurfaceAlt),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 10),
            Child = grid
        };
    }

    private async Task ShowAgreement(string title, string body)
    {
        // 用自绘主题对话框：深色模式下 Fluent 的浅色卡片会把正文压得看不清
        await StpDialog.Info(this, title, StpDialog.Paragraphs(body));
    }

    private const string LicenseText =
        "SmartTeachPen 是自由软件：你可以依据自由软件基金会发布的 GNU 通用公共许可证第 3 版\n" +
        "（或你选择的任何更新版本）的条款重新发布和/或修改它。\n\n" +
        "本程序分发时希望它有用，但不提供任何担保，甚至不提供适销性或特定用途适用性的默示担保。\n" +
        "详见 GPL-3.0 全文（https://www.gnu.org/licenses/gpl-3.0.html）。\n\n" +
        "源码仓库：https://github.com/HelloBang-Dev/SmartTeachPen\n" +
        "二次开发时请保留原作者署名与同样的 GPL-3.0 许可。";

    private const string PolicyText =
        "一、数据只留在本机\n" +
        "批注、点名名单、截图、天气缓存等全部保存在 %LOCALAPPDATA%\\SmartTeachPen，不会上传到任何服务器。\n\n" +
        "二、插件与主题包\n" +
        "插件、主题包由第三方提供，安装前请自行确认来源可信；插件的能力范围以其声明为准，卸载后其数据目录仍会保留，需手动清理。\n\n" +
        "三、课堂使用\n" +
        "请遵守所在学校的管理规定；录屏、随机点名等涉及师生个人信息的功能，需经当事人知情同意后使用。\n\n" +
        "四、数据清理\n" +
        "清理缓存或在设置中重置会删除本地配置与批注记录，重要板书请先导出或截图保存。\n\n" +
        "五、问题反馈\n" +
        "反馈时请附版本号与日志文件（数据目录下 logs 文件夹），便于定位问题。";

    // ── 03 基本 ─────────────────────────────────────────────────

    private Control BasicPage()
    {
        var panel = Page(Pages[1].Title, Pages[1].Desc);

        var ink = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var hex in PenPresets)
        {
            var color = StpTheme.Parse(hex, Color.Parse("#FFFF3B30"));
            var dot = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Background = StpTheme.Brush(color),
                BorderThickness = new Thickness(_cfg.PenColor.Equals(hex, StringComparison.OrdinalIgnoreCase) ? 3 : 0),
                BorderBrush = StpTheme.Brush(P.Text),
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
            };
            var captured = hex;
            dot.PointerPressed += (_, _) =>
            {
                _cfg.PenColor = captured;
                _cfg.Save();
                Render();
            };
            ink.Children.Add(dot);
        }
        panel.Children.Add(Setting("\uE70F", "笔迹颜色",
            "批注默认用的颜色，批注模式下还能临时换。", ink));

        var width = new TextBlock
        {
            Text = $"{_cfg.PenWidth:0.0}",
            FontSize = 12,
            Width = 34,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = StpTheme.Brush(P.TextMuted)
        };
        var widthBar = new Slider
        {
            Minimum = 1,
            Maximum = 16,
            TickFrequency = 0.5,
            IsSnapToTickEnabled = true,
            Value = _cfg.PenWidth,
            Width = 180,
            VerticalAlignment = VerticalAlignment.Center
        };
        widthBar.ValueChanged += (_, _) =>
        {
            _cfg.PenWidth = Math.Round(widthBar.Value, 1);
            width.Text = $"{_cfg.PenWidth:0.0}";
            _cfg.Save();
        };
        var widthBox = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        widthBox.Children.Add(widthBar);
        widthBox.Children.Add(width);
        panel.Children.Add(Setting("\uE70F", "笔宽",
            "1 – 16，压感开启时实际粗细再按压力缩放。", widthBox));

        return panel;
    }

    // ── 04 颜色主题 ─────────────────────────────────────────────

    private Control ThemePage()
    {
        var panel = Page(Pages[2].Title, Pages[2].Desc);

        var dark = new ToggleSwitch { IsChecked = _cfg.Dark, OnContent = null, OffContent = null };
        dark.IsCheckedChanged += (_, _) =>
        {
            _cfg.Dark = dark.IsChecked == true;
            _cfg.Save();
            App.ApplyTheme();
            App.Capsule?.RefreshLayout();
            Background = StpTheme.Brush(StpTheme.Current.Surface);
        };
        panel.Children.Add(Setting("\uE793", "深色模式",
            "跟随教室光线切换深浅配色，所有窗口都会跟着变。", dark));

        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        foreach (var hex in StpTheme.AccentPresets)
        {
            var color = StpTheme.Parse(hex, Color.Parse("#4C8DFF"));
            var dot = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                Background = StpTheme.Brush(color),
                BorderThickness = new Thickness(_cfg.Accent.Equals(hex, StringComparison.OrdinalIgnoreCase) ? 3 : 0),
                BorderBrush = StpTheme.Brush(P.Text),
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
            };
            ToolTip.SetTip(dot, hex);
            var captured = hex;
            dot.PointerPressed += (_, _) =>
            {
                _cfg.Accent = captured;
                _cfg.Save();
                App.ApplyTheme();
                App.Capsule?.RefreshLayout();
                Render();
            };
            swatches.Children.Add(dot);
        }
        panel.Children.Add(Setting("\uE790", "强调色",
            "按钮、笔迹高亮和选中项都用这个颜色。", swatches));

        return panel;
    }

    // ── 05 外观 ─────────────────────────────────────────────────

    private Control AppearancePage()
    {
        var panel = Page(Pages[3].Title, Pages[3].Desc);

        var value = new TextBlock
        {
            Text = $"{_cfg.Scale:0.00}×",
            FontSize = 12,
            Width = 46,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = StpTheme.Brush(P.TextMuted)
        };
        var slider = new Slider
        {
            Minimum = 0.8,
            Maximum = 1.3,
            TickFrequency = 0.05,
            IsSnapToTickEnabled = true,
            Value = _cfg.Scale,
            Width = 180,
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.ValueChanged += (_, _) =>
        {
            _cfg.Scale = Math.Round(slider.Value, 2);
            value.Text = $"{_cfg.Scale:0.00}×";
            _cfg.Save();
            App.Capsule?.RefreshLayout();
        };
        var scaleBox = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        scaleBox.Children.Add(slider);
        scaleBox.Children.Add(value);
        panel.Children.Add(Setting("\uE7F4", "主栏大小",
            "竖式胶囊的缩放比例，默认 1.00×，小屏可以调到 0.8×。", scaleBox));

        var smooth = new ToggleSwitch { IsChecked = _cfg.PenSmooth, OnContent = null, OffContent = null };
        smooth.IsCheckedChanged += (_, _) =>
        {
            _cfg.PenSmooth = smooth.IsChecked == true;
            _cfg.Save();
        };
        panel.Children.Add(Setting("\uE7C9", "笔画平滑",
            "笔迹按采样点做曲线平滑，关掉会贴得更“生硬”但更跟手。", smooth));

        var pressure = new ToggleSwitch { IsChecked = _cfg.Pressure, OnContent = null, OffContent = null };
        pressure.IsCheckedChanged += (_, _) =>
        {
            _cfg.Pressure = pressure.IsChecked == true;
            _cfg.Save();
        };
        panel.Children.Add(Setting("\uE7C9", "压感",
            "触屏笔按压力改变笔迹粗细，鼠标则固定为设定笔宽。", pressure));

        return panel;
    }

    // ── 05 系统（CI 同款勾选清单） ─────────────────────────────

    private Control SystemPage()
    {
        var panel = Page(Pages[4].Title, Pages[4].Desc);

        panel.Children.Add(CheckRow("\uE7E8", "开机自启",
            "在系统启动时自动运行本应用。",
            ShortcutService.IsAutoStartOn(), v =>
            {
                _cfg.AutoStart = v;
                _cfg.Save();
                ShortcutService.SetAutoStart(v);
            }));

        panel.Children.Add(CheckRow("\uE8A7", "创建桌面快捷方式",
            "在桌面上添加软件快捷方式。",
            ShortcutService.DesktopShortcutExists, v =>
            {
                if (v) ShortcutService.CreateDesktopShortcut();
                else ShortcutService.RemoveShortcut(ShortcutService.DesktopLink);
            }));

        panel.Children.Add(CheckRow("\uE700", "创建开始菜单快捷方式",
            "在开始菜单上添加软件快捷方式。",
            ShortcutService.StartMenuShortcutExists, v =>
            {
                if (v) ShortcutService.CreateStartMenuShortcut();
                else ShortcutService.RemoveShortcut(ShortcutService.StartMenuLink);
            }));

        panel.Children.Add(CheckRow("\uE71B", "注册 URL 协议",
            $"允许第三方应用或网页通过 smartteachpen:// 唤起本应用。",
            ShortcutService.IsUrlProtocolRegistered(), v =>
            {
                if (v) ShortcutService.RegisterUrlProtocol();
                else ShortcutService.UnregisterUrlProtocol();
            }));

        panel.Children.Add(CheckRow("\uE777", "启动时检查更新",
            "连 GitHub Releases 比对版本，发现新版本会在设置页提示。",
            _cfg.CheckUpdateOnStart, v =>
            {
                _cfg.CheckUpdateOnStart = v;
                _cfg.Save();
            }));

        return panel;
    }

    /// <summary>CI 同款勾选行：左边复选框，右边图标 + 标题 + 一句说明，整行可点。</summary>
    private Control CheckRow(string glyph, string title, string desc, bool initial, Action<bool> onChange)
    {
        var check = new CheckBox
        {
            IsChecked = initial,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0)
        };
        var icon = Ui.Glyph(glyph, 18, StpTheme.Brush(P.Text));
        icon.Margin = new Thickness(14, 2, 0, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;

        var texts = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Label(title, 14, StpTheme.Brush(P.Text), FontWeight.SemiBold));
        texts.Children.Add(new TextBlock
        {
            Text = desc,
            FontFamily = Ui.TextFont,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = StpTheme.Brush(P.TextMuted)
        });

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"),
            Margin = new Thickness(12, 10, 14, 10)
        };
        grid.Children.Add(check);
        Grid.SetColumn(icon, 1);
        grid.Children.Add(icon);
        Grid.SetColumn(texts, 2);
        texts.Margin = new Thickness(12, 0, 0, 0);
        grid.Children.Add(texts);

        check.IsCheckedChanged += (_, _) => onChange(check.IsChecked == true);

        var row = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            Margin = new Thickness(0, 0, 0, 2),
            Child = grid,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
        };
        row.PointerEntered += (_, _) => row.Background = StpTheme.Brush(P.SurfaceHover);
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        row.PointerPressed += (_, e) =>
        {
            // 点整行都能勾选，不用非得点到那个小方框
            if (e.Source is CheckBox) return;
            check.IsChecked = !(check.IsChecked == true);
        };

        return row;
    }

    // ── 关闭 / 完成 ─────────────────────────────────────────────

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowClose) return;

        e.Cancel = true;
        Dispatcher.UIThread.Post(async () =>
        {
            var ok = await StpDialog.Confirm(this, "退出 SmartTeachPen",
                "您需要完成设置才能开始使用本应用。关闭此窗口将直接退出应用，进度会丢失，下次打开仍需走完向导。",
                "关闭", "取消");
            if (!ok) return;

            _allowClose = true;
            Log.Info("首次启动向导被关闭，进度不保存，下次启动仍会要求通过");
            Close();
            App.ExitApp();
        });
    }

    private bool _allowClose;

    private void Finish()
    {
        _cfg.OobeDone = true;
        _cfg.Save();
        Log.Info("首次启动向导已完成，重启 SmartTeachPen 以带着新配置启动全部功能");
        _allowClose = true;
        // 向导完成后重启整个应用：向导期间只露出向导，其余功能在重启后完整出现
        App.RestartAfterOobe = true;
        Close();
    }

    // ── 小零件 ─────────────────────────────────────────────────

    private static Bitmap? LoadLogo() => AppIcons.Mark;

    private static Button RoundButton(string glyph, string tip, Action click, bool accent = false)
    {
        var button = new Button
        {
            Width = 48,
            Height = 48,
            CornerRadius = new CornerRadius(24),
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = new TextBlock
            {
                Text = glyph,
                FontSize = 18,
                FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"),
                HorizontalAlignment = HorizontalAlignment.Center
            }
        };
        if (accent) button.Classes.Add("accent");
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>CI 的 FASettingsExpander：左侧图标 + 标题/说明，右侧 Control。</summary>
    private Control Setting(string glyph, string header, string description, Control footer)
    {
        var left = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = header,
            FontSize = 14,
            Foreground = StpTheme.Brush(P.Text)
        });
        left.Children.Add(new TextBlock
        {
            Text = description,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 330,
            Foreground = StpTheme.Brush(P.TextMuted)
        });

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Margin = new Thickness(16, 12)
        };
        var icon = new TextBlock
        {
            Text = glyph,
            FontSize = 18,
            Margin = new Thickness(0, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Center,
            FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"),
            Foreground = StpTheme.Brush(P.TextMuted)
        };
        row.Children.Add(icon);
        row.Children.Add(left);
        Grid.SetColumn(left, 1);
        footer.VerticalAlignment = VerticalAlignment.Center;
        footer.Margin = new Thickness(16, 0, 0, 0);
        row.Children.Add(footer);
        Grid.SetColumn(footer, 2);

        return new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = StpTheme.Brush(P.SurfaceAlt),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 2),
            Child = row
        };
    }

    private Control Card(Control child) => new Border
    {
        CornerRadius = new CornerRadius(8),
        Background = StpTheme.Brush(P.SurfaceAlt),
        BorderBrush = StpTheme.Brush(P.Border),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(16, 14),
        Child = child
    };

    private Control Tip(string glyph, string header, string body)
    {
        var stack = new StackPanel { Spacing = 3 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        head.Children.Add(new TextBlock
        {
            Text = glyph,
            FontSize = 16,
            FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = StpTheme.Brush(P.Accent)
        });
        head.Children.Add(new TextBlock
        {
            Text = header,
            FontSize = 14,
            Foreground = StpTheme.Brush(P.Text)
        });
        stack.Children.Add(head);
        stack.Children.Add(new TextBlock
        {
            Text = body,
            FontSize = 12.5,
            LineHeight = 22,
            TextWrapping = TextWrapping.Wrap,
            Foreground = StpTheme.Brush(P.TextMuted)
        });
        return Card(stack);
    }

    private static HyperlinkButton Link(string text, Action click)
    {
        var link = new HyperlinkButton { Content = text, Padding = new Thickness(6, 2) };
        link.Click += (_, _) => click();
        return link;
    }

    private static readonly string[] PenPresets =
    {
        "#FFFF3B30", // 红
        "#FFFFFFFF", // 白
        "#FFFFD60A", // 黄
        "#FF34C759", // 绿
        "#FF4C8DFF", // 蓝
        "#FFAF52DE"  // 紫
    };

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Error("打开目录失败", ex); }
    }
}









