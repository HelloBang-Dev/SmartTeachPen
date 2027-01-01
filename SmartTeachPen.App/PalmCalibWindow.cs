using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>
/// 手掌擦校准：在画板上沿手掌外沿描一圈，算出真实手掌面积（cm²），
/// 判定阈值直接按这个面积推出来，不用在设置里瞎猜一个数。
/// </summary>
public sealed class PalmCalibWindow : Window
{
    private readonly Pad _pad = new();

    private Palette P => StpTheme.Current;

    public PalmCalibWindow()
    {
        Title = "手掌擦校准";
        Width = 760;
        Height = 560;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = StpTheme.Brush(Color.Parse("#F7F7F5"));
        Content = BuildBody();
    }

    private Control BuildBody()
    {
        var title = new TextBlock
        {
            Text = "沿手掌外沿描一圈",
            FontSize = 20,
            FontWeight = FontWeight.SemiBold,
            Foreground = StpTheme.Brush(P.Text)
        };
        var hint = new TextBlock
        {
            Text = "把整只手掌（掌心到指根，不用描手指）贴着屏幕按住，慢慢绕一圈，松手后看下面的面积。\n"
                 + "点「重描」可重新来一次；描好点「保存」。",
            FontSize = 12,
            Margin = new Thickness(0, 6, 0, 12),
            TextWrapping = TextWrapping.Wrap,
            Foreground = StpTheme.Brush(P.TextMuted)
        };

        _pad.Height = 300;
        _pad.Margin = new Thickness(0, 0, 0, 12);
        _pad.Changed += UpdateReadout;

        var readout = new TextBlock
        {
            Name = "readout",
            FontSize = 13,
            Foreground = StpTheme.Brush(P.Text)
        };

        var redo = Button("重描", false);
        redo.Click += (_, _) => { _pad.Clear(); UpdateReadout(); };
        var save = Button("保存", true);
        save.Click += (_, _) => { Save(); Close(); };
        var cancel = Button("取消", false);
        cancel.Click += (_, _) => Close();

        var buttons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Children = { redo, cancel, save }
        };

        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(title);
        root.Children.Add(hint);
        root.Children.Add(_pad);
        root.Children.Add(readout);
        root.Children.Add(new Border { Height = 12 });
        root.Children.Add(buttons);
        return root;
    }

    private static Button Button(string text, bool primary) => new()
    {
        Content = text,
        MinWidth = 88,
        Padding = new Thickness(16, 7, 16, 7),
        FontSize = 13,
        CornerRadius = new CornerRadius(6),
        Background = primary ? StpTheme.Brush(StpTheme.Parse("#3A6FF8", Colors.DodgerBlue))
                             : StpTheme.Brush(Color.Parse("#FFFFFF")),
        Foreground = primary ? Brushes.White : StpTheme.Brush(StpTheme.Current.Text),
        BorderBrush = StpTheme.Brush(Color.Parse("#E3E3DF")),
        BorderThickness = new Thickness(1)
    };

    private (double AreaCm2, double RadiusMm, int Count) Measure()
    {
        var hull = PalmDetector.ConvexHull(new List<Point>(_pad.Points));
        if (hull.Count < 3) return (0, 0, _pad.Points.Count);

        var scale = _pad.Scale;                    // DIP → 物理像素
        var mmX = App.PalmMmPerPx * scale;
        var mmY = App.PalmMmPerPx * scale;         // 屏幕像素接近方形，Y 用同一个值
        var areaCm2 = PalmDetector.PolygonArea(hull) * mmX * mmY / 100.0;
        var radiusMm = areaCm2 > 0 ? Math.Sqrt(areaCm2 * 100 / Math.PI) : 0;
        return (areaCm2, radiusMm, _pad.Points.Count);
    }

    private void UpdateReadout()
    {
        var (area, radius, count) = Measure();
        var text = Readout;
        if (text is null) return;
        text.Text = area <= 0
            ? $"已描 {count} 点 —— 围不出形状，请沿着手掌边缘多描几个点"
            : $"已描 {count} 点 ｜ 手掌面积 {area:0} cm² ｜ 等效半径 {radius:0} mm ｜ 判定阈值 {Math.Max(24, radius * 0.45):0} mm";
    }

    private TextBlock? Readout => (Content as StackPanel)?.Children.OfType<TextBlock>()
        .FirstOrDefault(t => t.Name == "readout");

    private void Save()
    {
        var (area, _, count) = Measure();
        if (area < 20 || count < 8)
        {
            App.Capsule?.ShowToast("描得太少，手掌面积算不出来");
            return;
        }
        App.Palm.AreaCm2 = Math.Clamp(area, 30, 400);
        App.Palm.CalibratedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        App.Palm.Save();
        Log.Info($"手掌校准：{App.Palm.AreaCm2:0} cm²，判定半径 {PalmDetector.ThresholdMm(App.Palm):0} mm");
    }

    /// <summary>画板：一边描一边看到轮廓、凸包和等效圆。</summary>
    private sealed class Pad : Control
    {
        private readonly List<Point> _pts = new();
        private bool _down;

        public event Action? Changed;

        public IReadOnlyList<Point> Points => _pts;

        /// <summary>DIP → 物理像素的缩放（本机 125% 就是 1.25）。</summary>
        public double Scale => (VisualRoot as TopLevel)?.RenderScaling ?? 1.0;

        public void Clear()
        {
            _pts.Clear();
            InvalidateVisual();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            _down = true;
            _pts.Clear();
            _pts.Add(e.GetPosition(this));
            e.Pointer.Capture(this);
            InvalidateVisual();
            Changed?.Invoke();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (!_down) return;
            var p = e.GetPosition(this);
            if (_pts.Count > 0 && PalmDetector.Distance(_pts[^1], p) < 2.0) return;   // 别把抖动全记下来
            _pts.Add(p);
            InvalidateVisual();
            Changed?.Invoke();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            _down = false;
            e.Pointer.Capture(null);
            InvalidateVisual();
            Changed?.Invoke();
        }

        public override void Render(DrawingContext ctx)
        {
            var b = new Rect(Bounds.Size);
            ctx.FillRectangle(StpTheme.Brush(Color.Parse("#FFFFFF")), b, 8);
            ctx.DrawRectangle(new Pen(StpTheme.Brush(Color.Parse("#E3E3DF")), 1), b, 8);

            // 1 cm 网格：一眼看出手掌多大
            var cm = 10 / Math.Max(0.01, App.PalmMmPerPx * Scale);
            var grid = new Pen(StpTheme.Brush(Color.Parse("#EFEFEA")), 1);
            for (var x = cm; x < Bounds.Width; x += cm) ctx.DrawLine(grid, new Point(x, 0), new Point(x, Bounds.Height));
            for (var y = cm; y < Bounds.Height; y += cm) ctx.DrawLine(grid, new Point(0, y), new Point(Bounds.Width, y));

            if (_pts.Count == 0)
            {
                var tip = new FormattedText("在这里按住，沿手掌外沿描一圈", System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 13,
                    StpTheme.Brush(StpTheme.Current.TextMuted));
                ctx.DrawText(tip, new Point(16, 14));
                return;
            }

            var stroke = new Pen(StpTheme.Brush(StpTheme.Parse("#3A6FF8", Colors.DodgerBlue)), 2.5);
            for (var i = 1; i < _pts.Count; i++) ctx.DrawLine(stroke, _pts[i - 1], _pts[i]);

            var hull = PalmDetector.ConvexHull(new List<Point>(_pts));
            if (hull.Count >= 3)
            {
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(hull[0], true);
                    for (var i = 1; i < hull.Count; i++) g.LineTo(hull[i]);
                    g.EndFigure(true);
                }
                ctx.DrawGeometry(StpTheme.Brush(Color.Parse("#3A6FF826")), null, geo);

                var (c, r) = PalmDetector.MinCircle(hull);
                ctx.DrawEllipse(null, new Pen(StpTheme.Brush(Color.Parse("#3A6FF8")), 1.5,
                    new DashStyle(new double[] { 4, 3 }, 0)), c, r, r);
            }
        }
    }
}
