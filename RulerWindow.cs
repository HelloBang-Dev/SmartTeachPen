using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using SmartTeachPen.Controls;

namespace SmartTeachPen;

/// <summary>贴屏尺规：可拖动、滚轮旋转，沿尺边拖动即画出笔直的墨线。</summary>
public sealed class RulerWindow : Window
{
    [DllImport("gdi32.dll")] private static extern IntPtr CreatePolygonRgn(Point32[] pts, int count, int mode);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);

    private const int Winding = 1;
    private const double EdgeHit = 22;   // 判定“贴边画线”的距离（DIP）

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32 { public int X; public int Y; }

    private readonly RulerVisual _visual;
    private readonly Canvas _host = new();
    private double _angle;
    private Point _center;

    private bool _drawing;
    private (Point A, Point B) _edge;
    private Point _fromLocal;

    /// <summary>开始画线（参数为屏幕坐标起点，起点终点相同）。</summary>
    public event Action<Point, Point>? StrokeBegin;
    public event Action<Point, Point>? StrokeMove;
    public event Action? StrokeEnd;

    public RulerWindow(RulerKind kind)
    {
        Kind = kind;
        _visual = new RulerVisual { Kind = kind };

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Cursor = Cursors.SizeAll;

        _host.ClipToBounds = false;
        Content = _host;
        _host.Children.Add(_visual);

        var wa = SystemParameters.WorkArea;
        _center = new Point(wa.Left + wa.Width * 0.34, wa.Top + wa.Height * 0.45);

        Loaded += (_, _) => { LayoutRuler(); UpdateRegion(); };
        SourceInitialized += (_, _) => UpdateRegion();

        PreviewMouseLeftButtonDown += OnDown;
        PreviewMouseMove += OnMove;
        PreviewMouseLeftButtonUp += OnUp;
        PreviewMouseRightButtonUp += (_, e) => { Close(); e.Handled = true; };
        MouseDoubleClick += (_, e) => { if (e.ChangedButton == MouseButton.Left) Close(); };
        PreviewMouseWheel += OnWheel;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        LayoutRuler();
    }

    public RulerKind Kind { get; }

    // ---------- 布局与命中区域 ----------
    private void LayoutRuler()
    {
        var size = RulerVisual.SizeOf(Kind);
        var rad = _angle * Math.PI / 180;
        var bw = Math.Abs(size.Width * Math.Cos(rad)) + Math.Abs(size.Height * Math.Sin(rad));
        var bh = Math.Abs(size.Width * Math.Sin(rad)) + Math.Abs(size.Height * Math.Cos(rad));

        Width = Math.Ceiling(bw) + 4;
        Height = Math.Ceiling(bh) + 4;
        Left = _center.X - Width / 2;
        Top = _center.Y - Height / 2;

        _visual.Width = size.Width;
        _visual.Height = size.Height;
        Canvas.SetLeft(_visual, (Width - size.Width) / 2);
        Canvas.SetTop(_visual, (Height - size.Height) / 2);
        _visual.RenderTransformOrigin = new Point(0.5, 0.5);
        _visual.RenderTransform = new RotateTransform(_angle);
        _visual.InvalidateVisual();
    }

    /// <summary>把窗口命中区域裁成尺子的实际轮廓，透明角落不再吞掉批注点击。</summary>
    private void UpdateRegion()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var poly = RulerVisual.PolygonOf(Kind);
        var rad = _angle * Math.PI / 180;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);
        var cx = _visual.Width / 2;
        var cy = _visual.Height / 2;
        var offX = Canvas.GetLeft(_visual);
        var offY = Canvas.GetTop(_visual);

        var toDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        var pts = poly.Select(p =>
        {
            var vx = p.X - cx;
            var vy = p.Y - cy;
            var x = cx + vx * cos - vy * sin + offX;
            var y = cy + vx * sin + vy * cos + offY;
            return new Point32 { X = (int)Math.Round(x * toDevice.M11), Y = (int)Math.Round(y * toDevice.M22) };
        }).ToArray();

        var rgn = CreatePolygonRgn(pts, pts.Length, Winding);
        SetWindowRgn(hwnd, rgn, true);   // 系统接管，勿释放
    }

    // ---------- 鼠标 ----------
    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(_visual);
        var (edge, dist) = NearestEdge(p);

        if (dist <= EdgeHit)
        {
            _drawing = true;
            _edge = edge;
            _fromLocal = ProjectToEdge(edge, p);
            var screen = ToScreen(_fromLocal);
            StrokeBegin?.Invoke(screen, screen);
            CaptureMouse();
        }
        else
        {
            try { DragMove(); }
            catch (InvalidOperationException) { }
            _center = new Point(Left + Width / 2, Top + Height / 2);
            UpdateRegion();
        }

        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_drawing) return;
        var p = e.GetPosition(_visual);
        var b = ProjectToEdge(_edge, p);
        StrokeMove?.Invoke(ToScreen(_fromLocal), ToScreen(b));
        e.Handled = true;
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_drawing) return;
        _drawing = false;
        ReleaseMouseCapture();
        StrokeEnd?.Invoke();
        e.Handled = true;
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        var step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 15 : 1;
        _angle = (_angle + (e.Delta > 0 ? step : -step) + 360) % 360;
        LayoutRuler();
        UpdateRegion();
        e.Handled = true;
    }

    /// <summary>滚轮微调后如需精确定位，可由外部重置角度。</summary>
    public void ResetAngle() => ApplyAngle(0);

    /// <summary>设定角度（调试 / 吸附用）。</summary>
    public void ApplyAngle(double angle)
    {
        _angle = ((angle % 360) + 360) % 360;
        LayoutRuler();
        UpdateRegion();
    }

    // ---------- 几何 ----------
    private ((Point A, Point B) Edge, double Dist) NearestEdge(Point p)
    {
        var best = RulerVisual.EdgesOf(Kind)[0];
        var bestDist = double.MaxValue;
        foreach (var edge in RulerVisual.EdgesOf(Kind))
        {
            var d = DistanceToSegment(p, edge.A, edge.B);
            if (d >= bestDist) continue;
            bestDist = d;
            best = edge;
        }
        return (best, bestDist);
    }

    private static Point ProjectToEdge((Point A, Point B) edge, Point p)
    {
        var dx = edge.B.X - edge.A.X;
        var dy = edge.B.Y - edge.A.Y;
        var len2 = dx * dx + dy * dy;
        if (len2 < 0.001) return edge.A;

        var t = ((p.X - edge.A.X) * dx + (p.Y - edge.A.Y) * dy) / len2;
        t = Math.Clamp(t, 0, 1);
        return new Point(edge.A.X + t * dx, edge.A.Y + t * dy);
    }

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = dx * dx + dy * dy;
        if (len2 < 0.001) return (p - a).Length;

        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
        var proj = new Point(a.X + t * dx, a.Y + t * dy);
        return (p - proj).Length;
    }

    private Point ToScreen(Point local) => _visual.PointToScreen(local);
}
