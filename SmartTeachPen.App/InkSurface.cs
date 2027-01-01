using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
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

    public bool IsErasing => _eraser || _tempErase;

    /// <summary>滚轮调粗细后通知外面（好让主栏/气泡同步）。</summary>
    public event Action<double>? PenWidthChanged;

    /// <summary>尺规吸附：给一个画布坐标，返回吸附后的坐标（null = 不吸附）。</summary>
    public Func<Point, Point?>? Snap { get; set; }

    /// <summary>当前尺规（拖尺子、滚轮转向都从画布的指针里转发）。</summary>
    public RulerOverlay? Ruler { get; set; }

    /// <summary>形状/函数层：笔迹照常画，图形拖动由这里转发。</summary>
    public ShapeLayer? Shapes { get; set; }

    private bool _shaping;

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
        if (_strokes.Count == 0) return;
        PushHistory();
        _strokes.Clear();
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

        _tempErase = right;   // 右键按住就是橡皮，跟 Inkeys 一样顺手擦
        Focus();
        if (Ruler is not null && Ruler.HitBody(e.GetPosition(this)))
        {
            _draggingRuler = true;
            Ruler.BeginDrag(e.GetPosition(this));
            e.Pointer.Capture(this);
            return;
        }
        if (Shapes is not null && Shapes.TryPress(e.GetPosition(this)))
        {
            _shaping = true;
            e.Pointer.Capture(this);
            return;
        }

        PushHistory();
        _drawing = true;
        e.Pointer.Capture(this);
        var p = ApplySnap(e.GetPosition(this));

        if (_eraser || _tempErase)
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



