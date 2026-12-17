using System.IO;
using DesktopFence.Models;

namespace DesktopFence.Services;

/// <summary>
/// 系统层：桌面扫描器。同时读取用户桌面和公共桌面。
/// 多屏底座说明：桌面文件夹本身是全局唯一的（不随显示器变化），
/// 所以里程碑 1 只扫描一次；"哪个分区属于哪块屏"的信息在里程碑 2/5 加入。
/// </summary>
public sealed class DesktopScanner
{
    /// <summary>%USERPROFILE%\Desktop</summary>
    public static string UserDesktopPath =>
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    /// <summary>%PUBLIC%\Desktop</summary>
    public static string PublicDesktopPath =>
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

    /// <summary>
    /// 扫描两个桌面，返回全部条目。
    /// 同名文件不去重：用户桌面和公共桌面的同名项是两个独立条目，各自带来源标记。
    /// </summary>
    public List<DesktopItem> Scan()
    {
        var result = new List<DesktopItem>();
        ScanOne(UserDesktopPath, DesktopSource.User, result);
        ScanOne(PublicDesktopPath, DesktopSource.Public, result);
        return result;
    }

    private static void ScanOne(string folder, DesktopSource source, List<DesktopItem> sink)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return;

        try
        {
            // 桌面根目录下只取直接子项，不递归（与资源管理器桌面视图一致）。
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                try
                {
                    var name = Path.GetFileName(path);
                    var isDir = Directory.Exists(path);
                    sink.Add(new DesktopItem(name, path, isDir, source));
                }
                catch (IOException)
                {
                    // 单个条目读取失败（如被占用）就跳过，不影响整体扫描。
                }
                catch (UnauthorizedAccessException)
                {
                    // 无权限访问的条目跳过。
                }
            }
        }
        catch (IOException)
        {
            // 整个目录读取失败时静默跳过该来源，保证程序不崩。
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
