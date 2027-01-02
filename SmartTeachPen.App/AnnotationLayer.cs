using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>
/// 批注层：只盖工作区（不盖任务栏），主栏永远压在它上面，Esc 退出。
/// 穿透打开后鼠标点击穿过这一层落到课件上，批注仍留在屏幕上。
/// </summary>
public sealed class AnnotationLayer : Window
{
    private readonly InkSurface _ink;

    /// <summary>画布本体（调试自检/外部查询用）。</summary>
    public InkSurface Ink => _ink;
    private readonly ShapeLayer _shapes;
    private readonly RulerOverlay _ruler;
    private readonly Border _frame;
    private readonly AppSettings _cfg;
    private bool _leaving;
    private bool _clickThrough;
    private int _shapePresence;

    public event Action? ClosedByUser;

    /// <summary>键盘/触控工具切换要回传给主栏（让主栏按钮状态跟着变）。</summary>
    public event Action? ToolChanged;

    /// <summary>E 键：让主栏那套「橡皮」开关走一遍，状态才一致。</summary>
    public event Action? ToggleEraserRequested;

    /// <summary>R 键：切尺规。</summary>
    public event Action? ToggleRulerRequested;

    private bool _eraserBeforeSpace;
    private bool _spaceHeld;

    public AnnotationLayer(AppSettings cfg)
    {
        Title = "SmartTeachPen 批注";
        SystemDecorations = SystemDecorations.None;
        WindowState = WindowState.Normal;
        Topmost = true;
        ShowInTaskbar = false;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _ink = new InkSurface(cfg);
        _cfg = cfg;
        _ink.PenWidthChanged += w => PenWidthChanged?.Invoke(w);
        _shapes = new ShapeLayer();
        // 画布上有图形 / 没有图形切换时才通知宿主：主栏要靠它决定「形状选择」这颗粒子出不出
        _shapes.Changed += () =>
        {
            var has = _shapes.Count > 0 ? 1 : 0;
            if (has == _shapePresence) return;
            _shapePresence = has;
            ShapePresenceChanged?.Invoke();
        };
        _ruler = new RulerOverlay(cfg);
        // 尺子自己带的 × ：收掉尺子并把状态回给主栏
        _ruler.CloseRequested += () =>
        {
            SetRuler("off");
            RulerClosed?.Invoke();
        };
        // 圆规「画圆」：以针尖为圆心，按当前半径在画布上走一圈，同时圆规跟着转
        _ruler.CircleRequested += () =>
        {
            _ruler.BeginSpin();
            _ink.StartCircle(_ruler.NeedleWorld, _ruler.Radius, _ruler.SpinTip);
        };
        _ink.Ruler = _ruler;
        _ink.Shapes = _shapes;
        _ink.Snap = p => _ruler.Snap(p);

        _frame = new Border
        {
            BorderBrush = StpTheme.Brush(StpTheme.WithAlpha(StpTheme.Current.Accent, 0x55), 0x55),
            BorderThickness = new Thickness(2),
            Child = new Grid { Children = { _shapes, _ink, _ruler } }
        };

        Content = _frame;
        AddHandler(KeyDownEvent, OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        KeyUp += OnKeyUp;
        Closed += (_, _) =>
        {
            if (!_leaving) ClosedByUser?.Invoke();
        };
        Opened += (_, _) => _ruler.ResetPosition();
    }

    private static readonly string[] Colors =
    {
        "#FFFF3B30", "#FFFF9500", "#FFFFCC00", "#FF34C759",
        "#FF0A84FF", "#FFBF5AF2", "#FFFFFFFF", "#FF1B1B1F"
    };

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        switch (e.Key)
        {
            case Key.Escape:
                Leave();
                ClosedByUser?.Invoke();
                e.Handled = true;
                return;

            case Key.Z when ctrl && shift:
            case Key.Y when ctrl:
                _ink.Redo();
                e.Handled = true;
                return;

            case Key.Z when ctrl:
                _ink.Undo();
                e.Handled = true;
                return;

            case Key.Delete:
            case Key.Back:
                _ink.Clear();
                e.Handled = true;
                return;

            case Key.E:
                ToggleEraserRequested?.Invoke();
                e.Handled = true;
                return;

            case Key.P:
                _ink.SetEraser(false);
                _cfg.PenType = "pen";
                ToolChanged?.Invoke();
                e.Handled = true;
                return;

            case Key.H:
                _ink.SetEraser(false);
                _cfg.PenType = "highlighter";
                ToolChanged?.Invoke();
                e.Handled = true;
                return;

            case Key.B:
                _ink.SetEraser(false);
                _cfg.PenType = "brush";
                ToolChanged?.Invoke();
                e.Handled = true;
                return;

            case Key.S:
                _ink.SetEraser(false);
                _cfg.PenType = "soft";
                ToolChanged?.Invoke();
                e.Handled = true;
                return;

            case Key.R:
                ToggleRulerRequested?.Invoke();
                e.Handled = true;
                return;

            case Key.OemOpenBrackets:
            case Key.Subtract:
                _cfg.PenWidth = Math.Clamp(_cfg.PenWidth - 1.5, 1, 40);
                _cfg.Save();
                ToolChanged?.Invoke();
                e.Handled = true;
                return;

            case Key.OemCloseBrackets:
            case Key.Add:
                _cfg.PenWidth = Math.Clamp(_cfg.PenWidth + 1.5, 1, 40);
                _cfg.Save();
                ToolChanged?.Invoke();
                e.Handled = true;
                return;

            case Key.Space:
                if (_spaceHeld) return;
                _spaceHeld = true;
                _eraserBeforeSpace = _ink.IsErasing;
                _ink.SetEraser(true);
                e.Handled = true;
                return;
        }

        // 1-8 直接换颜色
        var idx = e.Key switch
        {
            Key.D1 or Key.NumPad1 => 0,
            Key.D2 or Key.NumPad2 => 1,
            Key.D3 or Key.NumPad3 => 2,
            Key.D4 or Key.NumPad4 => 3,
            Key.D5 or Key.NumPad5 => 4,
            Key.D6 or Key.NumPad6 => 5,
            Key.D7 or Key.NumPad7 => 6,
            Key.D8 or Key.NumPad8 => 7,
            _ => -1
        };
        if (idx < 0) return;
        _cfg.PenColor = Colors[idx];
        _cfg.Save();
        ToolChanged?.Invoke();
        e.Handled = true;
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || !_spaceHeld) return;
        _spaceHeld = false;
        // 松手恢复按空格之前的笔 / 橡皮状态
        if (!_eraserBeforeSpace) _ink.SetEraser(false);
        e.Handled = true;
    }

    /// <summary>滚轮调了粗细：把数字回给主栏弹个提示。</summary>
    public event Action<double>? PenWidthChanged;

    /// <summary>
    /// 铺满整块屏幕（含任务栏那一条）。以前按「工作区」铺，任务栏占掉的那几十像素
    /// 就落在窗口外，鼠标到那儿画不出线 —— 批注本身是全屏置顶，任务栏在批注期间点不到是正常的。
    /// </summary>
    public void FitToWorkArea()
    {
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        if (screen is null) return;
        var b = screen.Bounds;
        var scale = screen.Scaling <= 0 ? 1 : screen.Scaling;
        Width = b.Width / scale;
        Height = b.Height / scale;
        Position = new PixelPoint(b.X, b.Y);
    }

    public void Enter()
    {
        _leaving = false;
        FitToWorkArea();
        Show();
        if (Handle != IntPtr.Zero) NativeMethods.TakeFocus(Handle);
        Activate();
        Focus();
        _ink.Focus();   // 键盘要有个焦点元素，否则快捷键一个都收不到
    }

    public void Leave()
    {
        // 只收起来、不销毁窗口：同一块画布、同一批笔迹下次直接用。
        // 以前每次退出都 Close()，再进批注要重建一块全屏半透明大窗，切来切去就是卡顿的来源。
        // 形状选择是「这一档」的临时状态，退出批注必须清掉，否则下次进批注点空白画不出来。
        _ink.ShapeSelectOnly = false;
        _leaving = true;
        Hide();
    }

    public void Undo() => _ink.Undo();

    public void Redo() => _ink.Redo();

    public void Clear() => _ink.Clear();
    public void SetEraser(bool on) => _ink.SetEraser(on);

    public int StrokeCount => _ink.StrokeCount;

    /// <summary>超级恢复：存 / 取上一次板书。</summary>
    public void SaveSession() => _ink.SaveSession();

    public bool RestoreSession() => _ink.RestoreSession();

    public bool HasRestore => _ink.HasRestore;

    public bool ClickThrough => _clickThrough;

    public IntPtr Handle => TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

    /// <summary>尺规：off / line / tri45 / tri60 / protractor / compass。</summary>
    public void SetRuler(string mode)
    {
        _ruler.SetMode(mode);
        _ruler.ResetPosition();
    }

    /// <summary>尺规被工具条上的 × 关掉时，宿主（主栏 / 画板）要跟着把选中态收回去。</summary>
    public event Action? RulerClosed;

    public string RulerMode => _ruler.Mode;

    /// <summary>调试：直接走一遍圆规画圆（不依赖鼠标）。</summary>
    public void StartCircleDebug()
    {
        _ruler.BeginSpin();
        _ink.StartCircle(_ruler.NeedleWorld, _ruler.Radius, _ruler.SpinTip);
    }

    /// <summary>调试：把尺规内部锚点与吸附结果回显出来（核对吸附是否对得上尺边）。</summary>
    public string RulerProbe()
    {
        var c = new Point(_ruler.Bounds.Width / 2, _ruler.Bounds.Height / 2);
        return $"rulerBounds={_ruler.Bounds.Width}x{_ruler.Bounds.Height} radius={_ruler.Radius} mode={_ruler.Mode} snapCfg={_cfg.RulerSnap} " +
               $"center={c} snap46={_ruler.Snap(new Point(c.X, c.Y - 46))}";
    }

    /// <summary>形状：null 表示不画，点一下图形可以拖动。</summary>
    public void SetShapeKind(ShapeKind? kind)
    {
        _shapes.SetActive(kind);
        // 选了具体形状去画 = 自动退出「形状选择」这一档，免得两种意图打架
        if (kind is not null) _ink.ShapeSelectOnly = false;
        ToolChanged?.Invoke();
    }

    /// <summary>
    /// 形状选择模式：画布上只认图形，点空白不落笔。
    /// 主栏那颗「形状选择」按下去就进这个模式，专门挑 / 拖已经画好的形状。
    /// </summary>
    public void SetShapeSelect(bool on)
    {
        _ink.ShapeSelectOnly = on;
        if (on) _shapes.SetActive(null);
    }

    public bool ShapeSelect => _ink.ShapeSelectOnly;

    /// <summary>画布上「有图形 / 没图形」发生切换时触发（主栏据此显隐「形状选择」）。</summary>
    public event Action? ShapePresenceChanged;

    public ShapeKind? ShapeKind => _shapes.ActiveKind;

    private Color _shapeColor = Color.Parse("#FF3B30");
    private double _shapeWidth = 3;
    private bool _shapeFill;
    private string _shapeHex = "#FFFF3B30";

    public void SetShapeStyle(Color color, double width, bool fill)
    {
        _shapeColor = color;
        _shapeWidth = width;
        _shapeFill = fill;
        _shapeHex = $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
        _shapes.Stroke = color;
        _shapes.StrokeWidth = width;
        _shapes.Fill = fill;
    }

    public Color ShapeColor => _shapeColor;
    public double ShapeWidth => _shapeWidth;
    public bool ShapeFill => _shapeFill;
    public string ShapeColorHex => _shapeHex;

    public void AddFunction(FnPlot plot)
    {
        _shapes.Add(plot);
        _layerRefresh();
    }

    public void AddShape(ShapeObj shape)
    {
        _shapes.Add(shape);
        _layerRefresh();
    }

    private void _layerRefresh() => _shapes.InvalidateVisual();

    public void ClearShapes() => _shapes.Clear();

    public void UndoShape() => _shapes.RemoveLast();

    public int ShapeCount => _shapes.Count;

    public void SetCompassRadius(double r) => _ruler.SetRadius(r);

    public double CompassRadius => _ruler.Radius;

    /// <summary>穿透：批注层不吃鼠标，能一边留着批注一边点下面的课件。</summary>
    public void SetClickThrough(bool on)
    {
        _clickThrough = on;
        if (Handle != IntPtr.Zero) NativeMethods.SetClickThrough(Handle, on);
        _frame.IsVisible = !on;
    }
}










