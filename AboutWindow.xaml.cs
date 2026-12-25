using System.Windows;

namespace SmartTeachPen;

public partial class AboutWindow : Window
{
    /// <summary>
    /// 强制声明文字，请勿修改。
    /// 依据与 inkeys 开发者的约定：软件关于页面必须写明此句。
    /// </summary>
    public const string InkeysNotice =
        "本应用使用了部分 inkeys 的代码以及其原理。";

    public AboutWindow()
    {
        InitializeComponent();
        ThirdPartyNotice.Text = InkeysNotice;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}