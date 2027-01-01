using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace SmartTeachPen.App;

public sealed class MainWindow : Window
{
    private readonly AppSettings _cfg;
    private readonly AnnotationLayer _layer;
    private bool _expanded;
    private bool _annotating;
    private bool _eraser;
    private bool _clickThrough;
    private PixelPoint _pressPos;
    private bool _capsuleDragging;
    private Point _capsuleFrom;
    private bool _capsuleTouch;
    private Point _lpStart;
    private bool _lpArmed;
    private int _lpToken;
    private bool _lpFired;
    private SettingsWindow? _settings;
    private ToastWindow? _toast;
    private DispatcherTimer? _toastTimer;
    private readonly EscHook _escHook = new();
    private ToolPopupWindow? _tools;
    private DrawKitWindow? _drawKit;
    private MenuPopupWindow? _menu;
    private RollCallWindow? _roll;
    private FreezeLayer? _freeze;
    private bool _presenting;
    private DispatcherTimer? _watch;

    private Palette P => StpTheme.Current;
    private double S(double v) => v * _cfg.Scale;

    public bool Annotating => _annotating;

    public MainWindow(AppSettings cfg)
    {
        _cfg = cfg;
        _expanded = cfg.Expanded;
        _layer = new AnnotationLayer(cfg);
        _escHook.Esc += () => Dispatcher.UIThread.Post(() =>
        {
            // 设置页开着时 Esc 只关设置页，别顺手把批注也退了
            if (_settings is { IsVisible: true }) return;
            if (_annotating) ToggleAnnotate();
        });
        _layer.ClosedByUser += () =>
        {
            _escHook.Uninstall();
            _annotating = false;
            _eraser = false;
            _clickThrough = false;
            Build();
        };
        // 批注层一被激活就会跑到主栏上面，主栏必须马上压回去，否则按钮点不到
        _layer.Activated += (_, _) => KeepOnTop();

        // 键盘改笔/色/粗细后，主栏与收纳栏跟着重建，状态不会对不上
        _layer.ToolChanged += () =>
        {
            Build();
            if (_tools is { IsVisible: true }) { _tools.Close(); _tools = null; ToggleTools(); }
            KeepOnTop();
        };
        _layer.ToggleEraserRequested += ToggleEraser;
        _layer.ToggleRulerRequested += ToggleRuler;
        _layer.PenWidthChanged += w => ShowToast($"笔粗 {w:0.#}");

        Title = "SmartTeachPen";
        Icon = AppIcons.Window;
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = S(92);

        StpTheme.Changed += Rebuild;
        WeatherService.Changed += OnWeatherChanged;
        Closed += (_, _) =>
        {
            StpTheme.Changed -= Rebuild;
            WeatherService.Changed -= OnWeatherChanged;
        };

        Build();
        Opened += (_, _) =>
        {
            PlaceCapsule();
            // 1.6 秒巡一次：① 把主栏重新顶到最上面（课件、放映器老爱抢）；② 判断是不是在放映，放映就切底栏
            _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            _watch.Tick += (_, _) => Watch();
            _watch.Start();
        };
        Closed += (_, _) => _watch?.Stop();
    }

    /// <summary>巡一次：保置顶 + 放映检测。</summary>
    private void Watch()
    {
        if (!IsVisible) return;
        // 整组一起抬：画布 → 笔面板 / 菜单 → 主栏，顺序不能乱，否则面板又被画布压住
        KeepOnTop();

        var cls = NativeMethods.ForegroundClass();
        var presenting = cls is "screenClass" or "PPFrame" or "wpp" ||
                         cls.Contains("screenClass", StringComparison.OrdinalIgnoreCase);
        if (presenting != _presenting) SetPresenting(presenting);
    }

    /// <summary>PPT / WPS 放映时：胶囊从右侧竖条切成屏幕底部的横条。</summary>
    private void SetPresenting(bool on)
    {
        _presenting = on;
        Width = on ? double.NaN : S(92);
        SizeToContent = on ? SizeToContent.WidthAndHeight : SizeToContent.Height;
        Build();
        if (on)
            Dispatcher.UIThread.Post(PlaceBottomBar, DispatcherPriority.Loaded);
        else
            Dispatcher.UIThread.Post(PlaceCapsule, DispatcherPriority.Loaded);
        Log.Info(on ? "检测到放映，主栏切到底栏模式" : "放映结束，主栏回到右侧竖条");
    }

    /// <summary>底栏：贴屏幕下沿居中，留一条不挡字幕的边距。</summary>
    private void PlaceBottomBar()
    {
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        if (screen is null) return;
        var wa = screen.WorkingArea;
        var widthPx = (int)(Bounds.Width * screen.Scaling);
        var heightPx = (int)(Bounds.Height * screen.Scaling);
        var x = wa.X + (wa.Width - widthPx) / 2;
        var y = wa.Y + wa.Height - heightPx - (int)(14 * screen.Scaling);
        Position = new PixelPoint(x, y);
    }

    /// <summary>天气数据到位（读缓存 / 刷新）后把顶上那颗温度牌换掉。</summary>
    private void OnWeatherChanged() =>
        Dispatcher.UIThread.Post(() =>
        {
            try { Build(); } catch { /* 窗口已关就算了 */ }
        }, DispatcherPriority.Background);

    // ---------------- 外观 ----------------

    private void Rebuild()
    {
        Width = S(92);
        Build();
    }

    /// <summary>缩放/配置变更后重排主栏（设置页改完立刻调用）。</summary>
    public void RefreshLayout()
    {
        Width = S(92);
        Build();
    }

    /// <summary>设置页「窗口 → 启动时展开收纳栏」：立刻按新状态重排主栏。</summary>
    public void SetExpanded(bool on)
    {
        _expanded = on;
        _cfg.Expanded = on;
        _cfg.Save();
        Build();
    }

    /// <summary>设置页「重置主栏位置」：清掉记忆坐标，放回默认的右侧靠上。</summary>
    public void ResetCapsulePosition()
    {
        _cfg.CapsuleX = -1;
        _cfg.CapsuleY = -1;
        _cfg.Save();
        PlaceCapsule();
    }

    private void Build()
    {
        Ui.ShowCaptions = _cfg.CapsuleLabels;
        // 收纳态：整条收成一颗圆牌（logo + SmartTeachPen BETA），点一下展开，按住能拖
        if (!_presenting && !_expanded && !_annotating)
        {
            BuildCollapsed();
            Dispatcher.UIThread.Post(ClampOnScreen, DispatcherPriority.Loaded);
            return;
        }

        if (!_presenting) Width = S(92);

        var stack = new StackPanel
        {
            Spacing = _presenting ? S(6) : S(8),
            Orientation = _presenting ? Orientation.Horizontal : Orientation.Vertical,
            // 上下都是半圆，内容要往里让一点，免得第一个按钮顶到弧线
            Margin = new Thickness(S(5), S(_presenting ? 6 : 16), S(5), S(4)),
            VerticalAlignment = VerticalAlignment.Center
        };
        if (!_presenting) stack.Children.Add(new Border { Height = S(2), Background = Brushes.Transparent });

        // 天气：不走组件、就是胶囊最顶端那一行，实时显示城市气温，点一下看简报
        if (!_presenting && _cfg.WeatherEnabled && !_annotating)
        {
            var w = WeatherService.Latest;
            var text = w is null ? _cfg.WeatherCity : $"{w.Temp:0}° {w.Text}";
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = S(4), HorizontalAlignment = HorizontalAlignment.Center };
            row.Children.Add(Ui.Glyph("\uE753", 14 * _cfg.Scale, StpTheme.Brush(P.TextMuted)));
            row.Children.Add(Ui.Label(text, 11.5 * _cfg.Scale, StpTheme.Brush(P.TextMuted)));
            var weatherBar = new Border
            {
                CornerRadius = new CornerRadius(S(10)),
                Padding = new Thickness(S(8), S(4), S(8), S(4)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = Brushes.Transparent,
                Child = row
            };
            weatherBar.Cursor = new Cursor(StandardCursorType.Hand);
            weatherBar.PointerPressed += (_, e) => { e.Handled = true; ShowWeatherBrief(); };
            stack.Children.Add(weatherBar);
        }

        // 主栏组件：顺序与显隐由「编辑主界面」（组件库 + 组件 + 预览）决定
        foreach (var id in CapsuleCatalog.Order(_cfg))
        {
            if (!CapsuleCatalog.Shown(_cfg, id)) continue;
            var def = CapsuleCatalog.Get(id);
            if (def is null) continue;
            // 天气就跟别的组件一样排在胶囊里，不再单独飘一颗圆牌
            // 收纳栏收起时只留「选择 / 批注 / 橡皮」，其余展开后才出现；批注模式一律全显示
            if (!_annotating && !_expanded &&
                id is not (CapsuleCatalog.Select or CapsuleCatalog.Annotate or CapsuleCatalog.Eraser)) continue;
            var button = CapsuleItemButton(def);
            if (button is not null) stack.Children.Add(button);
        }

        if (_annotating)
        {
            // 批注模式专属工具：随模式显隐，不进组件库
            stack.Children.Add(new Ui.CapButton("\uE7A7", "撤销", () => _layer.Undo(), _cfg.Scale, P));
            stack.Children.Add(new Ui.CapButton("\uE74D", "清屏", () => _layer.Clear(), _cfg.Scale, P));
            stack.Children.Add(new Ui.CapButton("\uE777", "超级恢复", SuperRestore, _cfg.Scale, P));
            // 尺规、形状、函数都在「工具」圆牌里，批注栏不再重复放
            stack.Children.Add(new Ui.CapButton("\uE722", "截图", Snip, _cfg.Scale, P));
            stack.Children.Add(new Ui.CapButton("\uE769", "定格", Freeze, _cfg.Scale, P));
            var throughBtn = new Ui.CapButton("\uE8B7", "穿透", ToggleClickThrough, _cfg.Scale, P, accentWhenActive: true);
            throughBtn.Active = _clickThrough;
            stack.Children.Add(throughBtn);
        }
        else
        {
            foreach (var item in App.Plugins.CapsuleItems)
            {
                // 插件的入口（拦截 / 扩展市场 / 作业看板 …）默认不上主栏，要自己在编辑界面里加
                if (!CapsuleCatalog.ExplicitlyAdded(_cfg, item.Id)) continue;
                var captured = item;
                stack.Children.Add(new Ui.CapButton(captured.Glyph, captured.Tip, captured.OnInvoke, _cfg.Scale, P));
            }
        }


        // 收尾那颗品牌圆牌：竖条时它不是排在胶囊里，而是盖在胶囊底边上（盖子），
        // 圆牌收在胶囊下半圆里：不透明的地方被胶囊自己的圆角包住，底下没有方角边框露出来
        var badge = LogoBadge();
        stack.Children.Add(badge);

        // 主栏不许长到屏幕外：超过工作区高度就封顶，内容自己滚动
        var scr = Screens.Primary ?? Screens.All.FirstOrDefault();
        if (!_presenting && scr is not null)
        {
            var log = scr.Scaling <= 0 ? 1 : scr.Scaling;
            MaxHeight = Math.Max(S(260), scr.WorkingArea.Height / log - S(28));
        }

        var hitArea = new Border { Background = Brushes.Transparent };
        hitArea.PointerPressed += (_, e) => CapsulePress(e, hitArea);
        hitArea.PointerMoved += (_, e) => CapsuleMove(e);
        hitArea.PointerReleased += (_, e) => CapsuleRelease(e);

        var root = new Border
        {
            // 上下都收成半圆：竖条就是一支完整的胶囊，两端都是圆弧，不再有方角
            CornerRadius = _presenting
                ? new CornerRadius(S(30))
                : new CornerRadius(S(46)),
            Background = StpTheme.Brush(P.Surface),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(new BoxShadow
            {
                OffsetX = 0,
                OffsetY = S(6),
                Blur = S(20),
                Color = P.Shadow
            }),
            Child = new Grid
            {
                Children =
                {
                    hitArea,
                    new ScrollViewer
                    {
                        Content = stack,
                        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden
                    }
                }
            }
        };

        root.AddHandler(InputElement.PointerPressedEvent, OnCapsuleRightClick, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        HookLongPress(root);
        Content = root;
        Dispatcher.UIThread.Post(ClampOnScreen, DispatcherPriority.Loaded);
    }

    /// <summary>收纳态的圆牌：一颗圆头像 + 品牌字，点一下展开，按住可拖。</summary>
    private void BuildCollapsed()
    {
        Width = S(104);
        MaxHeight = double.PositiveInfinity;

        var mark = new Image
        {
            Source = AppIcons.Mark,
            Width = S(48),
            Height = S(48),
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var word = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = S(1),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        word.Children.Add(new TextBlock
        {
            Text = "SmartTeachPen",
            FontSize = S(7.5),
            FontWeight = FontWeight.SemiBold,
            Foreground = StpTheme.Brush(P.Text)
        });
        word.Children.Add(new TextBlock
        {
            Text = "BETA",
            FontSize = S(7.5),
            FontWeight = FontWeight.Bold,
            Foreground = StpTheme.Brush(P.Accent)
        });

        var face = new Border
        {
            Width = S(104),
            Height = S(104),
            CornerRadius = new CornerRadius(S(52)),
            Background = StpTheme.Brush(P.Surface),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(new BoxShadow
            {
                OffsetX = 0,
                OffsetY = S(6),
                Blur = S(20),
                Color = P.Shadow
            }),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel
            {
                Spacing = S(3),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children = { mark, word }
            }
        };
        ToolTip.SetTip(face, $"SmartTeachPen {App.Version} · 点一下展开，按住可拖");

        face.PointerPressed += (_, e) => CapsulePress(e, face);
        face.PointerMoved += (_, e) => CapsuleMove(e);
        face.PointerReleased += (_, e) => CapsuleRelease(e);
        face.AddHandler(InputElement.PointerPressedEvent, OnCapsuleRightClick, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        HookLongPress(face);
        Content = face;
    }

    /// <summary>胶囊最底下那颗品牌圆牌：logo + 点一下进设置。</summary>
    private Control LogoBadge()
    {
        var size = S(_presenting ? 44 : 62);
        var badge = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, S(_presenting ? 4 : 8), 0, S(_presenting ? 4 : 12)),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new Image
            {
                Source = AppIcons.Mark,
                Width = S(_presenting ? 22 : 44),
                Height = S(_presenting ? 22 : 44),
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        ToolTip.SetTip(badge, $"SmartTeachPen {App.Version} · 拖动移动，点一下展开/收纳");
        // 圆牌当把手用：拖动挪窗口，点一下（没挪动）展开 / 收纳，不再跳设置
        badge.PointerPressed += (_, e) => CapsulePress(e, badge);
        badge.PointerMoved += (_, e) => CapsuleMove(e);
        badge.PointerReleased += (_, e) => CapsuleRelease(e);
        return badge;
    }

    /// <summary>跟 Ui.CapButton 一个模子，但里面放矢量图标（工具、天气这些没字形的）。</summary>
    private Border IconCap(Control icon, string tip, Action click, bool accentWhenActive = false, bool active = false, string? caption = null)
    {
        var normal = StpTheme.Brush(P.Text);
        Control inner = icon;
        if (Ui.ShowCaptions)
        {
            inner = new StackPanel
            {
                Spacing = 1 * _cfg.Scale,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    icon,
                    new TextBlock
                    {
                        Text = caption ?? Ui.ShortForTip(tip),
                        FontFamily = Ui.TextFont,
                        FontSize = 9.5 * _cfg.Scale,
                        Foreground = StpTheme.Brush(P.TextMuted),
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                }
            };
        }

        var border = new Border
        {
            Width = 64 * _cfg.Scale,
            Height = (Ui.ShowCaptions ? 60 : 46) * _cfg.Scale,
            CornerRadius = new CornerRadius(14 * _cfg.Scale),
            Background = active && accentWhenActive ? StpTheme.Brush(P.AccentSoft) : Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = inner
        };
        ToolTip.SetTip(border, tip);

        if (icon is Avalonia.Controls.Shapes.Path p)
            p.Stroke = active && accentWhenActive ? StpTheme.Brush(P.Accent) : normal;
        else if (icon is Grid g)
            foreach (var child in g.Children.OfType<Avalonia.Controls.Shapes.Path>())
                child.Stroke = active && accentWhenActive ? StpTheme.Brush(P.Accent) : normal;
        else if (icon is TextBlock tb)
            tb.Foreground = active && accentWhenActive ? StpTheme.Brush(P.Accent) : normal;

        var hovered = false;
        border.PointerEntered += (_, _) =>
        {
            hovered = true;
            if (!active) border.Background = StpTheme.Brush(P.SurfaceHover);
        };
        border.PointerExited += (_, _) =>
        {
            hovered = false;
            if (!active) border.Background = Brushes.Transparent;
        };
        // 触摸/笔没有悬停过程，按下就算进去了，否则橡皮、工具这些矢量图标在触屏上点不动
        border.PointerPressed += (_, e) =>
        {
            if (!Ui.IsPress(e, border)) return;
            hovered = true;
            if (!active) border.Background = StpTheme.Brush(P.SurfaceHover);
        };
        border.PointerReleased += (_, _) =>
        {
            if (hovered) click();
            hovered = false;
        };
        return border;
    }

    /// <summary>按组件定义生成主栏按钮。返回 null 表示这个组件当前模式不出现。</summary>
    private Control? CapsuleItemButton(CapsuleDef def)
    {
        switch (def.Id)
        {
            case CapsuleCatalog.Select:
                // 选择 = 鼠标模式：退出批注、关掉穿透，把鼠标还给系统
                return new Ui.CapButton(def.Glyph, def.Tip, SelectMode, _cfg.Scale, P, accentWhenActive: true);

            case CapsuleCatalog.Annotate:
            {
                var btn = new Ui.CapButton(def.Glyph, _annotating ? "退出批注" : def.Tip,
                    ToggleAnnotate, _cfg.Scale, P, accentWhenActive: true);
                btn.Active = _annotating;
                return btn;
            }

            case CapsuleCatalog.Eraser:
                return IconCap(EraserIcon(),
                    _annotating ? "橡皮（面积擦）" : "橡皮 · 没在批注就先开批注",
                    TapEraser, accentWhenActive: true, active: _eraser, caption: "橡皮");

            case CapsuleCatalog.RollCall:
                return new Ui.CapButton(def.Glyph, def.Tip, OpenRollCall, _cfg.Scale, P);

            case CapsuleCatalog.Tools:
                // 工具：尺规 / 形状 / 函数，外加截图、定格、穿透几个小工具
                return IconCap(CapsuleIcons.Toolbox(19 * _cfg.Scale, StpTheme.Brush(P.Text)),
                    def.Tip, ToggleDrawKit, caption: "工具");

            case CapsuleCatalog.Weather:
                return new Ui.CapButton(def.Glyph, WeatherTip(), ShowWeatherBrief, _cfg.Scale, P);

            case CapsuleCatalog.StiRoster:
            case CapsuleCatalog.StiSwap:
            case CapsuleCatalog.StiTemp:
            case CapsuleCatalog.StiUi:
                return new Ui.CapButton(def.Glyph, def.Tip, () => OpenSettings(CapsuleCatalog.StiPage), _cfg.Scale, P);

            default:
                return null;
        }
    }

    /// <summary>橡皮图标：设计稿里那块斜着的橡皮，用字形 E75C（就是同一块橡皮）。</summary>
    private Control EraserIcon() =>
        Ui.Glyph("\uE75C", 19 * _cfg.Scale, StpTheme.Brush(_eraser ? P.Accent : P.Text));

    /// <summary>选择 = 鼠标模式：退出批注、关掉穿透，鼠标交回系统。</summary>
    private void SelectMode()
    {
        if (_annotating) ToggleAnnotate();
        if (_clickThrough) ToggleClickThrough();
        _eraser = false;
        Build();
        KeepOnTop();
        ShowToast("鼠标模式：可以正常点选了");
    }

    /// <summary>点橡皮：没在批注就先开批注并把橡皮打开，已经在批注就纯切橡皮。</summary>
    private void TapEraser()
    {
        if (!_annotating)
        {
            ToggleAnnotate();
            _eraser = true;
            _layer.SetEraser(true);
            Build();
            KeepOnTop();
            ShowToast("橡皮已打开：按住拖过去就是面积擦");
            return;
        }
        ToggleEraser();
    }

    private string WeatherTip()
    {
        if (!_cfg.WeatherEnabled) return "天气简报（没开，去设置 → 天气里打开）";
        var w = WeatherService.Latest;
        return w is null
            ? $"天气简报（{_cfg.WeatherCity} · 同步中）"
            : $"天气简报（{_cfg.WeatherCity} · {w.Temp:0}° {w.Text}）";
    }

    /// <summary>点天气简报：把当前天气念出来，没开天气就引导去设置。</summary>
    private void ShowWeatherBrief()
    {
        if (!_cfg.WeatherEnabled)
        {
            ShowToast("天气简报没开：设置 → 天气里勾上「显示天气」");
            return;
        }
        var w = WeatherService.Latest;
        ShowToast(w is null
            ? $"{_cfg.WeatherCity}：天气还在同步，稍等一会儿再点"
            : $"{_cfg.WeatherCity} {w.Temp:0}° {w.Text} · {w.TMin:0}~{w.TMax:0}° · {w.Updated:HH:mm} 更新");
    }

    /// <summary>按当前窗口真实尺寸把主栏夹回工作区，主栏变高后底部圆牌不会被挤出屏幕。</summary>
    private void ClampOnScreen()
    {
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        if (screen is null) return;
        var wa = screen.WorkingArea;
        var scale = RenderScaling <= 0 ? 1 : RenderScaling;
        var w = (int)(Bounds.Width * scale);
        var h = (int)(Bounds.Height * scale);
        // 留出边距，主栏任何地方都不许贴到屏幕边框
        var gap = (int)(12 * scale);
        var x = Math.Clamp(Position.X, wa.X + gap, Math.Max(wa.X + gap, wa.X + wa.Width - w - gap));
        var y = Math.Clamp(Position.Y, wa.Y + gap, Math.Max(wa.Y + gap, wa.Y + wa.Height - h - gap));
        if (x != Position.X || y != Position.Y)
        {
            Position = new PixelPoint(x, y);
            _cfg.CapsuleX = x;
            _cfg.CapsuleY = y;
            _cfg.Save();
        }
    }

    private void PlaceCapsule()
    {
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        if (screen is null) return;

        var wa = screen.WorkingArea;
        var scale = screen.Scaling;
        var widthPx = (int)(S(92) * scale);

        int x, y;
        if (_cfg.CapsuleX >= 0 && _cfg.CapsuleY >= 0)
        {
            x = _cfg.CapsuleX;
            y = _cfg.CapsuleY;
        }
        else
        {
            x = wa.X + wa.Width - widthPx - (int)(20 * scale);
            y = wa.Y + (int)(wa.Height * 0.22);
        }

        // 夹回可视区域，防止上次拔显示器/改分辨率后主栏丢在屏幕外
        x = Math.Clamp(x, wa.X + (int)(12 * scale), Math.Max(wa.X + (int)(12 * scale), wa.X + wa.Width - widthPx - (int)(12 * scale)));
        y = Math.Clamp(y, wa.Y + (int)(12 * scale), Math.Max(wa.Y + (int)(12 * scale), wa.Y + wa.Height - (int)(120 * scale)));
        Position = new PixelPoint(x, y);
    }

    // ---------------- 行为 ----------------

    private void ToggleExpand()
    {
        _expanded = !_expanded;
        _cfg.Expanded = _expanded;
        _cfg.Save();
        Build();
    }

    private void ToggleTheme()
    {
        _cfg.Dark = !_cfg.Dark;
        _cfg.Save();
        App.ApplyTheme();
    }

    private void ToggleAnnotate()
    {
        if (_annotating)
        {
            // 退出批注：批注笔收纳栏跟着收回
            if (_tools is not null) { _tools.Close(); _tools = null; }
            // 超级恢复：先把这一屏板书存好再清空，下节课一键找回
            if (_cfg.RestoreBoard && _layer.StrokeCount > 0)
            {
                _layer.SaveSession();
                _layer.Clear();
            }
            _layer.Leave();
            _escHook.Uninstall();
            _annotating = false;
            _eraser = false;
            _clickThrough = false;
            Build();
            Log.Info("退出批注");
        }
        else
        {
            _annotating = true;
            _layer.Enter();
            if (_cfg.RulerMode != "off") _layer.SetRuler(_cfg.RulerMode);
            _escHook.Install();
            Build();
            KeepOnTop();
            // 进批注就把「批注笔」收纳栏摆到主栏左边，跟截图里一样是伸出来的
            if (_tools is null || !_tools.IsVisible) ToggleTools();
            ShowToast("批注中：Esc 退出 ·「穿透」可操作下面课件");
            Log.Info("进入批注");
        }
    }

    /// <summary>
    /// 主栏自己处理拖动：按下记住起点，按住移动才挪窗，松手时位置没变才算一次点击。
    /// 不用 BeginMoveDrag——它会进入系统拖窗循环，松手事件被吃掉，点圆牌就展不开。
    /// </summary>
    private void HookLongPress(Control root)
    {
        root.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (!Ui.IsPress(e, this)) return;
            _lpStart = e.GetPosition(this);
            _lpArmed = true;
            var token = ++_lpToken;
            Avalonia.Threading.DispatcherTimer.RunOnce(() =>
            {
                if (_lpToken != token || !_lpArmed) return;
                _lpFired = true;
                Log.Info("主栏长按 → 菜单");
                ShowCapsuleMenu();
            }, TimeSpan.FromMilliseconds(480));
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);

        root.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (!_lpArmed) return;
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - _lpStart.X) + Math.Abs(p.Y - _lpStart.Y) > 10) StopLongPress();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);

        root.AddHandler(InputElement.PointerReleasedEvent, (_, _) => StopLongPress(),
            Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
    }

    private void StopLongPress() => _lpArmed = false;

    private void CapsulePress(PointerPressedEventArgs e, Control owner)
    {
        if (!Ui.IsPress(e, this)) return;
        _pressPos = Position;
        _capsuleFrom = e.GetPosition(this);
        _capsuleDragging = true;
        _capsuleTouch = e.Pointer.Type is PointerType.Touch or PointerType.Pen;
        e.Pointer.Capture(owner);
    }

    private void CapsuleMove(PointerEventArgs e)
    {
        if (!_capsuleDragging) return;
        var p = e.GetPosition(this);
        var scale = RenderScaling <= 0 ? 1 : RenderScaling;
        var dx = (p.X - _capsuleFrom.X) * scale;
        var dy = (p.Y - _capsuleFrom.Y) * scale;
        var threshold = _capsuleTouch ? 10 : 3;
        if (Math.Abs(dx) < threshold && Math.Abs(dy) < threshold) return;
        Position = new PixelPoint((int)(_pressPos.X + dx), (int)(_pressPos.Y + dy));
    }

    private void CapsuleRelease(PointerReleasedEventArgs e)
    {
        if (!_capsuleDragging) return;
        _capsuleDragging = false;
        e.Pointer.Capture(null);
        if (_lpFired) { _lpFired = false; return; }
        if (Position == _pressPos) ToggleExpand();
        _cfg.CapsuleX = Position.X;
        _cfg.CapsuleY = Position.Y;
        _cfg.Save();
    }

    /// <summary>调试用（--annotate）：直接进批注模式，省得手点主栏。</summary>
    public void ToggleAnnotateDebug() => ToggleAnnotate();

    public void OpenDrawKitDebug() => ToggleDrawKit();

    public void CloseToolsDebug()
    {
        _tools?.Close();
        _tools = null;
    }

    /// <summary>调试用：直接选一个形状。</summary>
    public void SetShapeDebug(string name)
    {
        if (_layer is null) return;
        if (!Enum.TryParse<ShapeKind>(name, true, out var kind)) return;
        _layer.SetShapeKind(kind);
    }

    /// <summary>调试用：直接往画布摆一套形状。</summary>
    public void AddShapeDemo()
    {
        if (_layer is null) return;
        var accent = StpTheme.Current.Accent;
        var w = _layer.Bounds.Width;
        var h = _layer.Bounds.Height;
        void Put(ShapeKind kind, double x, double y, double dw, double dh, Color color)
        {
            _layer.AddShape(new ShapeObj
            {
                Kind = kind,
                A = new Point(x, y),
                B = new Point(x + dw, y + dh),
                Stroke = color,
                Width = 3
            });
        }

        Put(ShapeKind.Rect, w * 0.06, h * 0.10, 150, 100, accent);
        Put(ShapeKind.RoundRect, w * 0.06 + 190, h * 0.10, 150, 100, Colors.OrangeRed);
        Put(ShapeKind.Ellipse, w * 0.06, h * 0.10 + 150, 150, 100, Colors.DodgerBlue);
        Put(ShapeKind.Triangle, w * 0.06 + 190, h * 0.10 + 150, 150, 120, Colors.SeaGreen);
        Put(ShapeKind.Diamond, w * 0.06, h * 0.10 + 320, 150, 120, Colors.MediumPurple);
        Put(ShapeKind.Star, w * 0.06 + 190, h * 0.10 + 320, 140, 130, Colors.Gold);
        Put(ShapeKind.Arrow, w * 0.06, h * 0.10 + 490, 320, 60, Colors.Crimson);
    }

    /// <summary>调试用：直接往画布插一条函数曲线。</summary>
    public void AddFunctionDebug(string expr)
    {
        if (_layer is null) return;
        var plot = new FnPlot
        {
            Expr = expr,
            Origin = new Point(_layer.Bounds.Width * 0.45, _layer.Bounds.Height * 0.55),
            Color = StpTheme.Current.Accent
        };
        plot.Compile();
        _layer.AddFunction(plot);
    }

    /// <summary>超级恢复：把上一次退出批注时的板书放回画布。</summary>
    private void SuperRestore()
    {
        if (!_layer.RestoreSession())
        {
            ShowToast("没有可恢复的板书");
            return;
        }
        ShowToast("已恢复上一次板书");
    }

    private void ToggleClickThrough()
    {
        _clickThrough = !_clickThrough;
        _layer.SetClickThrough(_clickThrough);
        Build();
        KeepOnTop();
        ShowToast(_clickThrough ? "已穿透：点击落到下面的课件，批注仍在" : "已关闭穿透");
    }

    /// <summary>
    /// 置顶组里的顺序（后压的在上）：批注层 → 主栏 → 设置页。
    /// 设置页必须在最上面，否则批注画布会盖住它，连右上角的 ✕ 都点不到。
    /// </summary>
    private void KeepOnTop()
    {
        var layer = _layer.Handle;
        if (layer != IntPtr.Zero) NativeMethods.BringToTop(layer);

        // 批注笔收纳栏、右键菜单都要压在画布上面，不然点不动
        var tools = _tools is { IsVisible: true } ? _tools.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero : IntPtr.Zero;
        if (tools != IntPtr.Zero) NativeMethods.BringToTop(tools);

        // 形状 · 函数 · 尺规 面板同样要压在画布上，否则点不到
        var kit = _drawKit is { IsVisible: true } ? _drawKit.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero : IntPtr.Zero;
        if (kit != IntPtr.Zero) NativeMethods.BringToTop(kit);
        var menu = _menu is { IsVisible: true } ? _menu.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero : IntPtr.Zero;
        if (menu != IntPtr.Zero) NativeMethods.BringToTop(menu);

        var me = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (me != IntPtr.Zero) NativeMethods.BringToTop(me);

        var settings = _settings?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (settings != IntPtr.Zero) NativeMethods.BringToTop(settings);
    }

    /// <summary>右键主栏出菜单：自己画一个置顶小窗，系统 ContextMenu 会被批注画布挡住点不到。</summary>
    private void OnCapsuleRightClick(object? sender, PointerPressedEventArgs e)
    {
        var pt = e.GetCurrentPoint(this);
        if (!pt.Properties.IsRightButtonPressed) return;

        e.Handled = true;
        if (_menu is not null && _menu.IsVisible) { _menu.Close(); _menu = null; return; }

        ShowCapsuleMenu();
    }

    private void ShowCapsuleMenu()
    {
        if (_menu is not null && _menu.IsVisible) { _menu.Close(); _menu = null; return; }
        Ui.SuppressClicksUntil = DateTime.UtcNow.AddMilliseconds(700);
        Log.Info("主栏菜单：展开");
        _menu = new MenuPopupWindow(new (string, Action)[]
        {
            (_expanded ? "收起收纳栏" : "展开收纳栏", ToggleExpand)
        });
        _menu.Closed += (_, _) => { _menu = null; KeepOnTop(); };
        var scaling = (Screens.Primary?.Scaling ?? 1);
        _menu.ShowAt(new PixelPoint(Position.X - (int)(150 * scaling), Position.Y + (int)(40 * scaling)));
        KeepOnTop();
    }

    private void ToggleEraser()
    {
        _eraser = !_eraser;
        _layer.SetEraser(_eraser);
        Build();
    }

    /// <summary>笔宽 / 橡皮大小的浮动面板，贴着主栏左侧。</summary>
    private void ToggleTools()
    {
        if (_tools is not null && _tools.IsVisible)
        {
            _tools.Close();
            _tools = null;
            return;
        }
        _tools = new ToolPopupWindow(_cfg);
        _tools.Closed += (_, _) => _tools = null;
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        var scaling = screen?.Scaling ?? 1;
        _tools.ShowBeside(Position, S(92) * scaling, scaling);
    }

    /// <summary>形状 / 函数 / 尺规 面板。</summary>
    private void ToggleDrawKit()
    {
        if (_layer is null) return;
        if (_drawKit is not null && _drawKit.IsVisible)
        {
            _drawKit.Close();
            _drawKit = null;
            _layer.SetShapeKind(null);
            return;
        }
        // 尺规、形状、函数都画在批注画布上，没进批注先补一刀
        if (!_annotating) ToggleAnnotate();
        // 笔收纳栏和工具面板都贴主栏左侧，不能同时挂着
        if (_tools is not null)
        {
            _tools.Close();
            _tools = null;
        }
        _drawKit = new DrawKitWindow(_layer, _cfg, Snip, Freeze, ToggleClickThrough, ToggleExpand);
        _drawKit.Closed += (_, _) =>
        {
            _drawKit = null;
            _layer.SetShapeKind(null);
        };
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        var scaling = screen?.Scaling ?? 1;
        _drawKit.ShowBeside(Position, S(92) * scaling, scaling);
        Build();
    }

    /// <summary>尺规三态循环：关 → 直尺 → 量角器 → 关。</summary>
    private void ToggleRuler()    {
        var next = _layer.RulerMode switch
        {
            "off" => "line",
            "line" => "protractor",
            _ => "off"
        };
        _layer.SetRuler(next);
        _cfg.RulerMode = next;
        _cfg.Save();
        Build();
        ShowToast(next switch
        {
            "line" => "直尺：拖尺子移动、滚轮转向，笔碰尺边会吸附成直线",
            "protractor" => "量角器：拖动移动、滚轮转向",
            _ => "已收起尺规"
        });
    }

    /// <summary>截图：先把自己藏起来，再框选，框完进剪贴板并落盘。</summary>
    private async void Snip()
    {
        try
        {
            var area = ScreenCapture.FullPixels(this);
            var scaling = (Screens.Primary ?? Screens.All.First()).Scaling;
            var layerWasVisible = _annotating;
            _layer.Hide();
            Hide();
            await Task.Delay(220);

            var shot = ScreenCapture.Capture(area);
            if (shot is null)
            {
                Show();
                if (layerWasVisible) _layer.Show();
                KeepOnTop();
                ShowToast("抓屏失败，看看显卡驱动或权限");
                return;
            }

            var snip = new SnipLayer(shot, area, scaling, path =>
            {
                Show();
                if (layerWasVisible) _layer.Show();
                KeepOnTop();
                ShowToast(path is null ? "已取消截图" : $"截图已复制并保存：{Path.GetFileName(path)}");
            });
            snip.Closed += (_, _) =>
            {
                if (!IsVisible) Show();
                if (layerWasVisible && !_layer.IsVisible) _layer.Show();
                KeepOnTop();
            };
            snip.Show();
        }
        catch (Exception ex)
        {
            Log.Error("截图失败", ex);
            Show();
            ShowToast("截图失败，看日志");
        }
    }

    /// <summary>定格：把当前画面拍下来铺成一层，讲课时画面就不动了。</summary>
    private async void Freeze()
    {
        try
        {
            var area = ScreenCapture.WorkAreaPixels(this);
            var scaling = (Screens.Primary ?? Screens.All.First()).Scaling;
            Hide();
            await Task.Delay(200);
            var shot = ScreenCapture.Capture(area);
            Show();

            if (shot is null)
            {
                ShowToast("定格失败：抓不到屏幕");
                KeepOnTop();
                return;
            }

            if (_annotating)
            {
                _layer.Leave();
                _escHook.Uninstall();
                _annotating = false;
                _eraser = false;
                _clickThrough = false;
                Build();
            }

            _freeze = new FreezeLayer(shot, area, scaling);
            _freeze.Closed += (_, _) => _freeze = null;
            _freeze.Show();
            KeepOnTop();
            ShowToast("已定格：点一下画面或 Esc 恢复");
            Log.Info("定格");
        }
        catch (Exception ex)
        {
            Log.Error("定格失败", ex);
            ShowToast("定格失败，看日志");
        }
    }

    public void OpenRollCall()
    {
        if (_roll is not null && _roll.IsVisible)
        {
            _roll.Activate();
            return;
        }
        _roll = new RollCallWindow(_cfg);
        _roll.Closed += (_, _) => _roll = null;
        _roll.Show();
    }

    public void OpenSettings(string? startPageId = null)
    {
        Log.Info($"打开设置页（起始页 {startPageId ?? "默认"}）");
        if (_settings is not null && _settings.IsVisible)
        {
            _settings.Activate();
            KeepOnTop();
            return;
        }
        try
        {
            _settings = new SettingsWindow(_cfg, startPageId);
        }
        catch (Exception ex)
        {
            // 某一页画崩了不能让整窗消失，记日志、给个提示就退回主栏
            Log.Error("设置页打开失败", ex);
            ShowToast("设置页打开失败，详情见日志");
            return;
        }
        _settings.Closed += (_, _) =>
        {
            _settings = null;
            KeepOnTop(); // 设置页关掉，批注层回到直接压在下面
        };
        // 设置页每次被点回来都重压一次，保证它不会掉到画布下面
        _settings.Activated += (_, _) => KeepOnTop();
        _settings.Show();
        _settings.Activate();
        KeepOnTop();
    }

    /// <summary>设置页改了尺规默认值后，同步到批注层。</summary>
    public void ApplyRulerFromConfig()
    {
        if (_annotating) _layer.SetRuler(_cfg.RulerMode);
    }

    public void ShowToast(string message)
    {
        _toast ??= new ToastWindow();
        _toast.ShowMessage(message, this);

        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer?.Stop();
            _toast?.Hide();
        };
        _toastTimer.Start();
    }

    public void RestartApp()
    {
        try
        {
            var exe = AppPaths.AppExe;
            Program.ReleaseSingle();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Arguments = "--restart"
            });
        }
        catch (Exception ex) { Log.Error("重启失败", ex); }
        App.Settings.Save();
        Environment.Exit(0);
    }
}

















