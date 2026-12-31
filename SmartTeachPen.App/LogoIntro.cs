using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SmartTeachPen.App;

/// <summary>
/// 用代码“画”出来的 SmartTeachPen 标志演绎：不加载任何视频/序列帧，全部为 DrawingContext 矢量绘制。
/// 几何数据来自 LogoPaths（由 Assets/logo.png 反解），保证 1:1 还原官方标志。
/// 时间轴：网格 → 辅助线 → 板身描线 → 渐变填充 → 笔锋生长 → 笔杆/笔尖 → 标注 → 收光。
/// </summary>
public sealed class LogoIntro : Control
{
    private const double W = LogoPaths.Width;
    private const double H = LogoPaths.Height;
    private const double TotalSeconds = 6.4;

    // 官方主色（从 logo.png 采样）
    private static readonly Color CyanA = Color.Parse("#1EC6EE");
    private static readonly Color CyanB = Color.Parse("#3FE7D8");
    private static readonly Color CyanC = Color.Parse("#24CCE9");
    private static readonly Color PenC1 = Color.Parse("#22C8EE");
    private static readonly Color PenC2 = Color.Parse("#7BEAFF");
    private static readonly Color InkDark = Color.Parse("#242424");
    private static readonly Color GuideColor = Color.Parse("#7AFFFFFF");

    // 笔锋中线与半宽（像素坐标，逐列实测）
    private static readonly (double X, double Y, double R)[] Spine =
    {
        (44, 181, 8.5), (50, 172, 9.0), (55, 165, 9.5), (62, 152, 9.5), (70, 140, 8.5),
        (78, 132, 7.5), (88, 128, 6.5), (99, 130, 6.5), (110, 137, 7.0), (121, 146, 7.5),
        (133, 157, 7.0), (145, 165, 6.2), (157, 170, 6.0), (169, 174, 6.0), (181, 176, 6.0),
        (192, 172, 6.0), (203, 165, 6.0), (214, 157, 6.4), (225, 147, 7.0), (236, 134, 7.6),
        (245, 124, 8.0)
    };

    private static readonly Point[] BoardPoly = ToPoints(LogoPaths.Board);
    private static readonly Point[] Cap1 = ToPoints(LogoPaths.PenCap1);
    private static readonly Point[] Cap2 = ToPoints(LogoPaths.PenCap2);
    private static readonly Point[] Cap3 = ToPoints(LogoPaths.PenCap3);
    private static readonly Point[] Tip = ToPoints(LogoPaths.PenTip);
    private static readonly Rect BoardBox = BoundsOf(BoardPoly);

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private double _progress;
    private bool _finished;

    /// <summary>整段演绎播完（含原图顶替）时触发一次。</summary>
    public event Action? Finished;

    /// <summary>官方原始 logo，绘制完成后原位淡入顶替矢量稿（同一 315×256 坐标系，像素级对齐）。</summary>
    private static Bitmap? _source;

    private static Bitmap Source => _source ??= new Bitmap(AssetLoader.Open(new Uri("avares://SmartTeachPen/Assets/logo.png")));

    public LogoIntro()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) =>
        {
            _progress = Math.Clamp(_clock.Elapsed.TotalSeconds / TotalSeconds, 0, 1);
            InvalidateVisual();
            if (_progress >= 1)
            {
                _timer.Stop();
                if (!_finished)
                {
                    _finished = true;
                    Finished?.Invoke();
                }
            }
        };
        ClipToBounds = false;
    }

    public void Replay()
    {
        _clock.Restart();
        _progress = 0;
        _finished = false;
        _timer.Start();
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Dispatcher.UIThread.Post(Replay, DispatcherPriority.Loaded);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    public override void Render(DrawingContext ctx)
    {
        var scale = Math.Min(Bounds.Width / W, Bounds.Height / H);
        var offsetX = (Bounds.Width - W * scale) / 2;
        var offsetY = (Bounds.Height - H * scale) / 2;
        using var _ = ctx.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY));

        var p = _progress;
        // 深/浅两种模式各用一套辅助线颜色：深色用白线，浅色用墨线，否则浅色下整段动画什么都看不见
        var light = !StpTheme.Current.Dark;
        var guide = new SolidColorBrush(light ? Color.Parse("#33000000") : GuideColor);
        var outline = new SolidColorBrush(light ? Color.Parse("#8C000000") : Color.Parse("#CFFFFFFF"));
        var labelBrush = new SolidColorBrush(light ? Color.Parse("#99000000") : Color.Parse("#B3FFFFFF"));
        var center = BoardBox.Center;

        // 矢量稿 → 官方原图的原位切换（同一 315×256 坐标系，零位移、零缩放差）
        var reveal = Smooth(0.94, 1.0, p);
        if (reveal >= 1)
        {
            ctx.DrawImage(Source, new Rect(0, 0, W, H));
            return;
        }

        // 01 网格 + 十字
        var gridAlpha = Smooth(0.00, 0.12, p) * (1 - Smooth(0.78, 0.92, p));
        if (gridAlpha > 0.01)
        {
            using var __ = ctx.PushOpacity(gridAlpha * 0.45);
            for (var x = 0d; x <= W; x += 16) ctx.DrawLine(new Pen(guide, 0.6), new Point(x, 0), new Point(x, H));
            for (var y = 0d; y <= H; y += 16) ctx.DrawLine(new Pen(guide, 0.6), new Point(0, y), new Point(W, y));
            using var ___ = ctx.PushOpacity(0.7);
            ctx.DrawLine(new Pen(guide, 1), new Point(center.X, 0), new Point(center.X, H));
            ctx.DrawLine(new Pen(guide, 1), new Point(0, center.Y), new Point(W, center.Y));
        }

        // 02 辅助线：包围盒 + 圆
        var guides = Smooth(0.08, 0.24, p) * (1 - Smooth(0.76, 0.90, p));
        if (guides > 0.01)
        {
            using var __ = ctx.PushOpacity(guides);
            var box = BoardBox.Inflate(4);
            ctx.DrawRectangle(null, new Pen(guide, 0.9, new DashStyle(new double[] { 4, 5 }, 0)), box);
            ctx.DrawEllipse(null, new Pen(guide, 0.8, new DashStyle(new double[] { 3, 4 }, 0)), center, 118, 118);
            ctx.DrawEllipse(null, new Pen(guide, 0.6, new DashStyle(new double[] { 1, 5 }, 0)), center, 152, 152);
            Text(ctx, $"{W:0} × {H:0}", new Point(box.Left, box.Top - 14), 9, labelBrush);
        }

        // 03 板身：描线 → 渐变填充
        var trace = Smooth(0.16, 0.40, p);
        if (trace > 0 && trace < 1)
        {
            var partial = PartialPoly(BoardPoly, (int)Math.Round(BoardPoly.Length * trace));
            if (partial is not null)
                ctx.DrawGeometry(null, new Pen(outline, 2.2), partial);
        }

        var fillIn = Smooth(0.38, 0.52, p);
        if (fillIn > 0)
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.15, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0.85, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(CyanA, 0),
                    new GradientStop(CyanB, 0.55),
                    new GradientStop(CyanC, 1)
                }
            };
            using var __ = ctx.PushOpacity(fillIn);
            ctx.DrawGeometry(brush, null, Closed(BoardPoly));
        }

        // 04 笔锋：按长度生长，白 → 深灰
        var strokeIn = Smooth(0.50, 0.72, p);
        if (strokeIn > 0)
        {
            var geo = PartialRibbon((int)Math.Round(Spine.Length * 6 * strokeIn));
            if (geo is not null)
            {
                var brush = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0.1, 0.8, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 0.2, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.Parse("#F4F4F4"), 0),
                        new GradientStop(Color.Parse("#B8B8B8"), 0.5),
                        new GradientStop(InkDark, 1)
                    }
                };
                ctx.DrawGeometry(brush, null, geo);

                // 起笔端圆帽（官方笔锋起点是圆的）
                using var ___ = ctx.PushOpacity(Math.Clamp(strokeIn * 3, 0, 1));
                ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#F2F2F2")), null,
                    new Point(Spine[0].X, Spine[0].Y), Spine[0].R, Spine[0].R);
            }
        }

        // 05 笔：三段笔杆 + 深色笔尖
        var penIn = Smooth(0.70, 0.90, p);
        if (penIn > 0)
        {
            using var __ = ctx.PushOpacity(penIn);
            var bodyBrush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.1, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.9, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(PenC1, 0),
                    new GradientStop(PenC2, 0.55),
                    new GradientStop(PenC1, 1)
                }
            };
            if (Cap2.Length > 3) ctx.DrawGeometry(bodyBrush, null, Closed(Cap2));
            if (Cap1.Length > 3) ctx.DrawGeometry(bodyBrush, null, Closed(Cap1));
            if (Cap3.Length > 3) ctx.DrawGeometry(bodyBrush, null, Closed(Cap3));
            if (Tip.Length > 3)
            {
                var tipBrush = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(0.3, 1, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.Parse("#1FA9C6"), 0),
                        new GradientStop(InkDark, 0.8)
                    }
                };
                ctx.DrawGeometry(tipBrush, null, Closed(Tip));
            }
        }

        // 06 收光
        if (p > 0.93)
        {
            var glow = (p - 0.93) / 0.07;
            using var __ = ctx.PushOpacity(0.14 * (1 - glow));
            ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#7BEAFF")), null,
                new Point(268, 62), 10 + glow * 18, 10 + glow * 18);
        }

        // 07 官方原图以软边圆域从中心向外“长”出来顶替矢量稿：
        // 每个像素只属于矢量稿或原图其中一方，不存在两图叠加，所以过程中不会出现重影或暗边。
        if (reveal > 0)
        {
            var radius = 26 + 340 * reveal;
            using (ctx.PushGeometryClip(new EllipseGeometry(
                       new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2))))
            {
                ctx.DrawImage(Source, new Rect(0, 0, W, H));
            }

            // 扫描光圈：把两稿交接的那一圈变成有意的“光扫过”，而不是突兀的接缝
            var ring = 1 - reveal;
            using (ctx.PushOpacity(0.30 * ring))
                ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Color.Parse("#7BEAFF")), 8), center, radius, radius);
            using (ctx.PushOpacity(0.20 * ring))
                ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Color.Parse("#BFEFFF")), 2.4), center, radius, radius);
        }
    }

    // ── 数据换算 ─────────────────────────────────────────────

    private static Point[] ToPoints((double X, double Y)[] src)
    {
        var pts = new Point[src.Length];
        for (var i = 0; i < src.Length; i++) pts[i] = new Point(src[i].X, src[i].Y);
        return pts;
    }

    private static Rect BoundsOf(IReadOnlyList<Point> pts)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var pt in pts)
        {
            minX = Math.Min(minX, pt.X); minY = Math.Min(minY, pt.Y);
            maxX = Math.Max(maxX, pt.X); maxY = Math.Max(maxY, pt.Y);
        }
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    /// <summary>笔锋带状多边形：中线做 Catmull-Rom 插值，半宽线性插值。</summary>
    private static Point[] RibbonPoints()
    {
        var samples = new List<(double X, double Y, double R)>();
        const int per = 6;
        for (var i = 0; i < Spine.Length - 1; i++)
        {
            var p0 = Spine[Math.Max(0, i - 1)];
            var p1 = Spine[i];
            var p2 = Spine[i + 1];
            var p3 = Spine[Math.Min(Spine.Length - 1, i + 2)];
            for (var k = 0; k < per; k++)
            {
                var t = k / (double)per;
                var t2 = t * t;
                var t3 = t2 * t;
                var x = 0.5 * ((2 * p1.X) + (-p0.X + p2.X) * t + (2 * p0.X - 5 * p1.X + 4 * p2.X - p3.X) * t2 + (-p0.X + 3 * p1.X - 3 * p2.X + p3.X) * t3);
                var y = 0.5 * ((2 * p1.Y) + (-p0.Y + p2.Y) * t + (2 * p0.Y - 5 * p1.Y + 4 * p2.Y - p3.Y) * t2 + (-p0.Y + 3 * p1.Y - 3 * p2.Y + p3.Y) * t3);
                var r = p1.R + (p2.R - p1.R) * t;
                samples.Add((x, y, r));
            }
        }
        samples.Add(Spine[^1]);
        return Ribbon(samples, samples.Count);
    }

    private static Point[] Ribbon(IReadOnlyList<(double X, double Y, double R)> s, int count)
    {
        count = Math.Clamp(count, 2, s.Count);
        var left = new List<Point>(count);
        var right = new List<Point>(count);
        for (var i = 0; i < count; i++)
        {
            var prev = s[Math.Max(0, i - 1)];
            var next = s[Math.Min(s.Count - 1, i + 1)];
            var dx = next.X - prev.X;
            var dy = next.Y - prev.Y;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.001) len = 1;
            var nx = -dy / len;
            var ny = dx / len;
            left.Add(new Point(s[i].X + nx * s[i].R, s[i].Y + ny * s[i].R));
            right.Add(new Point(s[i].X - nx * s[i].R, s[i].Y - ny * s[i].R));
        }
        right.Reverse();
        left.AddRange(right);
        return left.ToArray();
    }

    private static double Shortest(double a)
    {
        while (a > Math.PI) a -= 2 * Math.PI;
        while (a < -Math.PI) a += 2 * Math.PI;
        return a;
    }

    private static readonly Point[] RibbonAll = RibbonPoints();

    /// <summary>按生长进度取前 count 段（0..1 之间），用整条带状多边形做裁剪前的近似。</summary>
    private static StreamGeometry? PartialRibbon(int count)
    {
        var total = RibbonAll.Length / 2;
        var n = Math.Clamp(count, 2, total);
        var samples = new List<(double X, double Y, double R)>();
        const int per = 6;
        for (var i = 0; i < Spine.Length - 1; i++)
        {
            var p0 = Spine[Math.Max(0, i - 1)];
            var p1 = Spine[i];
            var p2 = Spine[i + 1];
            var p3 = Spine[Math.Min(Spine.Length - 1, i + 2)];
            for (var k = 0; k < per; k++)
            {
                var t = k / (double)per;
                var t2 = t * t;
                var t3 = t2 * t;
                var x = 0.5 * ((2 * p1.X) + (-p0.X + p2.X) * t + (2 * p0.X - 5 * p1.X + 4 * p2.X - p3.X) * t2 + (-p0.X + 3 * p1.X - 3 * p2.X + p3.X) * t3);
                var y = 0.5 * ((2 * p1.Y) + (-p0.Y + p2.Y) * t + (2 * p0.Y - 5 * p1.Y + 4 * p2.Y - p3.Y) * t2 + (-p0.Y + 3 * p1.Y - 3 * p2.Y + p3.Y) * t3);
                var r = p1.R + (p2.R - p1.R) * t;
                samples.Add((x, y, r));
            }
        }
        samples.Add(Spine[^1]);
        var pts = Ribbon(samples, n);
        return PartialPoly(pts, pts.Length);
    }

    // ── 几何小工具 ───────────────────────────────────────────

    private static StreamGeometry Closed(IReadOnlyList<Point> pts)
    {
        var geo = new StreamGeometry();
        using var g = geo.Open();
        g.BeginFigure(pts[0], true);
        for (var i = 1; i < pts.Count; i++) g.LineTo(pts[i]);
        g.EndFigure(true);
        return geo;
    }

    private static StreamGeometry? PartialPoly(IReadOnlyList<Point> pts, int count)
    {
        if (pts.Count < 3) return null;
        count = Math.Clamp(count, 3, pts.Count);
        var geo = new StreamGeometry();
        using var g = geo.Open();
        g.BeginFigure(pts[0], true);
        for (var i = 1; i < count; i++) g.LineTo(pts[i]);
        g.EndFigure(true);
        return geo;
    }

    private static void Text(DrawingContext ctx, string text, Point at, double size, IBrush brush)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, brush);
        ctx.DrawText(ft, at);
    }

    private static double Smooth(double from, double to, double x)
    {
        var t = Math.Clamp((x - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }
}


