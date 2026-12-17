namespace DesktopFence.Models;

/// <summary>
/// 布局文件的根对象。按多分区结构预留（里程碑 5 会用到多个 Fence），
/// 第一阶段只有一个默认分区。
/// </summary>
public sealed class LayoutData
{
    /// <summary>布局格式版本，便于日后兼容升级。</summary>
    public int Version { get; set; } = 1;

    public List<FenceLayout> Fences { get; set; } = new();
}

/// <summary>单个分区的持久化信息。</summary>
public sealed class FenceLayout
{
    /// <summary>分区稳定标识。第一阶段固定为 "default"。</summary>
    public string Id { get; set; } = "default";

    public string Name { get; set; } = "桌面分区";

    /// <summary>
    /// 是否为默认分区：显示所有尚未归类到其它分区的桌面文件。
    /// 保证从单分区升级过来时，桌面文件仍有地方显示。
    /// </summary>
    public bool IsDefault { get; set; }

    /// <summary>
    /// 归属显示器的稳定设备名（如 \\.\DISPLAY1）。用它而非"第几块屏"，
    /// 显示器拔插、顺序变化后仍能找回原屏。
    /// </summary>
    public string MonitorDeviceName { get; set; } = "";

    // 位置与尺寸，WPF DIP 单位（与 Window.Left/Top/Width/Height 同坐标系）。
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }

    /// <summary>
    /// 分区内条目的完整路径列表。第一阶段文件来自实时扫描，此列表为空；
    /// 里程碑 5 做"拖放归类"后才会填充，届时失效路径在加载时自动清理。
    /// </summary>
    public List<string> Items { get; set; } = new();
}
