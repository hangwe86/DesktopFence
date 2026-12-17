using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopFence.Services.Interop;

namespace DesktopFence.Services;

/// <summary>
/// 系统层：图标提供者。取系统图标并按路径缓存，避免重复调用 Shell API。
/// 里程碑 1 先同步取图标；窗口只创建一次，条目数量有限，不会卡界面。
/// 后续分区多了再改为异步 + 虚拟化加载（文档要求"窗口里只显示可见部分"）。
/// </summary>
public sealed class IconProvider
{
    private readonly ConcurrentDictionary<string, ImageSource?> _cache = new();
    private const int IconSize = 32;

    /// <summary>取图标。失败时返回 null，由视图层显示占位图。</summary>
    public ImageSource? GetIcon(string path)
    {
        if (_cache.TryGetValue(path, out var cached))
            return cached;

        var icon = LoadIcon(path);
        _cache[path] = icon;
        return icon;
    }

    private static ImageSource? LoadIcon(string path)
    {
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            hBitmap = ShellItemImageFactory.GetIconBitmap(path, IconSize);
            if (hBitmap == IntPtr.Zero)
                return null;

            // HBITMAP -> WPF BitmapSource。CreateBitmapSourceFromHBitmap 会复制像素，
            // 复制完成后即可安全释放 HBITMAP。
            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze(); // 冻结后可跨线程安全共享
            return source;
        }
        finally
        {
            ShellItemImageFactory.ReleaseBitmap(hBitmap);
        }
    }

    /// <summary>释放某个路径的缓存（文件被删除/重命名时调用）。</summary>
    public void Invalidate(string path) => _cache.TryRemove(path, out _);
}
