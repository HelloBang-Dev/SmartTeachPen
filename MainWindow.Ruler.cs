using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using SmartTeachPen.Controls;

namespace SmartTeachPen;

/// <summary>尺规：直尺 / 三角板 / 量角器贴屏，沿尺边拖动画直线；圆规以按下点为圆心拖出半径。</summary>
public partial class MainWindow
{
    private RulerWindow? _ruler;
    private string _rulerKind = "";
    private Stroke? _rulerStroke;

    /// <summary>点工具芯片：同一把尺再点一次收起，换尺直接替换。</summary>
    private void ToggleRuler(string kind)
    {
        if (kind == "compass") { StartCompass(); return; }

        if (_ruler is { IsVisible: true } && _rulerKind == kind)
        {
            CloseRuler();
            return;
        }

        CloseRuler();

        var (k, name) = kind switch
        {
            "triangle" => (RulerKind.Triangle, "三角板"),
            "protractor" => (RulerKind.Protractor, "量角器"),
            _ => (RulerKind.Straight, "直尺")
        };

        var layer = EnsureLayer();
        layer.CircleMode = false;
        ShowPenLayer();
        layer.SetPen(_penColor, PenWidthFor(_penKind), _penKind == "high");

        _rulerKind = kind;
        _ruler = new RulerWindow(k) { Owner = layer };
        _ruler.StrokeBegin += OnRulerStrokeBegin;
        _ruler.StrokeMove += OnRulerStrokeMove;
        _ruler.StrokeEnd += () => _rulerStroke = null;
        _ruler.Closed += (_, _) =>
        {
            _ruler = null;
            _rulerKind = "";
            _rulerStroke = null;
            RefreshSelection();
        };
        _ruler.Show();

        Toast($"{name}：拖动尺身移动、滚轮旋转（Shift 一次 15°），沿亮色尺边拖动即可画直线；右键收起");
    }

    private void OnRulerStrokeBegin(Point a, Point b)
    {
        var layer = EnsureLayer();
        if (!layer.IsVisible) layer.Show();
        layer.CircleMode = false;
        layer.SetPen(_penColor, PenWidthFor(_penKind), _penKind == "high");
        _rulerStroke = layer.AddLineScreen(a, b);
    }

    private void OnRulerStrokeMove(Point a, Point b)
    {
        if (_rulerStroke is null) return;
        EnsureLayer().UpdateLineScreen(_rulerStroke, a, b);
    }

    /// <summary>圆规：按下定圆心、拖出半径。</summary>
    private void StartCompass()
    {
        CloseRuler();
        var layer = EnsureLayer();
        ShowPenLayer();
        layer.SetPen(_penColor, PenWidthFor(_penKind), _penKind == "high");
        layer.CircleMode = true;

        if (_compassToastAt == DateTime.MinValue || DateTime.Now - _compassToastAt > TimeSpan.FromSeconds(1))
        {
            Toast("圆规：按下定圆心，拖出半径松手成圆；切到其他工具即退出");
            _compassToastAt = DateTime.Now;
        }
    }

    private DateTime _compassToastAt = DateTime.MinValue;

    public void CloseRuler()
    {
        if (_ruler is not null)
        {
            _ruler.Close();
            _ruler = null;
        }
        _rulerKind = "";
        _rulerStroke = null;
    }

    private void StopCompass()
    {
        if (_layer is { IsVisible: true } layer)
        {
            layer.CancelCirclePreview();
            layer.CircleMode = false;
        }
    }

    /// <summary>当前是否挂着尺规（工具栏选中态用）。</summary>
    private bool RulerActive => _ruler is { IsVisible: true } || _layer?.CircleMode == true;

    /// <summary>调试用：直接打开某把尺规。</summary>
    public void OpenToolForShot(string kind) => ToggleRuler(kind);
}
