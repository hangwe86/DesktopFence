using System.Windows.Media;

namespace DesktopFence.Models;

/// <summary>
/// 一个桌面条目（文件或文件夹）。视图层只依赖这个模型，不直接接触文件系统。
/// </summary>
public sealed class DesktopItem
{
    /// <summary>显示名称（不含路径）。</summary>
    public string Name { get; }

    /// <summary>完整路径，用于打开、取图标等操作。</summary>
    public string FullPath { get; }

    /// <summary>是否为文件夹。</summary>
    public bool IsDirectory { get; }

    /// <summary>
    /// 来源桌面：用户桌面或公共桌面。
    /// 两个桌面可能有同名文件，必须用来源 + 完整路径区分，不能仅按文件名去重。
    /// </summary>
    public DesktopSource Source { get; }

    /// <summary>系统图标（由 IconProvider 异步填充）。</summary>
    public ImageSource? Icon { get; set; }

    public DesktopItem(string name, string fullPath, bool isDirectory, DesktopSource source)
    {
        Name = name;
        FullPath = fullPath;
        IsDirectory = isDirectory;
        Source = source;
    }
}

/// <summary>条目的来源桌面。</summary>
public enum DesktopSource
{
    User,   // %USERPROFILE%\Desktop
    Public  // %PUBLIC%\Desktop
}
