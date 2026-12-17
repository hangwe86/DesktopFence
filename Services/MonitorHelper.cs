using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DesktopFence.Services.Interop;

namespace DesktopFence.Services;

/// <summary>
/// 一块显示器的快照：稳定标识 + 工作区（DIP 单位）。
/// DeviceName 是系统分配的稳定设备名（如 \\.\DISPLAY1），
/// 比"第几块屏"可靠——显示器拔插、顺序变化后仍可识别。
/// </summary>
public sealed class MonitorSnapshot
{
    public string DeviceName { get; init; } = "";
    public bool IsPrimary { get; init; }
    /// <summary>工作区矩形，设备无关单位（DIP），与 WPF 的 Left/Top/Width/Height 同坐标系。</summary>
    public Rect WorkArea { get; init; }

    /// <summary>工作区矩形，物理像素。GetWindowRect 返回物理像素，越界判定在同一坐标系下比较才准确。</summary>
    public Rect WorkAreaPhysical { get; init; }
}

/// <summary>
/// 系统层：多显示器辅助。
/// 负责枚举显示器、判断窗口归属、把越界的窗口拉回可见区域。
/// 里程碑 2 先把这套底座建好；里程碑 5 的"各屏独立分区 / 跨屏拖动"直接复用它。
/// </summary>
public static class MonitorHelper
{
    /// <summary>枚举所有显示器的工作区（已换算成 DIP）。</summary>
    public static List<MonitorSnapshot> GetAllMonitors()
    {
        var list = new List<MonitorSnapshot>();

        // 用局部函数明确声明签名（ref 参数），避免 lambda 隐式参数带 ref 的解析歧义。
        bool Collect(IntPtr hMonitor, IntPtr hdcMonitor,
            ref NativeMethods.NativeRect lprcMonitor, IntPtr dwData)
        {
            var snap = FromHandle(hMonitor);
            if (snap is not null)
                list.Add(snap);
            return true; // 继续枚举
        }

        NativeMethods.EnumMonitorsProc callback = Collect;
        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback); // 防止委托在回调期间被回收
        return list;
    }

    /// <summary>取距指定窗口最近的显示器（窗口中心点落在哪块屏）。</summary>
    public static MonitorSnapshot? GetMonitorForWindow(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return null;

        IntPtr hMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        return FromHandle(hMonitor);
    }

    /// <summary>主显示器。</summary>
    public static MonitorSnapshot? GetPrimaryMonitor()
    {
        var hwnd = NativeMethods.MonitorFromWindow(IntPtr.Zero, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
        return FromHandle(hwnd);
    }

    /// <summary>按稳定设备名找显示器。用于布局恢复时找回窗口原来所在的屏。</summary>
    public static MonitorSnapshot? FindByDeviceName(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
            return null;
        return GetAllMonitors().FirstOrDefault(
            m => string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 确保窗口有足够部分落在某块显示器工作区内；几乎完全越界时拉回主屏中央。
    /// 这是文档要求："分区位置超出当前显示器范围时自动拉回"。
    ///
    /// 关键修正：DragMove() 走 Win32 原生消息移动窗口，WPF 的 Left/Top 依赖属性
    /// 在拖动结束后可能未同步（仍是旧值），据此判断会漏判。改用 GetWindowRect
    /// 直接读取窗口真实物理位置，并在同一物理像素坐标系下与工作区求交。
    /// 另外原逻辑用"是否相交"太宽松——只剩一丝在屏内也不拉回；改为
    /// "可见面积不足 25%" 才拉回，符合用户"拖出屏幕就该拉回"的直觉。
    /// 返回 true 表示发生了拉回。
    /// </summary>
    public static bool EnsureVisible(Window window)
    {
        var monitors = GetAllMonitors();
        if (monitors.Count == 0)
            return false;

        // 1) 读窗口真实位置（物理像素），不依赖可能未同步的 WPF Left/Top。
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out var wr))
            return false;

        var windowRect = new Rect(wr.Left, wr.Top, wr.Right - wr.Left, wr.Bottom - wr.Top);
        if (windowRect.IsEmpty || windowRect.Width <= 0 || windowRect.Height <= 0)
            return false;

        // 2) 计算窗口落在所有显示器工作区内的总面积，判断是否几乎完全越界。
        double windowArea = windowRect.Width * windowRect.Height;
        double visibleArea = 0;
        foreach (var m in monitors)
        {
            var overlap = windowRect;
            overlap.Intersect(m.WorkAreaPhysical);
            if (!overlap.IsEmpty)
                visibleArea += overlap.Width * overlap.Height;
        }

        // 可见面积 >= 25% 视为用户有意为之（例如刻意放在屏幕边缘），不打扰。
        if (windowArea > 0 && visibleArea / windowArea >= 0.25)
            return false;

        // 3) 几乎完全越界 → 拉回主屏工作区中央（WPF 用 DIP，所以用 WorkArea）。
        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        var area = primary.WorkArea;
        double width = Math.Min(window.ActualWidth, area.Width);
        double height = Math.Min(window.ActualHeight, area.Height);
        window.Left = area.Left + (area.Width - width) / 2;
        window.Top = area.Top + (area.Height - height) / 2;
        window.Width = width;
        window.Height = height;
        return true;
    }

    private static MonitorSnapshot? FromHandle(IntPtr hMonitor)
    {
        if (hMonitor == IntPtr.Zero)
            return null;

        var info = new NativeMethods.MonitorInfoEx
        {
            cbSize = Marshal.SizeOf<NativeMethods.MonitorInfoEx>()
        };
        if (!NativeMethods.GetMonitorInfo(hMonitor, ref info))
            return null;

        // GetMonitorInfo 返回物理像素，换算成 DIP（96 为基准）。
        // 多屏各屏缩放率可能不同，因此按每块屏自己的 DPI 换算。
        double scaleX = 1.0, scaleY = 1.0;
        if (NativeMethods.GetDpiForMonitor(hMonitor, NativeMethods.MDT_EFFECTIVE_DPI,
                out uint dpiX, out uint dpiY) == 0 && dpiX > 0 && dpiY > 0)
        {
            scaleX = dpiX / 96.0;
            scaleY = dpiY / 96.0;
        }

        var w = info.rcWork;
        var workAreaDip = new Rect(
            w.Left / scaleX,
            w.Top / scaleY,
            (w.Right - w.Left) / scaleX,
            (w.Bottom - w.Top) / scaleY);

        var workAreaPhysical = new Rect(w.Left, w.Top, w.Right - w.Left, w.Bottom - w.Top);

        return new MonitorSnapshot
        {
            DeviceName = info.szDevice,
            IsPrimary = (info.dwFlags & 0x00000001) != 0,
            WorkArea = workAreaDip,
            WorkAreaPhysical = workAreaPhysical
        };
    }
}
