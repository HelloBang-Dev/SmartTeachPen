using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SmartTeachPen.App;

public enum ShapeKind
{
    Rect,
    RoundRect,
    Ellipse,
    Triangle,
    RightTriangle,
    Diamond,
    Star,
    Line,
    Arrow
}

public static class ShapeKinds
{
    public static readonly (ShapeKind Kind, string Glyph, string Name)[] All =
    {
        (ShapeKind.Rect, "\uE739", "矩形"),
        (ShapeKind.RoundRect, "\uE739", "圆角矩形"),
        (ShapeKind.Ellipse, "\uEA3A", "椭圆"),
        (ShapeKind.Triangle, "\uE83F", "三角"),
        (ShapeKind.RightTriangle, "\uE83F", "直角"),
        (ShapeKind.Diamond, "\uE83F", "菱形"),
        (ShapeKind.Star, "\uE734", "五角星"),
        (ShapeKind.Line, "\uE738", "直线"),
        (ShapeKind.Arrow, "\uE72A", "箭头")
    };

    public static string NameOf(ShapeKind k) => All.FirstOrDefault(x => x.Kind == k).Name ?? "形状";
}

/// <summary>一个几何图形：两点定框，可选填充，可拖动。</summary>
public sealed class ShapeObj
{
    public ShapeKind Kind { get; set; } = ShapeKind.Rect;
    public Point A { get; set; }
    public Point B { get; set; }
    public Color Stroke { get; set; } = Colors.Red;
    public double Width { get; set; } = 3;
    public bool Fill { get; set; }

    public Rect Box
    {
        get
        {
            var x = Math.Min(A.X, B.X);
            var y = Math.Min(A.Y, B.Y);
            return new Rect(x, y, Math.Abs(B.X - A.X), Math.Abs(B.Y - A.Y));
        }
    }

    public bool Hit(Point p)
    {
        var box = Box;
        var tol = 10;
        if (Kind is ShapeKind.Line or ShapeKind.Arrow)
        {
            var d = DistanceToSegment(p, A, B);
            return d <= tol + Width;
        }
        return new Rect(box.X - tol, box.Y - tol, box.Width + tol * 2, box.Height + tol * 2).Contains(p);
    }

    public void Move(Vector delta)
    {
        A += delta;
        B += delta;
    }

    public void Draw(DrawingContext ctx)
    {
        var pen = new Pen(new SolidColorBrush(Stroke), Width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var fill = Fill ? new SolidColorBrush(Color.FromArgb(56, Stroke.R, Stroke.G, Stroke.B)) : null;
        var box = Box;

        switch (Kind)
        {
            case ShapeKind.Rect:
                if (box.Width > 0.5 && box.Height > 0.5) ctx.DrawRectangle(fill, pen, box);
                break;

            case ShapeKind.RoundRect:
                if (box.Width > 0.5 && box.Height > 0.5) ctx.DrawRectangle(fill, pen, box, 16, 16);
                break;

            case ShapeKind.Ellipse:
                if (box.Width > 0.5 && box.Height > 0.5)
                    ctx.DrawEllipse(fill, pen, box.Center, box.Width / 2, box.Height / 2);
                break;

            case ShapeKind.Triangle:
                DrawPoly(ctx, fill, pen, new[]
                {
                    new Point(box.Center.X, box.Top),
                    new Point(box.Right, box.Bottom),
                    new Point(box.Left, box.Bottom)
                });
                break;

            case ShapeKind.RightTriangle:
                DrawPoly(ctx, fill, pen, new[]
                {
                    new Point(box.Left, box.Bottom),
                    new Point(box.Right, box.Bottom),
                    new Point(box.Left, box.Top)
                });
                break;

            case ShapeKind.Diamond:
                DrawPoly(ctx, fill, pen, new[]
                {
                    new Point(box.Center.X, box.Top),
                    new Point(box.Right, box.Center.Y),
                    new Point(box.Center.X, box.Bottom),
                    new Point(box.Left, box.Center.Y)
                });
                break;

            case ShapeKind.Star:
                DrawPoly(ctx, fill, pen, StarPoints(box));
                break;

            case ShapeKind.Line:
                ctx.DrawLine(pen, A, B);
                break;

            case ShapeKind.Arrow:
                DrawArrow(ctx, pen, A, B);
                break;
        }
    }

    private static void DrawPoly(DrawingContext ctx, IBrush? fill, IPen pen, IReadOnlyList<Point> pts)
    {
        if (pts.Count < 2) return;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(pts[0], fill is not null);
            for (var i = 1; i < pts.Count; i++) g.LineTo(pts[i]);
            g.EndFigure(true);
        }
        ctx.DrawGeometry(fill, pen, geo);
    }

    private static Point[] StarPoints(Rect box)
    {
        var r = Math.Min(box.Width, box.Height) / 2;
        var c = box.Center;
        var pts = new Point[10];
        for (var i = 0; i < 10; i++)
        {
            var rr = i % 2 == 0 ? r : r * 0.42;
            var a = -Math.PI / 2 + i * Math.PI / 5;
            pts[i] = new Point(c.X + Math.Cos(a) * rr, c.Y + Math.Sin(a) * rr);
        }
        return pts;
    }

    private static void DrawArrow(DrawingContext ctx, IPen pen, Point a, Point b)
    {
        ctx.DrawLine(pen, a, b);
        var v = b - a;
        var len = Math.Sqrt(v.X * v.X + v.Y * v.Y);
        if (len < 8) return;
        var dir = new Vector(v.X / len, v.Y / len);
        var normal = new Vector(-dir.Y, dir.X);
        var head = 16 + pen.Thickness * 2;
        var p1 = b - dir * head + normal * (head * 0.45);
        var p2 = b - dir * head - normal * (head * 0.45);
        ctx.DrawLine(pen, b, p1);
        ctx.DrawLine(pen, b, p2);
    }

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var v = b - a;
        var len2 = v.X * v.X + v.Y * v.Y;
        if (len2 < 0.001) return Math.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));
        var t = Math.Clamp(((p.X - a.X) * v.X + (p.Y - a.Y) * v.Y) / len2, 0, 1);
        var proj = a + v * t;
        return Math.Sqrt((p.X - proj.X) * (p.X - proj.X) + (p.Y - proj.Y) * (p.Y - proj.Y));
    }
}

/// <summary>函数图像：网格 + 坐标轴 + y=f(x) 曲线（对标希沃白板函数工具）。</summary>
public sealed class FnPlot
{
    public string Expr { get; set; } = "sin(x)";
    public double DomainMin { get; set; } = -10;
    public double DomainMax { get; set; } = 10;
    public double Unit { get; set; } = 44;      // 每个单位多少像素
    public Point Origin { get; set; }
    public Color Color { get; set; } = Color.Parse("#FF0A84FF");
    public double Width { get; set; } = 2.6;
    public bool ShowGrid { get; set; } = true;
    public double ParamA { get; set; } = 1;
    public double ParamB { get; set; } = 1;

    public Func<double, double, double, double>? Fn { get; private set; }
    public string? Error { get; private set; }

    public bool Compile()
    {
        try
        {
            Fn = FnParser.Compile3(Expr);
            Error = null;
            return true;
        }
        catch (Exception ex)
        {
            Fn = null;
            Error = ex.Message;
            return false;
        }
    }

    public void Draw(DrawingContext ctx, Rect bounds)
    {
        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(60, 80, 120, 200)), 1);
        var axisPen = new Pen(new SolidColorBrush(Color.FromArgb(200, 40, 55, 80)), 1.4);
        var tickPen = new Pen(new SolidColorBrush(Color.FromArgb(160, 40, 55, 80)), 1);

        if (ShowGrid)
        {
            for (var x = Origin.X; x <= bounds.Right; x += Unit) ctx.DrawLine(gridPen, new Point(x, bounds.Top), new Point(x, bounds.Bottom));
            for (var x = Origin.X; x >= bounds.Left; x -= Unit) ctx.DrawLine(gridPen, new Point(x, bounds.Top), new Point(x, bounds.Bottom));
            for (var y = Origin.Y; y <= bounds.Bottom; y += Unit) ctx.DrawLine(gridPen, new Point(bounds.Left, y), new Point(bounds.Right, y));
            for (var y = Origin.Y; y >= bounds.Top; y -= Unit) ctx.DrawLine(gridPen, new Point(bounds.Left, y), new Point(bounds.Right, y));
        }

        // 轴 + 刻度
        if (Origin.Y >= bounds.Top && Origin.Y <= bounds.Bottom)
            ctx.DrawLine(axisPen, new Point(bounds.Left, Origin.Y), new Point(bounds.Right, Origin.Y));
        if (Origin.X >= bounds.Left && Origin.X <= bounds.Right)
            ctx.DrawLine(axisPen, new Point(Origin.X, bounds.Top), new Point(Origin.X, bounds.Bottom));

        var typeface = new Typeface("Microsoft YaHei UI,Segoe UI");
        for (var i = -40; i <= 40; i++)
        {
            if (i == 0) continue;
            var px = Origin.X + i * Unit;
            if (px >= bounds.Left && px <= bounds.Right)
            {
                ctx.DrawLine(tickPen, new Point(px, Origin.Y - 4), new Point(px, Origin.Y + 4));
                if (i % 1 == 0 && Unit >= 30)
                {
                    var ft = new FormattedText(i.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight, typeface, 10, new SolidColorBrush(Color.FromArgb(170, 40, 55, 80)));
                    ctx.DrawText(ft, new Point(px - ft.Width / 2, Origin.Y + 6));
                }
            }
            var py = Origin.Y + i * Unit;
            if (py >= bounds.Top && py <= bounds.Bottom)
            {
                ctx.DrawLine(tickPen, new Point(Origin.X - 4, py), new Point(Origin.X + 4, py));
                if (Unit >= 30)
                {
                    var ft = new FormattedText((-i).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight, typeface, 10, new SolidColorBrush(Color.FromArgb(170, 40, 55, 80)));
                    ctx.DrawText(ft, new Point(Origin.X - ft.Width - 7, py - ft.Height / 2));
                }
            }
        }

        if (Fn is null) return;

        // 曲线：逐像素采样，跳变处断开
        var geo = new StreamGeometry();
        var pen = new Pen(new SolidColorBrush(Color), Width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var started = false;
        Point? prev = null;
        var step = 1.0;
        using (var g = geo.Open())
        {
            for (var px = bounds.Left; px <= bounds.Right + 0.1; px += step)
            {
                var x = (px - Origin.X) / Unit;
                if (x < DomainMin || x > DomainMax) { started = false; prev = null; continue; }
                double y;
                try { y = Fn(x, ParamA, ParamB); }
                catch { started = false; prev = null; continue; }
                if (double.IsNaN(y) || double.IsInfinity(y) || Math.Abs(y) > 1e6) { started = false; prev = null; continue; }
                var py = Origin.Y - y * Unit;
                if (py < bounds.Top - 4000 || py > bounds.Bottom + 4000) { started = false; prev = null; continue; }
                var pt = new Point(px, py);
                if (!started)
                {
                    g.BeginFigure(pt, false);
                    started = true;
                }
                else
                {
                    if (prev is { } pp && Math.Abs(pt.Y - pp.Y) > Unit * 6)
                    {
                        g.EndFigure(false);
                        g.BeginFigure(pt, false);
                    }
                    else g.LineTo(pt);
                }
                prev = pt;
            }
            if (started) g.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, geo);

        // 公式贴在原点右上方
        var label = new FormattedText("y = " + Expr, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, 13, new SolidColorBrush(Color));
        ctx.DrawText(label, new Point(Origin.X + 12, Origin.Y - label.Height - 10));
    }

    public void Move(Vector delta) => Origin += delta;

    public void Zoom(double factor, Point anchor)
    {
        var nx = (anchor.X - Origin.X) / Unit;
        var ny = (Origin.Y - anchor.Y) / Unit;
        Unit = Math.Clamp(Unit * factor, 8, 200);
        Origin = new Point(anchor.X - nx * Unit, anchor.Y + ny * Unit);
    }
}

/// <summary>极简函数解析：+ - * / ^ 括号、隐式乘法、sin/cos/…、变量 x,a,b、常量 pi/e。</summary>
public static class FnParser
{
    private sealed class Node
    {
        public char Op;              // '+','-','*','/','^','v'(值),'x','n'(函数)
        public double Value;
        public string Name = "";
        public Node? L, R;
        public Node? Arg;

        public double Eval(double x, double a, double b)
        {
            switch (Op)
            {
                case 'x': return x;
                case 'a': return a;
                case 'b': return b;
                case 'v': return Value;
                case '+': return L!.Eval(x, a, b) + R!.Eval(x, a, b);
                case '-': return L!.Eval(x, a, b) - R!.Eval(x, a, b);
                case '*': return L!.Eval(x, a, b) * R!.Eval(x, a, b);
                case '/': return L!.Eval(x, a, b) / R!.Eval(x, a, b);
                case '^': return Math.Pow(L!.Eval(x, a, b), R!.Eval(x, a, b));
                case 'n': return Apply(Name, Arg!.Eval(x, a, b), L?.Eval(x, a, b) ?? 0);
            }
            return 0;
        }

        private static double Apply(string name, double v, double extra) => name switch
        {
            "sin" => Math.Sin(v),
            "cos" => Math.Cos(v),
            "tan" => Math.Tan(v),
            "asin" => Math.Asin(v),
            "acos" => Math.Acos(v),
            "atan" => Math.Atan(v),
            "sqrt" => Math.Sqrt(v),
            "abs" => Math.Abs(v),
            "ln" => Math.Log(v),
            "log" => Math.Log10(v),
            "exp" => Math.Exp(v),
            "floor" => Math.Floor(v),
            "ceil" => Math.Ceiling(v),
            "round" => Math.Round(v),
            "sign" => Math.Sign(v),
            "logb" => Math.Log(v, extra <= 0 ? 10 : extra),
            _ => double.NaN
        };
    }

    public static Func<double, double> Compile(string expr)
    {
        var src = (expr ?? "").Trim();
        if (src.Length == 0) throw new ArgumentException("表达式为空");
        var p = new Parser(src);
        var node = p.ParseExpression();
        p.ExpectEnd();
        return x => node.Eval(x, 1, 1);
    }

    public static Func<double, double, double, double> Compile3(string expr)
    {
        var p = new Parser((expr ?? "").Trim());
        var node = p.ParseExpression();
        p.ExpectEnd();
        return (x, a, b) => node.Eval(x, a, b);
    }

    private sealed class Parser
    {
        private readonly string _s;
        private int _i;

        public Parser(string s) => _s = s.Replace(" ", "").Replace("×", "*").Replace("÷", "/").Replace("π", "pi");

        public void ExpectEnd()
        {
            if (_i < _s.Length) throw new ArgumentException($"多余字符 '{_s[_i]}'");
        }

        public Node ParseExpression()
        {
            var node = ParseTerm();
            while (_i < _s.Length && (_s[_i] == '+' || _s[_i] == '-'))
            {
                var op = _s[_i++];
                var right = ParseTerm();
                node = new Node { Op = op, L = node, R = right };
            }
            return node;
        }

        private Node ParseTerm()
        {
            var node = ParseUnary();
            while (_i < _s.Length)
            {
                var c = _s[_i];
                if (c == '*' || c == '/')
                {
                    _i++;
                    node = new Node { Op = c, L = node, R = ParseUnary() };
                }
                else if (c == '(' || char.IsDigit(c) || char.IsLetter(c))
                {
                    // 隐式乘法：2x、3sin(x)、(x+1)(x-1)
                    node = new Node { Op = '*', L = node, R = ParseUnary() };
                }
                else break;
            }
            return node;
        }

        private Node ParseUnary()
        {
            if (_i < _s.Length && (_s[_i] == '-' || _s[_i] == '+'))
            {
                var op = _s[_i++];
                var v = ParseUnary();
                return op == '-' ? new Node { Op = '-', L = new Node { Op = 'v', Value = 0 }, R = v } : v;
            }
            return ParsePower();
        }

        private Node ParsePower()
        {
            var b = ParsePrimary();
            if (_i < _s.Length && _s[_i] == '^')
            {
                _i++;
                return new Node { Op = '^', L = b, R = ParseUnary() };
            }
            return b;
        }

        private Node ParsePrimary()
        {
            if (_i >= _s.Length) throw new ArgumentException("表达式不完整");
            var c = _s[_i];

            if (c == '(')
            {
                _i++;
                var inner = ParseExpression();
                if (_i < _s.Length && _s[_i] == ')') _i++;
                return inner;
            }

            if (char.IsDigit(c) || c == '.')
            {
                var start = _i;
                while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.')) _i++;
                var text = _s.Substring(start, _i - start);
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                    throw new ArgumentException($"数字 '{text}' 不对");
                return new Node { Op = 'v', Value = v };
            }

            if (char.IsLetter(c))
            {
                var start = _i;
                while (_i < _s.Length && (char.IsLetterOrDigit(_s[_i]))) _i++;
                var name = _s.Substring(start, _i - start).ToLowerInvariant();

                if (name is "x" or "a" or "b") return new Node { Op = name[0] };
                if (name == "pi") return new Node { Op = 'v', Value = Math.PI };
                if (name == "e") return new Node { Op = 'v', Value = Math.E };

                var node = new Node { Op = 'n', Name = name };
                if (_i < _s.Length && _s[_i] == '(')
                {
                    _i++;
                    node.Arg = ParseExpression();
                    if (_i < _s.Length && _s[_i] == ',')
                    {
                        _i++;
                        node.L = ParseExpression();
                    }
                    if (_i < _s.Length && _s[_i] == ')') _i++;
                }
                else if (name is "sin" or "cos" or "tan" or "sqrt" or "abs")
                {
                    node.Arg = ParsePower();   // sin x
                }
                else throw new ArgumentException($"未知名称 '{name}'");
                return node;
            }

            throw new ArgumentException($"多余字符 '{c}'");
        }
    }
}

/// <summary>形状层：在批注画布之上画图形与函数图像，支持拖建、拖动、撤销。</summary>
public sealed class ShapeLayer : Control
{
    private readonly List<object> _items = new();
    private readonly List<object> _redo = new();
    private ShapeObj? _draft;
    private ShapeObj? _moving;
    private FnPlot? _movingPlot;
    private Point _last;
    private bool _zoomWithWheel = true;

    public ShapeLayer()
    {
        IsHitTestVisible = false;   // 命中统一由 InkSurface 转发
        Focusable = false;
    }

    public ShapeKind? ActiveKind { get; private set; }
    public Color Stroke { get; set; } = Color.Parse("#FF3B30");
    public double StrokeWidth { get; set; } = 3;
    public bool Fill { get; set; }

    public int Count => _items.Count;

    public event Action? Changed;

    public void SetActive(ShapeKind? kind)
    {
        ActiveKind = kind;
        Cursor = kind is null ? new Cursor(StandardCursorType.Arrow) : new Cursor(StandardCursorType.Cross);
    }

    public void Add(ShapeObj shape)
    {
        _items.Add(shape);
        _redo.Clear();
        Changed?.Invoke();
        InvalidateVisual();
    }

    public void Add(FnPlot plot)
    {
        _items.Add(plot);
        _redo.Clear();
        Changed?.Invoke();
        InvalidateVisual();
    }

    public void RemoveLast()
    {
        if (_items.Count == 0) return;
        _redo.Add(_items[^1]);
        _items.RemoveAt(_items.Count - 1);
        Changed?.Invoke();
        InvalidateVisual();
    }

    public void Clear()
    {
        _items.Clear();
        _redo.Clear();
        Changed?.Invoke();
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        foreach (var item in _items)
        {
            switch (item)
            {
                case ShapeObj s: s.Draw(ctx); break;
                case FnPlot f: f.Draw(ctx, new Rect(Bounds.Size)); break;
            }
        }
        _draft?.Draw(ctx);

        if (_draft is not null)
        {
            var box = _draft.Box;
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(120, 46, 196, 166)), 1, new DashStyle(new double[] { 4, 3 }, 0));
            ctx.DrawRectangle(null, pen, new Rect(box.X - 2, box.Y - 2, box.Width + 4, box.Height + 4));
        }
    }

    // ---- 指针从 InkSurface 转发进来（本层不吃命中，笔迹照常画在最上面） ----

    public bool TryPress(Point p)
    {
        _last = p;

        if (ActiveKind is { } kind)
        {
            _draft = new ShapeObj { Kind = kind, A = p, B = p, Stroke = Stroke, Width = StrokeWidth, Fill = Fill };
            InvalidateVisual();
            return true;
        }

        for (var i = _items.Count - 1; i >= 0; i--)
        {
            switch (_items[i])
            {
                case ShapeObj s when s.Hit(p):
                    _moving = s;
                    return true;
                case FnPlot f when NearOrigin(f, p):
                    _movingPlot = f;
                    return true;
            }
        }
        return false;
    }

    public void TryMove(Point p)
    {
        if (_draft is not null)
        {
            _draft.B = p;
            InvalidateVisual();
            return;
        }
        if (_moving is not null)
        {
            _moving.Move(p - _last);
            _last = p;
            InvalidateVisual();
            return;
        }
        if (_movingPlot is not null)
        {
            _movingPlot.Move(p - _last);
            _last = p;
            InvalidateVisual();
        }
    }

    public void TryRelease(Point p)
    {
        if (_draft is not null)
        {
            var d = _draft;
            _draft = null;
            var box = d.Box;
            var ok = d.Kind is ShapeKind.Line or ShapeKind.Arrow
                ? Math.Abs(d.A.X - d.B.X) + Math.Abs(d.A.Y - d.B.Y) > 12
                : box.Width > 6 && box.Height > 6;
            if (ok)
            {
                _items.Add(d);
                _redo.Clear();
                Changed?.Invoke();
            }
            InvalidateVisual();
            return;
        }
        if (_moving is not null || _movingPlot is not null)
        {
            _moving = null;
            _movingPlot = null;
            Changed?.Invoke();
        }
    }

    /// <summary>滚轮缩放函数图像（返回 true 表示这一下滚轮已经被函数图吃掉）。</summary>
    public bool TryWheel(double delta, Point p)
    {
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            if (_items[i] is FnPlot f)
            {
                f.Zoom(delta > 0 ? 1.1 : 1 / 1.1, p);
                InvalidateVisual();
                return true;
            }
        }
        return false;
    }

    private static bool NearOrigin(FnPlot f, Point p) =>
        Math.Abs(p.X - f.Origin.X) <= 46 && Math.Abs(p.Y - f.Origin.Y) <= 46;
}


