using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace SmartTeachPen.Controls;

public enum RulerKind { Straight, Triangle45, Triangle30, Protractor }

/// <summary>尺身上的圆形按钮（自绘，由 RulerWindow 做命中）。</summary>
public enum RulerButton { None, Close, Zoom, Rotate, Flip, Reset, Drag }

/// <summary>尺身按钮的命中区域（本地坐标）。</summary>
public readonly record struct RulerHot(Rect Area, RulerButton Button);

/// <summary>
/// 贴屏尺规的画法：直尺 / 45° 三角板 / 30-60° 三角板 / 量角器。
/// 统一风格：半透明浅灰尺身、绿色原点旗标、左上关闭按钮、右侧放大/旋转/翻转，
/// 底部一张“线型 + 单位”小卡；量角器另有蓝色 ∠ 指示与两个可拖端点。
/// </summary>
public sealed class RulerVisual : FrameworkElement
{
    public const double Cm = 37.795;

    // ---- 配色（跟设计稿一致，不随主题变，避免尺子变色看不清） ----
    private static readonly Color BodyColor = Color.FromArgb(0xCC, 0xDD, 0xE5, 0xE9);
    private static readonly Color EdgeColor = Color.FromArgb(0xFF, 0x74, 0x87, 0x90);
    private static readonly Color InkColor = Color.FromArgb(0xFF, 0x3C, 0x4A, 0x52);
    private static readonly Color SoftColor = Color.FromArgb(0xFF, 0x6E, 0x7E, 0x86);
    private static readonly Color FlagColor = Color.FromArgb(0xFF, 0x22, 0xA6, 0x5B);
    private static readonly Color BlueColor = Color.FromArgb(0xFF, 0x2F, 0x6B, 0xFF);
    private static readonly Color CardColor = Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF);
    private static readonly Color HairColor = Color.FromArgb(0xFF, 0xC3, 0xD0, 0xD6);

    public RulerKind Kind { get; set; } = RulerKind.Straight;

    /// <summary>量角器蓝色指示角（度）。</summary>
    public double Angle { get; set; } = 30;

    public static Size SizeOf(RulerKind kind) => kind switch
    {
        RulerKind.Straight => new Size(900, 148),
        RulerKind.Triangle45 => new Size(520, 520),
        RulerKind.Triangle30 => new Size(620, 440),
        _ => new Size(520, 300)
    };

    /// <summary>可沿其画直线的边（本地坐标，未旋转）。protractor 用底边；三角板两条直角边 + 斜边。</summary>
    public static IReadOnlyList<(Point A, Point B)> EdgesOf(RulerKind kind) => kind switch
    {
        RulerKind.Straight => new[] { (new Point(16, 6), new Point(SizeOf(kind).Width - 16, 6)) },
        RulerKind.Triangle45 => Triangle45Edges(),
        RulerKind.Triangle30 => Triangle30Edges(),
        _ => ProtractorEdges()
    };

    private static (Point, Point)[] Triangle45Edges()
    {
        var s = SizeOf(RulerKind.Triangle45);
        var x0 = 22.0;
        var y1 = s.Height - 22;
        var leg = 470.0;
        return new[]
        {
            (new Point(x0, y1), new Point(x0 + leg, y1)),          // 底边
            (new Point(x0, y1), new Point(x0, y1 - leg)),          // 左边
            (new Point(x0, y1 - leg), new Point(x0 + leg, y1))     // 斜边
        };
    }

    private static (Point, Point)[] Triangle30Edges()
    {
        var s = SizeOf(RulerKind.Triangle30);
        var x0 = 24.0;
        var y1 = s.Height - 24;
        var w = 560.0;
        var h = 360.0;
        return new[]
        {
            (new Point(x0, y1), new Point(x0 + w, y1)),
            (new Point(x0, y1), new Point(x0, y1 - h)),
            (new Point(x0, y1 - h), new Point(x0 + w, y1))
        };
    }

    private static (Point, Point)[] ProtractorEdges()
    {
        var s = SizeOf(RulerKind.Protractor);
        var cy = s.Height - 16;
        var r = s.Width / 2 - 10;
        var cx = s.Width / 2;
        return new[] { (new Point(cx - r, cy), new Point(cx + r, cy)) };
    }

    /// <summary>窗口命中区域用的外轮廓。</summary>
    public static Point[] PolygonOf(RulerKind kind)
    {
        var s = SizeOf(kind);
        switch (kind)
        {
            case RulerKind.Straight:
                return new[]
                {
                    new Point(2, 6), new Point(s.Width - 2, 6),
                    new Point(s.Width - 2, s.Height - 2), new Point(2, s.Height - 2)
                };
            case RulerKind.Triangle45:
            {
                var e = Triangle45Edges();
                return new[] { e[1].Item2, e[0].Item2, e[2].Item2 };   // 左上、右下、左下
            }
            case RulerKind.Triangle30:
            {
                var e = Triangle30Edges();
                return new[] { e[1].Item2, e[0].Item2, e[2].Item2 };
            }
            default:
            {
                var cy = s.Height - 16;
                var r = s.Width / 2 - 10;
                var cx = s.Width / 2;
                var pts = new List<Point> { new(cx + r, cy) };
                for (var a = 0; a <= 180; a += 3)
                {
                    var rad = a * Math.PI / 180;
                    pts.Add(new Point(cx + r * Math.Cos(rad), cy - r * Math.Sin(rad)));
                }
                pts.Add(new Point(cx - r, cy));
                return pts.ToArray();
            }
        }
    }

    /// <summary>尺身上的按钮位置（本地坐标），RulerWindow 据此判断点到了哪个按钮。</summary>
    public static IReadOnlyList<RulerHot> HotsOf(RulerKind kind, Size size)
    {
        var list = new List<RulerHot>();
        switch (kind)
        {
            case RulerKind.Straight:
                list.Add(new RulerHot(new Rect(14, 58, 40, 40), RulerButton.Close));
                list.Add(new RulerHot(new Rect(size.Width - 152, 52, 40, 40), RulerButton.Zoom));
                list.Add(new RulerHot(new Rect(size.Width - 104, 52, 40, 40), RulerButton.Rotate));
                list.Add(new RulerHot(new Rect(size.Width - 56, 52, 40, 40), RulerButton.Flip));
                break;
            case RulerKind.Triangle45:
            case RulerKind.Triangle30:
            {
                // 四颗按钮放在直角附近的板内，避开斜边与刻度区
                var cx = kind == RulerKind.Triangle45 ? 132.0 : 138.0;
                var cy = size.Height - (kind == RulerKind.Triangle45 ? 132.0 : 118.0);
                list.Add(new RulerHot(new Rect(cx - 62, cy - 46, 40, 40), RulerButton.Close));
                list.Add(new RulerHot(new Rect(cx + 18, cy - 46, 40, 40), RulerButton.Zoom));
                list.Add(new RulerHot(new Rect(cx - 62, cy + 16, 40, 40), RulerButton.Drag));
                list.Add(new RulerHot(new Rect(cx + 18, cy + 16, 40, 40), RulerButton.Rotate));
                break;
            }
            default:
                list.Add(new RulerHot(new Rect(24, size.Height - 58, 38, 38), RulerButton.Close));
                list.Add(new RulerHot(new Rect(size.Width - 62, size.Height - 58, 38, 38), RulerButton.Reset));
                break;
        }
        return list;
    }

    public RulerButton HitButton(Point local)
        => (from h in HotsOf(Kind, RenderSize) where h.Area.Contains(local) select h.Button)
           .DefaultIfEmpty(RulerButton.None).First();

    protected override void OnRender(DrawingContext dc)
    {
        // 半透明尺身统一开启高质量抗锯齿
        RenderOptions.SetEdgeMode(this, EdgeMode.Unspecified);
        switch (Kind)
        {
            case RulerKind.Straight: DrawStraight(dc); break;
            case RulerKind.Triangle45: DrawTriangle(dc, RulerKind.Triangle45); break;
            case RulerKind.Triangle30: DrawTriangle(dc, RulerKind.Triangle30); break;
            default: DrawProtractor(dc); break;
        }
    }

    // ---------------- 通用小件 ----------------

    private static Brush Fill(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen Stroke(Color c, double w, double dash = 0)
    {
        var p = new Pen(Fill(c), w);
        if (dash > 0) p.DashStyle = new DashStyle(new[] { dash, dash }, 0);
        p.StartLineCap = PenLineCap.Round;
        p.EndLineCap = PenLineCap.Round;
        p.Freeze();
        return p;
    }

    private static Brush GlassBody()
    {
        var brush = new LinearGradientBrush(
            Color.FromArgb(0xE8, 0xEE, 0xF3, 0xF6),
            BodyColor, new Point(0, 0), new Point(0, 1));
        brush.Freeze();
        return brush;
    }

    private void Glass(DrawingContext dc, Geometry geo)
    {
        dc.DrawGeometry(GlassBody(), Stroke(EdgeColor, 1.3), geo);
        dc.DrawGeometry(Fill(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)), null, geo);   // 一点高光
    }

    /// <summary>绿色原点旗标：底边贴着尺边，小三角朝上。</summary>
    private void Flag(DrawingContext dc, Point at, bool down = false)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            if (!down)
            {
                ctx.BeginFigure(new Point(at.X - 11, at.Y), true, true);
                ctx.LineTo(new Point(at.X + 11, at.Y), true, false);
                ctx.LineTo(new Point(at.X, at.Y - 19), true, false);
            }
            else
            {
                ctx.BeginFigure(new Point(at.X - 11, at.Y), true, true);
                ctx.LineTo(new Point(at.X + 11, at.Y), true, false);
                ctx.LineTo(new Point(at.X, at.Y + 19), true, false);
            }
        }
        g.Freeze();
        dc.DrawGeometry(Fill(FlagColor), Stroke(Color.FromArgb(0xFF, 0x18, 0x86, 0x47), 1), g);
        dc.DrawEllipse(Fill(Colors.White), null, at, 3.2, 3.2);
    }

    private FormattedText Txt(string s, double size, Color c, FontWeight? weight = null) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal,
                weight ?? FontWeights.Normal, FontStretches.Normal),
            size, Fill(c), VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private void RoundButton(DrawingContext dc, Rect r, RulerButton kind)    {
        var center = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        dc.DrawEllipse(Fill(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF)), Stroke(Color.FromArgb(0xFF, 0xC3, 0xD0, 0xD6), 1), center, r.Width / 2, r.Height / 2);

        var pen = Stroke(InkColor, 1.7);
        var s = r.Width * 0.26;
        switch (kind)
        {
            case RulerButton.Close:
                dc.DrawLine(pen, new Point(center.X - s, center.Y - s), new Point(center.X + s, center.Y + s));
                dc.DrawLine(pen, new Point(center.X + s, center.Y - s), new Point(center.X - s, center.Y + s));
                break;
            case RulerButton.Zoom:
                dc.DrawEllipse(null, pen, new Point(center.X - s * 0.35, center.Y - s * 0.35), s * 0.9, s * 0.9);
                dc.DrawLine(pen, new Point(center.X + s * 0.35, center.Y + s * 0.35), new Point(center.X + s * 1.2, center.Y + s * 1.2));
                break;
            case RulerButton.Rotate:
                PolyArc(dc, pen, center, s * 1.15, 210, 480);
                dc.DrawLine(pen, new Point(center.X + s * 0.65, center.Y - s * 1.3), new Point(center.X + s * 1.25, center.Y - s * 0.95));
                break;
            case RulerButton.Flip:
                dc.DrawLine(pen, new Point(center.X - s * 1.1, center.Y), new Point(center.X - s * 0.2, center.Y - s * 0.9));
                dc.DrawLine(pen, new Point(center.X - s * 1.1, center.Y), new Point(center.X - s * 0.2, center.Y + s * 0.9));
                dc.DrawLine(pen, new Point(center.X + s * 1.1, center.Y), new Point(center.X + s * 0.2, center.Y - s * 0.9));
                dc.DrawLine(pen, new Point(center.X + s * 1.1, center.Y), new Point(center.X + s * 0.2, center.Y + s * 0.9));
                break;
            case RulerButton.Reset:
                PolyArc(dc, pen, center, s * 1.15, 210, 480);
                dc.DrawLine(pen, new Point(center.X - s * 1.3, center.Y - s * 0.9), new Point(center.X - s * 0.6, center.Y - s * 1.25));
                break;
            case RulerButton.Drag:
                dc.DrawLine(pen, new Point(center.X - s, center.Y), new Point(center.X + s, center.Y));
                dc.DrawLine(pen, new Point(center.X, center.Y - s), new Point(center.X, center.Y + s));
                dc.DrawLine(pen, new Point(center.X - s, center.Y), new Point(center.X - s * 0.45, center.Y - s * 0.55));
                dc.DrawLine(pen, new Point(center.X - s, center.Y), new Point(center.X - s * 0.45, center.Y + s * 0.55));
                dc.DrawLine(pen, new Point(center.X + s, center.Y), new Point(center.X + s * 0.45, center.Y - s * 0.55));
                dc.DrawLine(pen, new Point(center.X + s, center.Y), new Point(center.X + s * 0.45, center.Y + s * 0.55));
                break;
        }
    }

    /// <summary>底部“线型 + 单位”小卡。</summary>
    private void LineCard(DrawingContext dc, Point at, double width, bool protractor = false)
    {
        var r = new Rect(at.X, at.Y, width, 44);
        var geo = new RectangleGeometry(r, 10, 10);
        geo.Freeze();
        dc.DrawGeometry(Fill(CardColor), Stroke(HairColor, 1), geo);

        // 线型：一条样线 + 下拉箭头
        dc.DrawLine(Stroke(InkColor, 2.6), new Point(r.X + 14, r.Y + 22), new Point(r.X + 46, r.Y + 22));
        var arrow = new StreamGeometry();
        using (var ctx = arrow.Open())
        {
            ctx.BeginFigure(new Point(r.X + 54, r.Y + 19), false, false);
            ctx.LineTo(new Point(r.X + 60, r.Y + 26), true, false);
            ctx.LineTo(new Point(r.X + 66, r.Y + 19), true, false);
        }
        arrow.Freeze();
        dc.DrawGeometry(null, Stroke(SoftColor, 1.5), arrow);

        // 分隔线
        dc.DrawLine(Stroke(HairColor, 1), new Point(r.X + width * 0.42, r.Y + 11), new Point(r.X + width * 0.42, r.Y + 33));

        var unit = Txt(protractor ? "单位  °" : "单位  cm", 12, InkColor);
        dc.DrawText(unit, new Point(r.X + width * 0.42 + 12, r.Y + (44 - unit.Height) / 2));
    }

    // ---------------- 直尺 ----------------
    private void DrawStraight(DrawingContext dc)
    {
        var w = RenderSize.Width;
        var h = RenderSize.Height;
        var body = new RectangleGeometry(new Rect(2, 6, w - 4, h - 12), 12, 12);
        body.Freeze();
        Glass(dc, body);

        // 上沿画线边：加粗一条浅线，提示“沿这里画”
        dc.DrawLine(Stroke(Color.FromArgb(0x66, 0x74, 0x87, 0x90), 1), new Point(18, 6), new Point(w - 18, 6));

        Flag(dc, new Point(34, 6));

        var count = (int)Math.Floor((w - 60) / Cm);
        for (var i = 0; i <= count; i++)
        {
            var x = 34 + i * Cm;
            var major = i % 5 == 0;
            var len = major ? 22.0 : i % 1 == 0 ? 12.0 : 8.0;
            dc.DrawLine(Stroke(major ? InkColor : SoftColor, major ? 1.3 : 0.9), new Point(x, 6), new Point(x, 6 + len));
            if (i < count)
                dc.DrawLine(Stroke(Color.FromArgb(0x99, 0x6E, 0x7E, 0x86), 0.8), new Point(x + Cm / 2, 6), new Point(x + Cm / 2, 6 + 15));

            if (!major) continue;
            var label = Txt(i.ToString(CultureInfo.InvariantCulture), 11.5, InkColor);
            dc.DrawText(label, new Point(x - label.Width / 2, 34));
        }

        foreach (var hot in HotsOf(RulerKind.Straight, RenderSize)) RoundButton(dc, hot.Area, hot.Button);
        LineCard(dc, new Point(w - 300, h - 58), 262);
    }

    // ---------------- 三角板 ----------------
    private void DrawTriangle(DrawingContext dc, RulerKind kind)
    {
        var s = RenderSize;
        var edges = kind == RulerKind.Triangle45 ? Triangle45Edges() : Triangle30Edges();
        var top = edges[1].Item2;
        var right = edges[0].Item2;
        var corner = edges[0].Item1;   // 直角顶点（底边起点 = 左边终点）

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(top, true, true);
            ctx.LineTo(right, true, false);
            ctx.LineTo(corner, true, false);
        }
        geo.Freeze();
        Glass(dc, geo);

        // 内圈辅助虚线（真实三角板的内缩线）
        var inset = new StreamGeometry();
        using (var ctx = inset.Open())
        {
            ctx.BeginFigure(new Point(top.X + 40, top.Y + 24), false, false);
            ctx.LineTo(new Point(right.X - 46, right.Y - 34), true, false);
            ctx.LineTo(new Point(corner.X + 26, corner.Y - 24), true, false);
            ctx.LineTo(new Point(top.X + 40, top.Y + 24), true, false);
        }
        inset.Freeze();
        dc.DrawGeometry(null, Stroke(Color.FromArgb(0x88, 0x6E, 0x7E, 0x86), 1, 6), inset);

        // 三条边画亮一点，提示可沿线作画
        foreach (var (a, b) in edges)
            dc.DrawLine(Stroke(Color.FromArgb(0x70, 0x74, 0x87, 0x90), 1.2), a, b);

        Flag(dc, top);
        Flag(dc, new Point(corner.X + 14, corner.Y), down: false);
        Flag(dc, new Point(right.X - 14, right.Y), down: false);

        // 底边刻度
        var count = (int)Math.Floor((right.X - corner.X - 40) / Cm);
        for (var i = 0; i <= count; i++)
        {
            var x = corner.X + 20 + i * Cm;
            var major = i % 5 == 0;
            dc.DrawLine(Stroke(major ? InkColor : SoftColor, major ? 1.2 : 0.85),
                new Point(x, right.Y), new Point(x, right.Y - (major ? 20 : 11)));
            if (!major) continue;
            var label = Txt(i.ToString(CultureInfo.InvariantCulture), 11, InkColor);
            dc.DrawText(label, new Point(x - label.Width / 2, right.Y - 44));
        }

        // 左边刻度
        var vcount = (int)Math.Floor((corner.Y - top.Y - 40) / Cm);
        for (var i = 0; i <= vcount; i++)
        {
            var y = corner.Y - 20 - i * Cm;
            var major = i % 5 == 0;
            dc.DrawLine(Stroke(major ? InkColor : SoftColor, major ? 1.2 : 0.85),
                new Point(corner.X, y), new Point(corner.X + (major ? 20 : 11), y));
            if (!major) continue;
            var label = Txt(i.ToString(CultureInfo.InvariantCulture), 11, InkColor);
            dc.PushTransform(new RotateTransform(-90, corner.X + 40, y));
            dc.DrawText(label, new Point(corner.X + 40 - label.Width / 2, y - label.Height / 2));
            dc.Pop();
        }

        // 角度标注（贴着直角内侧，别压住按钮和刻度）
        var mark = Txt(kind == RulerKind.Triangle45 ? "45° · 45° · 90°" : "30° · 60° · 90°", 12, SoftColor);
        dc.DrawText(mark, new Point(corner.X + 24, top.Y + 30));

        foreach (var hot in HotsOf(kind, s)) RoundButton(dc, hot.Area, hot.Button);

        // 底部“线型 / 单位”小卡贴在底边中段，和设计稿一样靠右偏一点
        LineCard(dc, new Point((corner.X + right.X) / 2 - 10, corner.Y - 56), 246);
    }

    // ---------------- 量角器 ----------------
    private void DrawProtractor(DrawingContext dc)
    {
        var s = RenderSize;
        var cy = s.Height - 16;
        var r = s.Width / 2 - 10;
        var cx = s.Width / 2;

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(cx + r, cy), true, true);
            ctx.ArcTo(new Point(cx - r, cy), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
        }
        geo.Freeze();
        Glass(dc, geo);
        dc.DrawLine(Stroke(Color.FromArgb(0x88, 0x74, 0x87, 0x90), 1.2), new Point(cx - r, cy), new Point(cx + r, cy));

        // 内圈（180 反向读数）
        for (var a = 0; a <= 180; a++)
        {
            var rad = a * Math.PI / 180;
            var major = a % 10 == 0;
            var len = major ? 20.0 : a % 5 == 0 ? 13.0 : 7.0;
            var outer = new Point(cx + r * Math.Cos(rad), cy - r * Math.Sin(rad));
            var inner = new Point(cx + (r - len) * Math.Cos(rad), cy - (r - len) * Math.Sin(rad));
            dc.DrawLine(Stroke(major ? InkColor : SoftColor, major ? 1.2 : 0.75), outer, inner);

            if (!major) continue;
            var l1 = Txt(a.ToString(CultureInfo.InvariantCulture), 10.5, InkColor);
            var p1 = new Point(cx + (r - 32) * Math.Cos(rad) - l1.Width / 2, cy - (r - 32) * Math.Sin(rad) - l1.Height / 2);
            dc.DrawText(l1, p1);

            var back = 180 - a;
            var l2 = Txt(back.ToString(CultureInfo.InvariantCulture), 9, SoftColor);
            var p2 = new Point(cx + (r - 54) * Math.Cos(rad) - l2.Width / 2, cy - (r - 54) * Math.Sin(rad) - l2.Height / 2);
            dc.DrawText(l2, p2);
        }

        // 蓝色指示角 + 两个端点
        var ra = Angle * Math.PI / 180;
        var end = new Point(cx + r * Math.Cos(ra), cy - r * Math.Sin(ra));
        var arcPen = Stroke(BlueColor, 2);
        var arc = new StreamGeometry();
        using (var ctx = arc.Open())
        {
            ctx.BeginFigure(new Point(cx + r, cy), false, false);
            ctx.ArcTo(end, new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
        }
        arc.Freeze();
        dc.DrawGeometry(null, arcPen, arc);
        dc.DrawLine(Stroke(Color.FromArgb(0x99, 0x2F, 0x6B, 0xFF), 1.4), new Point(cx, cy), end);
        dc.DrawEllipse(Fill(BlueColor), Stroke(Colors.White, 2), new Point(cx + r, cy), 7, 7);
        dc.DrawEllipse(Fill(BlueColor), Stroke(Colors.White, 2), end, 7, 7);

        // 中心拖拽手柄
        dc.DrawEllipse(Fill(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF)), Stroke(HairColor, 1.2), new Point(cx, cy), 15, 15);
        dc.DrawEllipse(Fill(Color.FromArgb(0x33, 0x2F, 0x6B, 0xFF)), null, new Point(cx, cy), 5.5, 5.5);

        var angleLabel = Txt($"∠ {Angle:0}°", 16, BlueColor, FontWeights.SemiBold);
        dc.DrawText(angleLabel, new Point(cx - angleLabel.Width / 2, cy - r * 0.48));

        foreach (var hot in HotsOf(RulerKind.Protractor, s)) RoundButton(dc, hot.Area, hot.Button);
        LineCard(dc, new Point(cx - 120, cy - 76), 240, protractor: true);
    }
    /// <summary>用折线近似一段圆弧，画“旋转 / 重置”小图标。</summary>
    private static void PolyArc(DrawingContext dc, Pen pen, Point center, double radius, double startDeg, double sweepDeg)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            var first = true;
            for (var i = 0; i <= 10; i++)
            {
                var deg = startDeg + sweepDeg * i / 10.0;
                var rad = deg * Math.PI / 180;
                var p = new Point(center.X + radius * Math.Cos(rad), center.Y - radius * Math.Sin(rad));
                if (first) { ctx.BeginFigure(p, false, false); first = false; }
                else ctx.LineTo(p, true, false);
            }
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }
}
