using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SmartTeachPen;

/// <summary>批注层（全屏透明 Overlay）的持有与联动。</summary>
public partial class MainWindow
{
    private AnnotationLayer? _layer;

    private AnnotationLayer EnsureLayer()
    {
        if (_layer is null)
        {
            _layer = new AnnotationLayer();
            _layer.Closed += (_, _) => _layer = null;
        }
        return _layer;
    }

    private void ShowPenLayer()
    {
        var layer = EnsureLayer();
        layer.SetPen(_penColor, PenWidthFor(_penKind), _penKind == "high");
        if (!layer.IsVisible) layer.Show();
        layer.RefreshHole();
    }

    private void ShowEraserLayer(bool byPoint)
    {
        var layer = EnsureLayer();
        layer.SetEraser(byPoint);
        if (!layer.IsVisible) layer.Show();
        layer.RefreshHole();
    }

    private void HideLayer()
    {
        CloseRuler();
        StopCompass();
        if (_layer is { IsVisible: true }) _layer.Hide();
    }

    private void SyncLayerStyle()
    {
        if (_layer is { IsVisible: true })
            _layer.SetPen(_penColor, PenWidthFor(_penKind), _penKind == "high");
    }

    private double PenWidthFor(string kind) => kind switch
    {
        "soft" => _penWidth * 1.4,
        "brush" => _penWidth * 2.0,
        "high" => Math.Max(_penWidth * 5, 12),
        _ => _penWidth
    };

    private void OnHostMoved(object? sender, EventArgs e) => _layer?.RefreshHole();

    /// <summary>主栏位置/尺寸变化后重开洞（收纳栏展开也算）。</summary>
    private void RefreshLayerHole()
    {
        if (_layer is not { IsVisible: true }) return;
        Dispatcher.BeginInvoke(new Action(() => _layer?.RefreshHole()),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
