using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace SmartTeachPen.Controls;

public enum RulerKind { Straight, Triangle, Protractor }

/// <summary>贴屏尺规的画法：直尺 / 三角板 / 量角器。线稿随主题取色，尺边用主色标出来。</summary>
public sealed class RulerVisual : FrameworkElement
{
    /// <summary>96dpi 下 1cm 的像素数。</summary>
    public const double Cm = 37.795;

    public RulerKind Kind { get; set; } = RulerKind.Straight;

    public static Size SizeOf(RulerKind kind) => kind switch
    {
        RulerKind.Straight => new Size(880, 74),
        RulerKind.Triangle => new Size(470, 470),
        _ => new Size(400, 212)
    };

    /// <summary>可以沿其画直线的边（本地坐标，未旋转）。</summary>
    public static IReadOnlyList<(Point A, Point B)> EdgesOf(RulerKind kind)
    {
        var s = SizeOf(kind);
        return kind switch
        {
            RulerKind.Straight => new[] { (new Point(15, 0), new Point(s.Width - 15, 0)) },
            RulerKind.Triangle => new[]
            {
                (new Point(0, s.Height), new Point(s.Width, s.Height)),
                (new Point(0, 0), new Point(0, s.Height)),
                (new Point(0, 0), new Point(s.Width, s.Height))
            },
            _ => new[] { (new Point(0, s.Height), new Point(s.Width, s.Height)) }
        };
    }

    /// <summary>整把尺的外轮廓（用于窗口命中区域，避免透明角落吞点击）。</summary>
    public static Point[] PolygonOf(RulerKind kind)
    {
        var s = SizeOf(kind);
        if (kind == RulerKind.Triangle)
            return new[] { new Point(0, 0), new Point(s.Width, s.Height), new Point(0, s.Height) };

        if (kind == RulerKind.Protractor)
        {
            var cx = s.Width / 2;
            var r = s.Width / 2 - 8;
            var cy = s.Height - 12;
            var pts = new List<Point> { new(cx + r, cy), new(s.Width, s.Height), new(0, s.Height), new(cx - r, cy) };
            for (var a = 180; a >= 0; a -= 3)
            {
                var rad = a * Math.PI / 180;
                pts.Add(new Point(cx + r * Math.Cos(rad), cy - r * Math.Sin(rad)));
            }
            return pts.ToArray();
        }

        return new[]
        {
            new Point(0, 0), new Point(s.Width, 0), new Point(s.Width, s.Height), new Point(0, s.Height)
        };
    }

    protected override void OnRender(DrawingContext dc)
    {
        var fg = BrushOf("MdOnSurface", Colors.Black);
        var bg = BrushOf("MdSurface", Colors.White);
        var soft = BrushOf("MdOnSurfaceVariant", Colors.Gray);
        var accent = BrushOf("MdPrimary", Colors.DodgerBlue);

        var body = bg.Clone();
        body.Opacity = 0.94;

        var pen = new Pen(fg, 1.4);
        pen.Freeze();

        switch (Kind)
        {
            case RulerKind.Straight: DrawStraight(dc, body, pen, fg, soft, accent); break;
            case RulerKind.Triangle: DrawTriangle(dc, body, pen, fg, soft, accent); break;
            default: DrawProtractor(dc, body, pen, fg, soft, accent); break;
        }
    }

    private static Brush BrushOf(string key, Color fallback)
    {
        var res = Application.Current?.TryFindResource(key) as Brush;
        if (res is null) return new SolidColorBrush(fallback);
        var b = res.Clone();
        b.Freeze();
        return b;
    }

    // ---------- 直尺 ----------
    private void DrawStraight(DrawingContext dc, Brush body, Pen pen, Brush fg, Brush soft, Brush accent)
    {
        var w = Width;
        var h = Height;

        var geo = new RectangleGeometry(new Rect(0.7, 1.6, w - 1.4, h - 3.2), 16, 16);
        dc.DrawGeometry(body, pen, geo);

        // 画线用尺边（两端缩到圆角内侧，避免线头露在尺身外）
        var edge = new Pen(accent, 2);
        edge.Freeze();
        dc.DrawLine(edge, new Point(15, 1.6), new Point(w - 15, 1.6));

        var count = (int)Math.Floor((w - 24) / Cm);
        for (var i = 0; i <= count; i++)
        {
            var x = 12 + i * Cm;
            var major = true;
            dc.DrawLine(new Pen(fg, major ? 1.2 : 0.8), new Point(x, 2), new Point(x, 2 + (major ? 18 : 9)));
            dc.DrawLine(new Pen(soft, 0.7), new Point(x + Cm / 2, 2), new Point(x + Cm / 2, 2 + 12));

            if (!major) continue;
            var label = Text(i.ToString(CultureInfo.InvariantCulture), 10.5, fg);
            dc.DrawText(label, new Point(x - label.Width / 2, 24));
        }

        var unit = Text("cm", 9.5, soft);
        dc.DrawText(unit, new Point(w - unit.Width - 12, h - unit.Height - 8));
    }

    // ---------- 三角板（45°） ----------
    private void DrawTriangle(DrawingContext dc, Brush body, Pen pen, Brush fg, Brush soft, Brush accent)
    {
        var w = Width;
        var h = Height;

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(2, h - 2), true, true);
            ctx.LineTo(new Point(w - 2, h - 2), true, false);
            ctx.LineTo(new Point(2, 2), true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(body, pen, geo);

        // 内圈“镂空感”装饰线，贴近真实三角板
        var inner = new Pen(fg, 0.8) { DashStyle = new DashStyle(new double[] { 6, 5 }, 0) };
        inner.Freeze();
        var inset = new StreamGeometry();
        using (var ctx = inset.Open())
        {
            ctx.BeginFigure(new Point(18, h - 18), false, false);
            ctx.LineTo(new Point(w - 26, h - 18), true, false);
            ctx.LineTo(new Point(18, 26), true, false);
            ctx.LineTo(new Point(18, h - 18), true, false);
        }
        inset.Freeze();
        dc.DrawGeometry(null, inner, inset);

        var edgePen = new Pen(accent, 2);
        edgePen.Freeze();
        dc.DrawLine(edgePen, new Point(2, h - 2), new Point(w - 2, h - 2));
        dc.DrawLine(edgePen, new Point(2, 2), new Point(w - 2, h - 2));
        dc.DrawLine(edgePen, new Point(2, 2), new Point(2, h - 2));

        // 底边刻度（自左向右，每 1cm 一格、5cm 标数）
        var count = (int)Math.Floor((w - 46) / Cm);
        for (var i = 0; i <= count; i++)
        {
            var x = 18 + i * Cm;
            var major = i % 5 == 0;
            dc.DrawLine(new Pen(fg, major ? 1.1 : 0.75),
                new Point(x, h - 3), new Point(x, h - 3 - (major ? 17 : 9)));

            if (!major || i == 0) continue;
            var label = Text(i.ToString(CultureInfo.InvariantCulture), 9.5, soft);
            dc.DrawText(label, new Point(x - label.Width / 2, h - 44));
        }

        // 左边刻度（自下向上）
        for (var i = 0; i <= count; i++)
        {
            var y = h - 18 - i * Cm;
            if (y < 24) break;
            var major = i % 5 == 0;
            dc.DrawLine(new Pen(fg, major ? 1.1 : 0.75),
                new Point(3, y), new Point(3 + (major ? 17 : 9), y));

            if (!major || i == 0) continue;
            var label = Text(i.ToString(CultureInfo.InvariantCulture), 9.5, soft);
            label.SetFontWeight(FontWeights.Normal);
            dc.PushTransform(new RotateTransform(-90, 30, y));
            dc.DrawText(label, new Point(30 - label.Width / 2, y - label.Height / 2));
            dc.Pop();
        }

        // 角度标注
        var mark45 = Text("45°", 10, soft);
        dc.DrawText(mark45, new Point(30, 30));
        var mark90 = Text("90°", 10, soft);
        dc.DrawText(mark90, new Point(28, h - 62));
    }

    // ---------- 量角器 ----------
    private void DrawProtractor(DrawingContext dc, Brush body, Pen pen, Brush fg, Brush soft, Brush accent)
    {
        var w = Width;
        var cx = w / 2;
        var cy = Height - 12;
        var r = cx - 8;

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(cx + r, cy), true, true);
            ctx.ArcTo(new Point(cx - r, cy), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
            ctx.LineTo(new Point(cx - r, cy + 10), true, false);
            ctx.LineTo(new Point(cx + r, cy + 10), true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(body, pen, geo);

        var edgePen = new Pen(accent, 2);
        edgePen.Freeze();
        dc.DrawLine(edgePen, new Point(cx - r, cy), new Point(cx + r, cy));

        for (var a = 0; a <= 180; a++)
        {
            var rad = a * Math.PI / 180;
            var len = a % 10 == 0 ? 18 : a % 5 == 0 ? 12 : 7;
            var x1 = cx + r * Math.Cos(rad);
            var y1 = cy - r * Math.Sin(rad);
            var x2 = cx + (r - len) * Math.Cos(rad);
            var y2 = cy - (r - len) * Math.Sin(rad);
            dc.DrawLine(new Pen(a % 10 == 0 ? fg : soft, a % 10 == 0 ? 1.0 : 0.6), new Point(x1, y1), new Point(x2, y2));

            if (a % 10 != 0) continue;

            var label = Text(a.ToString(CultureInfo.InvariantCulture), 9.5, soft);
            var lx = cx + (r - 34) * Math.Cos(rad) - label.Width / 2;
            var ly = cy - (r - 34) * Math.Sin(rad) - label.Height / 2;
            ly = Math.Min(ly, cy - 18);   // 0/180 的读数抬离底边，别压在尺沿上
            dc.DrawText(label, new Point(lx, ly));
        }

        var unit = Text("0°—180°  沿底边可画直线", 9.5, soft);
        dc.DrawText(unit, new Point(cx - unit.Width / 2, cy - 44));
    }

    private FormattedText Text(string s, double size, Brush brush) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI"), size, brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
