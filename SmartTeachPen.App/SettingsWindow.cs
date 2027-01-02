using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.GestureRecognizers;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Text.Json;
using SmartTeachPen.Sdk;
using System.Text.Json.Nodes;

namespace SmartTeachPen.App;

/// <summary>设置窗：自绘标题栏 + 左侧分组导航，跟主栏同一套配色。</summary>
public sealed class SettingsWindow : Window
{
    private readonly AppSettings _cfg;
    private readonly StackPanel _nav = new() { Spacing = 2 };
    private readonly ScrollViewer _navScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly List<(int Page, Control Row)> _navRows = new();
    private readonly HashSet<string> _navCollapsed = new();
    private readonly ContentControl _body = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ScrollViewer _bodyScroll = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    private readonly List<(string Section, string Id, string Title, string Glyph, Func<Control> Page)> _pages = new();
    private int _selected;
    /// <summary>用户自己按 Esc/关闭按钮关窗：这条路上不记「被动关闭」栈。</summary>
    private bool _settingsClosingByUser;
    private Grid? _rootGrid;

    private Palette P => StpTheme.Current;

    public SettingsWindow(AppSettings cfg, string? startPage = null)
    {
        _cfg = cfg;

        Title = "SmartTeachPen 设置";
        Icon = AppIcons.Window;
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        // 设置页不置顶：打开设置时主栏和画布整条退到后面，普通窗口足够压住它们
        Topmost = false;
        // 调试用：截图时把设置窗钉在最上层，免得被浏览器/其它应用盖住
        if (Environment.GetEnvironmentVariable("STP_SETTINGS_TOPMOST") == "1") Topmost = true;
        Width = 980;
        Height = 660;        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // 插件提供的设置页用 StpUi 画，颜色从这里灌进去，看起来跟宿主自己的页一致
        SmartTeachPen.Sdk.StpUi.SetTheme(P.Text, P.TextMuted, P.Surface, P.SurfaceHover, P.Border, P.Accent);
        // 调试用：STP_REMINDER_EXPAND=1 让提供方设置页里的折叠项默认展开（截图核对用）
        SmartTeachPen.Sdk.StpUi.ExpandAllForScreenshot =
            Environment.GetEnvironmentVariable("STP_REMINDER_EXPAND") == "1";

        BuildPages();
        _navScroll.GestureRecognizers.Add(new ScrollGestureRecognizer { CanHorizontallyScroll = false, CanVerticallyScroll = true });
        if (!string.IsNullOrWhiteSpace(startPage))
        {
            var index = _pages.FindIndex(p =>
                string.Equals(p.Id, startPage, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.Title, startPage, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) _selected = index;
        }
        Build();

        // 设置页自己再抢一次最上：批注画布会时不时被激活，光靠外面调顺序不保险
        Activated += (_, _) =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle != IntPtr.Zero) NativeMethods.BringToTop(handle);
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { _settingsClosingByUser = true; Close(); }
        };

        StpTheme.Changed += Rebuild;
        Closed += (_, _) => StpTheme.Changed -= Rebuild;
        // 设置页只能由用户按 Esc / 点关闭按钮关掉；其它来路（事件串台、插件误调）一律拦下，
        // 否则会出现「刚打开两秒自己没了」这种鬼事
        Closing += (_, e) =>
        {
            if (_settingsClosingByUser) return;
            e.Cancel = true;
            Log.Info("拦下一次意外关闭设置窗（不是用户点的关闭）");
        };
    }

    private void BuildPages()
    {
        _pages.Clear();
        // 分组和顺序跟 ClassIsland 2.x 的设置窗对齐：通用 / 主界面 / 更新 / 插件 / 主题 / 关于
        _pages.Add(("通用", "basic", "基本", "\uE7EF", PageBasic));
        _pages.Add(("通用", "clock", "时钟", "\uE916", PageClock));
        _pages.Add(("通用", "storage", "存储", "\uEDA2", PageStorage));
        _pages.Add(("通用", "privacy", "隐私", "\uE72E", PagePrivacy));
        _pages.Add(("通用", "adv", "高级", "\uE713", PageAdvanced));
        _pages.Add(("主界面", "components", "组件", "\uE8B3", PageComponents));
        _pages.Add(("主界面", "appearance", "外观", "\uE790", PageAppearance));
        _pages.Add(("主界面", "window", "窗口", "\uE737", PageWindow));
        _pages.Add(("主界面", "reminder", "提醒", "\uEA8F", PageReminder));
        _pages.Add(("主界面", "rollcall", "点名", "\uE716", PageRollCall));
        _pages.Add(("主界面", "weather", "天气", "\uE706", PageWeather));
        _pages.Add(("更新", "update", "更新", "\uE895", PageUpdate));
        _pages.Add(("插件", "plug", "插件", "\uEA86", PagePlugins));
        _pages.Add(("主题", "theme", "主题", "\uE793", PageThemes));
        _pages.Add(("关于", "about", "关于", "\uE946", PageAbout));

        // 插件自带的设置页必须插在「插件」页正下方，和它同属一个「插件」分组；
        // 之前追加到末尾会在导航里多出一个「插件」标题，看起来像两个插件组。
        var insertAt = _pages.FindIndex(p => p.Id == "plug") + 1;
        // 每个插件一块自己的菜单：插件名当分组标题，下面才是它自己的设置页；
        // 「插件」页只管装/停用/卸载，不承载别家的设置项
        var pluginPages = App.Plugins.SettingsPagesByPlugin.ToList();
        Log.Info($"设置页导航：基础 {_pages.Count} 项 · 插件页 {pluginPages.Count} 项（插件 {App.Plugins.Plugins.Count(p => p.Loaded)} 个已加载）");
        foreach (var (plugin, page) in pluginPages)
            _pages.Insert(insertAt++, (plugin, page.Id, page.Title, page.Glyph, page.CreateView));
    }

    /// <summary>导航分组标题：小字次要色 + 右侧 chevron，点一下折叠/展开这一组（跟 CI 一样）。</summary>
    private Control BuildNavCaption(string section, bool collapsed)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var text = Ui.Label(section, 12.5, StpTheme.Brush(P.TextMuted), FontWeight.SemiBold);
        text.Margin = new Thickness(12, 0, 0, 0);
        text.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(text);
        var chevron = Ui.Glyph(collapsed ? "\uE76C" : "\uE70D", 10, StpTheme.Brush(P.TextMuted));
        chevron.HorizontalAlignment = HorizontalAlignment.Right;
        chevron.VerticalAlignment = VerticalAlignment.Center;
        chevron.Margin = new Thickness(0, 0, 10, 0);
        grid.Children.Add(chevron);
        Grid.SetColumn(chevron, 1);

        var host = new Border
        {
            Height = 34,
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = grid
        };
        host.PointerEntered += (_, _) => host.Background = StpTheme.Brush(P.SurfaceHover);
        host.PointerExited += (_, _) => host.Background = Brushes.Transparent;
        return host;
    }

    private void Rebuild()
    {
        Build();
    }

    /// <summary>插件设置页变了（新装/停用插件）时重建导航，尽量停在原来那一页。</summary>
    public void RefreshPages()
    {
        var keep = _selected >= 0 && _selected < _pages.Count ? _pages[_selected].Id : null;
        var offset = _navScroll.Offset.Y;
        BuildPages();
        var index = keep is null ? -1 : _pages.FindIndex(p => string.Equals(p.Id, keep, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) _selected = index;
        Build();
        _navScroll.Offset = new Vector(_navScroll.Offset.X, offset);
    }

    /// <summary>跳到指定页（插件自带页也走这个 id）。</summary>
    public void GoToPage(string id)
    {
        var index = _pages.FindIndex(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;
        _selected = index;
        Build();
    }

    private void Build()
    {
        // 重建时 _nav / _body 还挂在上一轮的外壳上，先摘下来，否则 Avalonia 会报
        // “The Control already has a parent”。
        // 左边导航是同一个 ScrollViewer 复用的，重建前先把滚动位置记下来，重建后还原，
        // 否则点下面那几个菜单（插件 / 主题 / 关于 …）会当场弹回最顶端。
        var navKeep = _navScroll.Offset.Y;
        Detach(_nav);
        Detach(_navScroll); // 导航壳子要复用，得先从上一轮的边框上摘下来，否则会报 already has a parent
        Detach(_bodyScroll);
        Detach(_body);

        var title = new Grid
        {
            Height = 46,
            Background = Brushes.Transparent,
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto")
        };

        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(16, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        brand.Children.Add(new Image
        {
            Source = AppIcons.Mark,
            Width = 16,
            Height = 16,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 0, 0)
        });
        brand.Children.Add(Ui.Label("应用设置", 13, StpTheme.Brush(P.Text), FontWeight.SemiBold));

        // 窗口刚显形时偶尔会收到一发"遗留"的鼠标释放事件，正好落在关闭按钮上，
        // 结果设置页开两秒就自己没了。给关闭按钮装个 700ms 闸门，真实点击完全无感。
        var openedAt = DateTime.UtcNow;
        var close = new Ui.CapButton("\uE711", "关闭", () =>
        {
            if ((DateTime.UtcNow - openedAt).TotalMilliseconds < 3000) return;
            _settingsClosingByUser = true;
            Close();
        }, 0.9, P);
        close.Width = 42;
        close.Height = 40;
        close.Margin = new Thickness(0, 0, 8, 0);
        close.HorizontalAlignment = HorizontalAlignment.Right;

        title.Children.Add(brand);
        Grid.SetColumn(brand, 0);
        title.Children.Add(close);
        Grid.SetColumn(close, 2);
        title.PointerPressed += (_, e) =>
        {
            if (Ui.IsPress(e, this)) BeginMoveDrag(e);
        };

        // 左侧导航：分组标题 + 页项，跟 CI 一样按组竖排，组标题可以点着折叠
        _nav.Children.Clear();
        _navRows.Clear();
        _nav.Margin = new Thickness(8, 4, 8, 12);
        var lastSection = "";
        for (var i = 0; i < _pages.Count; i++)
        {
            var index = i;
            var page = _pages[i];

            // 导航只留 CI 那 15 页；插件自带页不占导航，从「插件」页里点进去
            if (page.Section == "插件" && page.Id != "plug") continue;

            if (page.Section != lastSection)
            {
                lastSection = page.Section;
                var section = page.Section;
                var collapsed = _navCollapsed.Contains(section);
                var caption = BuildNavCaption(section, collapsed);
                caption.PointerReleased += (_, _) =>
                {
                    if (collapsed) _navCollapsed.Remove(section);
                    else _navCollapsed.Add(section);
                    Build();
                };
                _nav.Children.Add(caption);
            }

            if (_navCollapsed.Contains(page.Section)) continue;

            // CI 的导航项：高 44、选中整行浅底 + 左端 3px 强调条
            var isSelected = i == _selected;
            var rowContent = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 8, 0)
            };
            rowContent.Children.Add(Ui.Glyph(page.Glyph, 17, StpTheme.Brush(isSelected ? P.Accent : P.Text)));
            rowContent.Children.Add(Ui.Label(page.Title, 14.5, StpTheme.Brush(isSelected ? P.Accent : P.Text),
                isSelected ? FontWeight.SemiBold : FontWeight.Normal));
            var row = new Border
            {
                CornerRadius = new CornerRadius(6),
                Height = 44,
                Background = isSelected ? StpTheme.Brush(P.SurfaceHover) : Brushes.Transparent,
                BorderBrush = StpTheme.Brush(P.Accent),
                BorderThickness = new Thickness(isSelected ? 3 : 0, 0, 0, 0),
                Child = rowContent,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            row.PointerReleased += (_, _) =>
            {
                _selected = index;
                Build();
            };
            row.PointerEntered += (_, _) => { if (index != _selected) row.Background = StpTheme.Brush(P.SurfaceHover); };
            row.PointerExited += (_, _) => { if (index != _selected) row.Background = Brushes.Transparent; };
            _navRows.Add((index, row));
            _nav.Children.Add(row);
        }

        var navHost = new Border
        {
            Background = StpTheme.Brush(P.SurfaceAlt, 0x66),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = _navScroll
        };
        _navScroll.Content = _nav;

        // 内容区
        _body.Content = _selected < _pages.Count ? _pages[_selected].Page() : null;
        var bodyHost = new Border
        {
            Padding = new Thickness(Fluent2.ContentPaddingH, Fluent2.ContentPaddingTop, Fluent2.ContentPaddingH, Fluent2.ContentPaddingBottom),
            Child = _body
        };

        // 内容区要能滑：鼠标滚轮之外，手指/触控笔拖拽也要能滚（大屏上没人用滚轮）
        if (_bodyScroll.GestureRecognizers.Count == 0)
            _bodyScroll.GestureRecognizers.Add(new ScrollGestureRecognizer { CanHorizontallyScroll = false, CanVerticallyScroll = true });
        _bodyScroll.Content = bodyHost;

        var bodyGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("236,*") };
        bodyGrid.Children.Add(navHost);
        Grid.SetColumn(navHost, 0);
        bodyGrid.Children.Add(_bodyScroll);
        Grid.SetColumn(_bodyScroll, 1);

        _rootGrid = new Grid { RowDefinitions = new RowDefinitions("46,*") };
        _rootGrid.Children.Add(title);
        Grid.SetRow(title, 0);
        _rootGrid.Children.Add(bodyGrid);
        Grid.SetRow(bodyGrid, 1);

        Content = new Border
        {
            CornerRadius = new CornerRadius(Fluent2.RadiusWindow),
            Background = StpTheme.Brush(P.Surface),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 10, Blur = 34, Color = P.Shadow }),
            Child = _rootGrid
        };

        // 布局量完再把导航滚回去，并保证选中的那一项在可视区里
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var max = Math.Max(0, _navScroll.Extent.Height - _navScroll.Viewport.Height);
            var offset = Math.Min(navKeep, max);

            if (_selected >= 0)
            {
                var hit = _navRows.FirstOrDefault(r => r.Page == _selected);
                var row = hit.Row;
                if (row is not null)
                {
                var top = row.Bounds.Y;
                var height = row.Bounds.Height;
                var view = _navScroll.Viewport.Height;
                if (height > 0 && view > 0)
                {
                    if (top < offset) offset = top - 4;
                    else if (top + height > offset + view) offset = top + height - view + 4;
                }
                }
            }

            _navScroll.Offset = new Vector(0, Math.Clamp(offset, 0, max));
            // 换页后内容区回到顶部
            _bodyScroll.Offset = new Vector(0, 0);
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    // ---------------- 页面 ----------------

    private Control PageBasic()
    {
        var panel = Page("基本", "主栏行为与常规选项，改完立即生效。");

        Group("启动", "\uE7E8");
        panel.Children.Add(Row("开机自启",
            "登录 Windows 后自动启动主栏。",
            Toggle(_cfg.AutoStart, on =>
            {
                _cfg.AutoStart = on;
                _cfg.Save();
                ShortcutService.SetAutoStart(on);
            }), "\uE7E8"));

        panel.Children.Add(Row("重新走欢迎向导", "下次启动重新弹一遍首次启动向导。",
            TextButton("设为此状态", () =>
            {
                _cfg.OobeDone = false;
                _cfg.Save();
                App.Capsule?.ShowToast("下次启动会再走一次向导");
            }), "\uE8D0"));

        Group("快捷方式", "\uE8B7");
        panel.Children.Add(Row("创建桌面快捷方式",
            "在桌面放一个指向当前 exe 的快捷方式，图标取自 exe。",
            TextButton("创建", () =>
            {
                var ok = ShortcutService.CreateDesktopShortcut();
                App.Capsule?.ShowToast(ok ? "桌面快捷方式已创建" : "创建失败，看日志");
            }), "\uE8B7"));

        panel.Children.Add(Row("开始菜单快捷方式",
            "不想让桌面变乱就把入口放到开始菜单。",
            TextButton("创建", () =>
            {
                var ok = ShortcutService.CreateStartMenuShortcut();
                App.Capsule?.ShowToast(ok ? "开始菜单快捷方式已创建" : "创建失败，看日志");
            }), "\uE71D"));

        return panel;
    }

    // ---------------- 时钟 ----------------

    private Control PageClock()
    {
        var panel = Page("时钟", "顶栏看板上的时钟显示方式，改完看板当场跟着变。");

        if (!IslandBridge.Available)
        {
            panel.Children.Add(Ui.Card(Ui.Label("没装 SmartTeachIsland（顶栏看板）插件，装了才有时钟可配。",
                12, StpTheme.Brush(P.TextMuted)), 12, P, 14));
            return panel;
        }

        var cfg = IslandBridge.Load();
        var order = IslandBridge.Order(cfg);

        Group("时钟显示", "\uE823");
        panel.Children.Add(Row("在看板显示时钟",
            "关掉后顶栏不再有时钟块，其它组件自动顶上。",
            Toggle(IslandBridge.Bool(cfg, "ShowClock", true),
                on => IslandBridge.Set("ShowClock", JsonValue.Create(on)))));

        panel.Children.Add(Row("24 小时制",
            "关掉走 12 小时制，上午 / 下午带 AM、PM。",
            Toggle(IslandBridge.Bool(cfg, "Hour24", true),
                on => IslandBridge.Set("Hour24", JsonValue.Create(on)))));

        panel.Children.Add(Row("显示秒",
            "上课看秒更准，但每秒都在刷，低配机器建议关。",
            Toggle(IslandBridge.Bool(cfg, "ShowSeconds", false),
                on => IslandBridge.Set("ShowSeconds", JsonValue.Create(on)))));

        panel.Children.Add(Row("显示日期",
            "时钟下面那行「12月31日 周四」。",
            Toggle(IslandBridge.Bool(cfg, "ShowDate", true),
                on => IslandBridge.Set("ShowDate", JsonValue.Create(on)))));

        panel.Children.Add(Row("时钟字号",
            "0.8 – 1.8 倍，跟组件页的字号是同一个值。",
            Slider(0.8, 1.8, IslandBridge.Number(cfg, "FontScale", 1.0),
                v => IslandBridge.Set("FontScale", JsonValue.Create(Math.Round(v, 2))))));

        panel.Children.Add(Row("组件顺序", string.Join(" → ", order.Select(Name)),
            TextButton("去组件页排", () =>
            {
                _selected = _pages.FindIndex(p => p.Id == "components");
                Build();
            })));

        return panel;
    }

    private static string Name(string id) => id switch
    {
        "clock" => "时钟",
        "weather" => "天气",
        "timetable" => "课表",
        _ => id
    };

    // ---------------- 组件：CI 同款图形化编辑 ----------------

    private Control PageComponents()
    {
        var panel = Page("组件", "主栏是屏幕右侧那条竖胶囊；顶栏看板是 SmartTeachIsland 插件的横条。两块各排各的，进图形化编辑器排。");

        // ---- 主栏（STP 自己的竖胶囊）：组件库 + 组件 + 预览 ----
        panel.Children.Add(Ui.Label("主栏", 12, StpTheme.Brush(P.TextMuted)));
        Group("编辑方式");
        panel.Children.Add(Row("编辑方式 · 推荐图形化",
            "组件库 + 组件 + 预览三栏：左边点卡片加减组件，中间按住行拖动换顺序，右边实时看主栏效果。",
            TextButton("打开编辑器", OpenIslandEditor)));
        panel.Children.Add(CapsulePreviewCard());

        if (!IslandBridge.Available)
        {
            panel.Children.Add(Ui.Card(Ui.Label("没装 SmartTeachIsland（顶栏看板）插件，顶栏看板这块暂时没有可配的。",
                12, StpTheme.Brush(P.TextMuted)), 12, P, 14));
            return panel;
        }

        // STI 顶栏的组件清单、顺序、字号与预览都在插件自己的「编辑 STI 界面」页里，这里只留一个入口
        panel.Children.Add(Ui.Label("顶栏看板 · SmartTeachIsland", 12, StpTheme.Brush(P.TextMuted)));
        panel.Children.Add(Row("编辑 STI 界面",
            "组件清单、顺序、字号与顶栏预览都挪到 SmartTeachIsland 插件里了，点右边进插件专属页。",
            TextButton("打开 STI 界面", () => GoToPage("sti.ui"))));

        return panel;
    }

    private static string ShowKey(string id) => id switch
    {
        "clock" => "ShowClock",
        "weather" => "ShowWeather",
        _ => "ShowTimetable"
    };

    private Control ComponentRow(string id, Control right)
    {
        var glyph = id switch { "clock" => "\uE916", "weather" => "\uE706", _ => "\uE8A7" };
        var desc = id switch
        {
            "clock" => "当前时间 + 日期，24 小时制 / 显示秒在「时钟」页配。",
            "weather" => "温度与天气文案，数据来自主程序的天气缓存。",
            _ => "当前第几节上什么课、下一节什么时候开始。"
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var icon = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(9),
            Background = StpTheme.Brush(P.AccentSoft),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            Child = Ui.Glyph(glyph, 16, StpTheme.Brush(P.Accent))
        };
        grid.Children.Add(icon);

        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Label(Name(id), 13, StpTheme.Brush(P.Text), FontWeight.SemiBold));
        text.Children.Add(Ui.Label(desc, 11.5, StpTheme.Brush(P.TextMuted)));
        grid.Children.Add(text);
        Grid.SetColumn(text, 1);

        right.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(right);
        Grid.SetColumn(right, 2);

        return Ui.Card(grid, 12, P, 12);
    }

    private Control SmallButton(string glyph, string tip, bool enabled, Action click)
    {
        var border = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(8),
            Background = StpTheme.Brush(enabled ? P.AccentSoft : StpTheme.WithAlpha(P.TextMuted, 0x14)),
            Cursor = new Cursor(enabled ? StandardCursorType.Hand : StandardCursorType.Arrow),
            Opacity = enabled ? 1 : 0.4,
            Child = Ui.Glyph(glyph, 12, StpTheme.Brush(enabled ? P.Accent : P.TextMuted))
        };
        ToolTip.SetTip(border, tip);
        if (enabled) border.PointerReleased += (_, _) => click();
        return border;
    }

    /// <summary>组件库里的卡片：图标 + 名称 + 说明 + 添加/已添加。</summary>
    private Control LibraryTile(string id, bool on)
    {
        var glyph = id switch { "clock" => "\uE916", "weather" => "\uE706", _ => "\uE8A7" };
        var name = id switch { "clock" => "时钟", "weather" => "天气简况", _ => "课程表" };
        var desc = id switch
        {
            "clock" => "显示现在的时间，可精确到秒。",
            "weather" => "显示当前天气概况与温度区间。",
            _ => "显示当前课程与下一节时间。"
        };

        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        top.Children.Add(Ui.Glyph(glyph, 18, StpTheme.Brush(P.Accent)));
        top.Children.Add(Ui.Label(name, 12.5, StpTheme.Brush(P.Text), FontWeight.SemiBold));

        var body = new StackPanel { Spacing = 3 };
        body.Children.Add(top);
        body.Children.Add(Ui.Label(desc, 11, StpTheme.Brush(P.TextMuted)));

        var action = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = StpTheme.Brush(on ? StpTheme.WithAlpha(P.TextMuted, 0x14) : P.AccentSoft),
            Padding = new Thickness(9, 4),
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = Ui.Label(on ? "已添加 ✓" : "＋ 添加", 11,
                StpTheme.Brush(on ? P.TextMuted : P.Accent), FontWeight.SemiBold)
        };
        action.PointerReleased += (_, _) =>
        {
            IslandBridge.Set(ShowKey(id), JsonValue.Create(!on));
            Build();
        };
        body.Children.Add(action);

        var card = Ui.Card(body, 12, P, 12);
        card.Margin = new Thickness(0, 0, 8, 0);
        return card;
    }

    /// <summary>主栏当前排布的小样：横向一颗颗小胶囊，点一下进编辑器。</summary>
    private Control CapsulePreviewCard()
    {
        var order = CapsuleCatalog.Order(_cfg);
        var shown = order.Where(id => CapsuleCatalog.Shown(_cfg, id)).ToList();
        var hiddenCount = order.Count - shown.Count;

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var id in shown)
        {
            var def = CapsuleCatalog.Get(id);
            if (def is null) continue;
            var pill = new Border
            {
                Width = 34,
                Height = 26,
                CornerRadius = new CornerRadius(9),
                Background = StpTheme.Brush(id == CapsuleCatalog.Annotate ? P.AccentSoft : P.Surface),
                BorderBrush = StpTheme.Brush(P.Border),
                BorderThickness = new Thickness(1),
                Child = string.IsNullOrEmpty(def.Glyph)
                    ? CapsuleIcons.Toolbox(14, StpTheme.Brush(id == CapsuleCatalog.Annotate ? P.Accent : P.Text))
                    : Ui.Glyph(def.Glyph, 12,
                        StpTheme.Brush(id == CapsuleCatalog.Annotate ? P.Accent : P.Text))
            };
            ToolTip.SetTip(pill, def.Name);
            row.Children.Add(pill);
        }
        if (shown.Count == 0)
            row.Children.Add(Ui.Label("主栏一个组件都没有，点编辑器加回来。", 11.5, StpTheme.Brush(P.TextMuted)));

        var tail = hiddenCount > 0
            ? $"· 还藏着 {hiddenCount} 个"
            : "";

        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = StpTheme.Brush(P.SurfaceAlt),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children =
                {
                    row,
                    Ui.Label(string.Join(" → ", shown.Select(DisplayName)) + tail, 11, StpTheme.Brush(P.TextMuted))
                }
            }
        };
        ToolTip.SetTip(card, "点这里打开编辑器");
        card.PointerReleased += (_, _) => OpenIslandEditor();
        return card;
    }

    private static string DisplayName(string id) => CapsuleCatalog.Get(id)?.Name ?? id;

    private IslandEditor? _editor;
    private void OpenIslandEditor()
    {
        if (_editor is not null && _editor.IsVisible)
        {
            _editor.Activate();
            return;
        }
        _editor = new IslandEditor(_cfg);
        _editor.Closed += (_, _) =>
        {
            _editor = null;
            Build(); // 编辑器里改完，回来刷新预览和清单
        };
        _editor.Show();
    }

    private void MoveComponent(string id, int delta)    {
        var list = IslandBridge.Order(IslandBridge.Load()).ToList();
        var i = list.IndexOf(id);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= list.Count) return;
        (list[i], list[j]) = (list[j], list[i]);
        IslandBridge.Set("Order", new JsonArray(list.Select(x => (JsonNode)x!).ToArray()));
        Build();
    }

    /// <summary>预览里的一块组件：字体、层级和真看板一致，数据是示例值。</summary>
    private Control PreviewBlock(string id, double scale)
    {
        var white = StpTheme.Brush(Color.Parse("#FFFFFFFF"));
        switch (id)
        {
            case "clock":
            {
                var block = new StackPanel();
                block.Children.Add(new TextBlock
                {
                    Text = "08:45",
                    FontSize = 26 * scale,
                    FontWeight = FontWeight.SemiBold,
                    FontFamily = Ui.TextFont,
                    Foreground = white
                });
                block.Children.Add(new TextBlock
                {
                    Text = "12月31日 周四",
                    FontSize = 11 * scale,
                    FontFamily = Ui.TextFont,
                    Opacity = 0.75,
                    Foreground = white,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                return block;
            }
            case "weather":
            {
                var block = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 * scale };
                block.Children.Add(new TextBlock
                {
                    Text = "\uE708",
                    FontFamily = Ui.GlyphFont,
                    FontSize = 22 * scale,
                    Foreground = StpTheme.Brush(Color.Parse("#FFE9B44C")),
                    VerticalAlignment = VerticalAlignment.Center
                });
                block.Children.Add(new TextBlock
                {
                    Text = "26° 多云  18~27°",
                    FontSize = 13 * scale,
                    FontFamily = Ui.TextFont,
                    Foreground = white,
                    VerticalAlignment = VerticalAlignment.Center
                });
                return block;
            }
            default:
            {
                var block = new StackPanel();
                block.Children.Add(new TextBlock
                {
                    Text = "第 3 节 · 数学",
                    FontSize = 13 * scale,
                    FontWeight = FontWeight.SemiBold,
                    FontFamily = Ui.TextFont,
                    Foreground = white
                });
                block.Children.Add(new TextBlock
                {
                    Text = "09:55 开始",
                    FontSize = 11 * scale,
                    FontFamily = Ui.TextFont,
                    Opacity = 0.72,
                    Foreground = white
                });
                return block;
            }
        }
    }

    private static Control PreviewDivider(double height) => new Border
    {
        Width = 1,
        Height = height,
        Background = StpTheme.Brush(Color.Parse("#33FFFFFF")),
        VerticalAlignment = VerticalAlignment.Center
    };

    // ---------------- 窗口 ----------------

    private Control PageWindow()
    {
        var panel = Page("窗口", "悬浮主栏的尺寸与位置，改完当场生效。");

        Group("主栏");
        panel.Children.Add(Row("主栏缩放",
            "0.8 – 1.3，连续可调，主栏按钮和圆角一起缩放。",
            Slider(0.8, 1.3, _cfg.Scale, v =>
            {
                _cfg.Scale = Math.Round(v, 2);
                _cfg.Save();
                App.Capsule?.RefreshLayout();
            })));

        panel.Children.Add(Row("启动时展开收纳栏",
            "关掉就只有圆球，点一下才展开工具。",
            Toggle(_cfg.Expanded, on =>
            {
                _cfg.Expanded = on;
                _cfg.Save();
                App.Capsule?.SetExpanded(on);
            })));

        panel.Children.Add(Row("重置主栏位置",
            "主栏被拖到屏幕外或找不到时，放回右侧靠上。",
            TextButton("重置", () =>
            {
                App.Capsule?.ResetCapsulePosition();
                App.Capsule?.ShowToast("主栏已回到默认位置");
            })));

        return panel;
    }

    // ---------------- 高级 ----------------

    private Control PageAdvanced()
    {
        var panel = Page("高级", "排障用：配置、日志、诊断信息都在这儿。");

        Group("板书");
        panel.Children.Add(Row("退出批注时清空板书",
            "清空后可用主栏「超级恢复」找回。",
            Toggle(_cfg.RestoreBoard, on =>
            {
                _cfg.RestoreBoard = on;
                _cfg.Save();
            })));

        Group("PPT 兼容");
        foreach (var check in PptEnv.Scan())
            panel.Children.Add(Row(check.Name, check.Detail, PptChip(check.State)));

        panel.Children.Add(Row("Office 非要管理员才能开",
            "清掉 AppCompatFlags 里三个 exe 的 RUNASADMIN。",
            TextButton("清除", async () =>
            {
                var layers = PptEnv.LayerEntries();
                if (layers.Count == 0) { App.Capsule?.ShowToast("没有需要清理的标志"); return; }
                var user = layers.Count(x => x.Hive == "HKCU");
                var machine = layers.Count(x => x.Hive == "HKLM");
                var ok = await StpDialog.Confirm(this, "清除管理员运行标志",
                    $"将删除 {layers.Count} 条 RUNASADMIN（当前用户 {user} 条、本机 {machine} 条，本机那几条会弹一次 UAC）。",
                    "清除", "取消");
                if (!ok) return;
                var removed = PptEnv.RemoveUserLayers();
                if (machine > 0) PptEnv.FixMachineLayersElevated();
                App.Capsule?.ShowToast($"已清除 {removed} 条，重启 Office 后生效");
                Build();
            })));

        panel.Children.Add(Row("PPT 里的 Flash 黑框",
            "新版 Office 默认不放行 Flash，按教程装 Flash 再合并 .reg。",
            TextButton("教程", () => OpenUrl("https://www.inkeys.top/tutorial/ppt-flash.html"))));

        panel.Children.Add(Row("PPT 里的视频会卡",
            "老机器放高帧率视频必卡，用它原地压一遍，版式不变。",
            TextButton("获取", () => OpenUrl("https://github.com/Alan-CRL/PptxVideoProcessing"))));

        panel.Children.Add(Row("点了放映却毫无反应",
            "COM 注册被写坏的彻底修法：卸干净，先装 Office 再装 WPS。",
            TextButton("教程", () => OpenUrl("https://www.inkeys.top/tutorial/ppt-com.html"))));

        Group("本机文件");
        panel.Children.Add(Row("配置文件", AppPaths.ConfigFile, TextButton("打开目录", () => OpenFolder(AppPaths.Config))));

        panel.Children.Add(Row("日志",
            "出问题先看这里，每次启动一个 app-YYYYMMDD.log。",
            TextButton("打开最新日志", () =>
            {
                var file = LatestLog();
                if (file is null) { App.Capsule?.ShowToast("还没有日志文件"); return; }
                OpenUrl(file);
            })));

        panel.Children.Add(Row("导出配置到桌面",
            "把当前 app.json 复制一份到桌面，方便备份或贴给别人排查。",
            TextButton("导出", () =>
            {
                try
                {
                    var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    var target = Path.Combine(desktop, $"SmartTeachPen-配置-{DateTime.Now:yyyyMMdd-HHmm}.json");
                    File.Copy(AppPaths.ConfigFile, target, overwrite: true);
                    App.Capsule?.ShowToast("配置已导出到桌面");
                }
                catch (Exception ex)
                {
                    Log.Error("导出配置失败", ex);
                    App.Capsule?.ShowToast("导出失败，看日志");
                }
            })));

        panel.Children.Add(Row("重置全部设置",
            "恢复出厂配置，插件与名单不受影响。",
            TextButton("重置", async () =>
            {
                var ok = await StpDialog.Confirm(this, "重置全部设置",
                    "主题、笔迹、天气、TTS 参数回到默认，插件、主题包、截图、名单都不动。重启后完全生效。",
                    "重置", "取消");
                if (!ok) return;
                try
                {
                    var fresh = new AppSettings { OobeDone = true };
                    fresh.Save();
                    _cfg.Dark = fresh.Dark;
                    _cfg.Accent = fresh.Accent;
                    _cfg.Scale = fresh.Scale;
                    App.ApplyTheme();
                    App.Capsule?.RefreshLayout();
                    App.Capsule?.ShowToast("已恢复默认设置，建议重启");
                    Build();
                }
                catch (Exception ex)
                {
                    Log.Error("重置设置失败", ex);
                    App.Capsule?.ShowToast("重置失败，看日志");
                }
            })));

        var diag = string.Join(Environment.NewLine,
            $"版本      v{App.Version}",
            $"通道      Avalonia 12 · .NET 10",
            $"插件      {App.Plugins.Plugins.Count} 个（已加载 {App.Plugins.Plugins.Count(p => p.Loaded)}）",
            $"数据目录  {AppPaths.Root}",
            $"日志目录  {AppPaths.Logs}",
            $"内存      {GC.GetTotalMemory(false) / 1024 / 1024} MB",
            $"PPT 环境  {PptEnv.Summary()}",
            $"系统      {Environment.OSVersion.VersionString}");

        Group("诊断");
        panel.Children.Add(Row("诊断信息",
            "反馈问题时贴这段就够了。",
            BuildDiagPanel(diag)));

        return panel;
    }

    private Control BuildDiagPanel(string diag)
    {
        var export = TextButton("导出到桌面", () =>
        {
            try
            {
                var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var path = Path.Combine(desktop, $"SmartTeachPen-诊断-{DateTime.Now:yyyyMMdd-HHmm}.txt");
                File.WriteAllText(path, diag);
                OpenUrl(path);
                App.Capsule?.ShowToast("诊断信息已导出到桌面");
            }
            catch (Exception ex)
            {
                Log.Error("导出诊断信息失败", ex);
                App.Capsule?.ShowToast("导出失败，看日志");
            }
        });
        export.HorizontalAlignment = HorizontalAlignment.Left;

        return new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBox
                {
                    Text = diag,
                    IsReadOnly = true,
                    AcceptsReturn = true,
                    FontSize = 11.5,
                    Width = 340,
                    Height = 132,
                    TextWrapping = TextWrapping.NoWrap
                },
                export
            }
        };
    }

    private static string? LatestLog()
    {
        try
        {
            if (!Directory.Exists(AppPaths.Logs)) return null;
            return Directory.GetFiles(AppPaths.Logs, "*.log")
                .OrderByDescending(File.GetLastWriteTime)
                .FirstOrDefault();
        }
        catch { return null; }
    }


    // ---------------- 外观：配色 + 笔迹手感 ----------------

    private Control PageAppearance()
    {
        var panel = Page("外观", "配色只换色不改布局，笔迹参数改完下一笔就按新参数走。");

        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        foreach (var hex in StpTheme.AccentPresets)
        {
            var color = StpTheme.Parse(hex, Color.Parse("#4C8DFF"));
            var dot = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(17),
                Background = StpTheme.Brush(color),
                BorderThickness = new Thickness(_cfg.Accent.Equals(hex, StringComparison.OrdinalIgnoreCase) ? 3 : 0),
                BorderBrush = StpTheme.Brush(P.Text),
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            dot.PointerReleased += (_, _) =>
            {
                _cfg.Accent = hex;
                _cfg.Save();
                App.ApplyTheme();
            };
            swatches.Children.Add(dot);
        }

        // 自定义：显示当前色（若不在预设里就是这个色），点开色格 + HEX 取色
        var custom = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(17),
            Background = StpTheme.Brush(StpTheme.Parse(_cfg.Accent, Color.Parse("#4C8DFF"))),
            BorderThickness = new Thickness(2),
            BorderBrush = StpTheme.Brush(StpTheme.WithAlpha(P.Text, 0x33)),
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        ToolTip.SetTip(custom, "自定义颜色…（当前 " + _cfg.Accent + "）");
        custom.PointerReleased += async (_, _) =>
        {
            var hex = await AccentPicker.Pick(this, _cfg.Accent);
            if (hex is null) return;
            _cfg.Accent = hex;
            _cfg.Save();
            App.ApplyTheme();
            Build();
        };
        swatches.Children.Add(custom);

        Group("配色");
        panel.Children.Add(Row("主题色", "主栏高亮、设置页强调色都跟着它。", swatches));
        panel.Children.Add(Row("明暗",
            "深色适合暗光环境和投影，浅色适合白天。",
            Toggle(_cfg.Dark, on =>
            {
                _cfg.Dark = on;
                _cfg.Save();
                App.ApplyTheme();
            })));

        // ---- 笔迹手感（原「批注」页并到这里）----
        var colors = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var hex in new[] { "#FFFF3B30", "#FFFF9500", "#FFFFCC00", "#FF34C759", "#FF0A84FF", "#FFBF5AF2", "#FFFFFFFF", "#FF1B1B1F" })
        {
            var dot = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Background = StpTheme.Brush(StpTheme.Parse(hex, Colors.Red)),
                BorderThickness = new Thickness(_cfg.PenColor.Equals(hex, StringComparison.OrdinalIgnoreCase) ? 3 : 0),
                BorderBrush = StpTheme.Brush(P.Text),
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            dot.PointerReleased += (_, _) =>
            {
                _cfg.PenColor = hex;
                _cfg.Save();
                Build();
            };
            colors.Children.Add(dot);
        }
        Group("笔迹与橡皮");
        panel.Children.Add(Row("笔迹颜色", "深色课件用白色更清楚。", colors, "\uE70F"));

        panel.Children.Add(Row("笔宽",
            "1 – 16，压感开启时实际粗细再按压力缩放。",
            Slider(1, 16, _cfg.PenWidth, v =>
            {
                _cfg.PenWidth = Math.Round(v, 1);
                _cfg.Save();
            })));

        panel.Children.Add(Row("压感变宽",
            "触摸笔按压力改变线宽；鼠标没有压力值，按满宽画。",
            Toggle(_cfg.Pressure, on => { _cfg.Pressure = on; _cfg.Save(); })));

        panel.Children.Add(Row("笔画平滑",
            "把手抖的锯齿抹掉，代价是笔迹略微跟手延迟。",
            Toggle(_cfg.PenSmooth, on => { _cfg.PenSmooth = on; _cfg.Save(); })));

        panel.Children.Add(Row("橡皮大小（面积擦半径）",
            "8 – 120，圆形面积擦，擦掉落在圆里的一段。",
            Slider(8, 120, _cfg.EraserRadius, v =>
            {
                _cfg.EraserRadius = Math.Round(v);
                _cfg.Save();
            })));

        Group("面积手掌擦");
        panel.Children.Add(Row("手掌擦",
            "手掌压在屏上就擦掉手掌盖住的那一块，不用先切橡皮；单指触控照常画。",
            Toggle(App.Palm.Enabled, on => { App.Palm.Enabled = on; App.Palm.Save(); })));

        var palmBtn = new Button
        {
            Content = "描手掌",
            Padding = new Thickness(14, 5, 14, 5),
            FontSize = 12,
            CornerRadius = new CornerRadius(6),
            Background = StpTheme.Brush(Color.Parse("#FFFFFF")),
            Foreground = StpTheme.Brush(P.Text),
            BorderBrush = StpTheme.Brush(Color.Parse("#E3E3DF")),
            BorderThickness = new Thickness(1)
        };
        palmBtn.Click += (_, _) => new PalmCalibWindow().ShowDialog(this).ContinueWith(_ => Build());

        panel.Children.Add(Row("手掌面积",
            App.Palm.CalibratedAt is { } t
                ? $"{App.Palm.AreaCm2:0} cm²（{t} 描过），判定阈值 {PalmDetector.ThresholdMm(App.Palm):0} mm。"
                : $"{App.Palm.AreaCm2:0} cm²（还没描过，按成人均值算），判定阈值 {PalmDetector.ThresholdMm(App.Palm):0} mm。",
            palmBtn));

        panel.Children.Add(Row("屏幕物理尺寸",
            $"{(int)ScreenMm.WidthMm}×{(int)ScreenMm.HeightMm} mm，{App.PalmMmPerPx:0.0000} mm/px"
            + (ScreenMm.FromEdid ? "（读自 EDID）" : "（EDID 读不到，按系统估算值算，手掌擦可能偏松或偏紧）"),
            new Border { Width = 0, Height = 0 }));

        panel.Children.Add(Row("尺规吸附距离",
            "笔离直尺边多近就吸附成直线，默认 14。",
            Slider(4, 40, _cfg.RulerSnap, v =>
            {
                _cfg.RulerSnap = Math.Round(v);
                _cfg.Save();
            })));

        return panel;
    }

    private Control PagePlugins()
    {
        var panel = Page("插件", $"插件装在 data\\plugins\\ 下，每个插件一个目录：manifest.json + 主 dll。接口版本 {StpApi.Version}。");
        var list = new StackPanel { Spacing = 8 };

        if (App.Plugins.Plugins.Count == 0)
        {
            list.Children.Add(Ui.Label("还没装插件。把插件目录（含 manifest.json）丢进 data\\plugins\\ 后重启主程序即可。",
                12, StpTheme.Brush(P.TextMuted)));
        }

        foreach (var plugin in App.Plugins.Plugins)
        {
            var status = plugin.Loaded ? "已加载" : $"加载失败：{plugin.Error}";
            var row = new StackPanel { Spacing = 3 };
            row.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    Ui.Label(plugin.Manifest.Name, 13, StpTheme.Brush(P.Text), FontWeight.SemiBold),
                    Ui.Label($"v{plugin.Manifest.Version}", 11, StpTheme.Brush(P.TextMuted)),
                    new Border
                    {
                        CornerRadius = new CornerRadius(6),
                        Background = StpTheme.Brush(plugin.Loaded ? P.AccentSoft : StpTheme.WithAlpha(Color.Parse("#FF3B30"), 0x33)),
                        Padding = new Thickness(6, 1),
                        Child = Ui.Label(status, 11, StpTheme.Brush(plugin.Loaded ? P.Accent : Color.Parse("#E53935")))
                    }
                }
            });
            if (!string.IsNullOrWhiteSpace(plugin.Manifest.Description))
                row.Children.Add(Ui.Label(plugin.Manifest.Description, 12, StpTheme.Brush(P.TextMuted)));
            list.Children.Add(Ui.Card(row, 12, P, 12));
        }

        panel.Children.Add(list);

        // 这一页只做「装 / 卸 / 看状态」的管理；插件自己的设置页在导航里各自那块插件菜单下面，
        // 不在这里开，否则一个插件的东西会散落在「插件」页里
        Group("插件包");
        panel.Children.Add(Row("导入插件包（.stpspi）", "选一个插件安装包，导入后立即重载。",
            TextButton("导入", () => App.PickFileAsync("stpspi", "选择插件安装包（.stpspi）", path =>
            {
                if (string.IsNullOrEmpty(path)) return;
                var message = App.Plugins.InstallPackage(path);
                Log.Info($"导入插件包：{message}");
                App.Capsule?.ShowToast(message);
                Build();
            }))));

        panel.Children.Add(Row("重新载入插件", "改完插件目录不用重启主程序，这里重载一遍。",
            TextButton("重载", () =>
            {
                App.Plugins.LoadAll();
                App.Capsule?.RefreshLayout();
                Build();
                App.Capsule?.ShowToast($"已重载：{App.Plugins.Plugins.Count(p => p.Loaded)} 个插件正常");
            })));

        Group("插件目录");
        panel.Children.Add(Row("插件目录", AppPaths.Plugins, TextButton("打开", () =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppPaths.Plugins) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error("打开插件目录失败", ex); }
        })));

        return panel;
    }

    private Control PageThemes()
    {
        var panel = Page("主题", "主题包扩展名 .stptm，放 data\\themes\\ 或从设置导入（导入功能在阶段二接上）。");
        var files = Directory.Exists(AppPaths.Themes) ? Directory.GetFiles(AppPaths.Themes, "*.stptm") : Array.Empty<string>();

        if (files.Length == 0)
            panel.Children.Add(Ui.Label("data\\themes 里还没有主题包。", 12, StpTheme.Brush(P.TextMuted)));
        else
            foreach (var f in files)
            {
                var path = f;
                var inUse = string.Equals(_cfg.ThemePackPath, f, StringComparison.OrdinalIgnoreCase);
                var row = new Border
                {
                    CornerRadius = new CornerRadius(Fluent2.RadiusItem),
                    Padding = new Thickness(12, 9),
                    Background = StpTheme.Brush(inUse ? P.AccentSoft : P.SurfaceAlt),
                    Cursor = new Cursor(StandardCursorType.Hand),
                    Child = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 10,
                        Children =
                        {
                            Ui.Glyph("\uE790", 14, StpTheme.Brush(inUse ? P.Accent : P.Text)),
                            Ui.Label(Path.GetFileNameWithoutExtension(f), 12.5, StpTheme.Brush(inUse ? P.Accent : P.Text),
                                inUse ? FontWeight.SemiBold : FontWeight.Normal),
                            Ui.Label(inUse ? "使用中" : "点击套用", 11,
                                StpTheme.Brush(inUse ? P.Accent : P.TextMuted))
                        }
                    }
                };
                row.PointerReleased += (_, _) => ApplyPackFile(path);
                panel.Children.Add(row);
            }

        Group("主题包");
        panel.Children.Add(Row("导入主题包", "选一个 .stptm（JSON：name / accent / dark），导入即套用强调色。",
            TextButton("导入", async () =>
            {
                var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = "选择主题包",
                    AllowMultiple = false,
                    FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("STP 主题包") { Patterns = new[] { "*.stptm", "*.json" } } }
                });
                var path = files.FirstOrDefault()?.TryGetLocalPath();
                if (string.IsNullOrEmpty(path)) return;
                try
                {
                    Directory.CreateDirectory(AppPaths.Themes);
                    var dest = Path.Combine(AppPaths.Themes, Path.GetFileName(path));
                    if (!string.Equals(path, dest, StringComparison.OrdinalIgnoreCase))
                        File.Copy(path, dest, overwrite: true);
                    ApplyPackFile(dest);
                }
                catch (Exception ex)
                {
                    Log.Error("导入主题包失败", ex);
                    App.Capsule?.ShowToast("主题包格式不对");
                }
            })));

        panel.Children.Add(Row("打开主题目录", AppPaths.Themes, TextButton("打开", () =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppPaths.Themes) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error("打开主题目录失败", ex); }
        })));

        return panel;
    }

    /// <summary>套用一个 .stptm：读强调色 / 深浅 / 玻璃段，写进配置并立即重画。</summary>
    private void ApplyPackFile(string path)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            if (root.TryGetProperty("accent", out var accent) && accent.GetString() is { Length: > 0 } hex)
                _cfg.Accent = hex;
            if (root.TryGetProperty("dark", out var dark))
                _cfg.Dark = dark.ValueKind == System.Text.Json.JsonValueKind.True;
            _cfg.ThemePackPath = path;
            _cfg.Save();
            App.ApplyTheme();
            App.Capsule?.ShowToast($"已套用主题：{Path.GetFileNameWithoutExtension(path)}");
            Build();
        }
        catch (Exception ex)
        {
            Log.Error("套用主题包失败", ex);
            App.Capsule?.ShowToast("主题包格式不对");
        }
    }

    private Control PageAbout()
    {
        var panel = new StackPanel { Spacing = 12 };

        // ---- 大 logo + 软件名 + 版本 + 一排快捷链接（照 1.0 那版关于页的骨架）----
        var logo = new Border
        {
            Width = 78,
            Height = 78,
            CornerRadius = new CornerRadius(18),
            Background = StpTheme.Brush(P.AccentSoft),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new Image { Source = AppIcons.Mark, Width = 54, Height = 54, Stretch = Stretch.Uniform }
        };

        var names = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Ui.Label("SmartTeachPen for Windows", 24, StpTheme.Brush(P.Text), FontWeight.Bold));
        names.Children.Add(Ui.Label($"{App.VersionTag} {App.VersionName} · Avalonia 重写线", 12.5, StpTheme.Brush(P.Text)));

        var copy = new TextBlock
        {
            Text = "Copyright (c) 2026 HelloBang-Dev · GPL-3.0",
            FontSize = 11.5,
            FontFamily = Ui.TextFont,
            Foreground = StpTheme.Brush(P.TextMuted)
        };
        names.Children.Add(copy);

        var chips = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        chips.Children.Add(AboutChip("GitHub 仓库", () => OpenUrl("https://github.com/HelloBang-Dev/SmartTeachPen")));
        chips.Children.Add(AboutChip("问题反馈", () => OpenUrl("https://github.com/HelloBang-Dev/SmartTeachPen/issues")));
        chips.Children.Add(AboutChip("开源许可", ShowLicense, true));
        names.Children.Add(chips);

        var hero = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        hero.Children.Add(logo);
        hero.Children.Add(names);
        Grid.SetColumn(names, 1);
        names.Margin = new Thickness(16, 0, 0, 0);
        panel.Children.Add(hero);

        // ---- 关于本应用 ----
        panel.Children.Add(AboutSection("关于本应用"));
        panel.Children.Add(Wrap("SmartTeachPen 是一款面向教学大屏的屏幕批注工具：竖式胶囊主栏一点就展开，批注层写画都在最上面，" +
            "点名单、尺规、定格、穿透都收在主栏里；顶栏看板由 SmartTeachIsland 提供，可显示时钟、天气与课程表。" +
            "插件体系对标 ClassIsland，既能装 SmartTeachPen 原生插件（.stpspi），也能跑 ClassIsland 插件包（.cipx），不用另装 ClassIsland。"));

        // ---- 鸣谢 ----
        panel.Children.Add(AboutSection("鸣谢"));
        panel.Children.Add(Ui.Label("贡献人员", 13, StpTheme.Brush(P.Text), FontWeight.SemiBold));
        panel.Children.Add(Bullet("HelloBang-Dev", "设计、开发与维护。"));
        panel.Children.Add(Ui.Label("第三方组件与素材", 13, StpTheme.Brush(P.Text), FontWeight.SemiBold));
        panel.Children.Add(Bullet("HarmonyOS Sans", "界面字体，来自华为。", "https://developer.huawei.com/consumer/cn/"));
        panel.Children.Add(Bullet("Inkeys", "批注内核参考其公开实现（GPL-3.0），界面与交互由 SmartTeachPen 自行实现。", "https://www.inkeys.top/"));
        panel.Children.Add(Bullet("ClassIsland", "插件体系、设置页结构与提醒接口的参考实现（GPL-3.0）。", "https://github.com/ClassIsland/ClassIsland"));
        panel.Children.Add(Bullet("小米天气 API 文档", "天气字段与图标对照。", "https://zhuti.designer.xiaomi.com/docs/blog/weatherApi.html"));
        panel.Children.Add(Bullet("Avalonia · FluentAvaloniaUI", "UI 框架与控件库（MIT）。"));
        panel.Children.Add(Bullet("Fluent System Icons",
            "macOS / Linux 上使用的图标字形来源（MIT），已裁剪为仅含本程序用到的 68 个图标，" +
            "码位与 Windows 的 Segoe Fluent Icons 保持一致。",
            "https://github.com/microsoft/fluentui-system-icons"));

        panel.Children.Add(Ui.Label("SmartTeachPen 以 GPL-3.0 发布，可自由使用、修改与分发；分发衍生作品时请保留版权声明并同样开源。",
            11.5, StpTheme.Brush(P.TextMuted)));

        // ---- 主界面：STI 顶栏看板（CI 同款），直接摆在关于页里 ----
        panel.Children.Add(AboutSection("主界面"));
        panel.Children.Add(IslandPreview(panel));
        panel.Children.Add(Ui.Label("顶栏看板由 SmartTeachIsland 提供，时钟、天气、课程表都在这里改。", 11.5, StpTheme.Brush(P.TextMuted)));

        return panel;
    }

    /// <summary>
    /// 关于页里嵌一个看板预览：版式跟 STI 的 IslandBar 一致（圆角 14、半透明深底、时钟/日期 · 天气 · 课程表）。
    /// 不走插件进程，直接按同一套规则画，所以设置页里也能看见主界面长什么样。
    /// </summary>
    private Control IslandPreview(Panel host)
    {
        var clock = new TextBlock
        {
            FontSize = 26,
            FontWeight = FontWeight.SemiBold,
            FontFamily = Ui.TextFont,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var date = new TextBlock
        {
            FontSize = 11,
            Foreground = Brushes.White,
            Opacity = 0.75,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var clockBlock = new StackPanel { Spacing = 1, Children = { clock, date }, VerticalAlignment = VerticalAlignment.Center };

        var weatherGlyph = new TextBlock
        {
            Text = "\uE753",
            FontFamily = Ui.GlyphFont,
            FontSize = 22,
            Foreground = new SolidColorBrush(Color.Parse("#FFE9B44C")),
            VerticalAlignment = VerticalAlignment.Center
        };
        var weatherText = new TextBlock { FontSize = 13, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        var weatherBlock = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { weatherGlyph, weatherText }
        };

        var lesson = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
        var lessonSub = new TextBlock { FontSize = 11, Foreground = Brushes.White, Opacity = 0.72 };
        var lessonBlock = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { lesson, lessonSub } };

        Border Divider() => new()
        {
            Width = 1,
            Height = 22,
            Background = new SolidColorBrush(Color.Parse("#33FFFFFF")),
            VerticalAlignment = VerticalAlignment.Center
        };

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { clockBlock, Divider(), weatherBlock, Divider(), lessonBlock }
        };

        var shell = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.Parse("#B0121216")),
            Padding = new Thickness(18, 7),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = row
        };

        void Refresh()
        {
            var now = DateTime.Now;
            clock.Text = now.ToString("HH:mm");
            date.Text = now.ToString("M 月 d 日 dddd");

            var w = WeatherService.Latest;
            if (w is null)
            {
                weatherText.Text = "天气未更新";
            }
            else
            {
                weatherText.Text = $"{w.Text} {w.Temp:0}°C";
                weatherGlyph.Foreground = new SolidColorBrush(Color.Parse("#FFE9B44C"));
            }

            var (name, span) = NextLesson(now);
            lesson.Text = name;
            lessonSub.Text = span;
        }

        Refresh();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Refresh();
        void Start() => timer.Start();
        void Stop() => timer.Stop();

        // 设置窗关掉就把定时器停掉，别留个每秒空转的
        if (host is Control c)
        {
            c.AttachedToVisualTree += (_, _) => Start();
            c.DetachedFromVisualTree += (_, _) => Stop();
        }

        return new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            BorderBrush = StpTheme.Brush(P.Border),
            Padding = new Thickness(16, 14),
            Background = StpTheme.Brush(P.SurfaceAlt),
            Child = shell
        };
    }

    /// <summary>按 island.json 里今天这一天的课表，算出当前/下一节。</summary>
    private static (string Name, string Span) NextLesson(DateTime now)
    {
        try
        {
            var path = Path.Combine(AppPaths.Data, "island.json");
            if (!File.Exists(path)) return ("暂无课表", "");

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            if (!root.TryGetProperty("Periods", out var periods)) return ("暂无课表", "");

            var names = new List<(string Name, string Start, string End)>();
            foreach (var p in periods.EnumerateArray())
            {
                names.Add((p.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "",
                           p.TryGetProperty("Start", out var s) ? s.GetString() ?? "" : "",
                           p.TryGetProperty("End", out var e) ? e.GetString() ?? "" : ""));
            }

            var first = root.TryGetProperty("FirstDayOfWeek", out var fd) ? fd.GetInt32() : 1;
            var dayIndex = ((int)now.DayOfWeek - first + 7) % 7;
            var subjects = new List<string>();
            if (root.TryGetProperty("Subjects", out var subs) && subs.GetArrayLength() > dayIndex)
            {
                foreach (var s in subs[dayIndex].EnumerateArray()) subjects.Add(s.GetString() ?? "");
            }

            for (var i = 0; i < names.Count; i++)
            {
                var p = names[i];
                if (!TimeSpan.TryParse(p.End, out var end)) continue;
                if (now.TimeOfDay < end)
                {
                    var subject = i < subjects.Count && subjects[i].Length > 0 ? subjects[i] : "第 " + (i + 1) + " 节";
                    return (subject, $"{p.Start} - {p.End}");
                }
            }
            return ("今天课已上完", "");
        }
        catch
        {
            return ("暂无课表", "");
        }
    }

    private TextBlock AboutSection(string text) => new()
    {
        Text = text,
        FontSize = 15,
        FontWeight = FontWeight.SemiBold,
        FontFamily = Ui.TextFont,
        Foreground = StpTheme.Brush(P.Text),
        Margin = new Thickness(0, 8, 0, 0)
    };

    private TextBlock Wrap(string text) => new()
    {
        Text = text,
        FontSize = 12.5,
        FontFamily = Ui.TextFont,
        Foreground = StpTheme.Brush(P.Text),
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 21
    };

    /// <summary>关于页头那排小胶囊：默认用主题色，强调项（开源许可）用图标青色。</summary>
    private Control AboutChip(string text, Action click, bool link = false)
    {
        var ink = link ? P.Link : P.Accent;
        var border = new Border
        {
            CornerRadius = new CornerRadius(9),
            Background = StpTheme.Brush(StpTheme.WithAlpha(ink, P.Dark ? (byte)0x2E : (byte)0x1F)),
            Padding = new Thickness(11, 5),
            Margin = new Thickness(0, 0, 6, 0),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = Ui.Label(text, 12, StpTheme.Brush(ink), FontWeight.SemiBold)
        };
        border.PointerReleased += (_, _) => click();
        return border;
    }

    /// <summary>鸣谢里的圆点条目：主名称 + 说明，可带一个网址。</summary>
    private Control Bullet(string name, string desc, string? url = null)
    {
        var dot = new Border
        {
            Width = 5,
            Height = 5,
            CornerRadius = new CornerRadius(3),
            Background = StpTheme.Brush(P.TextMuted),
            Margin = new Thickness(6, 8, 10, 0),
            VerticalAlignment = VerticalAlignment.Top
        };

        var text = new WrapPanel { Orientation = Orientation.Horizontal };
        text.Children.Add(Ui.Label(name, 12.5, StpTheme.Brush(P.Text), FontWeight.SemiBold));
        text.Children.Add(Ui.Label("  " + desc, 12, StpTheme.Brush(P.TextMuted)));
        if (!string.IsNullOrEmpty(url))
        {
            var link = new HyperlinkButton
            {
                Content = "查看",
                FontSize = 11.5,
                Padding = new Thickness(6, 0),
                Foreground = StpTheme.Brush(P.Link),
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            link.Click += (_, _) => OpenUrl(url!);
            text.Children.Add(link);
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dot);
        row.Children.Add(text);
        return row;
    }

    /// <summary>开源许可：离线说明，不联网也能看。</summary>
    private void ShowLicense()
    {
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(Wrap("SmartTeachPen 以 GNU General Public License v3.0 发布（GPL-3.0）。"));
        body.Children.Add(Wrap("要点：可以自由运行、学习、修改与再分发本软件；分发修改后的版本时，必须同样以 GPL-3.0 开放源代码，并保留原始版权声明与免责声明；" +
            "本软件不提供任何担保。完整条款以仓库里的 LICENSE 文件为准。"));
        body.Children.Add(Wrap("仓库：https://github.com/HelloBang-Dev/SmartTeachPen"));
        _ = StpDialog.Info(this, "开源许可", body, "我知道了");
    }


    // ---------------- 提醒（STP 统一提醒接口，版式对齐 ClassIsland） ----------------

    /// <summary>提供方列表的筛选：0 全部 / 1 只看启用 / 2 只看停用。</summary>
    private int _remFilter;
    /// <summary>提醒页内容宽度：窗口 980 − 导航 206 − 两侧留白 48，跟 CI 的左侧设置栏同一个宽度感。</summary>
    private const double ReminderPageWidth = 688;
    private string? _remDragId;
    private bool _remDragging;
    private Point _remDragStart;
    private Border? _remGhost;
    private Border? _remMark;
    /// <summary>提醒页右侧正在看哪一位提供方的设置。</summary>
    private string _remProvider = "";
    /// <summary>启动调试用的 STP_REMINDER_PROVIDER 只认一次，免得「返回」被它一直顶回去。</summary>
    private static bool _remPresetDone;

    private Control PageReminder()
    {
        // 点进某位提供方，就整页换成它的设置页（CI 就是这么进去的，返回再回列表）
        // 调试用：STP_REMINDER_PROVIDER=lesson 只在启动后第一次建这一页时生效，
        // 之后点「返回」不能再被它顶回来（否则返回按钮看着像点不动）
        if (!_remPresetDone)
        {
            _remPresetDone = true;
            var preset = Environment.GetEnvironmentVariable("STP_REMINDER_PROVIDER");
            if (!string.IsNullOrWhiteSpace(preset) && Reminders.Instance.Providers.Any(x => x.Id == preset))
                _remProvider = preset!;
        }
        if (!string.IsNullOrEmpty(_remProvider) && Reminders.Instance.Providers.Any(x => x.Id == _remProvider))
            return BuildProviderPage(_remProvider);

        var panel = new StackPanel { Spacing = 0, Width = ReminderPageWidth, HorizontalAlignment = HorizontalAlignment.Left };
        _pagePanel = panel;
        _sink = null;

        panel.Children.Add(Ui.Label("提醒", 28, StpTheme.Brush(P.Text), FontWeight.Bold));
        panel.Children.Add(new Border { Height = 10, Background = Brushes.Transparent });
        panel.Children.Add(RemEnableCard());
        panel.Children.Add(new Border { Height = 16, Background = Brushes.Transparent });

        var providerTab = new RemTab("提醒提供方");
        var advTab = new RemTab("高级设置");
        var tabs = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 18,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        tabs.Children.Add(providerTab.Host);
        tabs.Children.Add(advTab.Host);

        var icons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center
        };
        icons.Children.Add(RemIconButton("\uE768", "试一条提醒", () => Reminders.Instance.Test()));
        icons.Children.Add(RemIconButton("\uE71C", "筛选提供方（全部 / 只看启用 / 只看停用）", CycleReminderFilter));
        icons.Children.Add(RemIconButton("\uE713", "全部启用 / 全部停用", ToggleAllProviders));
        icons.Children.Add(RemIconButton("\uE74A", "恢复默认顺序", ResetProviderOrder));

        var tabRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(0, 0, 0, 10)
        };
        tabRow.Children.Add(tabs);
        Grid.SetColumn(icons, 1);
        tabRow.Children.Add(icons);
        panel.Children.Add(tabRow);

        var body = new Border();
        panel.Children.Add(body);

        providerTab.OnClick = () =>
        {
            body.Child = BuildProviderBoard();
            providerTab.SetActive(true);
            advTab.SetActive(false);
        };
        advTab.OnClick = () =>
        {
            body.Child = BuildAdvancedBoard();
            providerTab.SetActive(false);
            advTab.SetActive(true);
        };
        providerTab.OnClick();
        // 调试用：STP_REMINDER_TAB=adv 直接落在「高级设置」那一档（截图核对用）
        if (string.Equals(Environment.GetEnvironmentVariable("STP_REMINDER_TAB"), "adv", StringComparison.OrdinalIgnoreCase))
            advTab.OnClick?.Invoke();
        return panel;
    }

    private void CycleReminderFilter()
    {
        _remFilter = (_remFilter + 1) % 3;
        App.Capsule?.ShowToast(_remFilter switch { 1 => "只看已启用的提供方", 2 => "只看已停用的提供方", _ => "显示全部提供方" });
        if (_body.Content is Control) GoToPage("reminder");
    }

    private void ToggleAllProviders()
    {
        var all = Reminders.Instance.Providers.ToList();
        var everyOn = all.All(p => Reminders.Instance.IsOnDirect(p.Id));
        Reminders.Instance.SetAllOn(!everyOn);
        GoToPage("reminder");
    }

    private void ResetProviderOrder()
    {
        Reminders.Instance.ResetOrder();
        GoToPage("reminder");
    }

    private Control RemEnableCard()
    {
        var cfg = Reminders.Instance.Settings;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(RemGlyph("\uE7ED", 22));

        var text = new StackPanel { Spacing = 3, Margin = new Thickness(14, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Label("启用提醒", 14.5, StpTheme.Brush(P.Text), FontWeight.SemiBold));
        text.Children.Add(RemWrap("启用提醒后，将会在对重要事件发出醒目提醒。拖动提醒提供方以调整对应类型提醒的优先级。",
            11.5, P.TextMuted, 420));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var sw = RemSwitch(cfg.Enabled, v => Reminders.Instance.Set(c => c.Enabled = v));
        Grid.SetColumn(sw, 2);
        grid.Children.Add(sw);

        return RemCard(grid, new Thickness(16, 14, 16, 14));
    }

    /// <summary>提醒提供方：左边一条列表（可拖动排序），右边预览区空态，跟 CI 一模一样。</summary>
    private Control BuildProviderBoard()
    {
        var rows = new StackPanel { Spacing = 4 };
        var layer = new Canvas { IsHitTestVisible = false };
        var host = new Grid();
        host.Children.Add(rows);
        host.Children.Add(layer);

        var list = new List<(Border Row, string Id)>();

        var first = Reminders.Instance.Providers.FirstOrDefault();

        void Render()
        {
            rows.Children.Clear();
            list.Clear();
            foreach (var p in Reminders.Instance.Providers)
            {
                var on = Reminders.Instance.IsOnDirect(p.Id);
                if (_remFilter == 1 && !on) continue;
                if (_remFilter == 2 && on) continue;

                var (card, zone) = RemProviderRow(p.Id, p.Glyph, p.Title, p.Description, on);
                rows.Children.Add(card);
                list.Add((card, p.Id));
                HookReminderDrag(zone, p.Id, rows, layer, list, Render, () =>
                {
                    // 点一下（没拖动）= 进这一位提供方的设置页
                    _remProvider = p.Id;
                    GoToPage("reminder");
                });
            }
        }

        Render();

        var left = new StackPanel { Spacing = 8 };
        left.Children.Add(host);

        var board = new Grid { ColumnDefinitions = new ColumnDefinitions("470,16,*") };
        board.Children.Add(left);
        Grid.SetColumn(left, 0);
        var empty = BuildPreviewEmpty();
        board.Children.Add(empty);
        Grid.SetColumn(empty, 2);
        return board;
    }

    /// <summary>提供方设置页：返回 + 名字 + 「基本设置 / 高级设置」，内容由提供方自己给。</summary>
    private Control BuildProviderPage(string id)
    {
        var p = Reminders.Instance.Providers.FirstOrDefault(x => x.Id == id);
        if (p is null) return BuildProviderDetail(id);

        var panel = new StackPanel { Spacing = 0, Width = ReminderPageWidth, HorizontalAlignment = HorizontalAlignment.Left };

        var back = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(0, 2, 14, 10),
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    Ui.Glyph("\uE72B", 12, StpTheme.Brush(P.TextMuted)),
                    Ui.Label("返回", 12.5, StpTheme.Brush(P.TextMuted))
                }
            }
        };
        // 平铺的点按区：只挂在文字上太小，触屏上不好点
        back.PointerReleased += (_, _) =>
        {
            _remProvider = "";
            GoToPage("reminder");
        };
        panel.Children.Add(back);

        var content = BuildProviderDetail(id);
        content.Margin = new Thickness(0);
        panel.Children.Add(content);
        return panel;
    }

    /// <summary>
    /// 一位提供方的设置页（CI 版式）：上面是提供方名字，下面是「基本设置 / 高级设置」两档，
    /// 内容由提供方自己给：插件在 StpReminderProvider.BasicSettings 里挂自己的界面。
    /// </summary>
    private Control BuildProviderDetail(string? id)
    {
        var p = Reminders.Instance.Providers.FirstOrDefault(x => x.Id == id);
        if (p is null) return BuildPreviewEmpty();

        Func<Control>? basic = p.Id switch
        {
            "stp.weather" => ReminderWeatherPage,
            _ => p.BasicSettings
        };
        var advanced = p.AdvancedSettings;
        if (basic is null && advanced is null) return BuildPreviewEmpty();

        var stack = new StackPanel { Spacing = 0 };
        stack.Children.Add(Ui.Label(p.Title, 20, StpTheme.Brush(P.Text), FontWeight.Bold));
        stack.Children.Add(new Border { Height = 16, Background = Brushes.Transparent });

        var host = new Border();
        var tabs = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 18,
            Margin = new Thickness(0, 0, 0, 12)
        };
        RemTab? basicTab = null, advTab = null;
        if (basic is not null) { basicTab = new RemTab("基本设置"); tabs.Children.Add(basicTab.Host); }
        if (advanced is not null) { advTab = new RemTab("高级设置"); tabs.Children.Add(advTab.Host); }
        stack.Children.Add(tabs);
        stack.Children.Add(host);

        void Pick(bool adv)
        {
            host.Child = SafeReminderPage(adv ? advanced : basic);
            basicTab?.SetActive(!adv);
            advTab?.SetActive(adv);
        }

        if (basicTab is not null) basicTab.OnClick = () => Pick(false);
        if (advTab is not null) advTab.OnClick = () => Pick(true);
        Pick(basic is null);

        return stack;
    }

    private Control SafeReminderPage(Func<Control>? factory)
    {
        if (factory is null) return BuildPreviewEmpty();
        try { return factory(); }
        catch (Exception ex)
        {
            Log.Error("提供方设置页打开失败", ex);
            return Ui.Label("这一页打不开了，看日志。", 12.5, StpTheme.Brush(P.TextMuted));
        }
    }

    /// <summary>天气预警提供方的基本设置：只用真实生效的三项，不摆空开关。</summary>
    private Control ReminderWeatherPage()
    {
        var stack = new StackPanel { Spacing = 0 };
        var cfg = _cfg;

        var enable = RemExpander("\uE9CA", "启用天气预报",
            "若启用天气预报，会在指定时间段显示今天和明后天两天的天气概况。",
            cfg.WeatherEnabled, v =>
            {
                cfg.WeatherEnabled = v;
                cfg.Save();
            }, out var body);

        body.Children.Add(RemField("城市", new TextBox
        {
            Text = cfg.WeatherCity,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxWidth = 400
        }));
        if (body.Children[^1] is StackPanel sp && sp.Children[1] is TextBox city)
            city.LostFocus += (_, _) =>
            {
                var v = (city.Text ?? "").Trim();
                if (v.Length == 0 || v == cfg.WeatherCity) return;
                cfg.WeatherCity = v;
                cfg.Save();
                _ = WeatherService.RefreshAsync(v);
            };

        body.Children.Add(RemField("刷新间隔（分钟）", RemSlider(5, 120, cfg.WeatherRefreshMinutes, v =>
        {
            cfg.WeatherRefreshMinutes = (int)Math.Round(v);
            cfg.Save();
        })));

        stack.Children.Add(enable);
        return stack;
    }

    private Control RemField(string label, Control field)
    {
        var stack = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 10) };
        stack.Children.Add(Ui.Label(label, 12.5, StpTheme.Brush(P.Text)));
        stack.Children.Add(field);
        return stack;
    }

    private Control BuildPreviewEmpty()
    {
        var box = new Avalonia.Controls.Shapes.Rectangle
        {
            Width = 56,
            Height = 56,
            Stroke = StpTheme.Brush(StpTheme.WithAlpha(P.TextMuted, 0x80)),
            StrokeThickness = 1.3,
            StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 3, 3 },
            RadiusX = 12,
            RadiusY = 12,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var stack = new StackPanel
        {
            Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 90, 0, 0)
        };
        stack.Children.Add(box);
        stack.Children.Add(Ui.Label("啥都没有", 12.5, StpTheme.Brush(P.TextMuted)));
        return stack;
    }

    private (Border Card, Border Zone) RemProviderRow(string id, string glyph, string title, string desc, bool on)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        grid.Children.Add(RemGlyph(glyph, 17));

        var text = new StackPanel { Spacing = 2, Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Label(title, 14, StpTheme.Brush(P.Text), FontWeight.SemiBold));
        text.Children.Add(RemWrap(desc, 11.5, P.TextMuted));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var sw = RemSwitch(on, v => Reminders.Instance.SetOn(id, v));
        Grid.SetColumn(sw, 2);
        grid.Children.Add(sw);

        // 拖动热区：盖住图标 + 文字两列（开关照常能点）
        var zone = new Border
        {
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.SizeAll)
        };
        Grid.SetColumn(zone, 0);
        Grid.SetColumnSpan(zone, 2);
        grid.Children.Add(zone);

        // 照 CI 的样子：提供方是扁平行，不套卡片，只有 hover 的时候才浮一层浅底
        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            Padding = new Thickness(10, 9),
            Child = grid
        };
        card.PointerEntered += (_, _) => { if (!_remDragging) card.Background = StpTheme.Brush(P.SurfaceHover); };
        card.PointerExited += (_, _) => card.Background = Brushes.Transparent;
        return (card, zone);
    }

    /// <summary>照 CI 的手感做拖动排序：拖动中显示一条胶囊拖影 + 一条插入线，松手落位。</summary>
    private void HookReminderDrag(Border zone, string id, StackPanel rows, Canvas layer,
        List<(Border Row, string Id)> list, Action rebuild, Action onSelect)
    {
        zone.PointerPressed += (_, e) =>
        {
            if (!Ui.IsPress(e, zone)) return;
            _remDragId = id;
            _remDragging = false;
            _remDragStart = e.GetPosition(rows);
            e.Pointer.Capture(zone);
            e.Handled = true;
        };

        zone.PointerMoved += (_, e) =>
        {
            if (_remDragId != id) return;
            var p = e.GetPosition(rows);
            if (!_remDragging)
            {
                if (Math.Abs(p.X - _remDragStart.X) + Math.Abs(p.Y - _remDragStart.Y) < 5) return;
                _remDragging = true;
                StartReminderGhost(layer, list, id);
            }
            MoveReminderGhost(layer, p);
            ShowReminderMark(layer, rows, list, p);
        };

        zone.PointerReleased += (_, e) =>
        {
            if (_remDragId != id) return;
            var p = e.GetPosition(rows);
            var wasDrag = _remDragging;
            var at = ReminderInsertIndex(rows, list, p);
            EndReminderGhost(layer, list);
            _remDragId = null;
            _remDragging = false;
            e.Pointer.Capture(null);
            if (!wasDrag) { onSelect(); return; }
            Reminders.Instance.MoveTo(id, at);
            rebuild();
        };

        zone.PointerCaptureLost += (_, _) =>
        {
            if (!_remDragging) { _remDragId = null; return; }
            EndReminderGhost(layer, list);
            _remDragId = null;
            _remDragging = false;
        };
    }

    private void StartReminderGhost(Canvas layer, List<(Border Row, string Id)> list, string id)
    {
        var p = Reminders.Instance.Providers.FirstOrDefault(x => x.Id == id);
        foreach (var (row, rid) in list)
            if (rid == id) row.Opacity = 0.35;

        var ghost = new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = StpTheme.Brush(P.AccentSoft),
            BorderBrush = StpTheme.Brush(StpTheme.WithAlpha(P.Accent, 0xC0)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 7),
            Opacity = 0.95,
            IsHitTestVisible = false,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    RemGlyph(p?.Glyph ?? "\uE7ED", 13),
                    Ui.Label(p?.Title ?? "提供方", 12.5, StpTheme.Brush(P.Text), FontWeight.SemiBold)
                }
            }
        };
        layer.Children.Add(ghost);
        _remGhost = ghost;

        var mark = new Border
        {
            Height = 2,
            Background = StpTheme.Brush(P.Accent),
            CornerRadius = new CornerRadius(1),
            IsHitTestVisible = false
        };
        layer.Children.Add(mark);
        _remMark = mark;
    }

    private void MoveReminderGhost(Canvas layer, Point p)
    {
        if (_remGhost is null) return;
        Canvas.SetLeft(_remGhost, Math.Max(0, p.X + 10));
        Canvas.SetTop(_remGhost, Math.Max(0, p.Y - 16));
    }

    private void ShowReminderMark(Canvas layer, StackPanel rows, List<(Border Row, string Id)> list, Point p)
    {
        if (_remMark is null) return;
        var at = ReminderInsertIndex(rows, list, p);
        var y = rows.Bounds.Height;
        if (at < list.Count)
            y = list[at].Row.TranslatePoint(new Point(0, 0), rows)?.Y ?? y;
        _remMark.Width = Math.Max(0, rows.Bounds.Width);
        Canvas.SetLeft(_remMark, 0);
        Canvas.SetTop(_remMark, Math.Max(0, y - 3));
    }

    private static int ReminderInsertIndex(StackPanel rows, List<(Border Row, string Id)> list, Point p)
    {
        for (var i = 0; i < list.Count; i++)
        {
            var row = list[i].Row;
            var mid = row.TranslatePoint(new Point(0, row.Bounds.Height / 2), rows)?.Y ?? 0;
            if (p.Y < mid) return i;
        }
        return list.Count;
    }

    private void EndReminderGhost(Canvas layer, List<(Border Row, string Id)> list)
    {
        if (_remGhost is not null) layer.Children.Remove(_remGhost);
        if (_remMark is not null) layer.Children.Remove(_remMark);
        _remGhost = null;
        _remMark = null;
        foreach (var (row, _) in list) row.Opacity = 1;
    }

    /// <summary>高级设置：四张可展开卡片，跟 CI 的高级设置页同序。</summary>
    private Control BuildAdvancedBoard()
    {
        var cfg = Reminders.Instance.Settings;
        var cards = new StackPanel { Spacing = 0 };

        // ① 语音
        var voiceCard = RemExpander("\uE8D2", "启用提醒语音", "在发出提醒时用语音播报提醒内容。",
            cfg.Voice, v => Reminders.Instance.Set(c => c.Voice = v), out var voiceBody);
        voiceBody.Children.Add(RemCheck("默认启用", cfg.VoiceDefault, v => Reminders.Instance.Set(c => c.VoiceDefault = v)));
        voiceBody.Children.Add(RemLabel("语音引擎"));
        var engines = new[] { "EdgeTTS", "系统 TTS" };
        voiceBody.Children.Add(RemCombo(engines, cfg.VoiceEngine == "sapi" ? 1 : 0, i =>
        {
            Reminders.Instance.Set(c =>
            {
                c.VoiceEngine = i == 1 ? "sapi" : "edge";
                c.VoiceName = "";
            });
            GoToPage("reminder");
        }));
        var engineKey = cfg.VoiceEngine == "sapi" ? "sapi" : "edge";
        voiceBody.Children.Add(RemLabel(engineKey == "edge" ? "EdgeTTS 说话人" : "系统语音"));
        var voices = Tts.Voices(engineKey);
        var voiceIndex = voices.IndexOf(cfg.VoiceName);
        voiceBody.Children.Add(RemCombo(voices.ToArray(), voiceIndex < 0 ? 0 : voiceIndex, i =>
        {
            Reminders.Instance.Set(c => c.VoiceName = i < voices.Count ? voices[i] : "");
            Reminders.Instance.SpeakText(string.IsNullOrWhiteSpace(cfg.VoiceTest) ? "测试一下声音" : cfg.VoiceTest);
        }));
        // 只有 EdgeTTS 需要这句提示，系统语音不适用，就不显示
        if (engineKey == "edge")
            voiceBody.Children.Add(RemWrap("注意：EdgeTTS需要联网工作，并且可能存在一定延迟。", 11, P.TextMuted));
        voiceBody.Children.Add(RemLabel("语音音量"));
        voiceBody.Children.Add(RemSlider(0, 100, cfg.VoiceVolume, v => Reminders.Instance.Set(c => c.VoiceVolume = Math.Round(v))));
        voiceBody.Children.Add(RemLabel("测试朗读文本"));
        var testBox = new TextBox { Text = cfg.VoiceTest, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        testBox.TextChanged += (_, _) => Reminders.Instance.Set(c => c.VoiceTest = testBox.Text ?? "");
        voiceBody.Children.Add(testBox);
        var tryRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 4, 0, 0) };
        tryRow.Children.Add(TextButton("测试语音", () =>
            Reminders.Instance.SpeakText(string.IsNullOrWhiteSpace(cfg.VoiceTest) ? "测试一下声音" : cfg.VoiceTest)));
        voiceBody.Children.Add(tryRow);
        cards.Children.Add(voiceCard);

        // ② 强调特效
        var fxCard = RemExpander("\uE8F1", "启用提醒强调特效", "启用后，发出提醒时会播放全屏强调特效。",
            cfg.Effect, v => Reminders.Instance.Set(c => c.Effect = v), out var fxBody);
        fxBody.Children.Add(RemCheck("默认启用", cfg.EffectDefault, v => Reminders.Instance.Set(c => c.EffectDefault = v)));
        fxBody.Children.Add(RemLabel("提醒特效渲染精度"));
        fxBody.Children.Add(RemSlider(0, 100, cfg.EffectQuality, v => Reminders.Instance.Set(c => c.EffectQuality = Math.Round(v))));
        fxBody.Children.Add(RemWrap("提醒特效渲染时的精度，使用较低的精度性能可以获得较好的性能。", 11, P.TextMuted));
        cards.Children.Add(fxCard);

        // ③ 音效
        var sndCard = RemExpander("\uE8D6", "启用提醒音效", "启用后，发出提醒时会播放音效。",
            cfg.Sound, v => Reminders.Instance.Set(c => c.Sound = v), out var sndBody);
        sndBody.Children.Add(RemCheck("默认启用", cfg.SoundDefault, v => Reminders.Instance.Set(c => c.SoundDefault = v)));
        sndBody.Children.Add(RemLabel("音效音量"));
        sndBody.Children.Add(RemSlider(0, 100, cfg.SoundVolume, v => Reminders.Instance.Set(c => c.SoundVolume = Math.Round(v))));
        sndBody.Children.Add(RemLabel("自定义音效"));
        var sndRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var sndBox = new TextBox
        {
            Text = cfg.SoundPath,
            Watermark = "（默认音效）",
            FontSize = 12,
            Width = 260
        };
        sndBox.TextChanged += (_, _) => Reminders.Instance.Set(c => c.SoundPath = sndBox.Text ?? "");
        sndRow.Children.Add(sndBox);
        sndRow.Children.Add(TextButton("选择文件", async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "选择提醒音效",
                AllowMultiple = false,
                FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("音频") { Patterns = new[] { "*.wav", "*.mp3" } } }
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrEmpty(path)) return;
            Reminders.Instance.Set(c => c.SoundPath = path);
            GoToPage("reminder");
        }));
        sndBody.Children.Add(sndRow);
        cards.Children.Add(sndCard);

        // ④ 置顶
        var topCard = RemExpander("\uE74A", "置顶提醒", "在发出提醒时强制显示并置顶主界面。",
            cfg.Topmost, v => Reminders.Instance.Set(c => c.Topmost = v), out var topBody);
        topBody.Children.Add(RemCheck("默认启用", cfg.TopmostDefault, v => Reminders.Instance.Set(c => c.TopmostDefault = v)));
        cards.Children.Add(topCard);

        var board = new Grid { ColumnDefinitions = new ColumnDefinitions("470,16,*") };
        board.Children.Add(cards);
        Grid.SetColumn(cards, 0);
        var empty = BuildPreviewEmpty();
        board.Children.Add(empty);
        Grid.SetColumn(empty, 2);
        return board;
    }

    // ---- 提醒页小零件 ----

    private Border RemCard(Control child, Thickness padding) => new()
    {
        CornerRadius = new CornerRadius(8),
        Background = StpTheme.Brush(P.SurfaceAlt),
        BorderBrush = StpTheme.Brush(P.Border),
        BorderThickness = new Thickness(1),
        Padding = padding,
        Child = child
    };

    private Control RemGlyph(string glyph, double size) => new TextBlock
    {
        Text = glyph,
        FontFamily = Ui.GlyphFont,
        FontSize = size,
        Foreground = StpTheme.Brush(P.Text),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Left
    };

    private TextBlock RemWrap(string text, double size, Color color, double maxWidth = 0)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = StpTheme.Brush(color),
            TextWrapping = TextWrapping.Wrap
        };
        if (maxWidth > 0) tb.MaxWidth = maxWidth;
        return tb;
    }

    private TextBlock RemLabel(string text) => Ui.Label(text, 12.5, StpTheme.Brush(P.Text));

    private Control RemSwitch(bool value, Action<bool> onChange)
    {
        var sw = new ToggleSwitch
        {
            IsChecked = value,
            OnContent = "开",
            OffContent = "关",
            FontSize = 12,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        sw.IsCheckedChanged += (_, _) => onChange(sw.IsChecked == true);
        return sw;
    }

    private Control RemCheck(string text, bool value, Action<bool> onChange)
    {
        var c = new CheckBox { Content = text, IsChecked = value, FontSize = 12.5 };
        c.IsCheckedChanged += (_, _) => onChange(c.IsChecked == true);
        return c;
    }

    private Control RemCombo(string[] items, int selected, Action<int> onChange)
    {
        var combo = new ComboBox
        {
            ItemsSource = items,
            SelectedIndex = Math.Clamp(selected, 0, Math.Max(0, items.Length - 1)),
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxWidth = 400
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0) onChange(combo.SelectedIndex);
        };
        return combo;
    }

    private Control RemSlider(double min, double max, double value, Action<double> onChange)
    {
        var s = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            Width = 260,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        s.ValueChanged += (_, e) => onChange(e.NewValue);
        return s;
    }

    private Control RemIconButton(string glyph, string tip, Action click)
    {
        var border = new Border
        {
            Width = 30,
            Height = 26,
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = Ui.Glyph(glyph, 12, StpTheme.Brush(P.TextMuted))
        };
        ToolTip.SetTip(border, tip);
        border.PointerEntered += (_, _) => border.Background = StpTheme.Brush(P.SurfaceHover);
        border.PointerExited += (_, _) => border.Background = Brushes.Transparent;
        border.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left) click(); };
        return border;
    }

    private Control RemExpander(string glyph, string title, string desc, bool value,
        Action<bool> onChange, out StackPanel body)
    {
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        head.Children.Add(RemGlyph(glyph, 17));

        var text = new StackPanel { Spacing = 3, Margin = new Thickness(14, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Label(title, 14, StpTheme.Brush(P.Text), FontWeight.SemiBold));
        text.Children.Add(RemWrap(desc, 11.5, P.TextMuted));
        Grid.SetColumn(text, 1);
        head.Children.Add(text);

        var sw = RemSwitch(value, onChange);
        Grid.SetColumn(sw, 2);
        head.Children.Add(sw);

        var chevron = new TextBlock
        {
            Text = "\uE70D",
            FontFamily = Ui.GlyphFont,
            FontSize = 11,
            Foreground = StpTheme.Brush(P.TextMuted),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var chevHost = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = chevron
        };
        Grid.SetColumn(chevHost, 3);
        head.Children.Add(chevHost);

        var panel = new StackPanel
        {
            Spacing = 7,
            Margin = new Thickness(50, 10, 16, 14),
            IsVisible = SmartTeachPen.Sdk.StpUi.ExpandAllForScreenshot
        };
        body = panel;
        if (SmartTeachPen.Sdk.StpUi.ExpandAllForScreenshot) chevron.Text = "\uE70E";

        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(panel);

        var card = RemCard(stack, new Thickness(16, 12, 16, 0));
        card.Margin = new Thickness(0, 0, 0, 8);

        void Flip()
        {
            panel.IsVisible = !panel.IsVisible;
            chevron.Text = panel.IsVisible ? "\uE70E" : "\uE70D";
        }

        chevHost.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left) Flip(); };
        return card;
    }

    /// <summary>CI 那种页签：选中一档是白字加粗 + 下面一条强调色短线。</summary>
    private sealed class RemTab
    {
        public readonly StackPanel Host = new() { Orientation = Orientation.Horizontal };
        private readonly TextBlock _text;
        private readonly Border _line;
        public Action? OnClick;

        public RemTab(string title)
        {
            _text = new TextBlock { Text = title, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center };
            _line = new Border
            {
                Height = 2,
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(0, 6, 0, 0)
            };
            var stack = new StackPanel();
            stack.Children.Add(_text);
            stack.Children.Add(_line);
            Host.Children.Add(stack);
            Host.Cursor = new Cursor(StandardCursorType.Hand);
            Host.PointerReleased += (_, _) => OnClick?.Invoke();
        }

        public void SetActive(bool on)
        {
            var p = StpTheme.Current;
            _text.Foreground = StpTheme.Brush(on ? p.Text : p.TextMuted);
            _text.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
            _line.Background = on ? StpTheme.Brush(p.Accent) : Brushes.Transparent;
        }
    }

    private Control PageRollCall()
    {
        var panel = Page("点名", "名单、抽取与语音播报，抽到谁就念谁。");

        Group("点名");
        panel.Children.Add(Row("点名展示渠道",
            "浮窗：屏幕中间弹大卡片；STI：推到顶栏那一条，不挡课件；两者都要：同一个人两边一起出。",
            Combo(new[] { "浮窗点名", "STI 顶栏看板", "两者都要" },
                _cfg.RollCallChannel switch { "sti" => 1, "both" => 2, _ => 0 }, i =>
            {
                _cfg.RollCallChannel = i switch { 1 => "sti", 2 => "both", _ => "overlay" };
                _cfg.Save();
            })));

        panel.Children.Add(Row("打开点名",
            "浮层一点就出，直接抽；再点一下抽下一个。",
            TextButton("打开", () => App.Capsule?.OpenRollCall())));

        _cfg.RollCallSeconds = Math.Clamp(_cfg.RollCallSeconds, 0, 15);
        panel.Children.Add(Row("显示时长",
            "抽完在屏幕上停几秒就自动收起，默认 3 秒；拖到 0 就一直停着只能手动关。鼠标压在卡片上时暂停计时。",
            Slider(0, 15, _cfg.RollCallSeconds, v =>
            {
                _cfg.RollCallSeconds = (int)Math.Round(v);
                _cfg.Save();
            }, 1)));

        panel.Children.Add(Row("强调特效",
            "CI 同款：点名时从屏幕中心扩散一圈强调色的波纹，半秒散开、一秒内收干净，不挡点击。",
            Toggle(_cfg.EmphasisEffect, on =>
            {
                _cfg.EmphasisEffect = on;
                _cfg.Save();
            })));

        panel.Children.Add(Row("名单文件",
            string.IsNullOrWhiteSpace(_cfg.RollCallListPath) ? "还没导入，点右边选 txt / csv。" : _cfg.RollCallListPath,
            TextButton("选择", async () =>
            {
                var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = "选择名单",
                    AllowMultiple = false,
                    FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("文本名单") { Patterns = new[] { "*.txt", "*.csv" } } }
                });
                var path = files.FirstOrDefault()?.TryGetLocalPath();
                if (string.IsNullOrEmpty(path)) return;
                _cfg.RollCallListPath = path;
                _cfg.Save();
                Build();
            })));

        panel.Children.Add(Row("播报开关", "抽到后念名字。", Toggle(_cfg.TtsEnabled, on =>
        {
            _cfg.TtsEnabled = on;
            _cfg.Save();
        })));

        // 引擎：Edge 在线语音（默认，好听）/ 系统 SAPI（离线兜底）
        var engines = new[] { "Edge 在线语音（推荐）", "系统语音 SAPI（离线）" };
        Group("语音");
        panel.Children.Add(Row("语音引擎",
            "Edge 用的是微软 Edge「大声朗读」那套在线神经语音，要联网；断网会自动退回系统语音。",
            Combo(engines, _cfg.TtsEngine == "sapi" ? 1 : 0, i =>
            {
                _cfg.TtsEngine = i == 0 ? "edge" : "sapi";
                // 换引擎时把旧引擎的声音名清掉，免得不匹配
                _cfg.TtsVoice = "";
                _cfg.Save();
                Build();
            })));

        var voices = Tts.Voices();
        panel.Children.Add(Row("语音",
            _cfg.TtsEngine == "edge"
                ? "微软神经语音，晓晓最自然；带口音的几位（东北 / 陕西）点名挺有气氛。"
                : "本机装的 SAPI 语音，中文的一般带 Huihui / Kangkang / Xiaoxiao。",
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    Combo(voices.ToArray(), Math.Max(0, voices.IndexOf(_cfg.TtsVoice)), i =>
                    {
                        _cfg.TtsVoice = voices[i];
                        _cfg.Save();
                        Tts.Speak($"{_cfg.TtsPrefix}张三{_cfg.TtsSuffix}", (int)_cfg.TtsRate, _cfg.TtsVoice);
                    }),
                    TextButton("试听", () =>
                        Tts.Speak($"{_cfg.TtsPrefix}张三{_cfg.TtsSuffix}", (int)_cfg.TtsRate, _cfg.TtsVoice))
                }
            }));

        panel.Children.Add(Row("播报前缀 / 后缀", "默认「请」+ 姓名 +「同学回答」，留空就只念姓名。",
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { TextBoxOf(_cfg.TtsPrefix, v => { _cfg.TtsPrefix = v; _cfg.Save(); }, 110),
                             TextBoxOf(_cfg.TtsSuffix, v => { _cfg.TtsSuffix = v; _cfg.Save(); }, 170) }
            }));

        panel.Children.Add(Row("语速", "-6 慢 … +6 快。", Slider(-6, 6, _cfg.TtsRate, v =>
        {
            _cfg.TtsRate = Math.Round(v);
            _cfg.Save();
        })));

        panel.Children.Add(Row("一轮内不重复", "抽过的人这一轮不再抽，抽完提示。",
            Toggle(_cfg.RollCallNoRepeat, on => { _cfg.RollCallNoRepeat = on; _cfg.Save(); })));

        return panel;
    }

    private Control PageWeather()
    {
        var panel = Page("天气", "数据来自小米天气（跟手机天气同一个源），拿不到时退回 Open-Meteo；缓存写到 data\\weather.json，STI 看板读这份。");

        Group("天气数据");
        panel.Children.Add(Row("在看板显示天气", "关掉后看板不再显示天气块。",
            Toggle(_cfg.WeatherEnabled, on =>
            {
                _cfg.WeatherEnabled = on;
                _cfg.Save();
            })));

        panel.Children.Add(Row("城市", "写中文城市名，例如 铜仁 / 贵阳 / 北京。",
            TextBoxOf(_cfg.WeatherCity, v => { _cfg.WeatherCity = v; _cfg.Save(); }, 160)));

        panel.Children.Add(Row("刷新间隔（分钟）", "5 – 720，默认 30。",
            Slider(5, 720, _cfg.WeatherRefreshMinutes, v =>
            {
                _cfg.WeatherRefreshMinutes = (int)Math.Round(v / 5) * 5;
                _cfg.Save();
            })));

        var status = Ui.Label(DescribeWeather(), 12, StpTheme.Brush(P.TextMuted));
        panel.Children.Add(Row("立即刷新", "立刻拉一次最新天气。",
            new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    status,
                    TextButton("刷新", async () =>
                    {
                        status.Text = "拉取中…";
                        var data = await WeatherService.RefreshAsync(_cfg.WeatherCity);
                        status.Text = data is null
                            ? "拉取失败，看日志"
                            : $"{data.City} {data.Temp:0}℃ {data.Text}（{(data.Source == "xiaomi" ? "小米天气" : "Open-Meteo")} · {data.Updated:HH:mm}）";
                        App.Capsule?.ShowToast(data is null ? "天气没拉到，过会儿再试" : $"天气：{data.City} {data.Temp:0}℃ {data.Text}");
                    })
                }
            }));

        return panel;
    }

    private static string DescribeWeather()
    {
        var data = WeatherService.Latest;
        if (data is null) return "还没有天气缓存";
        var src = string.IsNullOrEmpty(data.Source) ? "" : data.Source == "xiaomi" ? " · 小米天气" : " · Open-Meteo";
        return $"{data.City} {data.Temp:0}℃ {data.Text}（{data.Updated:HH:mm}{src}）";
    }

    private Control PageStorage()
    {
        var panel = Page("存储", "所有可变数据都在 %LOCALAPPDATA%\\SmartTeachPen，exe 目录只读。");

        Group("存放位置");
        panel.Children.Add(Row("数据根目录", AppPaths.Root, TextButton("打开", () => OpenFolder(AppPaths.Root))));
        panel.Children.Add(Row("截图目录", _cfg.ScreenshotDir, TextButton("打开", () => OpenFolder(_cfg.ScreenshotDir))));
        panel.Children.Add(Row("插件目录", AppPaths.Plugins, TextButton("打开", () => OpenFolder(AppPaths.Plugins))));
        panel.Children.Add(Row("主题目录", AppPaths.Themes, TextButton("打开", () => OpenFolder(AppPaths.Themes))));
        panel.Children.Add(Row("配置文件", AppPaths.ConfigFile, TextButton("打开", () => OpenFolder(AppPaths.Config))));

        panel.Children.Add(Row("占用空间", $"已用 {DirSize(AppPaths.Root)} MB。",
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    TextButton("清理日志", () =>
                    {
                        TryDelete(AppPaths.Logs, "*.log");
                        App.Capsule?.ShowToast("日志已清理");
                        Build();
                    }),
                    TextButton("清理截图", () =>
                    {
                        TryDelete(AppPaths.Screenshots, "*.png");
                        App.Capsule?.ShowToast("截图已清理");
                        Build();
                    })
                }
            }));

        return panel;
    }

    private Control PagePrivacy()
    {
        var panel = Page("隐私", "本地优先：不注册、不上传、不埋点。");

        var notes = new StackPanel { Spacing = 6 };
        notes.Children.Add(Ui.Label("· 配置、日志、截图、名单都只写在本机 %LOCALAPPDATA%\\SmartTeachPen。", 12, StpTheme.Brush(P.Text)));
        notes.Children.Add(Ui.Label("· 联网只发生在两件事：拉天气（Open-Meteo，带城市名）、检查更新（GitHub API）。", 12, StpTheme.Brush(P.Text)));
        notes.Children.Add(Ui.Label("· 不收集使用行为，不上传名单与截图。", 12, StpTheme.Brush(P.Text)));
        notes.Children.Add(Ui.Label("· 清空本机数据 = 删掉数据目录，配置、插件、主题、截图一起没。", 12, StpTheme.Brush(P.TextMuted)));
        panel.Children.Add(Ui.Card(notes, 12, P));

        Group("数据");
        panel.Children.Add(Row("清空本机数据",
            "只删 data 与 config 里的内容，不删 exe 本身。删完需要重启。",
            TextButton("清空", () =>
            {
                TryDelete(AppPaths.Logs, "*");
                TryDelete(AppPaths.Annotation, "*");
                TryDelete(AppPaths.Screenshots, "*");
                App.Capsule?.ShowToast("已清空日志 / 批注缓存 / 截图");
            })));

        return panel;
    }

    private Control PageUpdate()
    {
        var panel = new StackPanel { Spacing = 0, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(Ui.Label("更新", 24, StpTheme.Brush(P.Text), FontWeight.Bold));
        panel.Children.Add(new Border { Height = 16 });

        var arrow = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(11),
            BorderThickness = new Thickness(1.6),
            BorderBrush = StpTheme.Brush(P.Text),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Glyph("\uE74A", 22, StpTheme.Brush(P.Text))
        };

        var head = Ui.Label("您已更新到最新版本。", 17, StpTheme.Brush(P.Text), FontWeight.SemiBold);
        var sub = Ui.Label(LastCheckText(), 12, StpTheme.Brush(P.TextMuted));
        var headCol = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { head, sub } };

        var statusRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        statusRow.Children.Add(arrow);
        statusRow.Children.Add(headCol);
        Grid.SetColumn(headCol, 1);
        headCol.Margin = new Thickness(14, 0, 0, 0);
        panel.Children.Add(statusRow);

        panel.Children.Add(new Border { Height = 18 });
        Func<Task>? checkAction = null;
        var checkBtn = PrimaryButton("检查更新", () => { if (checkAction is not null) _ = checkAction(); });
        panel.Children.Add(checkBtn);

        panel.Children.Add(new Border { Height = 1, Background = StpTheme.Brush(P.Border), Margin = new Thickness(0, 22, 0, 0) });

        var logText = Ui.Label("更新日志", 13, StpTheme.Brush(P.Text), FontWeight.SemiBold);
        var logLine = new Border { Height = 2, Background = StpTheme.Brush(P.Accent), Margin = new Thickness(0, 7, 0, 0) };
        var logTab = new StackPanel { Spacing = 0, Cursor = new Cursor(StandardCursorType.Hand), Children = { logText, logLine } };

        var setText = Ui.Label("更新设置", 13, StpTheme.Brush(P.TextMuted), FontWeight.SemiBold);
        var setLine = new Border { Height = 2, Background = Brushes.Transparent, Margin = new Thickness(0, 7, 0, 0) };
        var setTab = new StackPanel { Spacing = 0, Cursor = new Cursor(StandardCursorType.Hand), Children = { setText, setLine } };

        var tabRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 26,
            Margin = new Thickness(0, 14, 0, 14),
            Children = { logTab, setTab }
        };
        panel.Children.Add(tabRow);

        var host = new StackPanel { Spacing = 0 };
        panel.Children.Add(host);

        var state = _cfg.LastUpdateCheck;
        var showingLog = true;
        var busy = false;

        void RenderLog()
        {
            var (line, tip, action, actionText) = state switch
            {
                var s when s.StartsWith("new:", StringComparison.Ordinal) =>
                    ($"有新版本 v{s[4..]} 可用。", "发现新版本啦，快去下载吧✧",
                        (Action)(() => OpenUrl(ReleasesUrl)), "去下载"),
                var s when s.StartsWith("error:", StringComparison.Ordinal) =>
                    ("检查更新失败。", "网络好像不太听话，再试一次？",
                        (Action)(() => _ = CheckNow()), "重试"),
                var s when s.StartsWith("none", StringComparison.Ordinal) =>
                    ("您已更新到最新版本。", "已经是最新版啦，真棒，夸夸你哦✧",
                        (Action)(() => OpenUrl(ChangelogUrl)), "查看更新日志"),
                _ => ("还没检查过更新。", "点一下「检查更新」，看看有没有新版～",
                        (Action)(() => _ = CheckNow()), "检查更新")
            };

            head.Text = line;
            sub.Text = LastCheckText();

            var wrap = new StackPanel
            {
                Spacing = 10,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 26, 0, 24)
            };
            wrap.Children.Add(new Image
            {
                Source = Mascot,
                Width = 116,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            wrap.Children.Add(new TextBlock
            {
                Text = "HelloBang",
                FontFamily = Ui.TextFont,
                FontSize = 10.5,
                Foreground = StpTheme.Brush(P.TextMuted),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            wrap.Children.Add(new TextBlock
            {
                Text = tip,
                FontFamily = Ui.TextFont,
                FontSize = 12.5,
                Foreground = StpTheme.Brush(P.Text),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            });
            var btn = GhostButton(actionText, action);
            btn.HorizontalAlignment = HorizontalAlignment.Center;
            wrap.Children.Add(btn);

            if (state.StartsWith("error:", StringComparison.Ordinal))
                wrap.Children.Add(new TextBlock
                {
                    Text = state[6..],
                    FontFamily = Ui.TextFont,
                    FontSize = 11,
                    Foreground = StpTheme.Brush(P.TextMuted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    MaxWidth = 460,
                    TextWrapping = TextWrapping.Wrap
                });

            host.Children.Clear();
            host.Children.Add(wrap);
        }

        void RenderSettings()
        {
            var stack = new StackPanel { Spacing = 10, Margin = new Thickness(0, 4, 0, 0) };
            stack.Children.Add(Row("开机时自动检查更新", "启动后静默查一次，有新版本只弹一行提示。",
                Toggle(_cfg.CheckUpdateOnStart, on => { _cfg.CheckUpdateOnStart = on; _cfg.Save(); })));
            stack.Children.Add(Row("当前版本", $"v{App.Version}", LinkButton("打开", ReleasesUrl)));
            host.Children.Clear();
            host.Children.Add(stack);
        }

        void Pick(bool log)
        {
            showingLog = log;
            logText.Foreground = StpTheme.Brush(log ? P.Text : P.TextMuted);
            logLine.Background = log ? StpTheme.Brush(P.Accent) : Brushes.Transparent;
            setText.Foreground = StpTheme.Brush(log ? P.TextMuted : P.Text);
            setLine.Background = log ? Brushes.Transparent : StpTheme.Brush(P.Accent);
            if (log) RenderLog(); else RenderSettings();
        }

        logTab.PointerReleased += (_, _) => Pick(true);
        setTab.PointerReleased += (_, _) => Pick(false);

        async Task CheckNow()
        {
            if (busy) return;
            busy = true;
            head.Text = "正在检查更新…";
            sub.Text = LastCheckText();
            var r = await UpdateCheck.CheckAsync();
            busy = false;

            state = r.Error is not null ? "error:" + r.Error
                : r.HasNew ? "new:" + r.Latest
                : "none";
            _cfg.LastUpdateCheck = state;
            _cfg.LastUpdateTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            _cfg.Save();
            Pick(showingLog);
        }

        checkAction = CheckNow;
        Pick(true);
        return panel;
    }

    private const string ReleasesUrl = "https://github.com/HelloBang-Dev/SmartTeachPen/releases";
    private const string ChangelogUrl = ReleasesUrl;

    private static Bitmap? _mascot;

    private static Bitmap? Mascot
    {
        get
        {
            if (_mascot is not null) return _mascot;
            try
            {
                using var stream = AssetLoader.Open(new Uri("avares://SmartTeachPen/Assets/update_mascot.png"));
                _mascot = new Bitmap(stream);
            }
            catch (Exception ex) { Log.Error("读取更新页吉祥物失败", ex); }
            return _mascot;
        }
    }

    private string LastCheckText()
    {
        var t = _cfg.LastUpdateTime;
        var when = string.IsNullOrWhiteSpace(t) ? "—"
            : DateTime.TryParse(t, out var dt) ? dt.ToString("yyyy/MM/dd HH:mm:ss") : "—";
        return "上次检查更新时间：" + when;
    }



    // ---------------- 小零件 ----------------

    private StackPanel? _pagePanel;
    private StackPanel? _sink;

    private StackPanel Page(string title, string subtitle = "")
    {
        var panel = new StackPanel { Spacing = 14 };
        var head = Ui.Label(title, 28, StpTheme.Brush(P.Text), FontWeight.Bold);
        head.Margin = new Thickness(0, 0, 0, 6);
        panel.Children.Add(head);

        // 页面标题下面不再挂说明性副文案：CI 的页面只有标题，多出来的解释都是噪音
        _pagePanel = panel;
        _sink = null;
        return panel;
    }

    /// <summary>
    /// CI 那种分组：组名在卡片外面（小图标 + 灰字），下面一张圆角带边框的卡，卡里一行一条设置，行间 1px 细线。
    /// 调完 Group 之后紧跟着的 Row 会自动落进这一组。
    /// </summary>
    private void Group(string title, string glyph = "\uE9D9")
    {
        if (_pagePanel is null) return;
        _pagePanel.Spacing = 0;

        var rows = new StackPanel();

        var head = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Thickness(14, 13, 14, 11)
        };
        var icon = Ui.Glyph(glyph, 13, StpTheme.Brush(P.TextMuted));
        icon.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(icon);
        var label = Ui.Label(title, 12.5, StpTheme.Brush(P.TextMuted), FontWeight.SemiBold);
        label.Margin = new Thickness(8, 0, 0, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(label);
        Grid.SetColumn(label, 1);

        var inner = new StackPanel();
        inner.Children.Add(head);
        inner.Children.Add(new Border { Height = 1, Background = StpTheme.Brush(P.Border) });
        inner.Children.Add(rows);

        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = StpTheme.Brush(P.SurfaceAlt),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 14),
            ClipToBounds = true,
            Child = inner
        };
        _pagePanel.Children.Add(card);
        _sink = rows;
    }

    /// <summary>关于页的链接行：网址本身画成超链接，用图标青色（已按深浅背景校正对比度），点一下就开浏览器。</summary>
    private Control LinkRow(string title, string url)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var left = new StackPanel { Spacing = 2 };
        left.Children.Add(Ui.Label(title, 13, StpTheme.Brush(P.Text), FontWeight.SemiBold));

        var link = new HyperlinkButton
        {
            Content = url,
            Padding = new Thickness(0, 1),
            FontSize = 11.5,
            Foreground = StpTheme.Brush(P.Link),
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        link.Click += (_, _) => OpenUrl(url);
        ToolTip.SetTip(link, url);
        left.Children.Add(link);

        grid.Children.Add(left);
        var open = LinkButton("打开", url);
        open.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(open);
        Grid.SetColumn(open, 1);
        return Ui.Card(grid, 12, P, 14);
    }

    private Control Row(string title, string desc, Control right, string glyph = "")
    {
        // 已经在某个分组里：画成组内的一行，不另起卡片
        if (_sink is not null)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                Margin = new Thickness(14, 12, 14, 12)
            };

            var icon = new TextBlock
            {
                Text = string.IsNullOrEmpty(glyph) ? "\uE9D9" : glyph,
                FontFamily = Ui.GlyphFont,
                FontSize = 15,
                Width = 26,
                Foreground = StpTheme.Brush(P.TextMuted),
                VerticalAlignment = VerticalAlignment.Center
            };
            grid.Children.Add(icon);

            var left = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(Ui.Label(title, 14, StpTheme.Brush(P.Text), FontWeight.SemiBold));
            left.Children.Add(Ui.Label(desc, 12, StpTheme.Brush(P.TextMuted)));
            grid.Children.Add(left);
            Grid.SetColumn(left, 1);

            right.VerticalAlignment = VerticalAlignment.Center;
            right.Margin = new Thickness(12, 0, 0, 0);
            grid.Children.Add(right);
            Grid.SetColumn(right, 2);

            var holder = new Border { Child = grid };
            if (_sink.Children.Count > 0)
            {
                // 行间细线从文字左对齐处开始，跟 CI 一样不是通栏横线
                holder.BorderThickness = new Thickness(0, 1, 0, 0);
                holder.BorderBrush = StpTheme.Brush(P.Border);
                holder.Margin = new Thickness(40, 0, 0, 0);
                holder.Padding = new Thickness(0);
                grid.Margin = new Thickness(0, 13, 14, 13);
            }
            _sink.Children.Add(holder);
            return new Border { Height = 0 }; // 真行已进分组，这里只占个位
        }

        var card = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var text = new StackPanel { Spacing = 3 };
        text.Children.Add(Ui.Label(title, 14, StpTheme.Brush(P.Text), FontWeight.SemiBold));
        text.Children.Add(Ui.Label(desc, 12, StpTheme.Brush(P.TextMuted)));
        card.Children.Add(text);
        right.VerticalAlignment = VerticalAlignment.Center;
        card.Children.Add(right);
        Grid.SetColumn(right, 1);
        return Ui.Card(card, 12, P, 14);
    }

    private Control Toggle(bool value, Action<bool> onChange)
    {
        var sw = new ToggleSwitch { IsChecked = value, OnContent = null, OffContent = null, MinWidth = 0 };
        sw.IsCheckedChanged += (_, _) => onChange(sw.IsChecked == true);
        return sw;
    }

    private Control Slider(double min, double max, double value, Action<double> onChange, double tick = 0.05)
    {
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = value,
            Width = 210,
            TickFrequency = tick,
            IsSnapToTickEnabled = true
        };
        slider.ValueChanged += (_, e) =>
        {
            if (Math.Abs(e.NewValue - value) < 0.001) return;
            value = e.NewValue;
            onChange(e.NewValue);
        };
        return slider;
    }

    /// <summary>超链接按钮：底色和文字都用图标青色（已按背景校正），深/浅模式都看得清。</summary>
    private Control LinkButton(string text, string url)
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(9),
            Background = StpTheme.Brush(StpTheme.WithAlpha(P.Link, P.Dark ? (byte)0x2E : (byte)0x1F)),
            Padding = new Thickness(12, 6),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = Ui.Label(text, 12, StpTheme.Brush(P.Link), FontWeight.SemiBold)
        };
        border.PointerReleased += (_, _) => OpenUrl(url);
        return border;
    }

    /// <summary>体检结果小胶囊：正常 / 注意 / 异常。</summary>
    private Control PptChip(PptState state)
    {
        var (text, color) = state switch
        {
            PptState.Ok => ("正常", Color.Parse("#1F9D55")),
            PptState.Warn => ("注意", Color.Parse("#C77700")),
            _ => ("异常", Color.Parse("#C42B1C"))
        };

        return new Border
        {
            CornerRadius = new CornerRadius(9),
            Background = StpTheme.Brush(StpTheme.WithAlpha(color, 0x22)),
            Padding = new Thickness(10, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Label(text, 11.5, StpTheme.Brush(color), FontWeight.SemiBold)
        };
    }

    private Control TextButton(string text, Action click)
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(9),
            Background = StpTheme.Brush(P.AccentSoft),
            Padding = new Thickness(12, 6),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = Ui.Label(text, 12, StpTheme.Brush(P.Accent), FontWeight.SemiBold)
        };
        border.PointerReleased += (_, _) => click();
        return border;
    }

    /// <summary>实心主按钮：小圆角、强调色底、白字。</summary>
    private Control PrimaryButton(string text, Action click)
    {
        var bg = StpTheme.Brush(P.Accent);
        var hover = StpTheme.Brush(StpTheme.WithAlpha(P.Accent, 0xC0));
        var border = new Border
        {
            CornerRadius = new CornerRadius(4),
            Background = bg,
            Padding = new Thickness(16, 8),
            Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = Ui.Label(text, 12.5, Brushes.White, FontWeight.SemiBold)
        };
        border.PointerEntered += (_, _) => border.Background = hover;
        border.PointerExited += (_, _) => border.Background = bg;
        border.PointerReleased += (_, _) => click();
        return border;
    }

    /// <summary>浅底次要按钮。</summary>
    private Control GhostButton(string text, Action click)
    {
        var bg = StpTheme.Brush(P.SurfaceAlt);
        var hover = StpTheme.Brush(P.SurfaceHover);
        var border = new Border
        {
            CornerRadius = new CornerRadius(4),
            Background = bg,
            Padding = new Thickness(14, 7),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = Ui.Label(text, 12, StpTheme.Brush(P.Text))
        };
        border.PointerEntered += (_, _) => border.Background = hover;
        border.PointerExited += (_, _) => border.Background = bg;
        border.PointerReleased += (_, _) => click();
        return border;
    }

    private Control Combo(string[] items, int selected, Action<int> onChange)
    {
        var combo = new ComboBox { ItemsSource = items, Width = 200, SelectedIndex = Math.Clamp(selected, 0, Math.Max(0, items.Length - 1)) };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0) onChange(combo.SelectedIndex);
        };
        return combo;
    }

    private Control TextBoxOf(string value, Action<string> onChange, double width)
    {
        var box = new TextBox { Text = value, Width = width };
        box.TextChanged += (_, _) => onChange(box.Text ?? "");
        return box;
    }

    private static void Detach(Control control)
    {
        switch (control.Parent)
        {
            case ContentControl cc: cc.Content = null; break;
            case Decorator d: d.Child = null; break;
            case Panel p: p.Children.Remove(control); break;
        }
    }

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Error("打开目录失败", ex); }
    }

    private static string DirSize(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return "0";
            var bytes = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Sum(f =>
            {
                try { return new FileInfo(f).Length; } catch { return 0; }
            });
            return (bytes / 1024.0 / 1024.0).ToString("0.0");
        }
        catch { return "?"; }
    }

    private static void TryDelete(string dir, string pattern)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly))
                File.Delete(f);
        }
        catch (Exception ex) { Log.Error("清理失败", ex); }
    }

    private static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("打开链接失败", ex); }
    }
}









