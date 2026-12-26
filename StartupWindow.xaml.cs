using System.Windows;
using System.Windows.Media.Animation;

namespace SmartTeachPen;

/// <summary>
/// 启动画面（CI 同款）：深色圆角小窗，logo + 名称 + 转圈 + 「正在启动…」+ 左下版本串。
/// 只在真正双击启动时出现，离屏出图（--shot 系列）和命令行动作不会弹。
/// </summary>
public partial class StartupWindow : Window
{
    public StartupWindow()
    {
        InitializeComponent();
        VersionText.Text = "1.0.01 阿尼厄娜 预览版";
    }

    /// <summary>转圈 + 内容轻微放大，窗口本身淡入。</summary>
    public void Play()
    {
        Opacity = 0;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));

        CenterScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        CenterScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

        SpinnerRotate.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(820)) { RepeatBehavior = RepeatBehavior.Forever });
    }

    public void SetStatus(string text) => StatusText.Text = text;

    /// <summary>淡出并关闭（主窗就绪后调用）。</summary>
    public void FadeOutAndClose(int ms = 220)
    {
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) => { try { Close(); } catch { } };
        BeginAnimation(OpacityProperty, fade);
    }
}
