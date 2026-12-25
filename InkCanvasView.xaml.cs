using System.Windows.Controls;

namespace SmartTeachPen.Controls;

public partial class InkCanvasView : UserControl
{
    public System.Windows.Ink.StrokeCollection Strokes { get; } = new();

    public InkCanvasView()
    {
        InitializeComponent();
        Ink.Strokes = Strokes;
    }

    public void ApplyStyle(System.Windows.Media.Color color, double thickness, bool highlighter)
    {
        var attrs = new System.Windows.Ink.DrawingAttributes
        {
            Color = color,
            Width = thickness,
            Height = thickness,
            IsHighlighter = highlighter,
            FitToCurve = true
        };
        Ink.DefaultDrawingAttributes = attrs;
    }

    public void SetEditingMode(System.Windows.Controls.InkCanvasEditingMode mode)
        => Ink.EditingMode = mode;

    public void Clear() => Strokes.Clear();

    public void Undo()
    {
        if (Ink.Strokes.Count > 0)
            Ink.Strokes.RemoveAt(Ink.Strokes.Count - 1);
    }
}