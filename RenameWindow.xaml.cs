using System.IO;
using System.Windows;

namespace DesktopFence;

/// <summary>简单的重命名输入框。确定后把新名字放进 NewName。</summary>
public partial class RenameWindow : Window
{
    public string? NewName { get; private set; }

    public RenameWindow(string currentName)
    {
        InitializeComponent();
        NameBox.Text = currentName;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            // 只选中主文件名，保留扩展名，减少用户输入量。
            int dot = currentName.LastIndexOf('.');
            if (dot > 0)
                NameBox.Select(0, dot);
            else
                NameBox.SelectAll();
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show("名称不能为空。", "重命名", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            MessageBox.Show("名称包含文件系统不允许的字符。", "重命名",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        NewName = name;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
