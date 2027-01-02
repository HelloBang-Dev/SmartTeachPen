using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace SmartTeachPen.App;

/// <summary>托盘菜单的一行。</summary>
public sealed record TrayMenuRow(string Glyph, string Text, Action Act, bool Check = false, Func<bool>? IsChecked = null, bool GapBefore = false);

/// <summary>
/// 托盘弹出的自绘菜单：圆角卡片、每行 34px、统一 15px 单色矢量图标、hover 高亮、右侧勾选。
/// 不用系统原生菜单，是因为原生菜单的小图标会被缩放糊掉、行距也不受控。
/// </summary>
public sealed class TrayFlyout : Window
{
    private readonly Palette _p = StpTheme.Current;

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out WinPoint p);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int w, int h, uint flags);

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001, SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040;

    [StructLayout(LayoutKind.Sequential)]
    private struct WinPoint { public int X; public int Y; }

    private readonly bool _keepOpen;

    public TrayFlyout(IReadOnlyList<TrayMenuRow> rows, bool keepOpen = false)
    {
        _keepOpen = keepOpen;
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.Height;
        Width = 246;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var stack = new StackPanel { Spacing = 0, Margin = new Thickness(5, 5, 5, 6) };
        stack.Children.Add(Brand());

        foreach (var row in rows)
        {
            if (row.GapBefore)
                stack.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(10, 4, 10, 4),
                    Background = StpTheme.Brush(_p.Border, 0x99)
                });
            stack.Children.Add(Row(row));
        }

        Content = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = StpTheme.Brush(_p.Surface),
            BorderBrush = StpTheme.Brush(_p.Border),
            BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(new BoxShadow
            {
                OffsetX = 0,
                OffsetY = 6,
                Blur = 22,
                Color = Color.Parse("#33000000")
            }),
            Child = stack
        };

        Deactivated += (_, _) =>
        {
            if (!_armed || _keepOpen) return;
            // 刚弹出来就被别的窗口抢焦点时别急着关：再确认一次是否真的不活跃了
            DispatcherTimer.RunOnce(() => { if (!IsActive) Close(); }, TimeSpan.FromMilliseconds(260));
        };
        Activated += (_, _) => _armed = true;
        Opened += (_, _) =>
        {
            Place();
            Topmost = false;
            Topmost = true;
            Log.Info($"托盘菜单位置 {Position} 尺寸 {Bounds.Width}x{Bounds.Height}");
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private bool _armed;

    /// <summary>贴着鼠标弹出来：菜单右下角压在托盘图标上方。</summary>
    public void ShowNearCursor()
    {
        Show();
        Activate();
        Place();
        DispatcherTimer.RunOnce(Place, TimeSpan.FromMilliseconds(80));
        DispatcherTimer.RunOnce(Place, TimeSpan.FromMilliseconds(200));
        Log.Info($"托盘菜单：已弹出 {Bounds}");
    }

    private void Place()
    {
        // 非 Windows 没有全局光标查询，直接贴右下角托盘区
        var p = default(WinPoint);
        var hasCursor = PlatformBridge.IsWindows && GetCursorPos(out p);
        var scr = Screens.Primary ?? Screens.All.FirstOrDefault();
        var s = scr?.Scaling ?? 1;
        if (s <= 0) s = 1;
        var wa = scr?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);
        var w = (int)Math.Ceiling((Bounds.Width > 2 ? Bounds.Width : Width) * s);
        var h = (int)Math.Ceiling(Math.Max(Bounds.Height, 120) * s);
        // 锚点：鼠标在屏幕右下角（托盘区）就用鼠标，否则一律贴右下角托盘上方，
        // 免得菜单跟着鼠标漂到屏幕左边去。
        var cx = hasCursor ? p.X : wa.X + wa.Width - 8;
        var cy = hasCursor ? p.Y : wa.Y + wa.Height - 8;
        var nearTray = cy > wa.Y + wa.Height * 0.7 && cx > wa.X + wa.Width * 0.5;
        if (!nearTray)
        {
            cx = wa.X + wa.Width - 8;
            cy = wa.Y + wa.Height - 8;
        }
        var x = cx - w + (int)(14 * s);
        var y = cy - h - (int)(10 * s);
        // 别压在悬浮主栏上：主栏在右边就把菜单挪到它左边
        if (App.Capsule is { } capsule)
        {
            var cw = (int)Math.Ceiling(capsule.Bounds.Width * s);
            var ch = (int)Math.Ceiling(capsule.Bounds.Height * s);
            var cLeft = capsule.Position.X;
            var cTop = capsule.Position.Y;
            var overlapX = x + w > cLeft - (int)(4 * s);
            var overlapY = y < cTop + ch && y + h > cTop;
            if (overlapX && overlapY)
                x = cLeft - w - (int)(8 * s);
        }
        x = Math.Clamp(x, wa.X + 8, Math.Max(wa.X + 8, wa.X + wa.Width - w - 8));
        y = Math.Clamp(y, wa.Y + 8, Math.Max(wa.Y + 8, wa.Y + wa.Height - h - 8));
        if (PlatformBridge.IsWindows && TryGetPlatformHandle() is { Handle: var hwnd } && hwnd != IntPtr.Zero)
            SetWindowPos(hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        else
            Position = new PixelPoint(x, y);
        Log.Info($"托盘菜单位置 {x},{y} 尺寸 {w}x{h} 缩放 {s}");
    }

    private Control Brand()
    {
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Height = 40,
            Margin = new Thickness(8, 0, 10, 4)
        };

        row.Children.Add(new Image
        {
            Source = AppIcons.Mark,
            Width = 18,
            Height = 18,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0)
        });

        var name = Ui.Label("SmartTeachPen", 13.5, StpTheme.Brush(_p.Text), FontWeight.SemiBold);
        name.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(name);
        Grid.SetColumn(name, 1);

        var ver = Ui.Label($"v{App.Version}", 10.5, StpTheme.Brush(_p.TextMuted));
        ver.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(ver);
        Grid.SetColumn(ver, 2);

        return row;
    }

    private Control Row(TrayMenuRow m)
    {
        var row = new Border
        {
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand)
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };

        var icon = new TextBlock
        {
            Text = m.Glyph,
            FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"),
            FontSize = 16.5,
            Foreground = StpTheme.Brush(_p.Text),
            Width = 34,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 2, 0)
        };
        grid.Children.Add(icon);

        var text = Ui.Label(m.Text, 13, StpTheme.Brush(_p.Text));
        text.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(text);
        Grid.SetColumn(text, 1);

        if (m.Check)
        {
            var tick = new TextBlock
            {
                Text = "\uE73E",
                FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"),
                FontSize = 12,
                Foreground = StpTheme.Brush(_p.Accent),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                IsVisible = m.IsChecked?.Invoke() ?? false
            };
            grid.Children.Add(tick);
            Grid.SetColumn(tick, 2);
        }

        row.Child = grid;

        row.PointerEntered += (_, _) =>
        {
            row.Background = StpTheme.Brush(_p.SurfaceHover);
            icon.Foreground = StpTheme.Brush(_p.Accent);
        };
        row.PointerExited += (_, _) =>
        {
            row.Background = Brushes.Transparent;
            icon.Foreground = StpTheme.Brush(_p.TextMuted);
        };
        row.PointerReleased += (_, e) =>
        {
            e.Handled = true;
            Close();
            Dispatcher.UIThread.Post(m.Act);
        };

        return row;
    }
}







