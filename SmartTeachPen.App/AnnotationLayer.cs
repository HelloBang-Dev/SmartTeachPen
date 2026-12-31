using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>
/// 批注层：只盖工作区（不盖任务栏），主栏永远压在它上面，Esc 退出。
/// 穿透打开后鼠标点击穿过这一层落到课件上，批注仍留在屏幕上。
/// </summary>
public sealed class AnnotationLayer : Window
{
    private readonly InkSurface _ink;
    private readonly RulerOverlay _ruler;
    private readonly Border _frame;
    private bool _leaving;
    private bool _clickThrough;

    public event Action? ClosedByUser;

    public AnnotationLayer(AppSettings cfg)
    {
        Title = "SmartTeachPen 批注";
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        WindowState = WindowState.Normal;
        Topmost = true;
        ShowInTaskbar = false;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _ink = new InkSurface(cfg);
        _ruler = new RulerOverlay(cfg);
        _ink.Ruler = _ruler;
        _ink.Snap = p => _ruler.Snap(p);

        _frame = new Border
        {
            BorderBrush = StpTheme.Brush(StpTheme.WithAlpha(StpTheme.Current.Accent, 0x55), 0x55),
            BorderThickness = new Thickness(2),
            Child = new Grid { Children = { _ink, _ruler } }
        };

        Content = _frame;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Leave();
                ClosedByUser?.Invoke();
            }
        };
        Closed += (_, _) =>
        {
            if (!_leaving) ClosedByUser?.Invoke();
        };
        Opened += (_, _) => _ruler.ResetPosition();
    }

    /// <summary>铺满主屏工作区（留任务栏），不能用 FullScreen —— 那样任务栏点不到。</summary>
    public void FitToWorkArea()
    {
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        if (screen is null) return;
        var wa = screen.WorkingArea;
        var scale = screen.Scaling <= 0 ? 1 : screen.Scaling;
        Width = wa.Width / scale;
        Height = wa.Height / scale;
        Position = new PixelPoint(wa.X, wa.Y);
    }

    public void Enter()
    {
        _leaving = false;
        FitToWorkArea();
        Show();
        if (Handle != IntPtr.Zero) NativeMethods.TakeFocus(Handle);
        Activate();
        Focus();
    }

    public void Leave()
    {
        _leaving = true;
        Close();
    }

    public void Undo() => _ink.Undo();

    public void Clear() => _ink.Clear();

    public void SetEraser(bool on) => _ink.SetEraser(on);

    public int StrokeCount => _ink.StrokeCount;

    /// <summary>超级恢复：存 / 取上一次板书。</summary>
    public void SaveSession() => _ink.SaveSession();

    public bool RestoreSession() => _ink.RestoreSession();

    public bool HasRestore => _ink.HasRestore;

    public bool ClickThrough => _clickThrough;

    public IntPtr Handle => TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

    /// <summary>尺规：off / line / protractor。</summary>
    public void SetRuler(string mode)
    {
        _ruler.SetMode(mode);
        _ruler.ResetPosition();
    }

    public string RulerMode => _ruler.Mode;

    /// <summary>穿透：批注层不吃鼠标，能一边留着批注一边点下面的课件。</summary>
    public void SetClickThrough(bool on)
    {
        _clickThrough = on;
        if (Handle != IntPtr.Zero) NativeMethods.SetClickThrough(Handle, on);
        _frame.IsVisible = !on;
    }
}
