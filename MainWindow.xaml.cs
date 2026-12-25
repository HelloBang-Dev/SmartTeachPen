using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using SmartTeachPen.Services;

namespace SmartTeachPen;

public partial class MainWindow : Window
{
    private readonly Services.ClassIslandBridge _bridge = new();
    private bool _reallyExit;
    private bool _collapsed;
    private string _currentItem = "annotate";

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        LocationChanged += OnHostMoved;
        SizeChanged += OnHostMoved;
        CanvasView.ApplyStyle(Colors.Red, 3, false);
        RefreshSelection();
        AppEvents.SettingsChanged += OnSettingsChanged;
        Closed += (_, _) => AppEvents.SettingsChanged -= OnSettingsChanged;
    }

    private void OnSettingsChanged()
        => Dispatcher.BeginInvoke(new Action(ApplyPreferences), DispatcherPriority.Background);

    /// <summary>把设置里的外观/组件开关应用到悬浮主栏（立即生效）。</summary>
    public void ApplyPreferences()
    {
        var cfg = AppSettings.Current;

        var scale = cfg.CapsuleSize switch
        {
            "small" => 0.88,
            "large" => 1.14,
            _ => 1.0
        };
        RootScaleTransform.ScaleX = scale;
        RootScaleTransform.ScaleY = scale;

        UpdateItemVisibility();
        UpdateWeatherAsync();

        if (!cfg.ShowCapsule)
        {
            if (IsVisible) Hide();
        }

        Dispatcher.BeginInvoke(new Action(SnapToRightBottom), DispatcherPriority.Loaded);
        StartWeatherTimer();
    }

    private static void RecordUsage(bool rollCall)
    {
        var cfg = AppSettings.Current;
        if (!cfg.UsageStats) return;
        if (rollCall) cfg.RollCallCount++;
        else cfg.AnnotateCount++;
        cfg.Save();
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => SnapToRightBottom();

    private void SnapToRightBottom()
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - ActualWidth - 12;
        Top = wa.Bottom - ActualHeight - 12;
    }

    // ---------- 圆球：单击收起/展开，按住拖动整栏 ----------
    private double _ballLeft0, _ballTop0;

    private void LogoBall_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        HideFlyout();
        _ballLeft0 = Left;
        _ballTop0 = Top;
        try { DragMove(); } catch (InvalidOperationException) { }
        var moved = Math.Abs(Left - _ballLeft0) > 2.5 || Math.Abs(Top - _ballTop0) > 2.5;
        if (!moved) ToggleCollapse();   // 没拖动就当成单击：收起 / 展开
        e.Handled = true;
    }

    private void LogoBall_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => e.Handled = true;

    // ---------- 胶囊空白：单击收起 / 展开 ----------
    private void Capsule_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement fe && fe.Tag is string) return;
        ToggleCollapse();
        e.Handled = true;
    }

    /// <summary>收起（只剩圆球）/ 展开（恢复功能项）。</summary>
    public void ToggleCollapse()
    {
        if (FlyoutVisible) HideFlyout();
        if (_weatherWindow is not null) { _weatherWindow.Close(); _weatherWindow = null; }
        _collapsed = !_collapsed;
        ApplyCollapseState();
    }

    /// <summary>把收起状态一次性落到界面上：显隐、圆角、内边距、贴边位置。</summary>
    private void ApplyCollapseState()
    {
        var animate = AppSettings.Current.Animations;

        UpdateItemVisibility();

        Capsule.Padding = _collapsed ? new Thickness(0) : new Thickness(0, 20, 0, 0);
        LogoBall.Margin = _collapsed ? new Thickness(0) : new Thickness(0, 16, 0, 0);

        // 收起时胶囊缩成和圆球同直径的正圆，圆球与品牌字都不会被裁
        Capsule.Width = 96;
        Capsule.CornerRadius = new CornerRadius(48);

        Capsule.ToolTip = _collapsed ? "单击展开主栏，按住可拖动" : "单击收起主栏，按住可拖动";

        // 展开时圆球淡入，收起时整栏直接到位（SizeToContent 下不做高度动画，避免低配掉帧）
        if (animate && !_collapsed)
        {
            LogoBall.BeginAnimation(OpacityProperty, null);
            LogoBall.Opacity = 0;
            LogoBall.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)) { FillBehavior = FillBehavior.Stop });
            LogoBall.Opacity = 1;
        }

        var wa = SystemParameters.WorkArea;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            // 收起/展开后高度变化：保持底边不动，避免往上跳
            Top = Math.Clamp(Top + 0, wa.Top + 8, wa.Bottom - ActualHeight - 8);
            if (Top + ActualHeight > wa.Bottom - 8) Top = wa.Bottom - ActualHeight - 8;
            Left = Math.Clamp(Left, wa.Left + 8, wa.Right - ActualWidth - 8);
        }), DispatcherPriority.Loaded);
    }

    /// <summary>按“组件”开关决定各个功能项是否显示（收起时全部隐藏）。</summary>
    private void UpdateItemVisibility()
    {
        var cfg = AppSettings.Current;
        var baseVis = _collapsed ? Visibility.Collapsed : Visibility.Visible;

        ItemSelect.Visibility = baseVis;
        ItemAnnotate.Visibility = baseVis;
        ItemEraser.Visibility = baseVis;
        ItemRollCall.Visibility = !_collapsed && cfg.ShowRollCall ? Visibility.Visible : Visibility.Collapsed;
        ItemTools.Visibility = !_collapsed && cfg.ShowTools ? Visibility.Visible : Visibility.Collapsed;
        ItemWeather.Visibility = !_collapsed && cfg.ShowWeather ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- 天气 ----------
    private DispatcherTimer? _weatherTimer;
    private WeatherService.WeatherNow? _weatherNow;
    private string _weatherCity = "";
    private DateTime _weatherFetchedAt = DateTime.MinValue;
    private WeatherWindow? _weatherWindow;
    private readonly TaskCompletionSource<bool> _weatherReady = new();
    /// <summary>离屏出图用：天气首次渲染完成（或失败）后完成。</summary>
    internal Task WeatherReady => _weatherReady.Task;

    private void StartWeatherTimer()
    {
        _weatherTimer?.Stop();
        var cfg = AppSettings.Current;
        if (!cfg.ShowWeather) return;

        _weatherTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(Math.Max(5, cfg.WeatherRefreshMinutes))
        };
        _weatherTimer.Tick += (_, _) => UpdateWeatherAsync(force: true);
        _weatherTimer.Start();
    }

    private async void UpdateWeatherAsync(bool force = false)
    {
        var cfg = AppSettings.Current;
        if (!cfg.ShowWeather) return;

        var fresh = _weatherNow is not null && _weatherCity == cfg.WeatherCity &&
                    DateTime.Now - _weatherFetchedAt < TimeSpan.FromMinutes(Math.Max(5, cfg.WeatherRefreshMinutes));
        if (!force && fresh)
        {
            RenderWeather();
            return;
        }

        var (data, _) = await WeatherService.FetchAsync(cfg.WeatherCity);
        if (data is null)
        {
            WeatherTempText.Text = "--°";
            _weatherReady.TrySetResult(false);
            return;
        }
        _weatherNow = data;
        _weatherCity = cfg.WeatherCity;
        _weatherFetchedAt = DateTime.Now;
        RenderWeather();
        _weatherReady.TrySetResult(true);
    }

    private void RenderWeather()
    {
        if (_weatherNow is null) return;
        WeatherIconSmall.Pack = AppSettings.Current.WeatherIconPack;
        WeatherIconSmall.Condition = _weatherNow.Code;
        WeatherTempText.Text = WeatherService.TempText(_weatherNow.Temp);
        ItemWeather.ToolTip = $"{_weatherNow.City} {_weatherNow.Text} {WeatherService.TempText(_weatherNow.Temp)}" +
                             $"\n体感 {WeatherService.TempText(_weatherNow.Feels)} · 湿度 {_weatherNow.Humidity}%";
    }

    private void OpenWeather()
    {
        if (_weatherWindow is { IsVisible: true })
        {
            _weatherWindow.Activate();
            return;
        }
        _weatherWindow = new WeatherWindow();
        _weatherWindow.PlaceNear(this);
        _weatherWindow.Show();
    }

    // ---------- 功能项 ----------
    private void Item_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string tag) return;
        e.Handled = true;

        if (tag == "weather")
        {
            HideFlyout();
            OpenWeather();
            return;
        }

        var panelOpen = FlyoutVisible;

        // 已选中的项再点一次：开 / 合自己的收纳栏（选择、点名没有收纳栏）
        if (tag == _currentItem && tag is "annotate" or "eraser" or "tools")
        {
            if (panelOpen) HideFlyout();
            else ShowFlyout(tag);
            return;
        }

        switch (tag)
        {
            case "select":
                CloseRuler();
                StopCompass();
                HideFlyout();
                HideLayer();
                SetEditingMode(InkCanvasEditingMode.None, "选择");
                break;
            case "annotate":
                CloseRuler();
                StopCompass();
                ApplyPen();
                ShowPenLayer();
                if (panelOpen) ShowFlyout("annotate");   // 面板已展开时直接换面板
                break;
            case "eraser":
                CloseRuler();
                StopCompass();
                SetEditingMode(InkCanvasEditingMode.EraseByPoint, "橡皮");
                ShowEraserLayer(true);
                if (panelOpen) ShowFlyout("eraser");
                break;
            case "rollcall":
                HideFlyout();
                OpenRollCall();
                break;
            case "tools":
                // 工具单击直接展开收纳栏
                SetEditingMode(InkCanvasEditingMode.None, "尺规");
                ShowFlyout("tools");
                break;
        }

        _currentItem = tag;
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        foreach (var (item, tag) in EnumerateItems())
        {
            bool isOn = tag == _currentItem;
            if (isOn)
                item.SetResourceReference(Border.BackgroundProperty, "MdPrimaryContainer");
            else
                item.ClearValue(Border.BackgroundProperty);

            foreach (var p in FindPaths(item))
            {
                if (isOn) p.SetResourceReference(Shape.StrokeProperty, "MdPrimary");
                else p.SetResourceReference(Shape.StrokeProperty, "MdOnSurface");
            }
        }
    }

    private RollCallWindow? _rollCall;

    private void OpenRollCall()
    {
        if (_rollCall is { IsVisible: true })
        {
            _rollCall.Activate();
            return;
        }
        RecordUsage(rollCall: true);
        _rollCall = new RollCallWindow();
    }

    // ---------- 定格 / 穿透（托盘入口） ----------
    public void FreezeScreen() => Toast("定格：下一步接入全屏冻结层");

    public void TogglePenetrate() => Toast("穿透：下一步接入穿透点击");

    private IEnumerable<(Border Item, string Tag)> EnumerateItems()
    {
        yield return (ItemSelect, "select");
        yield return (ItemAnnotate, "annotate");
        yield return (ItemEraser, "eraser");
        yield return (ItemRollCall, "rollcall");
        yield return (ItemTools, "tools");
    }

    private static IEnumerable<Path> FindPaths(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Path p) yield return p;
            foreach (var nested in FindPaths(child)) yield return nested;
        }
    }

    private void Toast(string message)
    {
        if (App.Current.TrayIcon is not null)
            App.Current.TrayIcon.ToolTipText = "SmartTeachPen - " + message;
    }

    // ---------- 对外接口（与原骨架保持一致） ----------
    public void SetPenStyle(Color color, double thickness, bool highlighter, string label)
    {
        CanvasView.SetEditingMode(InkCanvasEditingMode.Ink);
        CanvasView.ApplyStyle(color, thickness, highlighter);
    }

    public void SetEditingMode(InkCanvasEditingMode mode, string label) => CanvasView.SetEditingMode(mode);

    public async void ToggleClassIsland() => await _bridge.ConnectAsync();

    public void RequestRealExit()
    {
        _reallyExit = true;
        Close();
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (_reallyExit) return;

        // 关闭按钮行为：关掉“收起到托盘”就直接退出
        if (!AppSettings.Current.CloseToTray)
        {
            _reallyExit = true;
            Application.Current.Shutdown();
            return;
        }

        e.Cancel = true;
        Hide();
        if (App.Current.TrayIcon is not null)
            App.Current.TrayIcon.ToolTipText = "SmartTeachPen - 已收起到托盘";
    }
}
