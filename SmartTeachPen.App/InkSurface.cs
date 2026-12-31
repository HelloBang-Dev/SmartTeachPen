using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>一条笔迹：坐标点 + 每个点的实际粗细 + 刷子。粗细按压力逐点记录，画出来才像真笔。</summary>
public sealed class Stroke
{
    public required List<Point> Points { get; init; }
    public required List<double> Widths { get; init; }
    public required IBrush Brush { get; init; }
    public required double Width { get; init; }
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
    private Stroke? _current;
    private bool _drawing;
    private bool _eraser;
    private Point? _pointer;

    public bool IsErasing => _eraser;

    /// <summary>尺规吸附：给一个画布坐标，返回吸附后的坐标（null = 不吸附）。</summary>
    public Func<Point, Point?>? Snap { get; set; }

    /// <summary>当前尺规（拖尺子、滚轮转向都从画布的指针里转发）。</summary>
    public RulerOverlay? Ruler { get; set; }

    private bool _draggingRuler;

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
        if (_history.Count == 0) return;
        var prev = _history.Pop();
        _strokes.Clear();
        _strokes.AddRange(prev);
        InvalidateVisual();
    }

    public void Clear()
    {
        if (_strokes.Count == 0) return;
        PushHistory();
        _strokes.Clear();
        InvalidateVisual();
    }

    public int StrokeCount => _strokes.Count;

    private void PushHistory()
    {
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
        if (!Ui.IsPress(e, this)) return;

        Focus();
        if (Ruler is not null && Ruler.HitBody(e.GetPosition(this)))
        {
            _draggingRuler = true;
            Ruler.BeginDrag(e.GetPosition(this));
            e.Pointer.Capture(this);
            return;
        }
        PushHistory();
        _drawing = true;
        e.Pointer.Capture(this);
        var p = ApplySnap(e.GetPosition(this));

        if (_eraser)
        {
            EraseAt(e.GetPosition(this));
            return;
        }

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
        if (_draggingRuler)
        {
            Ruler?.DragTo(raw);
            return;
        }
        if (!_drawing)
        {
            if (_eraser) InvalidateVisual();
            return;
        }

        if (_eraser)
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
        InvalidateVisual();
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_draggingRuler)
        {
            _draggingRuler = false;
            Ruler?.EndDrag();
            e.Pointer.Capture(null);
            return;
        }
        EndStroke();
        e.Pointer.Capture(null);
    }

    private void EndStroke()
    {
        _drawing = false;
        _current = null;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (Ruler is { Mode: not "off" } r)
        {
            r.Rotate(e.Delta.Y * 3);
            e.Handled = true;
            return;
        }
        base.OnPointerWheelChanged(e);
    }

    private void EraseAt(Point p)
    {
        var r = _cfg.EraserRadius;
        var removed = _strokes.RemoveAll(s => Hit(s, p, r));
        if (removed > 0) InvalidateVisual();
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

    public override void Render(DrawingContext context)
    {
        // 透明底：Control 自己画一层，确保整块区域可命中
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

        foreach (var s in _strokes)
        {
            if (s.Points.Count == 1)
            {
                var w = s.Widths.Count > 0 ? s.Widths[0] : s.Width;
                context.DrawEllipse(s.Brush, null, s.Points[0], w / 2, w / 2);
                continue;
            }

            for (var i = 1; i < s.Points.Count; i++)
            {
                var w = (StrokeWidth(s, i - 1) + StrokeWidth(s, i)) / 2;
                var pen = new Pen(s.Brush, w, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                context.DrawLine(pen, s.Points[i - 1], s.Points[i]);
            }
        }

        if (_eraser && _pointer is { } c)
            context.DrawEllipse(null, new Pen(StpTheme.Brush(StpTheme.Current.TextMuted), 1.5),
                c, _cfg.EraserRadius, _cfg.EraserRadius);
    }

    private static double StrokeWidth(Stroke s, int i) =>
        i < s.Widths.Count ? s.Widths[i] : s.Width;
}


