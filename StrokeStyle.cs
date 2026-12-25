using System.Windows.Media;

namespace SmartTeachPen.Models;

public class StrokeStyle
{
    public string Name { get; set; } = "默认";
    public Color Color { get; set; } = Colors.Red;
    public double Thickness { get; set; } = 3;
    public bool IsHighlighter { get; set; } = false;
}