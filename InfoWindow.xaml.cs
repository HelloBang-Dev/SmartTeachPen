using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SmartTeachPen;

/// <summary>离线信息窗（开源许可 / 贡献人员 / 第三方库），正文可选中复制。</summary>
public partial class InfoWindow : Window
{
    public InfoWindow(string title, string body, bool monospaced = false)
    {
        InitializeComponent();
        TitleText.Text = title;
        BodyText.Text = body;
        if (monospaced) BodyText.FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
        else
        {
            var lines = body.Split('\n').Length;
            Height = Math.Clamp(180 + lines * 26, 260, 640);
        }
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>读取随程序打包的 GPL-3.0 全文（离线，不联网）。</summary>
    public static string LoadLicense()
    {
        try
        {
            var res = Application.GetResourceStream(new Uri("Assets/GPL-3.0.txt", UriKind.Relative));
            if (res is null) return "未能读取随程序打包的 GPL-3.0 文本。";
            using var sr = new StreamReader(res.Stream);
            return sr.ReadToEnd();
        }
        catch (Exception ex)
        {
            return "读取许可文本失败：" + ex.Message;
        }
    }
}
