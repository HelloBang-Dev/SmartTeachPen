using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SmartTeachPen.App;

public sealed class MainWindow : Window
{
    private readonly AppSettings _cfg;
    private readonly AnnotationLayer _layer;
    private bool _expanded;
    private bool _annotating;
    private bool _eraser;
    /// <summary>形状选择模式：画布上只认图形，点空白不落笔。</summary>
    private bool _shapeSelect;
    private bool _clickThrough;
    private PixelPoint _pressPos;
    private bool _capsuleDragging;
    private Point _capsuleFrom;
    private PixelPoint _pressScreen;
    private PixelPoint? _lastMoveScreen;
    private PixelPoint _dbgTarget;
    private bool _capsuleMoved;
    private bool _capsuleTouch;
    private Point _lpStart;
    private bool _lpArmed;
    private int _lpToken;
    private bool _lpFired;
    private SettingsWindow? _settings;
    /// <summary>设置页开着：主栏整条退到后面，不跟设置页抢最上层。</summary>
    private bool _settingsOpen;
    private ToastWindow? _toast;
    private DispatcherTimer? _toastTimer;
    private readonly EscHook _escHook = new();
    private ToolPopupWindow? _tools;
    private DrawKitWindow? _drawKit;
    private MenuPopupWindow? _menu;
    private RollCallOverlay? _roll;
    private int _stiWait;
    private FreezeLayer? _freeze;
    private bool _presenting;
    private bool _hiddenForShow;
    private DispatcherTimer? _watch;
    // 切模式只切这两块的显隐，主栏控件不重建
    private StackPanel? _paneNormal;
    private StackPanel? _paneAnnot;
    private Ui.CapButton? _btnAnnotate;
    private Border? _btnEraser;
    private Control? _eraserIcon;
    /// <summary>「形状选择」这颗（画布上有图形时才存在）＋它的矢量图标，用来跟着模式变亮/变暗。</summary>
    private Control? _btnShape;
    private Control? _shapeIcon;

    private Palette P => StpTheme.Current;
    private double S(double v) => v * _cfg.Scale;

    public bool Annotating => _annotating;

    /// <summary>手掌擦自检（--palm-test）：切进批注态，铺线再模拟手掌擦。</summary>
    public void PalmSelfTest(bool erase = true)
    {
        if (!_annotating) ToggleAnnotate();
        DispatcherTimer.RunOnce(() => _layer.Ink.PalmSelfTest(erase), TimeSpan.FromMilliseconds(600));
    }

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

        // 键盘改笔/色/粗细后，主栏与收纳栏跟着刷新，状态不会对不上（只切状态，不重建整条）
        _layer.ToolChanged += () =>
        {
            ApplyMode();
            if (_tools is { IsVisible: true }) ShowToolPanel(_eraser ? "eraser" : "pen");
            KeepOnTop();
        };
        _layer.ToggleEraserRequested += ToggleEraser;
        _layer.ToggleRulerRequested += ToggleRuler;
        _layer.PenWidthChanged += w => ShowToast($"笔粗 {w:0.#}");
        // 一落笔 / 点一下画布，笔·橡皮收纳栏就收回主栏；再点主栏上亮着的按钮才弹回来
        _layer.Ink.Pressed += StowTools;
        // 画布上刚画出一个图形（或最后一个图形被擦掉）时，主栏要重排一次：
        // 「形状选择」这颗只在有图形的时候出现
        _layer.ShapePresenceChanged += () => Dispatcher.UIThread.Post(() =>
        {
            try { Build(); } catch (Exception ex) { Log.Error("主栏按形状状态重排失败", ex); }
        }, DispatcherPriority.Background);

        Title = "SmartTeachPen";
        Icon = AppIcons.Window;
        SystemDecorations = SystemDecorations.None;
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

        // 拖动诊断：把每帧"我要求的位置"和"窗口实际落到的位置"都记下来。
        // 两者不一致就说明有别的东西在改 Position（系统重排、别的代码钉位置），一眼能看出来。
        PositionChanged += (_, _) =>
        {
            if (_capsuleDragging)
                Log.Info($"拖动位置：目标 {_dbgTarget.X},{_dbgTarget.Y} → 实际 {Position.X},{Position.Y}");
        };

        Closed += (_, _) =>
        {
            StpTheme.Changed -= Rebuild;
            WeatherService.Changed -= OnWeatherChanged;
        };

        // 高度一变就按球心重新摆顶边：内容变长（天气两行、按钮增减）、收展切换都不会让球挪位
        SizeChanged += (_, _) => { ApplyFromBall(); RememberHeights(); };

        PlaceCapsule();   // 先按记忆摆好再长出来，窗口就不会"先出现在上面、再掉到记忆位置"
        // 位置定好之前别让用户看见第一帧（Avalonia 是先 Show 再触发 Opened）
        Opacity = 0;
        Build();
        Opened += (_, _) =>
        {
            PlaceCapsule();
            // 位置摆稳了再显形，避免"先闪在默认位置一下再跳过去"
            Dispatcher.UIThread.Post(() => { ApplyFromBall(); Opacity = 1; }, DispatcherPriority.Loaded);
            // 1.6 秒巡一次：① 把主栏重新顶到最上面（课件、放映器老爱抢）；② 判断是不是在放映，放映就切底栏
            _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            _watch.Tick += (_, _) => Watch();
            _watch.Start();
            // 截图核对用：STP_TOGGLE_EXPAND=<秒> 启动后自动切换一次展开 / 收纳
            var dbgToggle = Environment.GetEnvironmentVariable("STP_TOGGLE_EXPAND");
            if (int.TryParse(dbgToggle, out var sec) && sec > 0)
                DispatcherTimer.RunOnce(ToggleExpand, TimeSpan.FromSeconds(sec));
        };
        Closed += (_, _) => _watch?.Stop();
    }

    /// <summary>巡一次：保置顶 + 放映检测。</summary>
    private int _watchTicks;

    private void Watch()
    {
        // 放映中主栏是收起的，这时也得继续巡，否则永远等不到放映结束
        if (!IsVisible && !_hiddenForShow) return;
        _watchTicks++;
        var firstTick = _watchTicks == 1;

        // 置顶保活不再每次心跳都做：以前每 1.6 秒对最多 6 个窗口各来一次 SetWindowPos，
        // 等于每 1.6 秒让桌面重排一次 z 序，用户感觉就是一秒半顿一下。
        // 现在只在批注/浮层正开着时，每 3 次心跳（≈4.8 秒）保活一次。
        var overlaysOn = _annotating || _tools is { IsVisible: true } || _drawKit is { IsVisible: true };
        if (!_hiddenForShow && overlaysOn && (firstTick || _watchTicks % 3 == 0)) KeepOnTop();

        // 放映检测要枚举窗口，隔一次心跳做一次就够了
        if (!firstTick && _watchTicks % 2 != 0) return;
        var presenting = NativeMethods.Presenting();
        if (presenting != _presenting) SetPresenting(presenting);
    }

    /// <summary>PPT / WPS 放映时主栏整条收起：底栏由 SmartTeachPPT 的深色横条提供，别再叠一条浅色的。</summary>
    private void SetPresenting(bool on)
    {
        _presenting = on;
        if (on)
        {
            _hiddenForShow = true;
            Hide();
            Log.Info("检测到放映，主栏收起，底栏交给 SmartTeachPPT");
            return;
        }

        _hiddenForShow = false;
        Show();
        Build();
        Dispatcher.UIThread.Post(PlaceCapsule, DispatcherPriority.Loaded);
        Log.Info("放映结束，主栏回到右侧竖条");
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
        var ball = IsVisible ? CurrentBallY() : 0;
        _expanded = on;
        _cfg.Expanded = on;
        _cfg.Save();
        if (ball > 0) AnimateCapsule(ball);
        else Build();
    }

    /// <summary>设置页「重置主栏位置」：清掉记忆坐标，放回默认的右侧靠上。</summary>
    public void ResetCapsulePosition()
    {
        _cfg.CapsuleX = -1;
        _cfg.CapsuleY = -1;
        _cfg.Save();
        PlaceCapsule();
    }

    /// <summary>底部那颗圆球的球心离窗口底边多少 DIP —— 展开态是胶囊里那颗 badge，收纳态是整张圆牌。</summary>
    private double BallCenterFromBottom() =>
        (!_presenting && !_expanded && !_annotating) ? S(52) : S(70);

    /// <summary>球心屏幕 Y（像素）。这是主栏位置的唯一真相：高度怎么变都由它反推窗口顶边，球自然不动。</summary>
    private double _ballY;

    /// <summary>
    /// 主栏此刻真正待在（或目标落在）的那块屏。多显示器缩放不一致时，
    /// 任何"按主屏算"的地方都会在跨屏后算错边界和物理尺寸，统一走这里。
    /// </summary>
    private Screen? CapsuleScreen(PixelPoint? probe = null)
    {
        var p = probe ?? new PixelPoint(
            Position.X + (int)Math.Max(1, Bounds.Width * 0.5),
            Position.Y + (int)Math.Max(1, Bounds.Height * 0.5));
        return Screens.ScreenFromPoint(p) ?? Screens.ScreenFromWindow(this) ?? Screens.Primary;
    }

    /// <summary>主栏此刻所在屏的缩放系数（跨屏后不能再用窗口旧的 RenderScaling）。</summary>
    private double CapsuleScale()
    {
        var s = CapsuleScreen()?.Scaling ?? RenderScaling;
        return s > 0 ? s : 1;
    }

    /// <summary>把球心夹进工作区：主栏不能顶出屏幕上沿，球也不能沉到任务栏下面。</summary>
    private double ClampBall(double ball, double hPx, double offPx)
    {
        if (CapsuleScreen() is not { } s) return ball;
        var scr = s.Scaling > 0 ? s.Scaling : 1;
        var wa = s.WorkingArea;
        var m = 4 * scr;
        // 离底预留按"最靠下的那种状态"算（展开态球离底更远），这样收纳状态下摆到底，
        // 点开时也不会因为空间不够把球往上顶一下。
        var reserve = Math.Max(offPx, S(70) * scr);
        var lowest = wa.Y + m + (hPx - offPx);
        var highest = wa.Y + wa.Height - m - reserve;
        return highest > lowest ? Math.Clamp(ball, lowest, highest) : ball;
    }

    /// <summary>按球心摆窗口。高度变化（内容长了、收展切换、天气刷新）时只挪窗口顶边，球心一动不动。</summary>
    private void ApplyFromBall(double ballY = 0)
    {
        if (_presenting || _capsuleAnimating || _capsuleDragging) return;
        var scr = CapsuleScreen()?.Scaling ?? RenderScaling;
        if (scr <= 0) scr = 1;
        var hPx = Bounds.Height * scr;
        if (hPx <= 1) return;
        var offPx = BallCenterFromBottom() * scr;
        if (ballY > 0) _ballY = ballY;
        var ball = _ballY > 0 ? _ballY : Position.Y + hPx - offPx;
        ball = ClampBall(ball, hPx, offPx);
        _ballY = ball;
        var y = (int)Math.Round(ball - (hPx - offPx));
        if (Position.Y != y) Position = new PixelPoint(Position.X, y);
    }

    private void Build(double anchorBallY = 0)
    {
        // 重建会改窗口高度；位置一律交给球心（ApplyFromBall）来定，不再"记住顶边再放回"
        void RestoreAfterBuild()
        {
            if (_capsuleAnimating) return;
            Dispatcher.UIThread.Post(() => ApplyFromBall(anchorBallY), DispatcherPriority.Background);
        }

        Ui.ShowCaptions = _cfg.CapsuleLabels;
        // 收纳态：整条收成一颗圆牌（logo + SmartTeachPen BETA），点一下展开，按住能拖
        if (!_presenting && !_expanded && !_annotating)
        {
            BuildCollapsed();
            Dispatcher.UIThread.Post(ClampOnScreen, DispatcherPriority.Loaded);
            RestoreAfterBuild();
            return;
        }

        // 窗口比胶囊宽一档：底部那颗圆球直径要大于胶囊，探出两侧才像把手
        if (!_presenting) Width = S(116);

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

        // 三颗模式钮（选择 / 批注 / 橡皮）常驻同一位置，切模式只切下面两块内容的显隐，
        // 不再整条胶囊重建 —— 那是「点半天才反应」的主要来源。
        var modes = new StackPanel { Spacing = S(8), VerticalAlignment = VerticalAlignment.Center };
        var normal = new StackPanel { Spacing = S(8), VerticalAlignment = VerticalAlignment.Center };
        var annot = new StackPanel { Spacing = S(8), VerticalAlignment = VerticalAlignment.Center };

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
            if (button is null) continue;
            if (id is CapsuleCatalog.Select or CapsuleCatalog.Annotate or CapsuleCatalog.Eraser)
            {
                modes.Children.Add(button);
                // 「形状选择」紧跟「选择」：画布上有图形时才出现，点它专门挑、拖图形
                if (id == CapsuleCatalog.Select && _layer.ShapeCount > 0 && (_expanded || _annotating))
                {
                    var on = _layer.ShapeSelect;
                    var shapeIcon = CapsuleIcons.SelectShape(19 * _cfg.Scale, StpTheme.Brush(on ? P.Accent : P.Text));
                    var shapeCap = IconCap(shapeIcon, "形状选择", TapShapeSelect,
                        accentWhenActive: true, active: on, caption: "形状");
                    _shapeIcon = shapeIcon;
                    _btnShape = shapeCap;
                    modes.Children.Add(shapeCap);
                }
            }
            else
            {
                normal.Children.Add(button);
            }
        }

        // 批注模式专属工具：随模式显隐，不进组件库
        annot.Children.Add(new Ui.CapButton("\uE7A7", "撤销", () => _layer.Undo(), _cfg.Scale, P));
        annot.Children.Add(new Ui.CapButton("\uE74D", "清屏", () => _layer.Clear(), _cfg.Scale, P));
        annot.Children.Add(new Ui.CapButton("\uE777", "超级恢复", SuperRestore, _cfg.Scale, P));
        // 尺规、形状、函数都在「工具」圆牌里，批注栏不再重复放
        annot.Children.Add(new Ui.CapButton("\uE722", "截图", Snip, _cfg.Scale, P));
        annot.Children.Add(new Ui.CapButton("\uE769", "定格", Freeze, _cfg.Scale, P));
        var throughBtn = new Ui.CapButton("\uE8B7", "穿透", ToggleClickThrough, _cfg.Scale, P, accentWhenActive: true);
        throughBtn.Active = _clickThrough;
        annot.Children.Add(throughBtn);

        foreach (var item in App.Plugins.CapsuleItems)
        {
            // 插件的入口（拦截 / 扩展市场 / 作业看板 …）默认不上主栏，要自己在编辑界面里加
            if (!CapsuleCatalog.ExplicitlyAdded(_cfg, item.Id)) continue;
            var captured = item;
            normal.Children.Add(new Ui.CapButton(captured.Glyph, captured.Tip, captured.OnInvoke, _cfg.Scale, P));
        }

        stack.Children.Add(modes);
        stack.Children.Add(normal);
        stack.Children.Add(annot);

        _paneNormal = normal;
        _paneAnnot = annot;
        normal.IsVisible = _expanded || _annotating;
        annot.IsVisible = _annotating;


        // 收尾那颗品牌圆牌：直径比胶囊还宽，压在底边当「盖子」，一眼看出是能抓的把手。
        // 竖条时它不进滚动内容（否则超出胶囊的部分会被 ScrollViewer 裁掉），改由外层 Grid 叠在底部。
        Control? inlineBadge = null;
        if (_presenting)
        {
            inlineBadge = LogoBadge();
            stack.Children.Add(inlineBadge);
        }
        else
        {
            // 球的上半截在胶囊里，给这半截让个位，别让最后一个按钮被压住
            stack.Children.Add(new Border { Height = S(54) + S(12), Background = Brushes.Transparent });
        }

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
            // 胶囊本体保持细条，窗口留出的宽度给底部圆球探出去
            Width = _presenting ? double.NaN : S(92),
            HorizontalAlignment = HorizontalAlignment.Center,
            // 上下都收成半圆：竖条就是一支完整的胶囊，两端都是圆弧，不再有方角
            CornerRadius = _presenting
                ? new CornerRadius(S(30))
                : new CornerRadius(S(46)),
            Background = StpTheme.Brush(P.Surface),
            BorderBrush = StpTheme.Brush(P.Border),
            BorderThickness = new Thickness(1),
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

        // 竖条：圆球挂在窗口层（挂在胶囊里就探不出底边），球心正好落在胶囊底沿，
        // 上半截藏在胶囊内、下半截露出来当把手，球比胶囊宽，把胶囊底部的圆角完全盖住
        var host = new Grid();
        if (!_presenting)
        {
            root.Margin = new Thickness(0, 0, 0, S(58));
            var ball = LogoBadge();
            ball.VerticalAlignment = VerticalAlignment.Bottom;
            ball.HorizontalAlignment = HorizontalAlignment.Center;
            ball.Margin = new Thickness(0, 0, 0, S(4));
            host.Children.Add(root);
            host.Children.Add(ball);
        }

        root.AddHandler(InputElement.PointerPressedEvent, OnCapsuleRightClick, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        HookLongPress(root);
        Content = _presenting ? root : host;
        Dispatcher.UIThread.Post(ClampOnScreen, DispatcherPriority.Loaded);
        RestoreAfterBuild();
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
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel
            {
                Spacing = S(3),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children = { mark, word }
            }
        };

        face.PointerPressed += (_, e) => CapsulePress(e, face);
        face.PointerMoved += (_, e) => CapsuleMove(e);
        face.PointerReleased += (_, e) => CapsuleRelease(e);
        face.AddHandler(InputElement.PointerPressedEvent, OnCapsuleRightClick, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        HookLongPress(face);
        Content = face;
    }

    /// <summary>胶囊最底下那颗品牌圆牌：圆球带轮廓，看得出手能抓；按住拖动挪窗口，点一下展开/收纳。</summary>
    private Control LogoBadge()
    {
        var size = S(_presenting ? 44 : 108);
        var rim = Math.Max(1, S(1.2));
        var badge = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, S(_presenting ? 4 : 8), 0, S(_presenting ? 4 : 12)),
            // 圆球给一点底色 + 一圈轮廓，跟上面那排平铺按钮区分开，一眼看出它是能抓的把手
            Background = StpTheme.Brush(P.SurfaceAlt),
            BorderBrush = StpTheme.Brush(P.TextMuted),
            BorderThickness = new Thickness(rim),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new Image
            {
                Source = AppIcons.Mark,
                Width = S(_presenting ? 22 : 54),
                Height = S(_presenting ? 22 : 44),
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        // 指针一靠近轮廓就亮成主题色：告诉用户这颗球是可以抓的
        badge.PointerEntered += (_, _) => badge.BorderBrush = StpTheme.Brush(P.Accent);
        badge.PointerExited += (_, _) =>
        {
            if (!_capsuleDragging) badge.BorderBrush = StpTheme.Brush(P.TextMuted);
        };
        // 圆牌当把手用：拖动挪窗口，点一下（没挪动）展开 / 收纳，不再跳设置
        badge.PointerPressed += (_, e) =>
        {
            badge.BorderBrush = StpTheme.Brush(P.Accent);
            CapsulePress(e, badge);
        };
        badge.PointerMoved += (_, e) => CapsuleMove(e);
        badge.PointerReleased += (_, e) =>
        {
            badge.BorderBrush = StpTheme.Brush(P.TextMuted);
            CapsuleRelease(e);
        };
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
                // 文案固定成「批注」，进出都点同一颗，靠 active 底色表示当前在不在批注
                var btn = new Ui.CapButton(def.Glyph, "批注（再点一下退出）",
                    TapAnnotate, _cfg.Scale, P, accentWhenActive: true);
                btn.Active = _annotating && !_eraser;
                _btnAnnotate = btn;
                return btn;
            }

            case CapsuleCatalog.Eraser:
            {
                var icon = EraserIcon();
                var cap = IconCap(icon, "橡皮（面积擦）",
                    TapEraser, accentWhenActive: true, active: _eraser, caption: "橡皮");
                _eraserIcon = icon;
                _btnEraser = cap;
                return cap;
            }

            case CapsuleCatalog.RollCall:
                return new Ui.CapButton(def.Glyph, def.Tip, () => OpenRollCall(), _cfg.Scale, P);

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

    /// <summary>
    /// 点「批注」：在橡皮上就是切回笔（画布继续批注，只是不再擦）；
    /// 不在橡皮才走原来的「进/退批注」。
    /// </summary>
    private void TapAnnotate()
    {
        // 手上还挂着「画形状」的档就先切回笔：不清掉的话画布永远优先画形状，
        // 批注按钮点了等于没反应（这是用户报的「选了形状切不了批注」）。
        _layer.SetShapeKind(null);
        if (_annotating && _eraser)
        {
            _eraser = false;
            _layer.SetEraser(false);
            _layer.SetShapeSelect(false);
            ApplyMode();
            ShowToolPanel("pen");
            KeepOnTop();
            ShowToast("笔模式：可以批注了");
            return;
        }
        if (_annotating)
        {
            // 形状选择档里点「批注」= 回到笔：那一档只认图形、点空白不落笔，先退出来再给笔
            if (_layer.ShapeSelect)
            {
                _layer.SetShapeSelect(false);
                ApplyMode();
                Build();
                ShowToolPanel("pen");
                KeepOnTop();
                ShowToast("笔模式：可以批注了");
                return;
            }
            // 批注中再点一次「批注」：面板收着就原样弹回来，弹着就收起来。
            // 退出批注走 Esc 或「选择」，不再靠这个按钮，免得贴着笔改参数时误退。
            ToggleTools();
            KeepOnTop();
            return;
        }
        ToggleAnnotate();
    }

    /// <summary>选择 = 鼠标模式：退出批注、关掉穿透，鼠标交回系统。</summary>
    private void SelectMode()
    {
        // 画布上还有图形：主栏就保持展开，让「形状选择」这些按钮还在，随时能回去挑图形
        if (_layer.ShapeCount > 0 && !_expanded)
        {
            _expanded = true;
            _cfg.Expanded = true;
            _cfg.Save();
        }
        if (_annotating) ToggleAnnotate();
        if (_clickThrough) ToggleClickThrough();
        _eraser = false;
        // 画布也要真的退出橡皮，否则下次进批注还是擦不掉这个残留
        _layer.SetEraser(false);
        _layer.SetShapeSelect(false);
        // 退出「画形状」档，否则回到批注也只会继续画形状
        _layer.SetShapeKind(null);
        Build();
        KeepOnTop();
        ShowToast("鼠标模式：可以正常点选了");
    }

    /// <summary>点橡皮：没在批注就先开批注，然后弹「橡皮」面板（不是笔面板）；已经在批注就直接切橡皮。</summary>
    private void TapEraser()
    {
        // 同批注：挂着画形状的档时先回到自由手，不然按下就被形状拖建抢走，橡皮根本擦不动
        _layer.SetShapeKind(null);
        if (!_annotating)
        {
            ToggleAnnotate();
            _eraser = true;
            _layer.SetEraser(true);
            _layer.SetShapeSelect(false);
            ApplyMode();
            ShowToolPanel("eraser");
            KeepOnTop();
            ShowToast("橡皮已打开：拖过去就是面积擦");
            return;
        }
        if (!_eraser)
        {
            _eraser = true;
            _layer.SetEraser(true);
            _layer.SetShapeSelect(false);
            ApplyMode();
            ShowToolPanel("eraser");
            KeepOnTop();
            return;
        }
        // 已经是橡皮：点一次收回去，再点一次弹回来
        ToggleTools();
        KeepOnTop();
    }

    /// <summary>
    /// 点「形状选择」：进批注，但这一档不是要画，是专门挑 / 拖画布上已经画好的图形，
    /// 点空白不会落笔。再点一次退出，回到正常批注笔。
    /// </summary>
    private void TapShapeSelect()
    {
        // 不管进还是退，形状面板一律先收掉：面板不能继续压在画布上挡手
        CloseDrawKit();

        if (_layer.ShapeSelect)
        {
            _layer.SetShapeSelect(false);
            Build();
            KeepOnTop();
            ShowToast("退出形状选择：可以继续批注了");
            return;
        }

        if (!_annotating) ToggleAnnotate();
        _eraser = false;
        _layer.SetEraser(false);
        _layer.SetShapeKind(null);
        _layer.SetShapeSelect(true);
        // 形状选择不需要笔面板挡在画布上
        StowTools();
        Build();
        KeepOnTop();
        ShowToast("形状选择：点中图形直接拖，点空白不落笔");
    }

    /// <summary>把「形状·函数·尺规」面板彻底关掉（不是 Hide —— 关掉才会从屏幕上消失）。</summary>
    private void CloseDrawKit()
    {
        var kit = _drawKit;
        _drawKit = null;
        if (kit is not null)
        {
            try
            {
                kit.Close();
            }
            catch (Exception ex)
            {
                Log.Error("关闭形状面板失败", ex);
            }
        }
        _layer.SetShapeKind(null);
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

    /// <summary>按当前窗口真实尺寸把主栏夹回工作区 —— 以球心为准，夹的是球，不是顶边。</summary>
    private void ClampOnScreen()
    {
        // 拖动中一律不夹：手指在带着窗口走，任何自动挪位置都会变成"跳一下"；动画中也不许插一脚
        if (_capsuleDragging || _presenting || _capsuleAnimating) return;
        // 夹取必须按「主栏自己所在的那块屏」来算：以前写死 Screens.Primary，
        // 多显示器缩放不一致（150% + 100%）时跨屏后会被主屏的边界和缩放拉回一段，
        // 这就是"拖过去位置偏了、再拖一次才归位"的根因。
        var screen = CapsuleScreen() ?? Screens.All.FirstOrDefault();
        if (screen is null) return;
        // 尺寸还没量出来（刚重建那一瞬间 Bounds 是 0）就别夹，否则会把主栏甩到左上角
        if (Bounds.Width < 10 || Bounds.Height < 10) return;
        var wa = screen.WorkingArea;
        // 用屏的缩放而不是 RenderScaling：跨屏那一两帧 RenderScaling 还停在旧屏上，
        // 拿它算出来的物理宽高一定差一截，夹完就成了位置偏移。
        var scale = screen.Scaling > 0 ? screen.Scaling : 1;
        var w = (int)(Bounds.Width * scale);
        var hPx = Bounds.Height * scale;
        var offPx = BallCenterFromBottom() * scale;
        // 留 4px 边距（以前 12px）：主栏能贴到屏幕边，但不至于完全看不见
        var gap = (int)(4 * scale);
        var x = Math.Clamp(Position.X, wa.X + gap, Math.Max(wa.X + gap, wa.X + wa.Width - w - gap));
        var ball = ClampBall(_ballY > 0 ? _ballY : Position.Y + hPx - offPx, hPx, offPx);
        var y = (int)Math.Round(ball - (hPx - offPx));
        if (x == Position.X && y == Position.Y && Math.Abs(ball - _ballY) < 0.5) return;
        _ballY = ball;
        Position = new PixelPoint(x, y);
        _cfg.CapsuleX = x;
        _cfg.CapsuleY = y;
        _cfg.Save();
    }

    private void PlaceCapsule()
    {
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        if (screen is null) return;

        var wa = screen.WorkingArea;
        var scale = screen.Scaling;
        var widthPx = (int)(S(116) * scale);

        int x, y;
        if (_cfg.CapsuleX >= 0 && _cfg.CapsuleY >= 0)
        {
            x = _cfg.CapsuleX;
            y = _cfg.CapsuleY;
        }
        else
        {
            x = wa.X + wa.Width - widthPx - (int)(20 * scale);
            y = wa.Y + (int)(wa.Height * 0.34);
        }

        // 夹回可视区域，防止上次拔显示器/改分辨率后主栏丢在屏幕外
        // 高度要按"实际窗口高"算，不能按固定 120：展开态有 400 多 DIP，会整条掉到屏幕下面
        var hPx = Bounds.Height > 1 ? Bounds.Height * scale : (_expanded ? S(430) : S(84)) * scale;
        var pad = (int)(4 * scale);
        x = Math.Clamp(x, wa.X + pad, Math.Max(wa.X + pad, wa.X + wa.Width - widthPx - pad));
        y = Math.Clamp(y, wa.Y + pad, Math.Max(wa.Y + pad, wa.Y + wa.Height - (int)hPx - pad));
        Position = new PixelPoint(x, y);
        // 球心交给 ApplyFromBall 用"当前顶边 + 真实高度"推一次，之后高度再变也稳在这颗球上
        _ballY = 0;
        ApplyFromBall();
    }

    // ---------------- 行为 ----------------

    private void ToggleExpand()
    {
        // 收紧主栏：贴着的形状面板 / 笔收纳栏一起收走，屏幕上不留浮层
        if (_expanded) CloseDrawKit();
        // 切换前先记住球心在屏幕上的位置：动画只让主栏长大 / 缩小，球是基准
        var ball = IsVisible ? CurrentBallY() : 0;
        _expanded = !_expanded;
        _cfg.Expanded = _expanded;
        _cfg.Save();
        AnimateCapsule(ball);
    }

    /// <summary>记住两种状态各自实测出来的自然高度，收展动画直接用它当目标，比现场测量可靠。</summary>
    private double _expandedH;
    private double _collapsedH;

    private void RememberHeights()
    {
        if (_capsuleAnimating || _presenting || _annotating || Bounds.Height <= 1) return;
        if (_expanded) _expandedH = Bounds.Height;
        else _collapsedH = Bounds.Height;
    }

    /// <summary>当前球心（屏幕像素）。有基准值就用手上的，没有就按窗口反推。</summary>
    private double CurrentBallY()
    {
        if (_ballY > 0) return _ballY;
        var scr = CapsuleScreen()?.Scaling ?? RenderScaling;
        if (scr <= 0) scr = 1;
        return Position.Y + Bounds.Height * scr - BallCenterFromBottom() * scr;
    }

    private DispatcherTimer? _capsuleAnim;
    private bool _capsuleAnimating;
    private Border? _capsuleShell;
    private Control? _capsuleShellLeaf;
    private static readonly bool _dbgAnim = Environment.GetEnvironmentVariable("STP_ANIM_TRACE") is { Length: > 0 };

    /// <summary>
    /// 展开 / 收纳的补间。窗口矩形一次性落到目标尺寸并钉在球心上，之后全程不动；
    /// 只有内容外面那层裁切壳的高度在变（球上方往上露出来 / 缩回球里），
    /// 所以任何一帧都不会出现"位置和实际高度对不上"的抖动。190ms，三次缓出。
    /// </summary>
    private void AnimateCapsule(double anchorBallY)
    {
        _capsuleAnim?.Stop();
        _capsuleAnim = null;
        _capsuleAnimating = false;
        EndShell();

        var scr = RenderScaling;
        var startDip = Bounds.Height;
        if (anchorBallY <= 0 || startDip <= 0)
        {
            SizeToContent = SizeToContent.Height;
            Build(anchorBallY: anchorBallY);
            return;
        }

        // 先换成目标状态的内容，窗口还按旧高度撑着，量出目标高
        _capsuleAnimating = true;
        SizeToContent = SizeToContent.Manual;
        Height = startDip;
        var startCx = Position.X + Bounds.Width * scr / 2;
        Build();

        var endW = Width;
        if (!double.IsNaN(endW) && endW > 0) Width = endW;   // 宽度一步到位，水平中心保持不动

        // 目标状态的高度：优先用实测记忆值，没记过才现场量
        var targetDip = _expanded ? _expandedH : _collapsedH;
        if (targetDip <= 1) targetDip = MeasureCapsule();
        if (targetDip <= 1)
        {
            Log.Info($"收展动画跳过：目标高 {targetDip:0}");
            _capsuleAnimating = false;
            SizeToContent = SizeToContent.Height;
            Build(anchorBallY: anchorBallY);
            return;
        }

        var offDip = BallCenterFromBottom();
        var from = anchorBallY;
        // 展开后整条不能顶出屏幕：空间不够时球心目标值夹在工作区里，然后在 190ms 里平缓挪过去
        var target = ClampBall(from, targetDip * scr, offDip * scr);
        var start = startDip;
        var end = targetDip;
        var wPx = (double.IsNaN(endW) || endW <= 0 ? Math.Max(1, Bounds.Width) : endW) * scr;
        var t = 0.0;

        _capsuleAnim = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        Log.Info($"收展动画开始：{start:0}→{end:0} · 球心 {from:0}→{target:0} · 展开={_expanded}");
        _capsuleAnim.Tick += (_, _) =>
        {
            t = Math.Min(1, t + 16.0 / 190.0);
            var e = 1 - Math.Pow(1 - t, 3);
            var h = start + (end - start) * e;
            var ball = from + (target - from) * e;
            Height = h;
            UpdateLayout();                       // 高度这一帧就落到窗口上，位置才不会拿旧高度算偏
            var hReal = Bounds.Height > 1 ? Bounds.Height : h;
            _ballY = ball;
            if (!_capsuleDragging)
                Position = new PixelPoint(
                    (int)Math.Round(startCx - wPx / 2),
                    (int)Math.Round(ball - (hReal * scr - offDip * scr)));
            if (_dbgAnim)
                Log.Info($"动画帧 t={t:0.00} 高={Height:0} 顶={Position.Y} 底={Position.Y + Bounds.Height * scr:0} 球心={_ballY:0}");
            if (t < 1) return;
            _capsuleAnim?.Stop();
            _capsuleAnim = null;
            _capsuleAnimating = false;
            _ballY = target;
            SizeToContent = SizeToContent.Height;
            Log.Info($"收展动画结束：高 {Height:0} · 顶 {Position.Y} · 球心 {_ballY:0} · 展开={_expanded}");
            Dispatcher.UIThread.Post(() => ApplyFromBall(target), DispatcherPriority.Background);
            DispatcherTimer.RunOnce(() => ApplyFromBall(target), TimeSpan.FromMilliseconds(120));
        };
        _capsuleAnim.Start();
    }

    /// <summary>拆掉动画用的裁切壳，把内容还原成真正的根，SizeToContent 才能重新接管高度。</summary>
    private void EndShell()
    {
        if (_capsuleShell is null) return;
        var leaf = _capsuleShellLeaf;
        _capsuleShell.Child = null;
        _capsuleShell = null;
        _capsuleShellLeaf = null;
        if (leaf is not null) Content = leaf;
    }

    /// <summary>量新内容想要多高（按目标宽度量，不受当前窗口高度约束）。</summary>
    private double MeasureCapsule()
    {
        if (Content is not Control c) return 0;
        var w = double.IsNaN(Width) || Width <= 0 ? Bounds.Width : Width;
        c.InvalidateMeasure();
        c.Measure(new Size(Math.Max(1, w), double.PositiveInfinity));
        var h = c.DesiredSize.Height;
        if (h <= 1)
        {
            // 有些控件（自绘面板）不报 DesiredSize，退一步按不约束高度量一遍
            c.InvalidateMeasure();
            c.Measure(Size.Infinity);
            h = c.DesiredSize.Height;
        }
        return Math.Ceiling(h);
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
            // 窗口是复用的，穿透样式必须显式清掉，否则下次进批注整层点不动
            _layer.SetClickThrough(false);
            _escHook.Uninstall();
            _annotating = false;
            _eraser = false;
            _clickThrough = false;
            ApplyMode();
            Log.Info("退出批注");
        }
        else
        {
            _annotating = true;
            _layer.SetClickThrough(false);
            // 形状选择是独立一档，进批注一律回到能落笔的笔状态
            _layer.SetShapeSelect(false);
            _layer.Enter();
            // 画布是本轮状态的真身：进批注时把橡皮同步过去，别让它还停在上一轮的橡皮上
            _layer.SetEraser(_eraser);
            if (_cfg.RulerMode != "off") _layer.SetRuler(_cfg.RulerMode);
            _escHook.Install();
            ApplyMode();
            KeepOnTop();
            // 进批注就把收纳栏摆到主栏左边；已经在橡皮上就直接给橡皮面板
            ShowToolPanel(_eraser ? "eraser" : "pen");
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
            }, TimeSpan.FromMilliseconds(700));
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);

        root.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (!_lpArmed) return;
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - _lpStart.X) + Math.Abs(p.Y - _lpStart.Y) > 10) StopLongPress();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);

        // 拖动也走隧道：按在按钮上时按钮会吃掉 PointerMoved，不隧道会拖两下就断，像不听使唤
        root.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (_capsuleDragging) CapsuleMove(e);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);

        root.AddHandler(InputElement.PointerReleasedEvent, (_, _) => StopLongPress(),
            Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
    }

    private void StopLongPress() => _lpArmed = false;

    /// <summary>
    /// 客户区内坐标 → 屏幕物理像素。刻意不用 TopLevel.PointToScreen：它内部读的是系统账本上
    /// 可能还滞后一帧的窗口位置，拖动时会一帧错一帧对，看着就是抖。这里用我们自己设定的 Position。
    /// </summary>
    private PixelPoint WindowPoint(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        var scale = RenderScaling <= 0 ? 1 : RenderScaling;
        return new PixelPoint(Position.X + (int)Math.Round(p.X * scale),
                              Position.Y + (int)Math.Round(p.Y * scale));
    }

    private void CapsulePress(PointerPressedEventArgs e, Control owner)
    {
        if (!Ui.IsPress(e, this)) return;
        _pressPos = Position;
        _dbgTarget = _pressPos;
        _capsuleFrom = e.GetPosition(this);
        // 拖动位移一律用「与窗口位置无关的屏幕物理像素」算：窗口自己在动，任何依赖窗口坐标系的量
        // 都会变成反馈回路（一拖就来回蹦）。
        _pressScreen = NativeMethods.Cursor() ?? WindowPoint(e);
        _capsuleMoved = false;
        _capsuleDragging = true;
        _capsuleTouch = e.Pointer.Type is PointerType.Touch or PointerType.Pen;
        _lastMoveScreen = _pressScreen;
        e.Pointer.Capture(owner);
    }

    private void CapsuleMove(PointerEventArgs e)
    {
        if (!_capsuleDragging) return;
        if (e.Pointer.Captured is null) { _capsuleDragging = false; return; }

        // 鼠标直接读光标物理坐标（与窗口位置完全无关，最可靠）；
        // 手指/笔没有光标，用「我们自己设的 Position + 客户区内坐标」手算屏幕点，也不走 PointToScreen
        var now = _capsuleTouch
            ? WindowPoint(e)
            : (NativeMethods.Cursor() ?? WindowPoint(e));
        var dx = now.X - _pressScreen.X;
        var dy = now.Y - _pressScreen.Y;

        var prevScreen = _lastMoveScreen;

        // 单帧蹦得离谱（>400px）说明这一帧的坐标是坏的（窗口位置滞后、指针重捕获），直接丢掉
        if (prevScreen is { } last)
        {
            if (Math.Abs(now.X - last.X) > 400 || Math.Abs(now.Y - last.Y) > 400)
            {
                Log.Info($"拖动：丢弃异常帧 ({now.X - last.X},{now.Y - last.Y})");
                return;
            }
        }
        _lastMoveScreen = now;

        if (!_capsuleMoved)
        {
            var threshold = _capsuleTouch ? 8 : 3;
            if (Math.Abs(dx) < threshold && Math.Abs(dy) < threshold) return;
            _capsuleMoved = true;
            Log.Info($"主栏开拖：屏幕位移 {dx},{dy} → 目标 {_pressPos.X + dx},{_pressPos.Y + dy}");
        }

        ApplyDrag(now, prevScreen);
    }

    /// <summary>
    /// 拖动真正落地的一步：按相邻两帧的屏幕位移把窗口挪过去，夹在工作区里。
    /// 鼠标和手指走的是同一个函数，`--drag-test` 自测也调它，改了这里就等于改了两条路径。
    /// </summary>
    private void ApplyDrag(PixelPoint now, PixelPoint? prev)
    {
        // 位移一律用「相邻两帧的增量」累加到上一帧的目标位置：
        // ① 鼠标坐标绝对准确，增量累加与"起点 + 总位移"等价；
        // ② 手指/笔坐标是"窗口内位置 + 窗口位置"推出来的，万一系统那边的窗口位置慢一帧，
        //    总位移会把这一帧的误差放大成跳跃，而差分里误差正好抵消。
        // 累加基准用 _dbgTarget（我们自己上一帧要求的位置），不回读 Position（异步生效，慢半拍就一帧一飘）。
        var aim = prev is { } p
            ? new PixelPoint(_dbgTarget.X + (now.X - p.X), _dbgTarget.Y + (now.Y - p.Y))
            : new PixelPoint(_pressPos.X + (now.X - _pressScreen.X), _pressPos.Y + (now.Y - _pressScreen.Y));

        var x = aim.X;
        var y = aim.Y;

        // 边界和缩放都按「目标位置落在哪块屏」算：多屏缩放不同（150% + 100%）时，
        // 用主屏或旧屏的缩放去算窗口物理宽高，跨屏一瞬就会被夹歪一段。
        var screen = Screens.ScreenFromPoint(aim)
                     ?? Screens.ScreenFromWindow(this)
                     ?? Screens.Primary;
        if (screen is not null)
        {
            var scale = screen.Scaling > 0 ? screen.Scaling : 1;
            var wa = screen.WorkingArea;
            var gap = (int)(4 * scale);
            var w = (int)(Bounds.Width * scale);
            var h = (int)(Bounds.Height * scale);
            x = Math.Clamp(x, wa.X + gap, Math.Max(wa.X + gap, wa.X + wa.Width - w - gap));
            y = Math.Clamp(y, wa.Y + gap, Math.Max(wa.Y + gap, wa.Y + wa.Height - h - gap));
        }

        // 累加基准记「没被夹的原始目标」：手指拖到屏幕边缘把窗口顶住之后，
        // 再往回拖能立刻跟手，不用先把被夹掉的那段位移补回来——以前就是这里让人觉得"拖不动 / 只能拖一段"。
        _dbgTarget = aim;
        var target = new PixelPoint(x, y);
        if (target != Position) Position = target;
    }

    private void CapsuleRelease(PointerReleasedEventArgs e)
    {
        if (!_capsuleDragging) return;
        _capsuleDragging = false;
        e.Pointer.Capture(null);
        if (_lpFired) { _lpFired = false; return; }
        var clicked = !_capsuleMoved;
        _capsuleMoved = false;
        // 先把「球心」同步到这次拖到的位置，再夹一次 ——
        // 以前顺序反了：ClampOnScreen 用的是拖动前的旧球心，于是横向能拖、纵向一松手就被拉回原位。
        // 球心按「主栏此刻所在屏」的缩放算：跨屏（150% ↔ 100%）时窗口物理高度会变，
        // 拿旧屏缩放算出来的球心一定是错的，松手后整条就偏一段 —— 这正是老的"跨屏偏移"。
        var relScale = CapsuleScale();
        _ballY = Position.Y + Bounds.Height * relScale - BallCenterFromBottom() * relScale;
        ClampOnScreen();   // 松手才夹一次，保证不会停在屏幕外
        relScale = CapsuleScale();
        _ballY = Position.Y + Bounds.Height * relScale - BallCenterFromBottom() * relScale;
        _cfg.CapsuleX = Position.X;
        _cfg.CapsuleY = Position.Y;
        _cfg.Save();
        // 一点都没挪才算点击；挪过就不能再触发展开，否则拖完一松手又展开一次
        if (clicked) ToggleExpand();
    }

    /// <summary>调试用：--ruler=line|tri45|tri60|protractor|compass 进批注并直接把尺规摆出来（截图核对用）。</summary>
    public void RulerDebug(string mode)
    {
        if (!_annotating) ToggleAnnotate();
        _cfg.RulerMode = mode;
        _cfg.Save();
        _layer.SetRuler(mode);
        KeepOnTop();
    }

    /// <summary>调试用：--circle-test 摆好圆规并按一次「画圆」，核对圆心标记与圆规跟转。</summary>
    public void CircleDebug()
    {
        RulerDebug("compass");
        _layer.StartCircleDebug();
    }

    /// <summary>调试用：--ink-stress=N 进批注并塞满板书，压测重绘（配合 STP_INK_TRACE 看帧耗时）。</summary>
    public void InkStressDebug(int count = 300)
    {
        if (!_annotating) ToggleAnnotate();
        DispatcherTimer.RunOnce(() =>
        {
            _layer.Ink.StressFill(count);
            var ticks = 0;
            // 连续刷 60 帧（约 2 秒）模拟连续落笔时的整画布重绘，然后停手
            DispatcherTimer.Run(() =>
            {
                _layer.Ink.InvalidateVisual();
                return ++ticks < 60;
            }, TimeSpan.FromMilliseconds(33));
        }, TimeSpan.FromMilliseconds(1400));
    }

    /// <summary>调试用：--ink-erase-test 塞笔后横扫橡皮，量擦除开销（配合 STP_INK_TRACE 看帧耗时）。</summary>
    public void InkEraseTestDebug(int count = 300)
    {
        if (!_annotating) ToggleAnnotate();
        DispatcherTimer.RunOnce(() =>
        {
            _layer.Ink.StressFill(count);
            DispatcherTimer.RunOnce(() => _layer.Ink.EraseScanTest(), TimeSpan.FromMilliseconds(800));
        }, TimeSpan.FromMilliseconds(1400));
    }

    /// <summary>调试用（--annotate）：直接进批注模式，省得手点主栏。</summary>
    public void ToggleAnnotateDebug() => ToggleAnnotate();

    /// <summary>调试用：--eraser-panel 直接进批注并弹橡皮面板。</summary>
    public void EraserPanelDebug() => TapEraser();

    /// <summary>调试用：--drawkit 直接进批注并弹「形状 · 函数 · 尺规」面板（截图核对缩略图用）。</summary>
    public void DrawKitDebug()
    {
        if (!_annotating) ToggleAnnotate();
        ToggleDrawKit();
    }

    /// <summary>调试用：--shape-select 直接进形状选择档（截图核对主栏那颗按钮用）。</summary>
    public void ShapeSelectDebug()
    {
        // 先塞一个形状，主栏才会长出「形状选择」这一颗
        var layer = _layer;
        layer.AddShape(new ShapeObj
        {
            Kind = ShapeKind.Rect,
            A = new Point(400, 300),
            B = new Point(700, 480),
            Stroke = Color.Parse("#FF3B30"),
            Width = 4
        });
        TapShapeSelect();
    }

    /// <summary>调试用：--drag-test 在程序里模拟一次拖动，逐步核对窗口有没有被别的逻辑拽回去。</summary>
    public async void DragSelfTest()
    {
        await Task.Delay(900);
        var start = Position;
        _pressPos = start;
        _dbgTarget = start;
        _pressScreen = new PixelPoint(start.X + 40, start.Y + 200);
        _lastMoveScreen = _pressScreen;
        _capsuleMoved = true;
        _capsuleDragging = true;
        Log.Info($"拖动自测：起点 {start.X},{start.Y}，窗口 {Bounds.Width:0}x{Bounds.Height:0}");
        var bad = 0;
        for (var i = 1; i <= 24; i++)
        {
            var now = new PixelPoint(_pressScreen.X - 18 * i, _pressScreen.Y - 5 * i);
            var prev = _lastMoveScreen;
            _lastMoveScreen = now;
            ApplyDrag(now, prev);          // 与鼠标、手指走的是同一个函数
            await Task.Delay(40);
            var want = new PixelPoint(start.X - 18 * i, start.Y - 5 * i);
            var ok = Position == want;
            if (!ok) bad++;
            Log.Info($"  步 {i}：期望 {want.X},{want.Y} → 实际 {Position.X},{Position.Y} {(ok ? "OK" : "偏了")}");
        }
        _capsuleDragging = false;
        Log.Info(bad == 0
            ? "拖动自测结论：24 步全部跟手，窗口位置没有被任何逻辑拉回。"
            : $"拖动自测结论：{bad}/24 步位置偏了，还有代码在改 Position。");
    }

    /// <summary>调试用：--mode-cycle 走一遍「批注 → 橡皮 → 笔」，把三态状态打进日志。</summary>
    public void ModeCycleDebug()
    {
        try
        {
            if (!_annotating) ToggleAnnotate();
            Log.Info($"自检 ①批注态：批注={_annotating} 橡皮={_eraser} 画布橡皮={_layer.Ink.IsErasing} 面板={_tools?.Mode ?? "无"}");
            TapEraser();
            Log.Info($"自检 ②橡皮态：批注={_annotating} 橡皮={_eraser} 画布橡皮={_layer.Ink.IsErasing} 面板={_tools?.Mode ?? "无"}");
            TapAnnotate();
            Log.Info($"自检 ③笔态：批注={_annotating} 橡皮={_eraser} 画布橡皮={_layer.Ink.IsErasing} 面板={_tools?.Mode ?? "无"}");

            // ④ 常见的「橡皮 → 选择 → 再进批注」：进批注后必须是笔，否则拖过去只会擦
            TapEraser();
            SelectMode();
            Log.Info($"自检 ④选择态：批注={_annotating} 橡皮={_eraser} 画布橡皮={_layer.Ink.IsErasing}");
            ToggleAnnotate();
            Log.Info($"自检 ⑤再进批注：批注={_annotating} 橡皮={_eraser} 画布橡皮={_layer.Ink.IsErasing} 面板={_tools?.Mode ?? "无"}");
        }
        catch (Exception ex)
        {
            Log.Error("三态自检异常", ex);
        }
    }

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
        // 设置页开着时主栏整条退到后面：否则主栏/画布一直抢最上层，设置页在下面点不到
        if (_settingsOpen) return;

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
        ApplyMode();
        // 收纳栏跟着切：开橡皮看橡皮面板，关橡皮回笔面板
        ShowToolPanel(_eraser ? "eraser" : "pen");
    }

    /// <summary>
    /// 模式切换的轻量路径：只切「普通 / 批注」两块内容的显隐 + 三颗模式钮的亮灭，
    /// 一棵控件树都不重建，所以从板书切到选择、再切回橡皮都是立刻响应。
    /// </summary>
    private void ApplyMode()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // 收纳态（圆牌）与展开态外观完全不同，那两个方向必须重建一次；
        // 展开态里来回切「选择 / 批注 / 橡皮」就只做显隐，一次重建都没有。
        if (_paneNormal is null || _paneAnnot is null || (!_expanded && !_annotating))
        {
            Build();
            Log.Info($"模式切换（重建）批注={_annotating} 橡皮={_eraser} {sw.ElapsedMilliseconds}ms");
            return;
        }

        _paneNormal.IsVisible = _expanded || _annotating;
        _paneAnnot.IsVisible = _annotating;
        if (_btnAnnotate is not null) _btnAnnotate.Active = _annotating && !_eraser;

        if (_btnEraser is not null)
        {
            _btnEraser.Background = _eraser ? StpTheme.Brush(P.AccentSoft) : Brushes.Transparent;
            if (_eraserIcon is TextBlock tb)
                tb.Foreground = StpTheme.Brush(_eraser ? P.Accent : P.Text);
            else if (_eraserIcon is Avalonia.Controls.Shapes.Path ep)
                ep.Stroke = StpTheme.Brush(_eraser ? P.Accent : P.Text);
        }

        if (_btnShape is Border shapeCap)
        {
            var on = _layer.ShapeSelect;
            shapeCap.Background = on ? StpTheme.Brush(P.AccentSoft) : Brushes.Transparent;
            if (_shapeIcon is Avalonia.Controls.Shapes.Path sp)
                sp.Stroke = StpTheme.Brush(on ? P.Accent : P.Text);
        }
        KeepOnTop();
        // 内容块显隐后高度变了，主栏要重新夹回工作区，别让底部圆牌伸出屏幕
        Dispatcher.UIThread.Post(ClampOnScreen, DispatcherPriority.Loaded);
        Log.Info($"模式切换 批注={_annotating} 橡皮={_eraser} {sw.ElapsedMilliseconds}ms");
    }

    /// <summary>
    /// 笔 / 橡皮的收纳栏，贴着主栏左侧弹出。mode 取 "pen" 或 "eraser"；
    /// 面板已经开着就原地换内容，不闪一下。
    /// </summary>
    private void ShowToolPanel(string mode)
    {
        try
        {
            var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
            var scaling = screen?.Scaling ?? 1;
            if (_tools is not null)
            {
                // 原来被「落笔自动收回」藏起来的那个就地复用，不重建、不闪一下
                _tools.SetMode(mode);
                _tools.ShowBeside(Position, S(92) * scaling, scaling);
                return;
            }
            _tools = new ToolPopupWindow(_cfg, mode, () => _layer.Clear());
            _tools.Closed += (_, _) => _tools = null;
            _tools.ShowBeside(Position, S(92) * scaling, scaling);
        }
        catch (Exception ex)
        {
            // 面板出问题不能连累模式切换：橡皮/笔该切还得切
            Log.Error($"收纳栏（{mode}）打开失败", ex);
        }
    }

    /// <summary>
    /// 把贴主栏的浮层收回主栏：笔·橡皮收纳栏、以及「形状·函数·尺规」面板都算。
    /// 只 Hide 不 Close，下次点按钮原样弹回同一块面板，已经调好的笔类型/颜色/tab 都还在。
    /// 绘制时浮层不挡手，就是靠这里。
    /// </summary>
    private void StowTools()
    {
        var toolsOpen = _tools is { IsVisible: true };
        var kitOpen = _drawKit is { IsVisible: true };
        if (!toolsOpen && !kitOpen) return;
        // 放到指针事件处理完之后再收：落笔那一帧动别的窗口会把 pointer capture 搞乱，笔迹会断
        Dispatcher.UIThread.Post(() =>
        {
            if (_tools is { IsVisible: true })
            {
                try
                {
                    _tools.Hide();
                }
                catch (Exception ex)
                {
                    Log.Error("收纳栏收回失败", ex);
                }
            }
            // 形状面板同理：画的时候让开，别挡住画布
            if (_drawKit is { IsVisible: true })
            {
                try
                {
                    _drawKit.Hide();
                }
                catch (Exception ex)
                {
                    Log.Error("形状面板收回失败", ex);
                }
            }
        }, DispatcherPriority.Background);
    }

    /// <summary>笔按钮：面板开着就收起来，关着就按当前模式弹出来。</summary>
    private void ToggleTools()
    {
        if (_tools is { IsVisible: true })
        {
            StowTools();
            return;
        }
        ShowToolPanel(_eraser ? "eraser" : "pen");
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
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        var scaling = screen?.Scaling ?? 1;
        if (_drawKit is not null)
        {
            // 刚才绘制时自动收回的那块：就地弹回来，当前 tab、函数表达式都还在
            _drawKit.ShowBeside(Position, S(92) * scaling, scaling);
            Build();
            return;
        }
        _drawKit = new DrawKitWindow(_layer, _cfg, Snip, Freeze, ToggleClickThrough, ToggleExpand);
        _drawKit.Closed += (_, _) =>
        {
            _drawKit = null;
            _layer.SetShapeKind(null);
        };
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

    /// <summary>点名：一点就出。浮窗 = 弹大卡片；STI = 推到顶栏那一条；两者都要 = 同一个人两边一起出。</summary>
    public void OpenRollCall(bool demo = false)
    {
        var channel = (_cfg.RollCallChannel ?? "overlay").Trim().ToLowerInvariant();
        var wantSti = !demo && channel is "sti" or "both";
        var wantOverlay = demo || channel != "sti";
        string? preset = null;

        // 刚开机那一小会儿 STI 顶栏还没建出来：先等几拍再抽，别把「两者都要」降级成只剩浮窗
        if (wantSti && !RollCallBridge.Ready && _stiWait < 10)
        {
            _stiWait++;
            DispatcherTimer.RunOnce(() => OpenRollCall(demo), TimeSpan.FromMilliseconds(280));
            return;
        }
        _stiWait = 0;

        if (wantSti)
        {
            App.RollNames.EnsureLoaded(_cfg.RollCallListPath);
            if (App.RollNames.All.Count == 0) { ShowToast("还没导入名单"); return; }
            preset = App.RollNames.Pick(_cfg.RollCallNoRepeat);
            if (preset is null) { ShowToast("这一轮已经抽完了"); return; }

            if (RollCallBridge.Push("点名", preset, "\uE716", _cfg.RollCallSeconds <= 0 ? 6 : _cfg.RollCallSeconds))
            {
                if (_cfg.TtsEnabled) Tts.Speak($"{_cfg.TtsPrefix}{preset}{_cfg.TtsSuffix}", (int)_cfg.TtsRate, _cfg.TtsVoice);
                Log.Info($"点名（STI 顶栏）：{preset}（{App.RollNames.Used.Count}/{App.RollNames.All.Count}）");
                if (!wantOverlay)
                {
                    if (_cfg.EmphasisEffect) ScreenRipple.Play();
                    return;
                }
            }
            else
            {
                // 顶栏真推不出去：人已经抽好了，就用同一个名字走浮窗，别再抽第二次
                if (!wantOverlay) { ShowToast("STI 顶栏没在，已改用浮窗"); wantOverlay = true; }
            }
        }

        if (!wantOverlay) return;

        if (_roll is { IsVisible: true })
        {
            _roll.Close();
            _roll = null;
        }
        _roll = new RollCallOverlay(_cfg, demo
            ? new[] { "王沐辰", "李思源", "张一诺", "陈嘉禾", "周予安", "吴知远", "郑清越", "孙悦然" }
            : null, preset);
        _roll.Closed += (_, _) => _roll = null;
        // 先放特效，再抬浮窗：后 Show 的窗口在置顶组里更靠上，名字不会被波纹糊住
        if (_cfg.EmphasisEffect) ScreenRipple.Play();
        _roll.Show();
        KeepOnTop();
    }

    /// <summary>插件设置页列表变了：设置窗如果开着，立刻重建导航。</summary>
    public void RefreshSettingsPages()
    {
        if (_settings is { IsVisible: true }) _settings.RefreshPages();
    }

    public void OpenSettings(string? startPageId = null)
    {
        Log.Info($"打开设置页（起始页 {startPageId ?? "默认"}）");
        if (_settings is not null && _settings.IsVisible)
        {
            _settings.Activate();
            return;
        }
        // 打开设置先退回「选择」模式：批注层不拦鼠标，主栏和画布也退到后面，设置页才好操作
        if (_annotating) ToggleAnnotate();
        EnterSettingsMode();
        try
        {
            _settings = new SettingsWindow(_cfg, startPageId);
        }
        catch (Exception ex)
        {
            // 某一页画崩了不能让整窗消失，记日志、给个提示就退回主栏
            Log.Error("设置页打开失败", ex);
            LeaveSettingsMode();
            ShowToast("设置页打开失败，详情见日志");
            return;
        }
        _settings.Closed += (_, _) =>
        {
            Log.Info("设置窗已关闭");
            _settings = null;
            LeaveSettingsMode(); // 设置页关掉：主栏回到最上层
        };
        _settings.Show();
        _settings.Activate();
        Log.Info($"设置窗已显示：可见={_settings.IsVisible} 位置={_settings.Position} 尺寸={_settings.Bounds.Width:0}x{_settings.Bounds.Height:0} 状态={_settings.WindowState}");
    }

    /// <summary>设置模式：主栏与画布退到同级窗口最下面，设置页自然浮在上面。</summary>
    private void EnterSettingsMode()
    {
        _settingsOpen = true;
        SendBehind();
        Log.Info("设置模式：主栏置底");
    }

    /// <summary>退出设置模式：主栏重新抢回最顶层。</summary>
    private void LeaveSettingsMode()
    {
        _settingsOpen = false;
        KeepOnTop();
        Log.Info("设置模式结束：主栏恢复置顶");
    }

    /// <summary>把主栏、批注层、收纳栏一起压到最底（只在设置期间用）。</summary>
    private void SendBehind()
    {
        void Down(IntPtr h) { if (h != IntPtr.Zero) NativeMethods.SendToBottom(h); }
        try { Down(_layer.Handle); } catch { }
        Down(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);
        Down(_tools is { IsVisible: true } ? _tools.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero : IntPtr.Zero);
        Down(_drawKit is { IsVisible: true } ? _drawKit.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero : IntPtr.Zero);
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
























