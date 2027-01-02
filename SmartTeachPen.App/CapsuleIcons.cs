using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace SmartTeachPen.App;

/// <summary>
/// 主栏里那几个没有合适字形的图标，直接用矢量画出来（跟设计稿一致）：
/// 「工具」是带尺子和三角板的工具箱，「天气」是太阳 / 云。
/// </summary>
public static class CapsuleIcons
{
    /// <summary>工具箱：下面一个盒子，上面一把刻度尺和一块三角板。</summary>
    public static Control Toolbox(double size, IBrush brush) => Make(
        "M 2.6,12.4 H 17.4 V 18 H 2.6 Z " +
        "M 5.4,4.2 V 12.2 H 8.2 V 4.2 Z " +
        "M 5.4,6.1 H 6.9 M 5.4,8 H 6.9 M 5.4,9.9 H 6.9 " +
        "M 10.4,12.2 V 6.4 L 15.2,12.2 Z",
        size, brush);

    /// <summary>太阳（晴天）/ 云（阴雨天）。</summary>
    public static Control Weather(double size, IBrush brush, bool sunny)
    {
        if (!sunny)
            return Make("M 5.5,14.6 A 3.4,3.4 0 0 1 6.1,7.9 A 4.6,4.6 0 0 1 14.9,9.6 A 2.9,2.9 0 0 1 14.4,14.6 Z",
                size, brush);

        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(new Ellipse
        {
            Width = size * 0.34,
            Height = size * 0.34,
            Stroke = brush,
            StrokeThickness = 1.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        grid.Children.Add(Make(
            "M 10,1.2 V 3.4 M 10,16.6 V 18.8 M 1.2,10 H 3.4 M 16.6,10 H 18.8 " +
            "M 3.8,3.8 L 5.4,5.4 M 14.6,14.6 L 16.2,16.2 M 16.2,3.8 L 14.6,5.4 M 5.4,14.6 L 3.8,16.2",
            size, brush));
        return grid;
    }

    /// <summary>形状选择：一个选中的方框 + 右下角一支指针，表示「去点画布上的图形」。</summary>
    public static Control SelectShape(double size, IBrush brush) => Make(
        "M 2.6,3.4 H 13.4 V 10.6 H 2.6 Z " +
        "M 7.2,9.6 L 17.4,14.2 L 12.8,15.4 L 10.8,20.2 Z",
        size, brush);

    private static Control Make(string data, double size, IBrush brush) => new Avalonia.Controls.Shapes.Path
    {
        Data = Geometry.Parse(data),
        Stroke = brush,
        StrokeThickness = 1.5,
        StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round,
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };
}
