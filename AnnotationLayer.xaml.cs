using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace SmartTeachPen;

/// <summary>全屏透明批注层：贴在所有窗口之上画墨迹，并在主栏位置开一个洞放行鼠标。</summary>
public partial class AnnotationLayer : Window
{
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(IntPtr dst, IntPtr a, IntPtr b, int mode);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);

    private const int RGN_DIFF = 4;

    public AnnotationLayer()
    {
        InitializeComponent();
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Loaded += (_, _) => ApplyFullRegion();

        Ink.MouseLeftButtonDown += CircleDown;
        Ink.MouseMove += CircleMove;
        Ink.MouseLeftButtonUp += CircleUp;
    }

    private void CircleDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!CircleMode) return;
        _circleActive = true;
        Ink.EditingMode = InkCanvasEditingMode.None;
        _circleCenter = e.GetPosition(Ink);
        _circlePreview = MakeStroke(CirclePoints(_circleCenter, 1));
        Ink.Strokes.Add(_circlePreview);
        Ink.CaptureMouse();
        e.Handled = true;
    }

    private void CircleMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_circleActive || _circlePreview is null) return;
        var radius = Math.Max(1, (e.GetPosition(Ink) - _circleCenter).Length);
        _circlePreview.StylusPoints = new StylusPointCollection(
            CirclePoints(_circleCenter, radius).Select(p => new StylusPoint(p.X, p.Y)));
        e.Handled = true;
    }

    private void CircleUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_circleActive) return;
        _circleActive = false;
        Ink.ReleaseMouseCapture();

        if (_circlePreview is not null)
        {
            var radius = _circlePreview.StylusPoints
                .Select(p => (new Point(p.X, p.Y) - _circleCenter).Length).DefaultIfEmpty(0).Max();
            if (radius < 5) Ink.Strokes.Remove(_circlePreview);   // 误点不留残迹
        }

        _circlePreview = null;
        e.Handled = true;
    }

    public void SetPen(Color color, double thickness, bool highlighter)
    {
        Ink.EditingMode = InkCanvasEditingMode.Ink;
        Ink.DefaultDrawingAttributes = new DrawingAttributes
        {
            Color = color,
            Width = thickness,
            Height = thickness,
            IsHighlighter = highlighter,
            FitToCurve = true,
            StylusTip = StylusTip.Ellipse
        };
    }

    public void SetEraser(bool byPoint)
    {
        Ink.EditingMode = byPoint ? InkCanvasEditingMode.EraseByPoint : InkCanvasEditingMode.EraseByStroke;
    }

    public void SetSelect() => Ink.EditingMode = InkCanvasEditingMode.None;

    // ---------- 尺规：直线 / 圆 ----------
    /// <summary>圆规模式：按下定圆心、拖出半径、松开成圆。</summary>
    public bool CircleMode { get; set; }

    private Stroke? _circlePreview;
    private Point _circleCenter;
    private bool _circleActive;

    private Stroke MakeStroke(IEnumerable<Point> points)
    {
        var collection = new StylusPointCollection(points.Select(p => new StylusPoint(p.X, p.Y)));
        return new Stroke(collection, Ink.DefaultDrawingAttributes.Clone());
    }

    /// <summary>沿尺边落一条直线（屏幕坐标），返回该笔画以便拖动时实时改写。</summary>
    public Stroke AddLineScreen(Point aScreen, Point bScreen)
    {
        var a = Ink.PointFromScreen(aScreen);
        var b = Ink.PointFromScreen(bScreen);
        var stroke = MakeStroke(LinePoints(a, b));
        Ink.Strokes.Add(stroke);
        return stroke;
    }

    public void UpdateLineScreen(Stroke stroke, Point aScreen, Point bScreen)
    {
        var a = Ink.PointFromScreen(aScreen);
        var b = Ink.PointFromScreen(bScreen);
        stroke.StylusPoints = new StylusPointCollection(
            LinePoints(a, b).Select(p => new StylusPoint(p.X, p.Y)));
    }

    private static IEnumerable<Point> LinePoints(Point a, Point b)
    {
        if ((b - a).Length < 0.6) b = new Point(a.X + 0.6, a.Y);
        yield return a;
        yield return b;
        yield return b;
    }

    public static IEnumerable<Point> CirclePoints(Point center, double radius)
    {
        const int steps = 96;
        for (var i = 0; i <= steps; i++)
        {
            var rad = i * 2 * Math.PI / steps;
            yield return new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
        }
    }

    public void CancelCirclePreview()
    {
        if (_circlePreview is not null) Ink.Strokes.Remove(_circlePreview);
        _circlePreview = null;
        _circleActive = false;
        Ink.ReleaseMouseCapture();
    }

    public void Undo()
    {
        if (Ink.Strokes.Count > 0) Ink.Strokes.RemoveAt(Ink.Strokes.Count - 1);
    }

    public void ClearAll() => Ink.Strokes.Clear();

    public int StrokeCount => Ink.Strokes.Count;

    // ---------- 窗口区域：整屏减去主栏矩形 ----------
    private void ApplyFullRegion()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var src = PresentationSource.FromVisual(this);
        var toDevice = src?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;

        var fullW = (int)Math.Ceiling(Width * toDevice.M11);
        var fullH = (int)Math.Ceiling(Height * toDevice.M22);
        var full = CreateRectRgn(0, 0, fullW, fullH);

        var hole = CreateRectRgn(0, 0, 0, 0);
        var host = Application.Current.MainWindow;
        if (host is { IsVisible: true })
        {
            var tl = host.PointToScreen(new Point(0, 0));
            var br = host.PointToScreen(new Point(host.ActualWidth, host.ActualHeight));
            int x1 = (int)Math.Floor(tl.X), y1 = (int)Math.Floor(tl.Y);
            int x2 = (int)Math.Ceiling(br.X), y2 = (int)Math.Ceiling(br.Y);
            // 转成相对本窗口窗口坐标（窗口原点即虚拟屏左上）
            x1 -= (int)Math.Round(Left * toDevice.M11);
            y1 -= (int)Math.Round(Top * toDevice.M22);
            x2 -= (int)Math.Round(Left * toDevice.M11);
            y2 -= (int)Math.Round(Top * toDevice.M22);
            // 留 2px 余量，避免边缘吞点击
            hole = CreateRectRgn(x1 - 2, y1 - 2, x2 + 2, y2 + 2);
        }

        CombineRgn(full, full, hole, RGN_DIFF);
        SetWindowRgn(hwnd, full, true);   // 系统接管 full，勿释放
        DeleteObject(hole);
    }

    /// <summary>主栏移动 / 尺寸变化后重新开洞。</summary>
    public void RefreshHole() => ApplyFullRegion();
}

