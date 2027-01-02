using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace SmartTeachPen.App;

/// <summary>
/// 强调特效，跟 ClassIsland 的提醒强调特效同一套参数，但只渲染屏幕顶部：
/// 窗口只占「屏幕最顶上一块居中条带」（默认屏高 1/3），圆心钉在顶部正中，
/// 600 ms 内 scale 0→1（QuadraticEaseIn）、同时 opacity 1→0（SineEaseIn），750 ms 收工关窗。
/// 看上去就是一圈强调色光晕从顶栏正中往外、往下铺开，下半屏完全不受影响。
/// 动画走渲染线程的 Composition（同 CI），不吃 UI 线程；窗口只加 WS_EX_TRANSPARENT，不抢焦点、不挡点击。
/// </summary>
public sealed class ScreenRipple : Window
{
    private static DateTime _lastPlay;

    /// <summary>播放一次（不阻塞调用方）。900 ms 内重复调用只播一次，免得点名时来回叠波浪。</summary>
    public static void Play()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastPlay).TotalMilliseconds < 900) return;
        _lastPlay = now;
        PlayWindow();
    }

    private static void PlayWindow()
    {
        try
        {
            var win = new ScreenRipple();
            var screen = win.Screens.Primary ?? win.Screens.All.FirstOrDefault();
            if (screen is null) { win.Close(); return; }

            var bounds = screen.Bounds;                 // 物理像素
            var scale = screen.Scaling <= 0 ? 1 : screen.Scaling;
            var w = bounds.Width / scale;               // 逻辑像素（Avalonia 单位）
            var h = bounds.Height / scale;

            // 整屏铺满，但圆心钉在屏幕顶端正中：光晕从顶栏正中往下、往两边铺满全屏
            var cx = w / 2;
            var cy = 0;
            var r = Math.Ceiling(Math.Sqrt(cx * cx + h * h));   // 到下面两个角的最远距离

            win.Setup(w, h, bounds, cx, cy, r);
            win.Show();
            win.Begin(r);
        }
        catch (Exception ex) { Log.Error("强调特效播放失败", ex); }
    }

    private readonly Ellipse _ring = new();
    private readonly Canvas _canvas = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private IDisposable? _closer;

    private ScreenRipple()
    {
        Title = "强调特效";
        SystemDecorations = SystemDecorations.None;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        CanMinimize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Content = _canvas;

        Opened += (_, _) =>
        {
            // 只加 WS_EX_TRANSPARENT：点击穿透，但窗口仍走正常合成，截图/录屏都抓得到
            var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd != IntPtr.Zero) NativeMethods.SetTransparentOnly(hwnd, true);
        };
    }

    private void Setup(double w, double h, PixelRect bounds, double cx, double cy, double r)
    {
        Width = w;
        Height = h;
        Position = new PixelPoint(bounds.X, bounds.Y);   // 顶到屏幕最上沿

        _ring.Width = r * 2;
        _ring.Height = r * 2;
        _ring.Fill = StpTheme.Brush(StpTheme.Current.Accent);
        _ring.Opacity = 1;
        Canvas.SetLeft(_ring, cx - r);
        Canvas.SetTop(_ring, cy - r);                    // 圆心钉在顶边中点，上半截被条带裁掉
        _canvas.Children.Add(_ring);
    }

    private void Begin(double r)
    {
        // 时长照 CI 原值 600ms；调试时可用环境变量拉长便于核对（正式运行不设）
        var dur = 600.0;
        if (int.TryParse(Environment.GetEnvironmentVariable("STP_RIPPLE_MS"), out var envMs) && envMs > 0) dur = envMs;
        Log.Info($"强调特效播放：顶部居中 ({Position.X},{Position.Y}) 条带 {Width}×{Height} 半径 {r:0}");

        var visual = ElementComposition.GetElementVisual(_ring);
        if (visual is null)
        {
            // 拿不到合成视觉就停一下直接关，绝不留一块不懂事的色块在屏幕上
            _closer = DispatcherTimer.RunOnce(Close, TimeSpan.FromMilliseconds(dur * 1.25));
            return;
        }

        // 以椭圆自身中心为缩放原点（元素坐标里就是 (r, r)）
        visual.CenterPoint = new Vector3D(r, r, 0);
        visual.Scale = new Vector3D(0, 0, 1);
        visual.Opacity = 1f;

        var compositor = visual.Compositor;

        var scaleAnim = compositor.CreateVector3DKeyFrameAnimation();
        scaleAnim.InsertKeyFrame(0f, new Vector3D(0, 0, 1));
        scaleAnim.InsertKeyFrame(1f, new Vector3D(1, 1, 1), new QuadraticEaseIn());
        scaleAnim.Duration = TimeSpan.FromMilliseconds(dur);
        visual.StartAnimation(nameof(visual.Scale), scaleAnim);

        var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
        opacityAnim.InsertKeyFrame(0f, 1f);
        opacityAnim.InsertKeyFrame(1f, 0f, new SineEaseIn());
        opacityAnim.Duration = TimeSpan.FromMilliseconds(dur);
        visual.StartAnimation(nameof(visual.Opacity), opacityAnim);

        _closer = DispatcherTimer.RunOnce(Close, TimeSpan.FromMilliseconds(dur * 1.25));
    }

    protected override void OnClosed(EventArgs e)
    {
        _closer?.Dispose();
        _closer = null;
        base.OnClosed(e);
    }
}


