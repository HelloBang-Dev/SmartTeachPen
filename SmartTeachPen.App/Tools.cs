using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SmartTeachPen.App;

/// <summary>
/// 尺规：直尺（可拖动、滚轮转向，笔碰到尺边会吸附成直线）与量角器（半圆刻度，纯参照）。
/// 自己画，不引第三方控件。
/// </summary>
public sealed class RulerOverlay : Control
{
    private readonly AppSettings _cfg;
    private Point _center;
    private double _angle; // 角度制
    private bool _dragging;

    public RulerOverlay(AppSettings cfg)
    {
        _cfg = cfg;
        IsHitTestVisible = false; // 指针统一由画布转发，尺规不抢命中
    }

    public string Mode { get; private set; } = "off";

    /// <summary>直尺长度（DIP）。</summary>
    public double LineLength { get; set; } = 1200;

    public void SetMode(string mode)
    {
        Mode = mode is "line" or "protractor" ? mode : "off";
        if (Mode == "off") return;
        if (_center == default)
        {
            _center = new Point(Bounds.Width / 2, Bounds.Height / 2);
            if (_center.X <= 0) _center = new Point(900, 600);
        }
        InvalidateVisual();
    }

    public void ResetPosition()
    {
        _center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        _angle = 0;
        InvalidateVisual();
    }

    /// <summary>这一下点是不是落在尺子本体上（落上了就拖尺子，不是就画线）。</summary>
    public bool HitBody(Point p)
    {
        if (Mode == "off") return false;
        if (Mode == "line")
        {
            var rad = _angle * Math.PI / 180;
            var dir = new Vector(Math.Cos(rad), Math.Sin(rad));
            var rel = p - _center;
            var along = rel.X * dir.X + rel.Y * dir.Y;
            var normal = Math.Abs(rel.X * -dir.Y + rel.Y * dir.X);
            return Math.Abs(along) <= LineLength / 2 && normal <= 36;
        }
        var d = Math.Sqrt((p.X - _center.X) * (p.X - _center.X) + (p.Y - _center.Y) * (p.Y - _center.Y));
        return d <= 262;
    }

    public void BeginDrag(Point p) => _dragging = true;

    public void DragTo(Point p)
    {
        if (!_dragging) return;
        _center = p;
        InvalidateVisual();
    }

    public void EndDrag() => _dragging = false;

    public void Rotate(double deg)
    {
        _angle = ((_angle + deg) % 360 + 360) % 360;
        InvalidateVisual();
    }

    /// <summary>笔尖吸附：命中直尺边线就投影到线上，学生用直尺画线不会歪。</summary>
    public Point? Snap(Point p)
    {
        if (Mode != "line") return null;
        var rad = _angle * Math.PI / 180;
        var dir = new Vector(Math.Cos(rad), Math.Sin(rad));
        var rel = p - _center;
        var along = rel.X * dir.X + rel.Y * dir.Y;
        var proj = _center + dir * along;
        var dist = Math.Sqrt((p.X - proj.X) * (p.X - proj.X) + (p.Y - proj.Y) * (p.Y - proj.Y));
        return dist <= _cfg.RulerSnap ? proj : null;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Mode == "off") return;

        if (Mode == "line") DrawLine(context);
        else DrawProtractor(context);
    }

    private void DrawLine(DrawingContext ctx)
    {
        var rad = _angle * Math.PI / 180;
        var dir = new Vector(Math.Cos(rad), Math.Sin(rad));
        var normal = new Vector(-dir.Y, dir.X);
        const double half = 34;

        using (ctx.PushTransform(Matrix.CreateTranslation(_center.X, _center.Y) * Matrix.CreateRotation(rad)))
        {
            var body = new Rect(-LineLength / 2, -half, LineLength, half * 2);
            ctx.DrawRectangle(new SolidColorBrush(Color.Parse("#B3FFFFFF")), new Pen(StpTheme.Brush(Color.Parse("#33202020")), 1), body, 6, 6);

            // 刻度：每 10 DIP 一根短线，每 50 DIP 一根长线
            var tick = new Pen(StpTheme.Brush(Color.Parse("#8A202020")), 1);
            for (var x = -LineLength / 2 + 10; x < LineLength / 2; x += 10)
            {
                var longTick = Math.Abs(x % 50) < 0.01;
                var h = longTick ? 14.0 : 8.0;
                ctx.DrawLine(tick, new Point(x, half - 2), new Point(x, half - 2 - h));
            }

            // 中间一条辅助线，就是吸附的那条边
            ctx.DrawLine(new Pen(StpTheme.Brush(StpTheme.Current.Accent, 0xAA), 1.5),
                new Point(-LineLength / 2, 0), new Point(LineLength / 2, 0));
        }
    }

    private void DrawProtractor(DrawingContext ctx)
    {
        var r = 260.0;
        using (ctx.PushTransform(Matrix.CreateTranslation(_center.X, _center.Y) * Matrix.CreateRotation((_angle + 180) * Math.PI / 180)))
        {
            ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#99FFFFFF")), new Pen(StpTheme.Brush(Color.Parse("#33202020")), 1),
                new Point(0, 0), r, r);

            var pen = new Pen(StpTheme.Brush(Color.Parse("#8A202020")), 1);
            for (var deg = 0; deg <= 180; deg += 5)
            {
                var a = deg * Math.PI / 180 - Math.PI / 2;
                var inner = deg % 30 == 0 ? r - 26 : r - 14;
                ctx.DrawLine(pen,
                    new Point(Math.Cos(a) * inner, Math.Sin(a) * inner),
                    new Point(Math.Cos(a) * r, Math.Sin(a) * r));
            }

            var centerPen = new Pen(StpTheme.Brush(StpTheme.Current.Accent, 0xCC), 1.5);
            ctx.DrawLine(centerPen, new Point(0, 0), new Point(r, 0));
            ctx.DrawEllipse(StpTheme.Brush(StpTheme.Current.Accent), null, new Point(0, 0), 3, 3);
        }
    }
}

/// <summary>抓屏：Win32 GDI 拿 BGRA 像素，直接建 WriteableBitmap，不依赖 System.Drawing。</summary>
public static class ScreenCapture
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public int bmiColors;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines, byte[] bits, ref BITMAPINFO bmi, uint usage);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);

    private const uint SRCCOPY = 0x00CC0020;
    private const uint DIB_RGB_COLORS = 0;

    /// <summary>抓一块屏幕（像素坐标）。</summary>
    public static CapturedShot? Capture(PixelRect area)
    {
        if (area.Width <= 0 || area.Height <= 0) return null;

        var screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return null;
        var memDc = CreateCompatibleDC(screenDc);
        var bmp = CreateCompatibleBitmap(screenDc, area.Width, area.Height);
        var old = SelectObject(memDc, bmp);
        CapturedShot? result = null;
        try
        {
            if (!BitBlt(memDc, 0, 0, area.Width, area.Height, screenDc, area.X, area.Y, SRCCOPY)) return null;

            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = area.Width,
                    biHeight = -area.Height, // 负数 = 自上而下
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                }
            };

            var stride = area.Width * 4;
            var buffer = new byte[stride * area.Height];
            if (GetDIBits(memDc, bmp, 0, (uint)area.Height, buffer, ref bmi, DIB_RGB_COLORS) == 0) return null;

            result = new CapturedShot { Bgra = buffer, Width = area.Width, Height = area.Height };
        }
        catch (Exception ex) { Log.Error("抓屏失败", ex); }
        finally
        {
            SelectObject(memDc, old);
            DeleteObject(bmp);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
        return result;
    }

    public static PixelRect WorkAreaPixels(Window any)
    {
        var screen = any.Screens.Primary ?? any.Screens.All.FirstOrDefault();
        if (screen is null) return new PixelRect(0, 0, 1920, 1080);
        return screen.WorkingArea;
    }

    public static PixelRect FullPixels(Window any)
    {
        var screen = any.Screens.Primary ?? any.Screens.All.FirstOrDefault();
        if (screen is null) return new PixelRect(0, 0, 1920, 1080);
        return new PixelRect(screen.Bounds.X, screen.Bounds.Y, screen.Bounds.Width, screen.Bounds.Height);
    }
}

/// <summary>一次抓屏的原始像素（BGRA，自上而下）。显示就转 Bitmap，进剪贴板就转 DIB。</summary>
public sealed class CapturedShot
{
    public required byte[] Bgra { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }

    public WriteableBitmap ToBitmap()
    {
        var bmp = new WriteableBitmap(new PixelSize(Width, Height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var fb = bmp.Lock();
        var stride = Width * 4;
        for (var y = 0; y < Height; y++)
            Marshal.Copy(Bgra, y * stride, fb.Address + y * fb.RowBytes, stride);
        return bmp;
    }
}

/// <summary>Avalonia 12 的剪贴板接口换成了 DataTransfer，这里直接走 Win32，稳定。</summary>
public static class ClipboardNative
{
    private const uint CfDib = 8;
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;

    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr hMem);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr hMem);

    /// <summary>把 BGRA 像素按 CF_DIB 格式放进剪贴板，粘到画图/文档里就是图片。</summary>
    public static bool PutImage(byte[] bgra, int width, int height)
    {
        try
        {
            const int headerSize = 40; // BITMAPINFOHEADER
            var stride = width * 4;
            var total = headerSize + stride * height;

            var hMem = GlobalAlloc(GmemMoveable, (UIntPtr)total);
            if (hMem == IntPtr.Zero) return false;
            var ptr = GlobalLock(hMem);
            if (ptr == IntPtr.Zero) return false;

            var buffer = new byte[total];
            BitConverter.GetBytes(headerSize).CopyTo(buffer, 0);
            BitConverter.GetBytes(width).CopyTo(buffer, 4);
            BitConverter.GetBytes(height).CopyTo(buffer, 8);
            BitConverter.GetBytes((short)1).CopyTo(buffer, 12);
            BitConverter.GetBytes((short)32).CopyTo(buffer, 14);
            BitConverter.GetBytes(0).CopyTo(buffer, 16); // BI_RGB
            BitConverter.GetBytes(stride * height).CopyTo(buffer, 20);

            for (var y = 0; y < height; y++)
            {
                var src = (height - 1 - y) * stride; // DIB 要自下而上
                Buffer.BlockCopy(bgra, src, buffer, headerSize + y * stride, stride);
            }

            Marshal.Copy(buffer, 0, ptr, total);
            GlobalUnlock(hMem);

            if (!OpenClipboard(IntPtr.Zero)) return false;
            try
            {
                EmptyClipboard();
                SetClipboardData(CfDib, hMem);
            }
            finally { CloseClipboard(); }
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("写剪贴板位图失败", ex);
            return false;
        }
    }

    public static bool PutText(string text)
    {
        try
        {
            if (!OpenClipboard(IntPtr.Zero)) return false;
            try
            {
                EmptyClipboard();
                var bytes = System.Text.Encoding.Unicode.GetBytes(text + "\0");
                var hMem = GlobalAlloc(GmemMoveable, (UIntPtr)bytes.Length);
                if (hMem == IntPtr.Zero) return false;
                var ptr = GlobalLock(hMem);
                if (ptr == IntPtr.Zero) return false;
                Marshal.Copy(bytes, 0, ptr, bytes.Length);
                GlobalUnlock(hMem);
                SetClipboardData(CfUnicodeText, hMem);
                return true;
            }
            finally { CloseClipboard(); }
        }
        catch (Exception ex)
        {
            Log.Error("写剪贴板文本失败", ex);
            return false;
        }
    }
}

/// <summary>定格：把当前屏幕拍下来铺成一层，讲课时画面就不动了；点一下或 Esc 恢复。</summary>
public sealed class FreezeLayer : Window
{
    public FreezeLayer(CapturedShot shot, PixelRect area, double scaling)
    {
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Black;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        WindowState = WindowState.Normal;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = area.Width / scaling;
        Height = area.Height / scaling;
        Position = new PixelPoint(area.X, area.Y);

        Content = new Image
        {
            Source = shot.ToBitmap(),
            Stretch = Stretch.Fill
        };

        PointerPressed += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Opened += (_, _) => Dispatcher.UIThread.Post(() => Focus(), DispatcherPriority.Loaded);
    }
}

/// <summary>截图：全屏压暗，框一块，进剪贴板 + 存到 data\screenshots。</summary>
public sealed class SnipLayer : Window
{
    private readonly CapturedShot _full;
    private readonly PixelRect _area;
    private readonly double _scaling;
    private readonly Action<string?> _done;
    private readonly Canvas _canvas = new();
    private readonly Border _rect;
    private readonly TextBlock _hint;
    private Point _start;
    private bool _dragging;

    public SnipLayer(CapturedShot full, PixelRect area, double scaling, Action<string?> done)
    {
        _full = full;
        _area = area;
        _scaling = scaling;
        _done = done;

        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        WindowState = WindowState.Normal;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Cursor = new Cursor(StandardCursorType.Cross);
        Width = area.Width / scaling;
        Height = area.Height / scaling;
        Position = new PixelPoint(area.X, area.Y);

        _rect = new Border
        {
            BorderBrush = StpTheme.Brush(StpTheme.Current.Accent),
            BorderThickness = new Thickness(2),
            Background = new SolidColorBrush(Color.Parse("#334C8DFF")),
            IsVisible = false
        };
        _hint = Ui.Label("按住左键框选截图区域 · Esc 取消", 13, Brushes.White);
        Canvas.SetLeft(_hint, 24);
        Canvas.SetTop(_hint, 20);
        var hintBg = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.Parse("#B3000000")),
            Padding = new Thickness(12, 6),
            Child = _hint
        };
        Canvas.SetLeft(hintBg, 24);
        Canvas.SetTop(hintBg, 18);

        _canvas.Children.Add(_rect);
        _canvas.Children.Add(hintBg);
        Content = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#66000000")),
            Child = _canvas
        };

        PointerPressed += (_, e) =>
        {
            if (!Ui.IsPress(e, this)) return;
            _start = e.GetPosition(this);
            _dragging = true;
            _rect.IsVisible = true;
            Canvas.SetLeft(_rect, _start.X);
            Canvas.SetTop(_rect, _start.Y);
            _rect.Width = 0;
            _rect.Height = 0;
        };
        PointerMoved += (_, e) =>
        {
            if (!_dragging) return;
            var p = e.GetPosition(this);
            Canvas.SetLeft(_rect, Math.Min(_start.X, p.X));
            Canvas.SetTop(_rect, Math.Min(_start.Y, p.Y));
            _rect.Width = Math.Abs(p.X - _start.X);
            _rect.Height = Math.Abs(p.Y - _start.Y);
        };
        PointerReleased += (_, e) =>
        {
            if (!_dragging) return;
            _dragging = false;
            var p = e.GetPosition(this);
            var x = (int)(Math.Min(_start.X, p.X) * _scaling);
            var y = (int)(Math.Min(_start.Y, p.Y) * _scaling);
            var w = (int)(Math.Abs(p.X - _start.X) * _scaling);
            var h = (int)(Math.Abs(p.Y - _start.Y) * _scaling);
            Close();
            if (w < 8 || h < 8) { _done(null); return; }
            _done(SaveCrop(new PixelRect(_area.X + x, _area.Y + y, w, h)));
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); _done(null); } };
    }

    private string? SaveCrop(PixelRect crop)
    {
        try
        {
            var shot = ScreenCapture.Capture(crop);
            if (shot is null) return null;

            // 跟着设置里的「截图目录」走，改目录后新截图立刻换个地方存
            var dir = App.Settings.ScreenshotDir;
            if (string.IsNullOrWhiteSpace(dir)) dir = AppPaths.Screenshots;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"snip-{DateTime.Now:yyyyMMdd-HHmmss}.png");
            shot.ToBitmap().Save(path);
            ClipboardNative.PutImage(shot.Bgra, shot.Width, shot.Height);
            return path;
        }
        catch (Exception ex)
        {
            Log.Error("保存截图失败", ex);
            return null;
        }
    }
}




