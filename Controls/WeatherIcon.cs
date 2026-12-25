using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace SmartTeachPen.Controls;

/// <summary>天气图标：与 ClassIsland 同款图标包（Lucide / Fluent Design / SF Symbols / 纯文本）。
/// 图标全部为内置矢量绘制，不依赖外部字体或图片资源。</summary>
public sealed class WeatherIcon : FrameworkElement
{
    public static readonly DependencyProperty ConditionProperty = DependencyProperty.Register(
        nameof(Condition), typeof(string), typeof(WeatherIcon),
        new FrameworkPropertyMetadata("clear", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PackProperty = DependencyProperty.Register(
        nameof(Pack), typeof(string), typeof(WeatherIcon),
        new FrameworkPropertyMetadata("lucide", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IconBrushProperty = DependencyProperty.Register(
        nameof(IconBrush), typeof(Brush), typeof(WeatherIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>clear / partly / cloudy / rain / heavyrain / thunder / snow / fog / wind</summary>
    public string Condition
    {
        get => (string)GetValue(ConditionProperty);
        set => SetValue(ConditionProperty, value);
    }

    /// <summary>lucide / fluent / sf / text</summary>
    public string Pack
    {
        get => (string)GetValue(PackProperty);
        set => SetValue(PackProperty, value);
    }

    public Brush? IconBrush
    {
        get => (Brush?)GetValue(IconBrushProperty);
        set => SetValue(IconBrushProperty, value);
    }

    public WeatherIcon()
    {
        SnapsToDevicePixels = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2) return;
        double side = Math.Min(w, h);
        double pad = side * 0.04;
        var box = new Rect((w - side) / 2 + pad, (h - side) / 2 + pad, side - pad * 2, side - pad * 2);
        var fg = IconBrush ?? (TryFindResource("MdOnSurface") as Brush) ?? Brushes.Black;
        var bg = (TryFindResource("MdSurface") as Brush) ?? Brushes.White;
        WeatherGlyph.Draw(dc, Condition, Pack, box, fg, bg, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }
}

/// <summary>各图标包的矢量画法。</summary>
public static class WeatherGlyph
{
    public static readonly (string Key, string Label)[] Catalog =
    {
        ("clear", "晴"), ("partly", "多云"), ("cloudy", "阴"), ("rain", "小雨"),
        ("heavyrain", "大雨"), ("thunder", "雷阵雨"), ("snow", "雪"), ("fog", "雾"), ("wind", "风")
    };

    public static string LabelOf(string? condition)
    {
        var k = (condition ?? "clear").Trim().ToLowerInvariant();
        foreach (var (key, label) in Catalog)
            if (key == k) return label;
        return "晴";
    }

    static readonly Dictionary<string, Geometry> Geo = new();
    static Geometry G(string key, string data)
    {
        if (!Geo.TryGetValue(key, out var g))
            Geo[key] = g = Geometry.Parse(data);
        return g;
    }

    const string CloudPath = "M18 10h-1.26A8 8 0 1 0 9 20h9a5 5 0 0 0 0-10z";
    const string BoltPath = "M13.2 12.4 9 18.9h3.4L11 23.4l4.7-6.9h-3.2z";
    const string DropPath = "M12 2.69l5.66 5.66a8 8 0 1 1-11.31 0z";

    public static void Draw(DrawingContext dc, string? condition, string? pack, Rect box,
                            Brush fg, Brush bg, double pixelsPerDip)
    {
        var cond = (condition ?? "clear").Trim().ToLowerInvariant();
        var p = Normalize(pack);

        if (p == "text")
        {
            DrawText(dc, cond, box, fg, pixelsPerDip);
            return;
        }

        double s = box.Width / 24.0;
        dc.PushTransform(new TranslateTransform(box.X, box.Y));
        dc.PushTransform(new ScaleTransform(s, s));

        if (p == "fluent") DrawFluent(dc, cond, bg);
        else DrawStroke(dc, cond, p == "sf" ? 2.2 : 1.85, fg, bg, p == "sf");

        dc.Pop();
        dc.Pop();
    }

    public static string Normalize(string? pack) => (pack ?? "lucide").Trim().ToLowerInvariant() switch
    {
        "fluent" or "fluentdesign" or "fluent design" => "fluent",
        "sf" or "sfsymbols" or "sf symbols" => "sf",
        "text" or "纯文本" => "text",
        _ => "lucide"
    };

    // ---------------- 线稿（Lucide / SF Symbols） ----------------

    static void DrawStroke(DrawingContext dc, string cond, double thickness, Brush fg, Brush bg, bool sf)
    {
        var pen = new Pen(fg, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        var haloPen = new Pen(bg, thickness + 2.6)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        var thinPen = new Pen(fg, Math.Max(1.2, thickness * 0.8))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        var cloud = G("cloud", CloudPath);
        var sunPen = pen;

        void Sun(double cx, double cy, double r, double rayIn, double rayOut, bool filled)
        {
            if (filled)
                dc.DrawEllipse(fg, null, new Point(cx, cy), r * 0.8, r * 0.8);
            else
                dc.DrawEllipse(null, sunPen, new Point(cx, cy), r, r);

            for (int i = 0; i < 8; i++)
            {
                double a = Math.PI / 4 * i;
                var p1 = new Point(cx + Math.Cos(a) * rayIn, cy + Math.Sin(a) * rayIn);
                var p2 = new Point(cx + Math.Cos(a) * rayOut, cy + Math.Sin(a) * rayOut);
                dc.DrawLine(sunPen, p1, p2);
            }
        }

        // 先铺一层背景色描边，把下层（太阳/闪电）和云分开，避免细线糊成一团
        void Cloud(double dx = 0, double dy = 0, double scale = 1, bool halo = false)
        {
            dc.PushTransform(new TranslateTransform(dx, dy));
            if (Math.Abs(scale - 1) > 0.001)
                dc.PushTransform(new ScaleTransform(scale, scale));
            if (halo) dc.DrawGeometry(null, haloPen, cloud);
            dc.DrawGeometry(null, pen, cloud);
            if (Math.Abs(scale - 1) > 0.001) dc.Pop();
            dc.Pop();
        }

        void Drops(int count)
        {
            for (int i = 0; i < count; i++)
            {
                double x = 6.8 + i * (10.4 / Math.Max(1, count - 1));
                dc.DrawLine(pen, new Point(x, 19.4), new Point(x - 1.3, 22.8));
            }
        }

        void Snowflakes(int count)
        {
            for (int i = 0; i < count; i++)
            {
                double cx = 6.6 + i * (5.4);
                double cy = 21.4, r = 2.6;
                for (int k = 0; k < 3; k++)
                {
                    double a = Math.PI / 3 * k;
                    dc.DrawLine(thinPen,
                        new Point(cx - Math.Cos(a) * r, cy - Math.Sin(a) * r),
                        new Point(cx + Math.Cos(a) * r, cy + Math.Sin(a) * r));
                }
            }
        }

        switch (cond)
        {
            case "clear":
                Sun(12, 12, sf ? 4.2 : 4.0, 6.6, 9.2, sf);
                break;

            case "partly":
                Sun(7.2, 6.2, sf ? 2.3 : 2.2, 3.8, 5.2, sf);
                Cloud(4.8, 5.4, 0.74, halo: true);
                break;

            case "cloudy":
                if (sf)
                {
                    Cloud(-1.6, -2.6, 0.6);
                    Cloud(2.6, 3.4, 0.78, halo: true);
                }
                else Cloud();
                break;

            case "rain":
                Cloud(0, -2.4, 0.92);
                Drops(3);
                break;

            case "heavyrain":
                Cloud(0, -3.0, 0.88);
                Drops(5);
                break;

            case "thunder":
                Cloud(0, -4.2, 0.84);
                dc.DrawGeometry(null, haloPen, G("bolt", BoltPath));
                dc.DrawGeometry(null, pen, G("bolt", BoltPath));
                break;

            case "snow":
                Cloud(0, -3.2, 0.9);
                Snowflakes(3);
                break;

            case "fog":
                Cloud(0, -5.0, 0.82);
                for (int i = 0; i < 3; i++)
                {
                    double y = 17.2 + i * 3.0;
                    double x1 = i == 1 ? 2.8 : 4.4;
                    double x2 = i == 1 ? 21.2 : 19.4;
                    dc.DrawLine(pen, new Point(x1, y), new Point(x2, y));
                }
                break;

            case "wind":
                dc.DrawGeometry(null, pen, G("wind1", "M3 9h11a2.6 2.6 0 1 0-2.6-2.6"));
                dc.DrawGeometry(null, pen, G("wind2", "M3 14h15a2.6 2.6 0 1 1-2.6 2.6"));
                dc.DrawGeometry(null, pen, G("wind3", "M3 19h8.4"));
                break;

            default:
                Sun(12, 12, 4.0, 6.6, 9.2, sf);
                break;
        }
    }

    // ---------------- Fluent Design（实色填充） ----------------

    static void DrawFluent(DrawingContext dc, string cond, Brush bg)
    {
        var sun = new SolidColorBrush(Color.FromRgb(0xF5, 0xA5, 0x23));
        var cloudBrush = new SolidColorBrush(Color.FromRgb(0x9F, 0xB0, 0xBF));
        var dropBrush = new SolidColorBrush(Color.FromRgb(0x4F, 0xA3, 0xE3));
        var boltBrush = new SolidColorBrush(Color.FromRgb(0xF2, 0xC2, 0x30));
        var snowBrush = new SolidColorBrush(Color.FromRgb(0x8E, 0xD4, 0xFF));
        var cloudLight = new SolidColorBrush(Color.FromRgb(0xC5, 0xD1, 0xDB));
        sun.Freeze(); cloudBrush.Freeze(); dropBrush.Freeze(); boltBrush.Freeze(); snowBrush.Freeze(); cloudLight.Freeze();

        var meta = G("cloud", CloudPath);
        var cloudPen = new Pen(bg, 1.6) { LineJoin = PenLineJoin.Round };

        void Sun(double cx, double cy, double r, double rayIn, double rayOut)
        {
            dc.DrawEllipse(sun, null, new Point(cx, cy), r, r);
            var rayPen = new Pen(sun, 1.7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            for (int i = 0; i < 8; i++)
            {
                double a = Math.PI / 4 * i;
                dc.DrawLine(rayPen,
                    new Point(cx + Math.Cos(a) * rayIn, cy + Math.Sin(a) * rayIn),
                    new Point(cx + Math.Cos(a) * rayOut, cy + Math.Sin(a) * rayOut));
            }
        }

        void Cloud(double dx = 0, double dy = 0, double scale = 1, Brush? brush = null, bool outline = true)
        {
            dc.PushTransform(new TranslateTransform(dx, dy));
            if (Math.Abs(scale - 1) > 0.001)
                dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawGeometry(brush ?? cloudBrush, outline ? cloudPen : null, meta);
            if (Math.Abs(scale - 1) > 0.001) dc.Pop();
            dc.Pop();
        }

        void Drops(int count, Brush brush)
        {
            var pen = new Pen(brush, 1.9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            for (int i = 0; i < count; i++)
            {
                double x = 6.8 + i * (10.4 / Math.Max(1, count - 1));
                dc.DrawLine(pen, new Point(x, 19.4), new Point(x - 1.3, 22.8));
            }
        }

        switch (cond)
        {
            case "clear":
                Sun(12, 12, 4.4, 7.0, 9.4);
                break;
            case "partly":
                Sun(7.2, 6.2, 2.4, 3.9, 5.3);
                Cloud(4.8, 5.4, 0.74);
                break;
            case "cloudy":
                Cloud(-1.4, -2.8, 0.58, cloudLight, outline: false);
                Cloud(2.6, 3.2, 0.8);
                break;
            case "rain":
                Cloud(0, -2.4, 0.92);
                Drops(3, dropBrush);
                break;
            case "heavyrain":
                Cloud(0, -3.0, 0.88);
                Drops(5, dropBrush);
                break;
            case "thunder":
                Cloud(0, -4.2, 0.84);
                dc.DrawGeometry(boltBrush, null, G("bolt", BoltPath));
                break;
            case "snow":
                Cloud(0, -3.2, 0.9);
                for (int i = 0; i < 3; i++)
                {
                    double cx = 6.8 + i * 5.2, cy = 21.6;
                    dc.DrawEllipse(snowBrush, null, new Point(cx, cy), 1.7, 1.7);
                }
                break;
            case "fog":
                Cloud(0, -5.0, 0.82);
                var fogPen = new Pen(cloudBrush, 2.1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(fogPen, new Point(4.4, 17.2), new Point(19.4, 17.2));
                dc.DrawLine(fogPen, new Point(2.8, 20.2), new Point(21.2, 20.2));
                dc.DrawLine(fogPen, new Point(4.4, 23.2), new Point(17.4, 23.2));
                break;
            case "wind":
                var wpen = new Pen(cloudBrush, 2.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawGeometry(null, wpen, G("wind1", "M3 9h11a2.6 2.6 0 1 0-2.6-2.6"));
                dc.DrawGeometry(null, wpen, G("wind2", "M3 14h15a2.6 2.6 0 1 1-2.6 2.6"));
                dc.DrawGeometry(null, wpen, G("wind3", "M3 19h8.4"));
                break;
            default:
                Sun(12, 12, 4.4, 7.0, 9.4);
                break;
        }
    }

    // ---------------- 纯文本 ----------------

    static void DrawText(DrawingContext dc, string cond, Rect box, Brush fg, double ppd)
    {
        var text = LabelOf(cond);
        double size = Math.Max(8, box.Height * 0.38);
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("HarmonyOS Sans SC, Microsoft YaHei UI, Segoe UI"), FontStyles.Normal,
                FontWeights.SemiBold, FontStretches.Normal), size, fg, ppd);
        dc.DrawText(ft, new Point(box.X + (box.Width - ft.Width) / 2, box.Y + (box.Height - ft.Height) / 2));
    }
}


