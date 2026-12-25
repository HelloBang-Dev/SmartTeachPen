using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SmartTeachPen.Services;

namespace SmartTeachPen;

/// <summary>竖式胶囊的收纳栏（弹出面板）：笔/橡皮/尺规三套，包住主栏左侧展开。</summary>
public partial class MainWindow
{
    private const double FlyoutWidth = 254; // 244 + 10 间距

    private Color _penColor = Color.FromRgb(0xE5, 0x39, 0x35);
    private double _penWidth = 3;
    private string _penKind = "hard";

    private bool FlyoutVisible => Flyout.Visibility == Visibility.Visible;

    /// <summary>调试用：直接打开某个收纳栏。</summary>
    public void OpenFlyoutForShot(string kind)
    {
        _currentItem = kind;
        RefreshSelection();
        ShowFlyout(kind);
    }

    // ---------- 打开 / 关闭 ----------
    private void ShowFlyout(string kind)
    {
        var showPen = kind == "annotate";
        var showEraser = kind == "eraser";
        var showTools = kind == "tools";

        if (!showPen && !showEraser && !showTools) { HideFlyout(); return; }

        PenPanel.Visibility = showPen ? Visibility.Visible : Visibility.Collapsed;
        EraserPanel.Visibility = showEraser ? Visibility.Visible : Visibility.Collapsed;
        ToolsPanel.Visibility = showTools ? Visibility.Visible : Visibility.Collapsed;

        if (showPen) SyncWidthSlider();

        if (!FlyoutVisible)
        {
            Left -= FlyoutWidth;   // 锚定胶囊，面板向左拓开
            Flyout.Visibility = Visibility.Visible;
            if (AppSettings.Current.Animations)
            {
                Flyout.BeginAnimation(OpacityProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            }
            else
            {
                Flyout.BeginAnimation(OpacityProperty, null);
                Flyout.Opacity = 1;
            }
            RefreshLayerHole();
        }
    }

    private void HideFlyout()
    {
        if (!FlyoutVisible) return;
        Flyout.BeginAnimation(OpacityProperty, null);
        Flyout.Opacity = 1;
        Flyout.Visibility = Visibility.Collapsed;
        Left += FlyoutWidth;
        RefreshLayerHole();
    }

    private void Window_Deactivated(object? sender, EventArgs e) => HideFlyout();

    // ---------- 笔 ----------
    private void PenKind_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string kind) _penKind = kind;
        ApplyPen();
    }

    private void PenColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string hex) return;
        _penColor = (Color)ColorConverter.ConvertFromString("#" + hex);
        ApplyPen();
    }

    private void PenWidth_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _penWidth = Math.Clamp(Math.Round(e.NewValue), 1, 30);
        if (PenWidthText is not null) PenWidthText.Text = ((int)_penWidth).ToString();
        if (IsLoaded) ApplyPen();
    }

    private void SyncWidthSlider()
    {
        if (PenWidthSlider is null) return;
        PenWidthSlider.ValueChanged -= PenWidth_Changed;
        PenWidthSlider.Value = _penWidth;
        PenWidthText.Text = ((int)_penWidth).ToString();
        PenWidthSlider.ValueChanged += PenWidth_Changed;
    }

    private void ApplyPen()
    {
        var highlighter = _penKind == "high";
        var width = _penKind switch
        {
            "soft" => _penWidth * 1.4,
            "brush" => _penWidth * 2.0,
            "high" => Math.Max(_penWidth * 5, 12),
            _ => _penWidth
        };

        PenPreview.Stroke = new SolidColorBrush(_penColor);
        PenPreview.StrokeThickness = Math.Clamp(width, 1, 40);
        PenPreview.Opacity = highlighter ? 0.45 : 1;

        CanvasView.SetEditingMode(InkCanvasEditingMode.Ink);
        CanvasView.ApplyStyle(_penColor, width, highlighter);
        SyncLayerStyle();
        _currentItem = "annotate";
        RefreshSelection();
    }

    // ---------- 橡皮 ----------
    private void EraseKind_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string kind) return;
        var byPoint = kind == "area";
        CanvasView.SetEditingMode(byPoint ? InkCanvasEditingMode.EraseByPoint : InkCanvasEditingMode.EraseByStroke);
        ShowEraserLayer(byPoint);
        _currentItem = "eraser";
        RefreshSelection();
    }

    // ---------- 尺规 ----------
    private void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tool) return;
        ToggleRuler(tool);
    }
}
