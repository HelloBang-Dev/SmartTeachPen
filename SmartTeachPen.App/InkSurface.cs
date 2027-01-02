using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using System.IO;
using System.Text.Json;

namespace SmartTeachPen.App;

/// <summary>一条笔迹：坐标点 + 每个点的实际粗细 + 刷子。粗细按压力逐点记录，画出来才像真笔。</summary>
public sealed class Stroke
{
    public required List<Point> Points { get; init; }
    public required List<double> Widths { get; init; }
    public required IBrush Brush { get; init; }
    public required double Width { get; init; }

    /// <summary>渲染缓存：整笔合并成几条路径（同宽段合并），连同画这几条路径的画笔一起缓存。
    /// 画笔缓存在这里是为了不再每帧 new Pen —— 满屏千笔时那是每帧上千次分配，GC 一顿一顿的就是它。</summary>
    public List<(Geometry Geo, Pen Pen)>? Paths { get; set; }

    /// <summary>命中预筛用的包围盒（第一次用的时候算一次）。</summary>
    public Rect Box { get; set; }
    public bool Boxed { get; set; }
}

/// <summary>
/// 批注画布。自己画线，不用 Shape 控件堆节点，几千笔也不掉帧；
/// 橡皮做「点到线段距离」命中，整笔删除，清屏留快照可撤销。
/// </summary>
public sealed class InkSurface : Control
{
    private readonly AppSettings _cfg;
    private readonly List<Stroke> _strokes = new();
    private readonly Stack<List<Stroke>> _history = new();
    private readonly Stack<List<Stroke>> _redo = new();
    private bool _penDown;
    private DateTime _penUpAt = DateTime.MinValue;
    private bool _tempErase;
    private Stroke? _current;
    private bool _drawing;
    private bool _eraser;
    private Point? _pointer;

    // 面积手掌擦：同时按在屏上的触点（触摸），够大就当手掌，拿它盖住的那块面积去擦
    private readonly Dictionary<IPointer, Point> _touches = new();
    private bool _palmErasing;
    private bool _palmPending;
    private bool _palmHistoryPushed;
    private List<Point> _palmHull = new();
    private readonly List<Point> _simTouches = new();   // 只给自检用：没法伪造 IPointer，就单独存

    /// <summary>每 DIP 多少毫米（屏幕物理尺寸按 EDID 标定，乘上当前缩放）。</summary>
    private double MmPerDip => App.PalmMmPerPx * ((VisualRoot as TopLevel)?.RenderScaling ?? 1.0);

    private List<Point> AllContacts()
    {
        var list = new List<Point>(_touches.Values);
        list.AddRange(_simTouches);
        return list;
    }

    public bool IsErasing => _eraser || _tempErase;

    // 橡皮拖动时不必每 16ms 重绘一次整层（几千笔时那一帧最贵）：压到 ~25fps，
    // 但停手后一定补一次重绘，不然最后一个位置擦的看不出来。
    private DateTime _erasePaintAt = DateTime.MinValue;
    private bool _erasePaintPending;

    private void RequestErasePaint()
    {
        // 笔少的时候没必要省，25ms 一帧跟手；笔多了才压到 40ms 保手感不顿
        var gap = _strokes.Count > 260 ? 40 : 25;
        var now = DateTime.UtcNow;
        if ((now - _erasePaintAt).TotalMilliseconds >= gap)
        {
            _erasePaintAt = now;
            _erasePaintPending = false;
            InvalidateVisual();
            return;
        }
        if (_erasePaintPending) return;
        _erasePaintPending = true;
        DispatcherTimer.RunOnce(() =>
        {
            _erasePaintPending = false;
            _erasePaintAt = DateTime.UtcNow;
            InvalidateVisual();
        }, TimeSpan.FromMilliseconds(gap));
    }

    /// <summary>滚轮调粗细后通知外面（好让主栏/气泡同步）。</summary>
    public event Action<double>? PenWidthChanged;

    /// <summary>画布被按下（落笔 / 点一下 / 右键擦）时通知宿端，用来把笔·橡皮收纳栏收回主栏。</summary>
    public event Action? Pressed;

    /// <summary>
    /// 形状选择模式：画布上只认图形，点空白不落笔。
    /// 主栏那颗「形状选择」按下去就是进这个模式，专用来挑、拖画好的形状。
    /// </summary>
    public bool ShapeSelectOnly { get; set; }

    /// <summary>尺规吸附：给一个画布坐标，返回吸附后的坐标（null = 不吸附）。</summary>
    public Func<Point, Point?>? Snap { get; set; }

    /// <summary>当前尺规（拖尺子、滚轮转向都从画布的指针里转发）。</summary>
    public RulerOverlay? Ruler { get; set; }

    // 圆规「画圆」动画：以针尖为圆心，笔沿着圆周一点点走出一圈
    private DispatcherTimer? _circleTimer;
    private Stroke? _circleStroke;
    private Point _circleCenter;
    private double _circleRadius;
    private double _circleAngle;

    /// <summary>一个小圆环的点集（用来标圆心）。</summary>
    private static List<Point> BuildRing(Point c, double r)
    {
        var list = new List<Point>(13);
        for (var d = 0; d <= 360; d += 30)
        {
            var rad = d * Math.PI / 180;
            list.Add(new Point(c.X + Math.Cos(rad) * r, c.Y + Math.Sin(rad) * r));
        }
        return list;
    }

    /// <summary>
    /// 圆规画圆：先在圆心打一枚小圆圈，再从 0° 开始每帧推进几度让笔迹长出来，
    /// 画满 360° 补一个闭合点收尾；spin 每帧回调一次，宿主用它让圆规本体跟着转。
    /// </summary>
    public void StartCircle(Point center, double radius, Action<double>? spin = null)
    {
        if (_drawing || radius < 10) return;
        PushHistory();
        var style = PenStyle();
        var color = StpTheme.Parse(_cfg.PenColor, Color.Parse("#FFFF3B30"));
        if (style.Alpha < 1) color = Color.FromArgb((byte)(style.Alpha * 255), color.R, color.G, color.B);
        var brush = new SolidColorBrush(color);
        var width = _cfg.PenWidth * style.Factor;

        // 圆心：只画一枚干净的小圆圈，一个圆就一个圆心
        _strokes.Add(new Stroke
        {
            Points = BuildRing(center, 6.5),
            Widths = Enumerable.Repeat(Math.Max(2.0, width * 0.42), 13).ToList(),
            Brush = brush,
            Width = Math.Max(2.0, width * 0.42)
        });

        var stroke = new Stroke
        {
            Points = new List<Point>(),
            Widths = new List<double>(),
            Brush = brush,
            Width = width
        };
        _strokes.Add(stroke);
        _circleStroke = stroke;
        _current = stroke;
        _circleCenter = center;
        _circleRadius = radius;
        _circleAngle = 0;
        _drawing = true;
        // 起点先落一个点，第一帧就能看见笔尖已经贴上去了
        stroke.Points.Add(new Point(center.X + radius, center.Y));
        stroke.Widths.Add(width);
        InvalidateVisual();

        // 一圈大约 0.9 秒：每帧推进 6°，整圈按当前角度重算一遍再画，
        // 这样每一帧都是一个连续的弧，不会因为逐点追加出现接缝或飞线
        _circleTimer?.Stop();
        _circleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        _circleTimer.Tick += (_, _) =>
        {
            if (_circleStroke is null) return;
            _circleAngle = Math.Min(360, _circleAngle + 6);

            var pts = _circleStroke.Points;
            var wds = _circleStroke.Widths;
            pts.Clear();
            wds.Clear();
            var w = _circleStroke.Width;
            for (var d = 0; d <= _circleAngle; d += 3)
            {
                var rad = d * Math.PI / 180;
                pts.Add(new Point(
                    _circleCenter.X + Math.Cos(rad) * _circleRadius,
                    _circleCenter.Y + Math.Sin(rad) * _circleRadius));
                wds.Add(w);
            }
            // 收口：最后一帧把起点补上，圆闭合
            if (_circleAngle >= 360)
            {
                pts.Add(new Point(_circleCenter.X + _circleRadius, _circleCenter.Y));
                wds.Add(w);
            }
            _circleStroke.Paths = null;
            spin?.Invoke(_circleAngle);
            InvalidateVisual();

            if (_circleAngle < 360) return;
            _circleTimer?.Stop();
            _circleTimer = null;
            _circleStroke = null;
            _current = null;
            _drawing = false;
            InvalidateVisual();
        };
        _circleTimer.Start();
    }

    /// <summary>形状/函数层：笔迹照常画，图形拖动由这里转发。</summary>
    public ShapeLayer? Shapes { get; set; }

    private bool _shaping;

    private bool _rulerInteracting;

    public InkSurface(AppSettings cfg)
    {
        _cfg = cfg;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Cross);
        ClipToBounds = true;

        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerExited += (_, _) => { _pointer = null; InvalidateVisual(); };
        PointerCaptureLost += (_, _) => EndStroke();
    }

    public void SetEraser(bool on)
    {
        _eraser = on;
        Cursor = new Cursor(on ? StandardCursorType.No : StandardCursorType.Cross);
        InvalidateVisual();
    }

    public void Undo()
    {
        // 清屏时一起清掉的整批图形，跟着这一次撤销一起回来
        var shapesBack = Shapes?.RestoreCleared() == true;
        if (_history.Count == 0)
        {
            if (shapesBack) InvalidateVisual();
            return;
        }
        _redo.Push(_strokes.ToList());
        var prev = _history.Pop();
        _strokes.Clear();
        _strokes.AddRange(prev);
        InvalidateVisual();
    }

    /// <summary>重做：撤销掉的笔画再放回来。</summary>
    public void Redo()
    {
        if (_redo.Count == 0) return;
        _history.Push(_strokes.ToList());
        var next = _redo.Pop();
        _strokes.Clear();
        _strokes.AddRange(next);
        InvalidateVisual();
    }

    public bool CanUndo => _history.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Clear()
    {
        var hadInk = _strokes.Count > 0;
        if (hadInk) PushHistory();
        _strokes.Clear();
        // 清屏把图形也一起清掉（以前只清笔画，形状还在画布上）
        Shapes?.Clear();
        InvalidateVisual();
    }

    public int StrokeCount => _strokes.Count;

    /// <summary>超级恢复：上次退出批注时的板书落盘位置。</summary>
    private static string RestoreFile => Path.Combine(AppPaths.Data, "superrestore.json");

    public bool HasRestore => File.Exists(RestoreFile);

    /// <summary>把当前这一屏板书存成「上一次板书」，退出批注后还能一键找回（超级恢复）。</summary>
    public void SaveSession()
    {
        try
        {
            if (_strokes.Count == 0) return;
            var items = _strokes.Select(s => new StrokeDto
            {
                C = s.Brush is ISolidColorBrush b ? b.Color.ToUInt32() : 0xFFFF3B30,
                W = Math.Round(s.Width, 2),
                P = s.Points.SelectMany(p => new[] { Math.Round(p.X, 1), Math.Round(p.Y, 1) }).ToArray(),
                S = s.Widths.Select(w => Math.Round(w, 1)).ToArray()
            }).ToList();
            Directory.CreateDirectory(AppPaths.Data);
            File.WriteAllText(RestoreFile, JsonSerializer.Serialize(items));
            Log.Info($"超级恢复：已保存 {items.Count} 笔板书");
        }
        catch (Exception ex)
        {
            Log.Error("保存板书快照失败", ex);
        }
    }

    /// <summary>把上一次板书放回画布；可以撤销回放之前的样子。</summary>
    public bool RestoreSession()
    {
        try
        {
            if (!File.Exists(RestoreFile)) return false;
            var items = JsonSerializer.Deserialize<List<StrokeDto>>(File.ReadAllText(RestoreFile));
            if (items is null || items.Count == 0) return false;

            PushHistory();
            _strokes.Clear();
            foreach (var item in items)
            {
                var points = new List<Point>(item.P.Length / 2);
                for (var i = 0; i + 1 < item.P.Length; i += 2)
                    points.Add(new Point(item.P[i], item.P[i + 1]));
                if (points.Count == 0) continue;
                var widths = item.S.Length == points.Count
                    ? item.S.ToList()
                    : Enumerable.Repeat(item.W, points.Count).ToList();
                _strokes.Add(new Stroke
                {
                    Points = points,
                    Widths = widths,
                    Brush = new SolidColorBrush(Color.FromUInt32(item.C)),
                    Width = item.W
                });
            }
            InvalidateVisual();
            Log.Info($"超级恢复：恢复 {_strokes.Count} 笔板书");
            return _strokes.Count > 0;
        }
        catch (Exception ex)
        {
            Log.Error("恢复板书快照失败", ex);
            return false;
        }
    }

    private sealed class StrokeDto
    {
        public uint C { get; set; }
        public double W { get; set; }
        public double[] P { get; set; } = Array.Empty<double>();
        public double[] S { get; set; } = Array.Empty<double>();
    }

    private void PushHistory()
    {
        _redo.Clear();
        _history.Push(_strokes.ToList());
        if (_history.Count > 100) // 别无限长
        {
            var keep = _history.Take(100).Reverse().ToList();
            _history.Clear();
            foreach (var s in keep) _history.Push(s);
        }
    }

    private Point ApplySnap(Point p) => Snap?.Invoke(p) ?? p;

    /// <summary>笔类型：粗细倍数 + 透明度。荧光笔要宽且半透，刷子更粗。</summary>
    private (double Factor, double Alpha) PenStyle() => _cfg.PenType switch
    {
        "soft" => (1.25, 1.0),
        "highlighter" => (3.2, 0.32),
        "brush" => (1.7, 1.0),
        _ => (1.0, 1.0)
    };

    private double WidthFor(PointerPoint pt)
    {
        var baseWidth = _cfg.PenWidth * PenStyle().Factor;
        if (!_cfg.Pressure) return baseWidth;
        // 鼠标没有压力值（固定 0.5），触摸笔才有；鼠标按满宽画，避免越写越细
        var pressure = pt.Properties.Pressure;
        if (pt.Pointer.Type == PointerType.Mouse) return baseWidth;
        var k = 0.35 + 0.65 * Math.Clamp(pressure, 0, 1);
        return Math.Max(0.8, baseWidth * k);
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        var pt = e.GetCurrentPoint(this);
        var right = pt.Properties.IsRightButtonPressed;

        // 笔优先：笔在写的时候，手掌/手指按到屏幕不算数
        if (e.Pointer.Type == PointerType.Pen) _penDown = true;
        else if (e.Pointer.Type == PointerType.Touch && (_penDown || (DateTime.UtcNow - _penUpAt).TotalMilliseconds < 400)) return;

        if (!right && !Ui.IsPress(e, this)) return;

        // 手一落下（不管是要写还是要擦、还是只点一下），先把笔·橡皮收纳栏收回主栏，
        // 浮层不挡笔迹；想再改笔就点一下主栏上亮着的那个按钮。
        Pressed?.Invoke();

        // 面积手掌擦：手掌压在屏上是一片触点，不是单点。
        // 认出是手掌就用这块凸包当橡皮，而且不落笔。
        if (e.Pointer.Type == PointerType.Touch)
        {
            _touches[e.Pointer] = e.GetPosition(this);
            if (TryPalmErase(e.Pointer)) return;
        }

        Focus();
        // 尺规优先：点在工具条的圆钮（× / 密度 / 旋转 / 拉伸）、线型·单位小卡、或者尺身上，
        // 都由尺规自己吃掉；返回 false 才轮到落笔 —— 点绿色指示器走的就是这条路，笔会贴到尺边画线。
        if (Ruler is { Mode: not "off" } rulerTry && rulerTry.TryPress(e.GetPosition(this)))
        {
            _rulerInteracting = true;
            e.Pointer.Capture(this);
            return;
        }
        _tempErase = right;   // 右键按住就是橡皮，跟 Inkeys 一样顺手擦
        // 橡皮最优先：就算手上还挂着「画形状」的档，点了橡皮也要能直接擦，
        // 不能被下面的形状拖建抢走按下事件（这正是之前「选了形状就切不了橡皮」的原因）。
        // 面积擦同时管笔画和形状。
        if (_eraser || _tempErase)
        {
            PushHistory();
            _drawing = true;
            e.Pointer.Capture(this);
            EraseAt(e.GetPosition(this));
            return;
        }

        if (Shapes is not null && Shapes.TryPress(e.GetPosition(this)))
        {
            _shaping = true;
            e.Pointer.Capture(this);
            return;
        }

        // 形状选择模式：点到空白什么都不画，只认画布上的图形
        if (ShapeSelectOnly) return;

        PushHistory();
        _drawing = true;
        e.Pointer.Capture(this);
        var p = ApplySnap(e.GetPosition(this));

        var style = PenStyle();
        var color = StpTheme.Parse(_cfg.PenColor, Color.Parse("#FFFF3B30"));
        if (style.Alpha < 1) color = Color.FromArgb((byte)(style.Alpha * 255), color.R, color.G, color.B);

        _current = new Stroke
        {
            Points = new List<Point> { p },
            Widths = new List<double> { WidthFor(pt) },
            Brush = new SolidColorBrush(color),
            Width = _cfg.PenWidth * style.Factor
        };
        _strokes.Add(_current);
        InvalidateVisual();
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        var raw = e.GetPosition(this);
        _pointer = raw;

        if (_touches.ContainsKey(e.Pointer))
        {
            _touches[e.Pointer] = raw;
            if (_palmErasing)
            {
                PalmEraseStep();
                return;
            }
        }
        if (_rulerInteracting)
        {
            Ruler?.Move(raw);
            return;
        }
        Ruler?.Hover(raw);   // 没按的时候绿指示器跟着笔走
        if (_shaping)
        {
            Shapes?.TryMove(raw);
            return;
        }
        if (!_drawing)
        {
            if (_eraser) InvalidateVisual();
            return;
        }

        if (_eraser || _tempErase)
        {
            EraseAt(raw);
            InvalidateVisual();
            return;
        }

        if (_current is null) return;
        var p = ApplySnap(raw);
        // 抽稀：距离太近的点不要，省内存也省无谓重绘
        var last = _current.Points[^1];
        if (Math.Abs(p.X - last.X) + Math.Abs(p.Y - last.Y) < 1.1) return;
        _current.Points.Add(p);
        _current.Widths.Add(WidthFor(e.GetCurrentPoint(this)));
        _current.Paths = null;   // 这一笔还在长，路径缓存作废
        InvalidateVisual();
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_touches.Remove(e.Pointer) && _touches.Count < PalmDetector.MinContacts)
        {
            _palmErasing = false;
            _palmPending = false;
            _palmHistoryPushed = false;
            _palmHull.Clear();
        }

        if (_rulerInteracting)
        {
            _rulerInteracting = false;
            Ruler?.Release();
            e.Pointer.Capture(null);
            return;
        }
        if (_shaping)
        {
            _shaping = false;
            Shapes?.TryRelease(e.GetPosition(this));
            e.Pointer.Capture(null);
            return;
        }
        EndStroke();
        _tempErase = false;
        if (e.Pointer.Type == PointerType.Pen)
        {
            _penDown = false;
            _penUpAt = DateTime.UtcNow;
        }
        e.Pointer.Capture(null);
        InvalidateVisual();
    }

    private void EndStroke()
    {
        _drawing = false;
        _current = null;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (Ruler is { Mode: "compass" } compass)
        {
            compass.SetRadius(compass.Radius + e.Delta.Y * 24);
            e.Handled = true;
            return;
        }
        if (Ruler is { Mode: not "off" } r)
        {
            r.Rotate(e.Delta.Y * 3);
            e.Handled = true;
            return;
        }
        if (Shapes is not null && Shapes.TryWheel(e.Delta.Y, e.GetPosition(this)))
        {
            e.Handled = true;
            return;
        }
        var step = e.Delta.Y > 0 ? 1.5 : -1.5;
        _cfg.PenWidth = Math.Clamp(_cfg.PenWidth + step, 1, 40);
        _cfg.Save();
        PenWidthChanged?.Invoke(_cfg.PenWidth);
        e.Handled = true;
    }

    /// <summary>圆形面积擦：擦掉落在圆里的那一段笔画，不是整笔消失；压到的图形整块删掉。</summary>
    private void EraseAt(Point p)
    {
        var r = _cfg.EraserRadius;

        // 图形一起擦：形状没法切段，橡皮圆压到就整块没
        var shapesGone = Shapes?.EraseAt(p, r) == true;

        // 包围盒快筛：离橡皮圆还远的笔画直接跳过，不再逐点算距离（以前一拖就卡在这）
        var changed = false;
        var next = new List<Stroke>(_strokes.Count + 4);
        foreach (var s in _strokes)
        {
            if (!Near(s, p, r))
            {
                next.Add(s);
                continue;
            }
            bool In(Stroke st, Point q) => PalmDetector.Distance(q, p) <= r + st.Width / 2;
            if (!s.Points.Any(q => In(s, q)))
            {
                next.Add(s);
                continue;
            }
            changed = true;
            next.AddRange(SplitStroke(s, q => In(s, q)));
        }

        if (!changed)
        {
            if (shapesGone) InvalidateVisual();
            return;
        }
        _strokes.Clear();
        _strokes.AddRange(next);
        RequestErasePaint();
    }

    /// <summary>
    /// 手掌判定的入口：触点够多、围出来的凸包够大就认成手掌，
    /// 拿这块面积当橡皮擦一遍，并且不落笔。返回 true 表示这次按下已经被手掌擦吃掉。
    /// </summary>    /// <summary>
    /// 手掌判定的入口：触点够多、围出来的凸包够大就认成手掌。
    /// 但「支撑掌」（写字时手掌搭在屏上）和「擦除掌」（想擦一块）长得一样，
    /// 所以先等一小会儿：这期间笔落下了就是支撑掌，什么都不做；否则才开擦。
    /// 返回 true 表示这次按下先被手掌接管，不落笔。
    /// </summary>
    private bool TryPalmErase(IPointer pointer)
    {
        var profile = App.Palm;
        if (profile is null || !profile.Enabled) return false;

        var contacts = AllContacts();
        if (contacts.Count < PalmDetector.MinContacts) return false;
        if (!PalmDetector.TryDetect(contacts, MmPerDip, profile, out _, out _)) return false;

        pointer.Capture(this);

        if (_palmErasing) return true;
        if (_palmPending) return true;

        _palmPending = true;
        Avalonia.Threading.DispatcherTimer.RunOnce(() =>
        {
            if (!_palmPending) return;
            _palmPending = false;
            // 这段等待里笔落下过 → 手掌只是搭着写字，别擦
            if (_penDown || (DateTime.UtcNow - _penUpAt).TotalMilliseconds < 120) return;
            if (_touches.Count < 3) return;        // 手已经抬起或只剩单指，当普通触控
            StartPalmErase();
        }, TimeSpan.FromMilliseconds(220));

        return true;
    }

    /// <summary>确认是大面积落掌：撤掉可能已经起笔的那一小段，然后开始按掌面积擦。</summary>
    private void StartPalmErase()
    {
        if (_drawing && _current is not null)
        {
            _strokes.Remove(_current);
            _current = null;
            _drawing = false;
        }

        if (!_palmHistoryPushed)
        {
            PushHistory();
            _palmHistoryPushed = true;
        }

        _palmErasing = true;
        PalmEraseStep();
        Log.Info("手掌擦：落掌面积够大，开始擦");
    }

    /// <summary>手掌擦一步：按当前所有触点的凸包当区域，擦掉落在里面的笔画段。</summary>
    private void PalmEraseStep()
    {
        var hull = PalmDetector.ConvexHull(AllContacts());
        if (hull.Count >= 3) _palmHull = hull;
        var region = _palmHull;
        if (region.Count < 3) return;

        var box = RegionBox(region);
        var changed = false;
        var next = new List<Stroke>(_strokes.Count + 4);
        foreach (var s in _strokes)
        {
            EnsureBox(s);
            if (!s.Box.Intersects(box))
            {
                next.Add(s);
                continue;
            }
            if (!s.Points.Any(q => PalmDetector.InPolygon(region, q) || NearRegionEdge(region, q, s.Width / 2)))
            {
                next.Add(s);
                continue;
            }
            changed = true;
            next.AddRange(SplitStroke(s,
                q => PalmDetector.InPolygon(region, q) || NearRegionEdge(region, q, s.Width / 2)));
        }

        if (changed)
        {
            _strokes.Clear();
            _strokes.AddRange(next);
        }
        RequestErasePaint();      // 手掌圈要跟手走；降频到 ~25fps，满屏板书时不至于把帧率吃光
    }

    private static Rect RegionBox(IReadOnlyList<Point> poly)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var p in poly)
        {
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }
        return new Rect(minX, minY, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY));
    }

    /// <summary>是否贴着区域边界（掌边缘也算擦到，不然擦完留一圈毛边）。</summary>
    private static bool NearRegionEdge(IReadOnlyList<Point> poly, Point q, double tol)
    {
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            if (PalmDetector.Distance(q, ClosestOnSegment(q, a, b)) <= tol) return true;
        }
        return false;
    }

    private static Point ClosestOnSegment(Point p, Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = dx * dx + dy * dy;
        if (len2 <= 0.0001) return a;
        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
        return new Point(a.X + t * dx, a.Y + t * dy);
    }

    /// <summary>按「是否被擦掉」把一条笔切成若干段保留下来（中间被擦的部分直接丢）。</summary>
    private static List<Stroke> SplitStroke(Stroke s, Func<Point, bool> erased)
    {
        var result = new List<Stroke>();
        List<Point>? pts = null;
        List<double>? ws = null;

        for (var i = 0; i < s.Points.Count; i++)
        {
            if (erased(s.Points[i]))
            {
                if (pts is not null && Keep(pts))
                {
                    result.Add(Clone(s, pts, ws!));
                }
                pts = null;
                ws = null;
                continue;
            }

            pts ??= new List<Point>();
            ws ??= new List<double>();
            pts.Add(s.Points[i]);
            ws.Add(s.Widths.Count > i ? s.Widths[i] : s.Width);
        }

        if (pts is not null && Keep(pts)) result.Add(Clone(s, pts, ws!));
        return result;

        // 擦除会在边界上切出很多只有几个点、还没手指粗的碎渣。
        // 以前这些碎渣全都留着，擦几下笔数就翻几倍，越擦越卡 —— 直接丢掉。
        static bool Keep(List<Point> p)
        {
            if (p.Count >= 6) return true;
            double len = 0;
            for (var i = 1; i < p.Count; i++) len += Distance(p[i - 1], p[i]);
            return len >= 3;
        }
    }

    private static Stroke Clone(Stroke s, List<Point> pts, List<double> ws) => new()
    {
        Points = pts,
        Widths = ws,
        Brush = s.Brush,
        Width = s.Width
    };

    /// <summary>包围盒快筛：离橡皮圆还远的笔画直接跳过，不再逐点算距离。</summary>
    private static bool Near(Stroke s, Point p, double r)
    {
        EnsureBox(s);
        var b = s.Box;
        return p.X >= b.X - r && p.X <= b.Right + r && p.Y >= b.Y - r && p.Y <= b.Bottom + r;
    }

    /// <summary>笔画包围盒，第一次用到时算一次，之后一直复用。</summary>
    private static void EnsureBox(Stroke s)
    {
        if (s.Boxed) return;
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxW = 1;
        foreach (var q in s.Points)
        {
            if (q.X < minX) minX = q.X;
            if (q.Y < minY) minY = q.Y;
            if (q.X > maxX) maxX = q.X;
            if (q.Y > maxY) maxY = q.Y;
        }
        foreach (var w in s.Widths) if (w > maxW) maxW = w;
        if (maxW < s.Width) maxW = s.Width;
        var pad = maxW / 2 + 1;
        s.Box = new Rect(minX - pad, minY - pad,
            Math.Max(1, maxX - minX + pad * 2), Math.Max(1, maxY - minY + pad * 2));
        s.Boxed = true;
    }

    private static bool Hit(Stroke s, Point p, double radius)
    {
        if (s.Points.Count == 1)
            return Distance(s.Points[0], p) <= radius + s.Width / 2;

        for (var i = 1; i < s.Points.Count; i++)
            if (DistanceToSegment(p, s.Points[i - 1], s.Points[i]) <= radius + s.Width / 2)
                return true;

        return false;
    }

    private static double Distance(Point a, Point b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = dx * dx + dy * dy;
        if (len2 <= 0.0001) return Distance(p, a);
        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
        return Distance(p, new Point(a.X + t * dx, a.Y + t * dy));
    }

    /// <summary>
    /// 手掌擦自检（--palm-test）：铺几条横线，再用一圈触点模拟手掌压下去擦一下，
    /// 日志里能看出判没判成手掌、擦后剩几段。本机没有触控屏时靠它验收算法。
    /// </summary>
    public void PalmSelfTest(bool erase = true)
    {
        _strokes.Clear();
        _simTouches.Clear();
        _palmErasing = false;

        var width = Bounds.Width > 100 ? Bounds.Width : 1536;
        for (var i = 0; i < 6; i++)
        {
            var y = 150.0 + i * 100;
            var pts = new List<Point>();
            var ws = new List<double>();
            for (var x = 120.0; x <= width - 120; x += 4)
            {
                pts.Add(new Point(x, y));
                ws.Add(6);
            }
            _strokes.Add(new Stroke
            {
                Points = pts,
                Widths = ws,
                Brush = StpTheme.Brush(StpTheme.Current.Text),
                Width = 6
            });
        }
        InvalidateVisual();
        Log.Info($"手掌自检：铺了 {_strokes.Count} 条线，{MmPerDip:0.0000} mm/DIP，判定阈值 {PalmDetector.ThresholdMm(App.Palm):0} mm");

        Avalonia.Threading.DispatcherTimer.RunOnce(() =>
        {
            if (!erase)
            {
                var pts = _strokes.Sum(s => s.Points.Count);
                Log.Info($"手掌自检（只铺线）：{_strokes.Count} 段 / {pts} 点，画布 {Bounds.Width:0}×{Bounds.Height:0}");
                return;
            }
            SimulatePalm(new Point(width / 2, 400), 55);
        }, TimeSpan.FromMilliseconds(900));
    }

    private void SimulatePalm(Point center, double radiusMm)
    {
        var rDip = radiusMm / Math.Max(0.0001, MmPerDip);
        _simTouches.Clear();
        for (var i = 0; i < 7; i++)
        {
            var a = i / 7.0 * Math.PI * 2;
            _simTouches.Add(new Point(center.X + Math.Cos(a) * rDip * 0.75, center.Y + Math.Sin(a) * rDip * 0.75));
        }
        _simTouches.Add(center);

        var contacts = AllContacts();
        var ok = PalmDetector.TryDetect(contacts, MmPerDip, App.Palm, out var c, out var r);
        Log.Info($"手掌自检：触点 {contacts.Count} 个，判定手掌={ok}，中心 ({c.X:0},{c.Y:0})，覆盖半径 {r:0}px");
        if (!ok) return;

        var before = _strokes.Count;
        _palmHull = PalmDetector.ConvexHull(contacts);
        _palmErasing = true;
        PalmEraseStep();        Log.Info($"手掌自检：擦前 {before} 条 → 擦后 {_strokes.Count} 段" +
                 $"（被切断的笔画会变成两段，所以数量变多是正常的）");
        foreach (var s in _strokes.Take(12))
        {
            if (s.Points.Count == 0) continue;
            Log.Info($"  残留段 {s.Points.Count} 点，x {s.Points[0].X:0}→{s.Points[^1].X:0}，y {s.Points[0].Y:0}，宽 {s.Width:0}");
        }
        _palmErasing = false;
        InvalidateVisual();
    }

    /// <summary>编辑笔画集合后让缓存知道失效（尺寸/缩放/集合任何变化都会由 CacheMatches 自动发现，
    /// 这里只留给外部强制刷新用）。</summary>
    public void InvalidateInkCache()
    {
        _inkCache = null;
        _cachedSet = Array.Empty<Stroke>();
        InvalidateVisual();
    }

    // ---------------- 板书位图缓存（低配机满屏批注的关键） ----------------
    private RenderTargetBitmap? _inkCache;
    private Stroke[] _cachedSet = Array.Empty<Stroke>();
    private Size _cacheSize;
    private double _cacheScale;
    private int _cacheMisses;

    // 帧耗时采样（STP_INK_TRACE=1 时每 60 帧写一条日志，用来量化"满屏批注还掉不掉帧"）
    private static readonly bool _inkTrace = Environment.GetEnvironmentVariable("STP_INK_TRACE") is { Length: > 0 };
    private readonly List<double> _frameMs = new();

    private void TrackFrame(long t0)
    {
        var ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        _frameMs.Add(ms);
        if (_frameMs.Count < 60) return;
        double sum = 0, max = 0;
        foreach (var m in _frameMs)
        {
            sum += m;
            if (m > max) max = m;
        }
        Log.Info($"画布 Render：{_strokes.Count} 笔，位图缓存={(_inkCache is not null ? "有" : "无")}，60 帧平均 {sum / _frameMs.Count:0.00} ms，最大 {max:0.00} ms");
        _frameMs.Clear();
    }

    /// <summary>笔画太少时不建缓存：直接画更快，也省下十几 MB 位图内存（1 GB 机器友好）。</summary>
    private const int CacheMinStrokes = 20;

    /// <summary>缓存底图上最多允许"落后"多少笔还靠逐笔补画顶上，再多就折叠一次（别让补画越拉越长）。</summary>
    private const int CacheFoldLimit = 200;

    private int PaintableCount => _strokes.Count - (_drawing && _current is not null ? 1 : 0);

    private bool SizeMatches(double scale) =>
        Math.Abs(_cacheSize.Width - Bounds.Width) <= 0.5 &&
        Math.Abs(_cacheSize.Height - Bounds.Height) <= 0.5 &&
        Math.Abs(_cacheScale - scale) <= 0.001;

    /// <summary>缓存里那批笔是否仍是集合的前缀（只有末尾追加才成立）。</summary>
    private bool PrefixMatches(int n)
    {
        if (_inkCache is null) return false;
        if (n < _cachedSet.Length) return false;
        for (var i = 0; i < _cachedSet.Length; i++)
            if (!ReferenceEquals(_cachedSet[i], _strokes[i])) return false;
        return true;
    }

    /// <summary>
    /// 缓存还能不能当底图：尺寸/缩放对得上，且那批笔仍是集合的前缀。
    /// 撤销、面积擦、清屏、恢复会打断前缀，必须重新折叠。
    /// </summary>
    private bool CacheUsable(double scale, int n) =>
        n >= CacheMinStrokes && SizeMatches(scale) && PrefixMatches(n);

    private void DropCache()
    {
        _inkCache = null;
        _cachedSet = Array.Empty<Stroke>();
    }

    private void RebuildCache(double scale)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        var n = PaintableCount;
        if (w < 1 || h < 1 || n < CacheMinStrokes)
        {
            DropCache();
            return;
        }

        // 底图按 DIP 分辨率存（不按物理像素）：1 GB 机器上少一半位图内存和一半 blit 带宽，
        // 批注线粗，肉眼看不出差别。绘制坐标本来就是 DIP，正好 1:1。
        var pw = Math.Max(1, (int)Math.Ceiling(w));
        var ph = Math.Max(1, (int)Math.Ceiling(h));
        RenderTargetBitmap? old = null;
        var reuse = false;
        if (_inkCache is { } cached && SizeMatches(scale) && PrefixMatches(n))
        {
            old = cached;
            reuse = true;
        }

        var bmp = new RenderTargetBitmap(new PixelSize(pw, ph), new Vector(96, 96));
        using (var dc = bmp.CreateDrawingContext())
        {
            var from = 0;
            if (reuse && old is not null)
            {
                dc.DrawImage(old, new Rect(0, 0, w, h));
                from = _cachedSet.Length;
            }
            for (var i = from; i < n; i++) DrawStroke(dc, _strokes[i]);
        }

        _inkCache = bmp;
        _cacheSize = new Size(w, h);
        _cacheScale = scale;
        _cachedSet = _strokes.Take(n).ToArray();
        if (_inkTrace) Log.Info($"画布缓存折叠：{n} 笔（补画 {n - (reuse ? _cachedSet.Length : 0)}）");
    }

    /// <summary>调试（--ink-erase-test）：塞完笔沿对角线扫一遍橡皮，量擦除算法和擦除期间重绘的开销。</summary>
    public async void EraseScanTest()
    {
        var before = _strokes.Count;
        var sw = new System.Diagnostics.Stopwatch();
        double total = 0, max = 0;
        var w = Math.Max(50, Bounds.Width);
        var h = Math.Max(50, Bounds.Height);
        _tempErase = true;
        for (var i = 0; i < 40; i++)
        {
            var p = new Point(w * (0.1 + 0.8 * i / 39.0), h * (0.15 + 0.7 * i / 39.0));
            sw.Restart();
            EraseAt(p);
            sw.Stop();
            total += sw.Elapsed.TotalMilliseconds;
            if (sw.Elapsed.TotalMilliseconds > max) max = sw.Elapsed.TotalMilliseconds;
            await Task.Delay(30);   // 让渲染真的插进来，才好量"擦除中每帧"的代价
        }
        _tempErase = false;
        Log.Info($"橡皮压测：40 步横扫，算法合计 {total:0.0} ms，单步最大 {max:0.0} ms；笔数 {before} → {_strokes.Count}");
    }

    /// <summary>调试（--ink-stress）：塞满随机笔画，压测满屏板书下的重绘开销。</summary>
    public int StressFill(int count)
    {
        _strokes.Clear();
        _history.Clear();
        _redo.Clear();
        var rnd = new Random(20270102);
        var w = Bounds.Width > 10 ? Bounds.Width : 1920;
        var h = Bounds.Height > 10 ? Bounds.Height : 1080;
        var brush = new SolidColorBrush(Color.Parse("#D9333333"));
        for (var i = 0; i < count; i++)
        {
            var pts = new List<Point>(46);
            var wds = new List<double>(46);
            double x = rnd.NextDouble() * w, y = rnd.NextDouble() * h;
            for (var k = 0; k < 44; k++)
            {
                pts.Add(new Point(x, y));
                wds.Add(3);
                x = Math.Clamp(x + rnd.NextDouble() * 70 - 35, 1, Math.Max(2, w - 1));
                y = Math.Clamp(y + rnd.NextDouble() * 70 - 35, 1, Math.Max(2, h - 1));
            }
            _strokes.Add(new Stroke { Points = pts, Widths = wds, Brush = brush, Width = 3 });
        }
        InvalidateInkCache();
        Log.Info($"压测：已塞入 {count} 笔，画布 {w:0}x{h:0}");
        return count;
    }

    // 橡皮光标 / 手掌圈用的画刷和画笔：建一次反复用，别每帧 new（每帧 new 就是每帧一份垃圾）
    private IBrush? _creamBrush, _creamDot, _palmFill;
    private Pen? _creamPen, _palmPen;

    private void EnsureCursorInk()
    {
        if (_creamBrush is not null) return;
        _creamBrush = StpTheme.Brush(Color.FromArgb(196, 247, 240, 219));
        _creamDot = StpTheme.Brush(Color.FromArgb(150, 255, 255, 255));
        _creamPen = new Pen(StpTheme.Brush(Color.FromArgb(235, 197, 184, 152)), 1.6);
        _palmFill = StpTheme.Brush(Color.FromArgb(38, 255, 255, 255));
        _palmPen = new Pen(StpTheme.Brush(Color.FromArgb(150, 255, 255, 255)), 1.5,
            new DashStyle(new double[] { 5, 4 }, 0));
    }

    public override void Render(DrawingContext context)
    {
        var traceT0 = _inkTrace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;

        // 透明底：Control 自己画一层，确保整块区域可命中
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

        var cacheScale = (VisualRoot as TopLevel)?.RenderScaling ?? 1.0;
        if (cacheScale <= 0) cacheScale = 1.0;

        if (Bounds.Width >= 1 && Bounds.Height >= 1)
        {
            var paintable = PaintableCount;
            if (paintable < CacheMinStrokes)
            {
                // 笔画少：直接逐笔画，不占位图内存
                _inkCache = null;
                _cachedSet = Array.Empty<Stroke>();
                for (var i = 0; i < paintable; i++) DrawStroke(context, _strokes[i]);
            }
            else
            {
                if (CacheUsable(cacheScale, paintable))
                {
                    _cacheMisses = 0;
                    // 新画完的笔攒够一小批再折叠进底图；而且只在手停下时折叠，
                    // 免得折叠那次开销正好落在落笔/擦除的那一帧上，被当成"卡了一下"。
                    if (paintable - _cachedSet.Length > CacheFoldLimit && !_drawing && !_palmErasing)
                        RebuildCache(cacheScale);
                }
                else
                {
                    // 只重建一次：面积擦 / 手掌擦 / 连续撤销会一帧一变，
                    // 若每帧都从头重走整场板书，低配机直接卡死。连续失效期间逐笔画，稳定后下一帧再重建。
                    _cacheMisses++;
                    if (_cacheMisses == 1) RebuildCache(cacheScale);
                }

                if (_inkCache is { } cache)
                {
                    // 底图整张 blit 上屏，之后新画完的笔逐笔补上（通常只有一两笔）
                    context.DrawImage(cache, new Rect(0, 0, Bounds.Width, Bounds.Height));
                    for (var i = _cachedSet.Length; i < paintable; i++) DrawStroke(context, _strokes[i]);
                }
                else
                {
                    for (var i = 0; i < paintable; i++) DrawStroke(context, _strokes[i]);
                }
            }

            // 正在长的那一笔实时画，不入缓存
            if (_drawing && _current is not null) DrawStroke(context, _current);
        }

        // 橡皮光标：米白实心 + 略深一圈边，白板 / 深色底上都看得见（以前透明填充白边，白板上等于没画）
        if (_eraser && _pointer is { } c)
        {
            EnsureCursorInk();
            context.DrawEllipse(_creamBrush, _creamPen, c, _cfg.EraserRadius, _cfg.EraserRadius);
            // 圆心一点暖白，拖大面积擦的时候能盯住擦到哪一格
            context.DrawEllipse(_creamDot, null, c, _cfg.EraserRadius * 0.28, _cfg.EraserRadius * 0.28);
        }

        // 手掌擦时把当前手掌盖住的区域描出来，手一动就跟手，能看清擦到哪了
        if (_palmErasing && _palmHull.Count >= 3)
        {
            EnsureCursorInk();
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(_palmHull[0], true);
                for (var i = 1; i < _palmHull.Count; i++) g.LineTo(_palmHull[i]);
                g.EndFigure(true);
            }
            context.DrawGeometry(_palmFill, _palmPen, geo);
        }

        if (_inkTrace) TrackFrame(traceT0);
    }

    /// <summary>画一笔：单点画圆点，多点走缓存的合并路径（粗细相近的段并成一条）。</summary>
    private static void DrawStroke(DrawingContext ctx, Stroke s)
    {
        if (s.Points.Count == 0) return;

        if (s.Points.Count == 1)
        {
            var w0 = s.Widths.Count > 0 ? s.Widths[0] : s.Width;
            ctx.DrawEllipse(s.Brush, null, s.Points[0], w0 / 2, w0 / 2);
            return;
        }

        var paths = s.Paths ??= BuildPaths(s);
        if (paths.Count == 0)
        {
            // 路径建失败就退回逐线段画，不能整笔消失
            for (var i = 1; i < s.Points.Count; i++)
            {
                var w = (StrokeWidth(s, i - 1) + StrokeWidth(s, i)) / 2;
                ctx.DrawLine(new Pen(s.Brush, w, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round),
                    s.Points[i - 1], s.Points[i]);
            }
            return;
        }

        foreach (var (geo, pen) in paths)
            ctx.DrawGeometry(null, pen, geo);
    }

    /// <summary>
    /// 把一笔按「粗细相近」合并成少量 StreamGeometry：无压感的笔整笔一条路径，
    /// 压感笔按粗细变化切成几段。路径和画笔都挂在 Stroke 上，一帧只建一次。
    /// </summary>
    private static List<(Geometry Geo, Pen Pen)> BuildPaths(Stroke s)
    {
        var list = new List<(Geometry Geo, Pen Pen)>();
        StreamGeometry? geo = null;
        StreamGeometryContext? ctx = null;
        var curW = 0.0;
        try
        {
            for (var i = 1; i < s.Points.Count; i++)
            {
                var w = (StrokeWidth(s, i - 1) + StrokeWidth(s, i)) / 2;
                if (geo is null || Math.Abs(w - curW) > 0.45)
                {
                    ctx?.Dispose();
                    geo = new StreamGeometry();
                    ctx = geo.Open();
                    ctx.BeginFigure(s.Points[i - 1], false);
                    curW = w;
                    list.Add((geo, new Pen(s.Brush, curW,
                        lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round)));
                }
                ctx!.LineTo(s.Points[i]);
            }
        }
        catch
        {
            list.Clear();
        }
        finally
        {
            ctx?.Dispose();
        }
        return list;
    }

    private static double StrokeWidth(Stroke s, int i) =>
        i < s.Widths.Count ? s.Widths[i] : s.Width;
}



