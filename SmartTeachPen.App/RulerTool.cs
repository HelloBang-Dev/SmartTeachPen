using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>尺规工具条上的四颗圆钮。</summary>
public enum RulerButton
{
    None,
    Close,      // ×：收掉尺子
    Density,    // 放大镜：刻度密度换档（尺子变长/变短）
    Rotate,     // 旋转：按住自由转
    Stretch     // 双向箭头：刻度按厘米加长
}

/// <summary>
/// 尺规：直尺 / 45°·60° 三角尺 / 量角器 / 圆规 —— 全部按设计图自绘。
/// <para>尺边那颗绿色指示器就是落笔位置：按住它左右拖，笔就贴着尺边画出一条直线。</para>
/// <para>旋转钮按住可以自由转（跟手，不再按固定步进），拉伸钮是把刻度按厘米加长，不是把尺子拉变形。</para>
/// <para>尺子自己不抢命中（IsHitTestVisible=false），所有指针由批注画布转发进来。</para>
/// </summary>
public sealed class RulerOverlay : Control
{
    // 尺寸：刻度带 + 工具条
    private const double TickH = 34;
    private const double BarH = 58;
    private const double BodyH = TickH + BarH;
    private const double BaseCmPx = 45;      // 密度 1.0 时 1 cm = 45 DIP
    private const double BtnR = 17;
    private const double CardW = 84;
    private const double CardH = 46;
    private const double ProR = 250;         // 量角器半径

    private readonly AppSettings _cfg;
    private Point _center;
    private double _angle;
    private double _radius = 145;
    private double _compassAngle = -15;   // 笔腿相对针尖的朝向（度），拖笔尖就转它
    private bool _tipDrag;

    private int _cm = 20;            // 直尺刻度到几厘米（拉伸 +1）
    private int _triCm = 8;          // 三角尺直角边厘米
    private double _density = 1;     // 刻度密度档 0.8 / 1.0 / 1.3
    private const bool Solid = false; // 尺身固定半透明（线型选项已去掉）
    private bool _unitMm;            // 单位：cm / mm
    private int _proAngle = 30;      // 量角器当前角

    private double _guideX;          // 绿色指示器在尺上的位置（本地 x，以尺中心为原点）
    private bool _guideVisible;

    private bool _dragging;
    private bool _rotating;
    private double _rotStartAngle;
    private double _rotStartPointer;
    private Point _grabLocal;

    public RulerOverlay(AppSettings cfg)
    {
        _cfg = cfg;
        IsHitTestVisible = false;
    }

    /// <summary>点了工具条上的 ×：宿主负责把尺收掉。</summary>
    public event Action? CloseRequested;

    /// <summary>点了圆规上的「画圆」：宿主负责以针尖为圆心、当前半径在画布上画一圈。</summary>
    public event Action? CircleRequested;

    /// <summary>针尖的世界坐标（画圆的圆心）。</summary>
    public Point NeedleWorld => ToWorld(NeedleLocal);

    private double _spinBase;

    /// <summary>画圆动画开始前记下笔尖当前的朝向。</summary>
    public void BeginSpin() => _spinBase = _compassAngle;

    /// <summary>画圆动画：笔尖跟着圆周转，看起来就是握着圆规在画。</summary>
    public void SpinTip(double deg)
    {
        _compassAngle = _spinBase + deg;
        InvalidateVisual();
    }

    public string Mode { get; private set; } = "off";

    public double Radius => _radius;

    /// <summary>旧字段，保留兼容（尺长现在按厘米算）。</summary>
    public double LineLength { get; set; } = 1200;

    private static readonly string[] Kinds = { "off", "line", "tri45", "tri60", "protractor", "compass" };

    private double CmPx => BaseCmPx * _density;
    private double BodyW => _cm * CmPx;                 // 直尺整条宽度
    private double TriA => _triCm * CmPx;               // 三角尺水平直角边
    private double TriB => TriA * (Mode == "tri60" ? 1.732 : 1); // 竖直直角边
    private double BarY => -BodyH / 2 + TickH + BarH / 2;        // 工具条圆心 y

    // 圆规：针尖固定，笔尖绕针尖转（拖笔尖 = 改半径 + 改朝向）
    private static readonly Point NeedleLocal = new(-58, 92);
    private Point TipLocal => new(
        NeedleLocal.X + Math.Cos(_compassAngle * Math.PI / 180) * _radius,
        NeedleLocal.Y + Math.Sin(_compassAngle * Math.PI / 180) * _radius);

    public void SetMode(string mode)
    {
        Mode = Kinds.Contains(mode) ? mode : "off";
        if (Mode == "off")
        {
            _guideVisible = false;
            InvalidateVisual();
            return;
        }
        if (_center == default)
        {
            _center = new Point(Bounds.Width / 2, Bounds.Height / 2);
            if (_center.X <= 0) _center = new Point(900, 600);
        }
        _guideX = -BodyW / 2 + 6;
        InvalidateVisual();
    }

    public void ResetPosition()
    {
        _center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        if (_center.X <= 0) _center = new Point(900, 600);
        _angle = 0;
        _radius = 180;
        _compassAngle = -15;
        _guideX = -BodyW / 2 + 6;
        _guideVisible = false;
        InvalidateVisual();
    }

    // ---------------- 坐标换算 ----------------

    private Point ToLocal(Point w)
    {
        var rad = -_angle * Math.PI / 180;
        var c = Math.Cos(rad);
        var s = Math.Sin(rad);
        var d = w - _center;
        return new Point(d.X * c - d.Y * s, d.X * s + d.Y * c);
    }

    private Point ToWorld(Point l)
    {
        var rad = _angle * Math.PI / 180;
        var c = Math.Cos(rad);
        var s = Math.Sin(rad);
        return new Point(_center.X + l.X * c - l.Y * s, _center.Y + l.X * s + l.Y * c);
    }

    private double AngleOf(Point w) =>
        Math.Atan2(w.Y - _center.Y, w.X - _center.X) * 180 / Math.PI;

    private double Dist(Point p) =>
        Math.Sqrt((p.X - _center.X) * (p.X - _center.X) + (p.Y - _center.Y) * (p.Y - _center.Y));

    // ---------------- 布局：工具条圆钮 / 底部小卡 ----------------

    /// <summary>按当前模式算出四颗钮（和线型·单位小卡）的本地位置，绘制与命中都用这一份。</summary>
    private List<(RulerButton Kind, double X, double Y)> LayoutButtons()
    {
        var list = new List<(RulerButton, double, double)>(4);
        switch (Mode)
        {
            case "line":
                list.Add((RulerButton.Close, -BodyW / 2 + 34, BarY));
                list.Add((RulerButton.Density, BodyW / 2 - 148, BarY));
                list.Add((RulerButton.Rotate, BodyW / 2 - 94, BarY));
                list.Add((RulerButton.Stretch, BodyW / 2 - 40, BarY));
                break;

            case "tri45":
            case "tri60":
            {
                // 三角尺：一行四颗排在三角形重心偏上，留出边上的刻度
                var cy = TriB / 6;
                var x0 = -TriA / 2 + 52;
                list.Add((RulerButton.Close, x0, cy));
                list.Add((RulerButton.Density, x0 + 54, cy));
                list.Add((RulerButton.Stretch, x0 + 108, cy));
                list.Add((RulerButton.Rotate, x0 + 162, cy));
                break;
            }

            case "protractor":
                list.Add((RulerButton.Close, -ProR * 0.62, 22));
                list.Add((RulerButton.Rotate, ProR * 0.62, 22));
                break;

            case "compass":
                list.Add((RulerButton.Close, 0, -186));
                break;
        }
        return list;
    }

    private Rect CardRect => new(-CardW / 2, BodyH / 2 + 12, CardW, CardH);

    /// <summary>圆规底部那颗「画圆」胶囊。</summary>
    private static Rect CircleRect => new(-56, 146, 112, 40);

    private bool InCircle(Point l, double cx, double cy, double r) =>
        Math.Abs(l.X - cx) <= r && Math.Abs(l.Y - cy) <= r;

    // ---------------- 交互 ----------------

    /// <summary>
    /// 按下时先问尺规：点在钮上/小卡上/尺身上就被尺规吃掉，返回 true；
    /// 返回 false 说明这一下不该拦，画布照常落笔（点绿色指示器就是这种情况，笔会贴到尺边去画）。
    /// </summary>
    public bool TryPress(Point w)
    {
        if (Mode == "off") return false;
        var l = ToLocal(w);

        foreach (var (kind, bx, by) in LayoutButtons())
        {
            if (!InCircle(l, bx, by, BtnR + 8)) continue;
            switch (kind)
            {
                case RulerButton.Close:
                    CloseRequested?.Invoke();
                    return true;

                case RulerButton.Density:
                    _density = _density < 0.95 ? 1.0 : _density < 1.15 ? 1.3 : 0.8;
                    InvalidateVisual();
                    return true;

                case RulerButton.Stretch:
                    if (Mode is "tri45" or "tri60")
                        _triCm = Math.Clamp(_triCm + 1, 6, 26);
                    else if (Mode == "line")
                        _cm = Math.Clamp(_cm + 1, 6, 40);
                    _guideX = Math.Clamp(_guideX, -BodyW / 2 + 6, BodyW / 2 - 6);
                    InvalidateVisual();
                    return true;

                case RulerButton.Rotate:
                    _rotating = true;
                    _rotStartAngle = _angle;
                    _rotStartPointer = AngleOf(w);
                    return true;
            }
        }

        // 底部「单位」小卡
        if (Mode is "line" or "tri45" or "tri60" && CardRect.Contains(l))
        {
            _unitMm = !_unitMm;
            InvalidateVisual();
            return true;
        }

        // 量角器：拖两个蓝手柄改角度；点圆心那一块是拖整把尺
        if (Mode == "protractor")
        {
            if (InCircle(l, -ProR, 4, 26) || InCircle(l, ProR, 4, 26))
            {
                _rotating = true;
                _rotStartAngle = _angle;
                _rotStartPointer = AngleOf(w);
                return true;
            }
        }

        // 圆规：笔尖可以拖着转（绕针尖），右侧手柄只改半径，「画圆」按一下就开始画
        if (Mode == "compass")
        {
            if (CircleRect.Contains(l))
            {
                CircleRequested?.Invoke();
                return true;
            }
            var tipL = TipLocal;
            if (InCircle(l, tipL.X, tipL.Y, 30))
            {
                _tipDrag = true;
                return true;
            }
            if (InCircle(l, 96, 46, 30))
            {
                _radius = Math.Clamp(Len(l, NeedleLocal), 40, 900);
                InvalidateVisual();
                return true;
            }
        }

        if (HitBody(w))
        {
            _dragging = true;
            _grabLocal = l;
            _guideVisible = true;
            return true;
        }
        return false;
    }

    public void Move(Point w)
    {
        if (Mode == "off") return;

        if (_rotating)
        {
            var a = AngleOf(w);
            _angle = ((_rotStartAngle + (a - _rotStartPointer)) % 360 + 360) % 360;
            InvalidateVisual();
            return;
        }

        if (_dragging)
        {
            // 拖整把尺：让按下时抓住的那个点始终贴住手指
            var gl = _grabLocal;
            var dx = ToWorld(gl).X - _center.X;
            var dy = ToWorld(gl).Y - _center.Y;
            _center = new Point(w.X - dx, w.Y - dy);
            InvalidateVisual();
            return;
        }

        // 拖笔尖：以针尖为轴，一边转一边改半径
        if (_tipDrag)
        {
            var l = ToLocal(w);
            var dx = l.X - NeedleLocal.X;
            var dy = l.Y - NeedleLocal.Y;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len > 6)
            {
                _compassAngle = Math.Atan2(dy, dx) * 180 / Math.PI;
                _radius = Math.Clamp(len, 40, 900);
                InvalidateVisual();
            }
            return;
        }

        UpdateGuide(w);
    }

    public void Release()
    {
        _dragging = false;
        _rotating = false;
        _tipDrag = false;
    }

    /// <summary>只是移动（没按）：绿指示器跟着笔走，表示这一笔落在尺的哪一格。</summary>
    public void Hover(Point w) => UpdateGuide(w);

    private void UpdateGuide(Point w)
    {
        if (Mode is "protractor" or "compass" or "off") return;
        var l = ToLocal(w);
        var lo = -BodyW / 2 + 4;
        var hi = BodyW / 2 - 4;
        if (Mode is "tri45" or "tri60")
        {
            lo = -TriA / 2 + 4;
            hi = TriA / 2 - 4;
        }
        var x = Math.Clamp(l.X, lo, hi);
        var changed = Math.Abs(x - _guideX) > 0.4 || !_guideVisible;
        _guideX = x;
        _guideVisible = true;
        if (changed) InvalidateVisual();
    }

    /// <summary>滚轮：转向（保留旧行为）。</summary>
    public void Rotate(double deg)
    {
        _angle = ((_angle + deg) % 360 + 360) % 360;
        InvalidateVisual();
    }

    /// <summary>圆规半径（滚轮/拖动）。</summary>
    public void SetRadius(double r)
    {
        _radius = Math.Clamp(r, 40, 900);
        InvalidateVisual();
    }

    /// <summary>这一下点是不是落在尺子本体上（落上了就拖尺，不是就画线）。</summary>
    public bool HitBody(Point p)
    {
        if (Mode == "off") return false;
        var l = ToLocal(p);
        switch (Mode)
        {
            case "line":
                // 上沿让出 4 DIP：绿色指示器的三角尖就落在这条边上，点它要能落笔而不是被当成"拖尺"
                return Math.Abs(l.X) <= BodyW / 2 && l.Y >= -BodyH / 2 + 4 && l.Y <= BodyH / 2;

            case "tri45":
            case "tri60":
                return InPoly(l, TriCorners());

            case "protractor":
            {
                if (Math.Abs(l.Y) <= 10 && Math.Abs(l.X) <= ProR) return true;   // 直径条
                return Math.Abs(Dist(p) - ProR) <= 16 || Dist(p) <= 22;           // 弧边 / 圆心
            }

            case "compass":
            {
                // 点在两腿附近就是抓整把尺
                if (Len(l, NeedleLocal) < 26 || Len(l, TipLocal) < 26) return true;
                var cap = new Point(0, -132);
                static bool NearSeg(Point q, Point a, Point b) => Len(q, Project(q, a, b)) <= 12;
                return NearSeg(l, cap, NeedleLocal) || NearSeg(l, cap, TipLocal) || Len(l, cap) <= 26;
            }
        }
        return false;
    }

    private Point[] TriCorners() => Mode == "tri60"
        ? new[] { new Point(-TriA / 2, TriB / 2), new Point(TriA / 2, TriB / 2), new Point(-TriA / 2, TriB / 2 - TriB) }
        : new[] { new Point(-TriA / 2, TriA / 2), new Point(TriA / 2, TriA / 2), new Point(-TriA / 2, TriA / 2 - TriA) };

    private static bool InPoly(Point p, Point[] pts)
    {
        var inside = false;
        for (int i = 0, j = pts.Length - 1; i < pts.Length; j = i++)
        {
            if ((pts[i].Y > p.Y) != (pts[j].Y > p.Y) &&
                p.X < (pts[j].X - pts[i].X) * (p.Y - pts[i].Y) / (pts[j].Y - pts[i].Y) + pts[i].X)
                inside = !inside;
        }
        return inside;
    }

    // ---------------- 吸附 ----------------

    /// <summary>笔尖吸附：直尺吸到顶边（那条就是绿色指示器所在的边），三角尺吸三条边，量角器吸直径与弧，圆规吸圆周。</summary>
    public Point? Snap(Point p)
    {
        switch (Mode)
        {
            case "off":
                return null;

            case "line":
            {
                // 尺顶边：本地 y = -BodyH/2，x 从 -BodyW/2 到 BodyW/2
                var a = ToWorld(new Point(-BodyW / 2, -BodyH / 2));
                var b = ToWorld(new Point(BodyW / 2, -BodyH / 2));
                var proj = Project(p, a, b);
                return Near(p, proj, _cfg.RulerSnap) ? proj : null;
            }

            case "tri45":
            case "tri60":
            {
                var c = TriCorners().Select(ToWorld).ToArray();
                Point? best = null;
                var bestDist = double.MaxValue;
                for (var i = 0; i < 3; i++)
                {
                    var proj = Project(p, c[i], c[(i + 1) % 3]);
                    var d = Len(p, proj);
                    if (d < bestDist) { bestDist = d; best = proj; }
                }
                return bestDist <= _cfg.RulerSnap ? best : null;
            }

            case "protractor":
            {
                // 直径线
                var a = ToWorld(new Point(-ProR, 0));
                var b = ToWorld(new Point(ProR, 0));
                var proj = Project(p, a, b);
                if (Near(p, proj, _cfg.RulerSnap)) return proj;
                // 半圆弧
                var d = Dist(p);
                if (d < 1) return null;
                var onArc = new Point(_center.X + (p.X - _center.X) / d * ProR, _center.Y + (p.Y - _center.Y) / d * ProR);
                return Math.Abs(d - ProR) <= _cfg.RulerSnap ? onArc : null;
            }

            case "compass":
            {
                // 圆周以针尖为圆心，半径是笔尖到针尖的距离
                var n = ToWorld(NeedleLocal);
                var d = Len(p, n);
                if (d < 1) return null;
                var onCircle = new Point(n.X + (p.X - n.X) / d * _radius, n.Y + (p.Y - n.Y) / d * _radius);
                return Math.Abs(d - _radius) <= _cfg.RulerSnap ? onCircle : null;
            }

            default:
                return null;
        }
    }

    private static Point Project(Point p, Point a, Point b)
    {
        var v = b - a;
        var len2 = v.X * v.X + v.Y * v.Y;
        if (len2 < 0.0001) return a;
        var t = ((p.X - a.X) * v.X + (p.Y - a.Y) * v.Y) / len2;
        t = Math.Clamp(t, 0, 1);
        return a + v * t;
    }

    private static double Len(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static bool Near(Point a, Point b, double tol) => Len(a, b) <= tol;

    // ---------------- 绘制 ----------------

    private static readonly Typeface Font = new("Microsoft YaHei UI,Segoe UI");

    private static IBrush B(string hex) => StpTheme.Brush(Color.Parse(hex));

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Mode == "off") return;

        var rad = _angle * Math.PI / 180;
        using (context.PushTransform(Matrix.CreateTranslation(_center.X, _center.Y) * Matrix.CreateRotation(rad)))
        {
            switch (Mode)
            {
                case "line": DrawStraight(context); break;
                case "tri45":
                case "tri60": DrawTri(context); break;
                case "protractor": DrawProtractor(context); break;
                case "compass": DrawCompass(context); break;
            }
        }
    }

    private IBrush BodyBrush => B(Solid ? "#FFF3F3F3" : "#C8F7F7F7");
    private IBrush BandBrush => B(Solid ? "#FFEAEAEA" : "#E6ECECEC");
    private IBrush BarBrush => B(Solid ? "#FFDCDCDC" : "#E6DEDEDE");
    private Pen EdgePen => new(B("#4D000000"), 1.3);
    private Pen TickPen => new(B("#8C757575"), 1);
    private IBrush NumBrush => B("#CC4A4A4A");
    private IBrush Green => B("#FF35C759");
    private IBrush IconBrush => B("#FF707070");

    private void DrawStraight(DrawingContext ctx)
    {
        var w = BodyW;
        var half = w / 2;
        var top = -BodyH / 2;
        var bandTop = top;
        var barTop = top + TickH;

        // 尺身（工具条底色，下沿圆角）
        ctx.DrawRectangle(BarBrush, EdgePen, new Rect(-half, top, w, BodyH), 4, 4);
        // 刻度带
        ctx.DrawRectangle(BandBrush, null, new Rect(-half, bandTop, w, TickH), 3, 3);
        // 基准边（画线就贴这条）
        ctx.DrawLine(new Pen(B("#55202020"), 1), new Point(-half, bandTop), new Point(half, bandTop));

        var labelW = 26.0;
        for (var i = 0; i <= _cm * 10; i++)
        {
            var x = -half + i * (CmPx / 10);
            var isCm = i % 10 == 0;
            var isHalf = i % 5 == 0;
            var len = isCm ? 13.0 : isHalf ? 8.0 : 5.0;
            ctx.DrawLine(TickPen, new Point(x, bandTop + 1), new Point(x, bandTop + 1 + len));

            if (!isCm) continue;
            var text = _unitMm ? (i * 10).ToString(CultureInfo.CurrentCulture)
                               : (i / 10).ToString(CultureInfo.CurrentCulture);
            var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, 10, NumBrush);
            var tx = Math.Clamp(x - ft.Width / 2, -half + 2, half - ft.Width - 2);
            ctx.DrawText(ft, new Point(tx, bandTop + 16));
            _ = labelW;
        }

        // 工具条分隔线与右侧「可用边」标记
        ctx.DrawLine(new Pen(B("#22000000"), 1), new Point(-half, barTop), new Point(half, barTop));
        ctx.DrawLine(new Pen(B("#40202020"), 1.2), new Point(half - 16, bandTop + 2), new Point(half - 16, barTop - 2));

        DrawButtons(ctx, LayoutButtons());
        DrawCard(ctx);
        DrawGuide(ctx);
    }

    private void DrawTri(DrawingContext ctx)
    {
        var a = TriA;
        var b = TriB;
        var p0 = new Point(-a / 2, b / 2);          // 直角（左下）
        var p1 = new Point(a / 2, b / 2);           // 右下
        var p2 = new Point(-a / 2, b / 2 - b);      // 左上

        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(p0, true);
            g.LineTo(p1);
            g.LineTo(p2);
            g.EndFigure(true);
        }
        ctx.DrawGeometry(B(Solid ? "#FFF0F0F0" : "#D2F7F7F7"), new Pen(B("#5A000000"), 1.4), geo);

        // 直角标
        ctx.DrawRectangle(null, new Pen(B("#66000000"), 1), new Rect(p0.X + 7, p0.Y - 23, 16, 16));

        // 水平边（下边）厘米刻度
        for (var i = 0; i <= _triCm; i++)
        {
            var x = p0.X + i * CmPx;
            ctx.DrawLine(TickPen, new Point(x, p0.Y - 1), new Point(x, p0.Y - 11));
            var ft = new FormattedText(i.ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, Font, 9.5, NumBrush);
            ctx.DrawText(ft, new Point(x + 1.5, p0.Y - 25));
        }

        // 竖直边（左边）厘米刻度，从下往上
        for (var i = 1; i <= _triCm; i++)
        {
            var y = p0.Y - i * CmPx;
            ctx.DrawLine(TickPen, new Point(p0.X + 1, y), new Point(p0.X + 11, y));
            var ft = new FormattedText(i.ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, Font, 9.5, NumBrush);
            ctx.DrawText(ft, new Point(p0.X + 13, y - 6.5));
        }

        // 斜边：细边 + 每厘米刻度（斜边长度按实际长度算）
        ctx.DrawLine(new Pen(B("#5A000000"), 1.4), p1, p2);
        var edgeLen = Len(p1, p2);
        var ux = (p2.X - p1.X) / edgeLen;
        var uy = (p2.Y - p1.Y) / edgeLen;
        // 指向三角形内部的法线
        var nx = -uy;
        var ny = ux;
        if (nx * (p0.X - p1.X) + ny * (p0.Y - p1.Y) < 0) { nx = -nx; ny = -ny; }
        for (var i = 0; i * CmPx <= edgeLen; i++)
        {
            var t = i * CmPx;
            var basePt = new Point(p1.X + ux * t, p1.Y + uy * t);
            var len = i % 5 == 0 ? 11.0 : 6.0;
            ctx.DrawLine(TickPen, basePt, new Point(basePt.X + nx * len, basePt.Y + ny * len));
        }

        DrawButtons(ctx, LayoutButtons());
        // 小卡挪到三角形左外侧，别压在刻度上
        DrawCard(ctx, -TriA / 2 - CardW / 2 - 26);
        DrawGuide(ctx);
    }

    private void DrawProtractor(DrawingContext ctx)
    {
        // 半圆
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(-ProR, 0), true);
            g.ArcTo(new Point(ProR, 0), new Size(ProR, ProR), 0, false, SweepDirection.Clockwise);
            g.EndFigure(true);
        }
        ctx.DrawGeometry(B(Solid ? "#FFF0F0F0" : "#CCFFFFFF"), new Pen(B("#5A000000"), 1.4), geo);
        ctx.DrawLine(new Pen(B("#66000000"), 1.2), new Point(-ProR, 0), new Point(ProR, 0));

        // 双圈刻度 + 数字（外圈左 0 → 右 180，内圈右 0 → 左 180）
        for (var deg = 0; deg <= 180; deg += 5)
        {
            var a = deg * Math.PI / 180;
            var cos = Math.Cos(a);
            var sin = -Math.Sin(a);
            var outerLen = deg % 10 == 0 ? 22 : 12;
            ctx.DrawLine(TickPen,
                new Point(cos * (ProR - 2), sin * (ProR - 2)),
                new Point(cos * (ProR - 2 - outerLen), sin * (ProR - 2 - outerLen)));

            if (deg % 10 != 0) continue;
            // 外圈读数：左 0 → 右 180
            var o = new Point(cos * (ProR - 30), sin * (ProR - 30));
            var f1 = new FormattedText(deg.ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, Font, 10, NumBrush);
            ctx.DrawText(f1, new Point(o.X - f1.Width / 2, o.Y - f1.Height / 2));
            // 内圈读数：右 0 → 左 180
            var i2 = new Point(cos * (ProR - 58), sin * (ProR - 58));
            var f2 = new FormattedText((180 - deg).ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, Font, 9, B("#B3707070"));
            ctx.DrawText(f2, new Point(i2.X - f2.Width / 2, i2.Y - f2.Height / 2));
        }

        // 当前角的红线 + 蓝色延长线
        var pa = _proAngle * Math.PI / 180;
        var tip = new Point(Math.Cos(pa) * ProR, -Math.Sin(pa) * ProR);
        ctx.DrawLine(new Pen(B("#FFE5484D"), 2.4), new Point(0, 0), tip);

        var blue = new Pen(B("#FF1E6FFF"), 1.6);
        var handL = new Point(-ProR - 34, 0);
        ctx.DrawLine(blue, new Point(0, 0), handL);
        var dir = new Vector(tip.X, tip.Y);
        var dl = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
        if (dl > 1)
        {
            var ext = new Point(tip.X + dir.X / dl * 46, tip.Y + dir.Y / dl * 46);
            ctx.DrawLine(blue, new Point(0, 0), ext);
            ctx.DrawEllipse(B("#FFFFFFFF"), new Pen(B("#FF1E6FFF"), 2), ext, 7, 7);
        }
        ctx.DrawEllipse(B("#FFFFFFFF"), new Pen(B("#FF1E6FFF"), 2), handL, 7, 7);

        // 中心朝下的小箭头（拖整把尺的地方）
        ctx.DrawLine(new Pen(IconBrush, 1.6), new Point(0, -14), new Point(0, -4));
        ctx.DrawLine(new Pen(IconBrush, 1.6), new Point(-5, -9), new Point(0, -4));
        ctx.DrawLine(new Pen(IconBrush, 1.6), new Point(5, -9), new Point(0, -4));

        // 角度标注
        var ft = new FormattedText($"∠{_proAngle}°", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Font, 15, B("#FF1E6FFF"));
        ctx.DrawText(ft, new Point(-ft.Width / 2 + 26, 6));

        DrawButtons(ctx, LayoutButtons());
    }

    private void DrawCompass(DrawingContext ctx)
    {
        var cap = new Point(0, -132);       // 顶部握块
        var needle = NeedleLocal;           // 针尖（旋转轴，不动）
        var tip = TipLocal;                 // 笔尖（拖着转）

        // 两条腿：浅灰肉 + 深色描边（白底上也看得见）
        var legPen = new Pen(B("#FF5A5A5A"), 2.2);
        var legFill = new Pen(B("#FFF6F6F6"), 8, lineCap: PenLineCap.Round);
        ctx.DrawLine(legFill, cap, needle);
        ctx.DrawLine(legPen, cap, needle);
        ctx.DrawLine(legFill, cap, tip);
        ctx.DrawLine(legPen, cap, tip);

        // 针尖：一根细针
        ctx.DrawLine(new Pen(B("#FF4A4A4A"), 2.4, lineCap: PenLineCap.Round),
            needle, new Point(needle.X - 3, needle.Y + 18));
        ctx.DrawEllipse(B("#FF4A4A4A"), null, new Point(needle.X - 3, needle.Y + 18), 2.6, 2.6);

        // 笔尖：白底红圈的小把手，提示"这里能拖"
        ctx.DrawEllipse(B("#FFFFFFFF"), new Pen(B("#FFE5484D"), 2.4), tip, 9, 9);
        ctx.DrawEllipse(B("#FFE5484D"), null, tip, 3, 3);

        // 顶部握块
        ctx.DrawRectangle(B("#FF4A4A4A"), null, new Rect(-19, -160, 38, 34), 8, 8);
        ctx.DrawLine(new Pen(B("#FFFFFFFF"), 2, lineCap: PenLineCap.Round), new Point(-8, -143), new Point(8, -143));
        ctx.DrawLine(new Pen(B("#FFFFFFFF"), 2, lineCap: PenLineCap.Round), new Point(0, -151), new Point(0, -135));

        // 右侧手柄（拖动只改半径）：双向箭头
        var hx = 96.0;
        var hy = 46.0;
        ctx.DrawEllipse(B("#FFFFFFFF"), new Pen(B("#FF707070"), 1.8), new Point(hx, hy), 11, 11);
        var ap = new Pen(IconBrush, 1.6);
        ctx.DrawLine(ap, new Point(hx - 6.5, hy), new Point(hx + 6.5, hy));
        ctx.DrawLine(ap, new Point(hx - 6.5, hy), new Point(hx - 2.5, hy - 4));
        ctx.DrawLine(ap, new Point(hx - 6.5, hy), new Point(hx - 2.5, hy + 4));
        ctx.DrawLine(ap, new Point(hx + 6.5, hy), new Point(hx + 2.5, hy - 4));
        ctx.DrawLine(ap, new Point(hx + 6.5, hy), new Point(hx + 2.5, hy + 4));

        // 半径：针尖到笔尖的虚线 + 标注
        var dashed = new Pen(B("#FFE5484D"), 1.4, new DashStyle(new double[] { 4, 3 }, 0));
        ctx.DrawLine(dashed, needle, tip);
        var mid = new Point((needle.X + tip.X) / 2, (needle.Y + tip.Y) / 2);
        var ft = new FormattedText($"r = {_radius / CmPx:0.0} cm", CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, Font, 12, B("#FFE5484D"));
        ctx.DrawRectangle(B("#D9FFFFFF"), null,
            new Rect(mid.X - ft.Width / 2 - 4, mid.Y - 9, ft.Width + 8, 18), 4, 4);
        ctx.DrawText(ft, new Point(mid.X - ft.Width / 2, mid.Y - 8));

        // 「画圆」按钮：按一下就以针尖为圆心画一圈
        var cr = CircleRect;
        ctx.DrawRectangle(B("#F2F2F2"), new Pen(B("#4D000000"), 1.2), cr, 20, 20);
        var cx0 = cr.X + 30;
        var cy0 = cr.Y + cr.Height / 2;
        ctx.DrawEllipse(null, new Pen(B("#FF35C759"), 1.8), new Point(cx0, cy0), 8, 8);
        ctx.DrawEllipse(B("#FF35C759"), null, new Point(cx0 + 5.5, cy0 - 5.5), 2.4, 2.4);
        var ftb = new FormattedText("画圆", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Font, 13, B("#FF303030"));
        ctx.DrawText(ftb, new Point(cx0 + 16, cy0 - ftb.Height / 2));

        DrawButtons(ctx, LayoutButtons());
    }

    // ---------------- 工具条 / 小卡 / 绿指示器 ----------------

    private void DrawButtons(DrawingContext ctx, List<(RulerButton Kind, double X, double Y)> buttons)
    {
        foreach (var (kind, x, y) in buttons)
        {
            ctx.DrawEllipse(B("#F2F2F2"), new Pen(B("#1F000000"), 1), new Point(x, y), BtnR, BtnR);
            DrawIcon(ctx, kind, x, y);
        }
    }

    private void DrawIcon(DrawingContext ctx, RulerButton kind, double cx, double cy)
    {
        var pen = new Pen(IconBrush, 1.6, lineCap: PenLineCap.Round);
        switch (kind)
        {
            case RulerButton.Close:
                ctx.DrawLine(pen, new Point(cx - 6, cy - 6), new Point(cx + 6, cy + 6));
                ctx.DrawLine(pen, new Point(cx + 6, cy - 6), new Point(cx - 6, cy + 6));
                break;

            case RulerButton.Density:
                ctx.DrawEllipse(null, pen, new Point(cx - 1.5, cy - 1.5), 6, 6);
                ctx.DrawLine(pen, new Point(cx + 3, cy + 3), new Point(cx + 7, cy + 7));
                break;

            case RulerButton.Rotate:
            {
                // 逆时针一段弧 + 箭头
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(new Point(cx + 6.5, cy - 3), false);
                    for (var d = 0; d <= 300; d += 10)
                    {
                        var a = d * Math.PI / 180;
                        g.LineTo(new Point(cx + Math.Cos(a) * 7, cy + Math.Sin(a) * 7));
                    }
                }
                ctx.DrawGeometry(null, pen, geo);
                ctx.DrawLine(pen, new Point(cx + 6.5, cy - 3), new Point(cx + 2, cy - 8));
                ctx.DrawLine(pen, new Point(cx + 6.5, cy - 3), new Point(cx + 11, cy - 7));
                break;
            }

            case RulerButton.Stretch:
                ctx.DrawLine(pen, new Point(cx - 7, cy), new Point(cx + 7, cy));
                ctx.DrawLine(pen, new Point(cx - 7, cy), new Point(cx - 3, cy - 4));
                ctx.DrawLine(pen, new Point(cx - 7, cy), new Point(cx - 3, cy + 4));
                ctx.DrawLine(pen, new Point(cx + 7, cy), new Point(cx + 3, cy - 4));
                ctx.DrawLine(pen, new Point(cx + 7, cy), new Point(cx + 3, cy + 4));
                break;
        }
    }

    /// <summary>底部「单位」小卡，cx 是卡片中心在本地坐标的 x。</summary>
    private void DrawCard(DrawingContext ctx, double cx = 0)
    {
        var rect = new Rect(cx - CardW / 2, CardRect.Y, CardW, CardH);
        ctx.DrawRectangle(B("#F2FFFFFF"), new Pen(B("#33000000"), 1), rect, 6, 6);

        var f2 = new FormattedText(_unitMm ? "mm" : "cm", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Font, 16, B("#FF3A3A3A"));
        ctx.DrawText(f2, new Point(rect.X + (CardW - f2.Width) / 2, rect.Y + 5));
        var f3 = new FormattedText("单位", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Font, 9.5, B("#A64A4A4A"));
        ctx.DrawText(f3, new Point(rect.X + (CardW - f3.Width) / 2, rect.Y + 29));
    }

    /// <summary>尺边那颗绿色指示器：直尺尖朝下指着刻度边，三角尺尖朝上指着底边，表示这一笔落在哪一格。</summary>
    private void DrawGuide(DrawingContext ctx)
    {
        if (!_guideVisible) return;
        var tri = Mode is "tri45" or "tri60";
        var half = tri ? TriA / 2 : BodyW / 2;
        var x = Math.Clamp(_guideX, -half + 4, half - 4);
        var top = tri ? TriB / 2 : -BodyH / 2;
        var white = new Pen(B("#99FFFFFF"), 1);

        if (tri)
        {
            // 杆在尺外，尖朝上咬住底边
            ctx.DrawRectangle(Green, white, new Rect(x - 2.6, top + 8, 5.2, 14));
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(new Point(x - 8, top + 9), true);
                g.LineTo(new Point(x + 8, top + 9));
                g.LineTo(new Point(x, top));
                g.EndFigure(true);
            }
            ctx.DrawGeometry(Green, white, geo);
        }
        else
        {
            ctx.DrawRectangle(Green, white, new Rect(x - 2.6, top - 20, 5.2, 14));
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(new Point(x - 8, top - 9), true);
                g.LineTo(new Point(x + 8, top - 9));
                g.LineTo(new Point(x, top));
                g.EndFigure(true);
            }
            ctx.DrawGeometry(Green, white, geo);
        }
    }
}
