using System.Windows;
using System.Windows.Threading;
using DesktopFence.Models;
using DesktopFence.Services;

namespace DesktopFence;

/// <summary>
/// 里程碑 5A 中枢：管理多个分区窗口的生命周期、布局持久化、文件分配与统一刷新。
/// App 启动时创建它；所有 FenceWindow 通过它回调。
/// </summary>
public sealed class FenceManager
{
    private readonly LayoutStore _layoutStore = new();
    private readonly DesktopScanner _scanner = new();
    private readonly IconProvider _iconProvider = new();
    private readonly List<FenceWindow> _windows = new();
    private DesktopWatcher? _watcher;
    private LayoutData _layout = new();
    private DispatcherTimer? _saveTimer;

    /// <summary>最近一次扫描的桌面项，供各分区按路径取用（图标Provider共享缓存）。</summary>
    private List<DesktopItem> _allItems = new();

    public void Start()
    {
        _layout = _layoutStore.Load();
        if (_layout.Fences.Count == 0)
            _layout.Fences.Add(NewDefaultFence());

        // 保证至少有一个默认分区：没有就把第一个设为默认。
        if (!_layout.Fences.Any(f => f.IsDefault))
            _layout.Fences[0].IsDefault = true;

        // 关键：在创建任何窗口之前统一修正布局数据。
        // 窗口刚 Show() 时还在系统级联默认位置（主屏），若此时让各窗口自己判断归属屏，
        // 副屏分区会被误判成主屏、坐标被判越界而拉回主屏，多个分区于是互相盖住。
        // 这里在数据层按保存的 MonitorDeviceName 归屏，逐屏做越界与重叠避让，从源头保证不重合。
        NormalizeLayout();

        // 保存定时器必须先于窗口创建：窗口 Loaded 时会 RequestSave()，
        // 若那时定时器还没建立，首次保存请求会被丢弃。
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveNow();
        };

        ScanDesktop();
        foreach (var fence in _layout.Fences)
            CreateWindow(fence);

        // 桌面变化统一监听：任一处变化 → 重新扫描 → 刷新所有分区（300ms 防抖在 watcher 内）。
        _watcher = new DesktopWatcher(() =>
        {
            ScanDesktop();
            RefreshAllFences();
        });
    }

    // ==================== 分区生命周期 ====================

    private static FenceLayout NewDefaultFence() => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Name = "桌面",
        IsDefault = true,
        MonitorDeviceName = "",
        Width = 900,
        Height = 560,
    };

    private FenceLayout NewFence(string name) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Name = name,
        IsDefault = false,
        MonitorDeviceName = "",
        Width = 420,
        Height = 360,
    };

    /// <summary>
    /// 启动前的布局规范化：按保存的归属屏分组，逐屏修正"越界"和"明显重叠"的分区，
    /// 保证重开后各分区各回各屏、互不重合。
    ///
    /// 为什么必须在数据层做：窗口刚 Show() 时还未应用保存的坐标，此刻它实际待在系统
    /// 级联位置（几乎总是主屏）。若在窗口侧按"当前位置"判断归属屏，副屏分区会被写成
    /// 主屏，随后用主屏工作区判定副屏坐标越界，被拉回主屏同一点 → 全部重合。
    /// 数据层只信布局文件里的 MonitorDeviceName（窗口存活期间才由拖拽更新），不受
    /// 启动瞬间窗口位置干扰。
    /// </summary>
    private void NormalizeLayout()
    {
        var monitors = MonitorHelper.GetAllMonitors();
        if (monitors.Count == 0)
            return;
        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

        // 按归属屏分组。原设备名已不存在（拔屏/改名）时降级到主屏，并写回设备名，
        // 避免下次启动反复找不到同一设备。
        var groups = new Dictionary<string, List<FenceLayout>>(StringComparer.OrdinalIgnoreCase);
        foreach (var fence in _layout.Fences)
        {
            var target = MonitorHelper.FindByDeviceName(fence.MonitorDeviceName) ?? primary;
            fence.MonitorDeviceName = target.DeviceName;
            if (!groups.TryGetValue(target.DeviceName, out var list))
                groups[target.DeviceName] = list = new List<FenceLayout>();
            list.Add(fence);
        }

        foreach (var (deviceName, fences) in groups)
        {
            var monitor = monitors.First(m =>
                string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
            var area = monitor.WorkArea;

            var placed = new List<Rect>();
            foreach (var fence in fences)
            {
                // 尺寸钳制到本屏工作区，防止大分区被拉回后还超出屏幕。
                double w = Math.Min(Math.Max(fence.Width, MinFenceWidth), area.Width);
                double h = Math.Min(Math.Max(fence.Height, MinFenceHeight), area.Height);
                fence.Width = w;
                fence.Height = h;

                var rect = new Rect(fence.Left, fence.Top, w, h);
                bool outside = IsMostlyOutside(rect, area);
                // 只拆"明显重叠"（小块 50% 以上被盖住）。正常叠放/边缘搭一点不动。
                bool overlapped = placed.Any(p => IsSignificantOverlap(rect, p));

                if (outside || overlapped)
                {
                    var (left, top) = FenceManager.FindFreeSpot(area, w, h, placed, fence.Id);
                    fence.Left = left;
                    fence.Top = top;
                    rect = new Rect(left, top, w, h);
                }

                placed.Add(rect);
            }
        }
    }

    private const double MinFenceWidth = 120;
    private const double MinFenceHeight = 100;

    /// <summary>矩形中心点落在工作区外，视为越界。</summary>
    private static bool IsMostlyOutside(Rect rect, Rect area)
    {
        double cx = rect.Left + rect.Width / 2;
        double cy = rect.Top + rect.Height / 2;
        return cx < area.Left || cx > area.Right || cy < area.Top || cy > area.Bottom;
    }

    /// <summary>小块面积有一半以上被另一块盖住，视为"意外重合"。</summary>
    private static bool IsSignificantOverlap(Rect a, Rect b)
    {
        var inter = a;
        inter.Intersect(b);
        if (inter.IsEmpty || inter.Width <= 0 || inter.Height <= 0)
            return false;
        double smaller = Math.Min(a.Width * a.Height, b.Width * b.Height);
        return smaller > 0 && (inter.Width * inter.Height) / smaller > 0.5;
    }

    private void CreateWindow(FenceLayout fence)
    {
        var win = new FenceWindow(fence, this, _scanner, _iconProvider);
        _windows.Add(win);
        win.Show();
    }

    /// <summary>新建分区：在目标屏上找一个不与现有分区重叠的空位。</summary>
    public void CreateFence()
    {
        var fence = NewFence($"分区 {_layout.Fences.Count + 1}");
        var primary = MonitorHelper.GetPrimaryMonitor();
        if (primary is not null)
        {
            var area = primary.WorkArea;
            fence.Width = Math.Min(fence.Width, area.Width);
            fence.Height = Math.Min(fence.Height, area.Height);
            fence.MonitorDeviceName = primary.DeviceName;
        }
        // 关键修复：不再用 24px 固定间隔（会导致连续新建的分区几乎完全重叠），
        // 改为按网格扫描找一个与所有现有分区都不相交的空位。
        var occupied = GetOccupiedRectsExcept(fence, fence.MonitorDeviceName);
        var area2 = MonitorHelper.FindByDeviceName(fence.MonitorDeviceName)?.WorkArea
                    ?? primary?.WorkArea ?? new Rect(0, 0, 1920, 1032);
        var (left, top) = FindFreeSpot(area2, fence.Width, fence.Height, occupied, fence.Id);
        fence.Left = left;
        fence.Top = top;

        _layout.Fences.Add(fence);
        CreateWindow(fence);
        RequestSave();
    }

    /// <summary>
    /// 在 workArea 内按网格找一个与 occupied 中任一矩形都不相交的位置。
    /// 纯函数，便于自检；找不到空位时回退到"中央 + 稳定小偏移"，保证不同分区不会落到同一点。
    /// </summary>
    public static (double left, double top) FindFreeSpot(
        Rect workArea, double w, double h, IReadOnlyList<Rect> occupied, string seed)
    {
        const double gap = 32;
        w = Math.Max(w, 120);
        h = Math.Max(h, 100);
        double stepX = w + gap;
        double stepY = h + gap;

        for (double y = workArea.Top + 40; y + h <= workArea.Bottom - 20; y += stepY)
        {
            for (double x = workArea.Left + 40; x + w <= workArea.Right - 20; x += stepX)
            {
                var cand = new Rect(x, y, w, h);
                if (!occupied.Any(o => cand.IntersectsWith(o)))
                    return (x, y);
            }
        }

        // 工作区放不下所有分区：中央 + 基于 Id 的稳定偏移，至少让它们不重合。
        int s = Math.Abs(seed.GetHashCode()) % 4;
        double fx = Math.Max(workArea.Left,
            Math.Min(workArea.Left + (workArea.Width - w) / 2 + s * gap, workArea.Right - w));
        double fy = Math.Max(workArea.Top,
            Math.Min(workArea.Top + (workArea.Height - h) / 2 + s * gap, workArea.Bottom - h));
        return (fx, fy);
    }

    /// <summary>取除 self 之外、指定显示器上的分区占用矩形，供新建/恢复避让。</summary>
    public List<Rect> GetOccupiedRectsExcept(FenceLayout self, string? deviceName = null)
    {
        return _layout.Fences
            .Where(f => !ReferenceEquals(f, self))
            .Where(f => deviceName is null ||
                        string.Equals(f.MonitorDeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
            .Select(f => new Rect(f.Left, f.Top, Math.Max(f.Width, 1), Math.Max(f.Height, 1)))
            .ToList();
    }

    /// <summary>删除分区：至少保留一个；删默认分区时把另一个自动升为默认，避免文件无处显示。</summary>
    public void RemoveFence(FenceWindow window)
    {
        var fence = window.Layout;
        _windows.Remove(window);
        _layout.Fences.Remove(fence);
        window.Close();

        if (_layout.Fences.Count == 0)
        {
            // 不能一个分区都不剩（否则程序无窗口、且没托盘无法恢复）。重建一个默认分区。
            var replacement = NewDefaultFence();
            _layout.Fences.Add(replacement);
            CreateWindow(replacement);
        }
        else if (fence.IsDefault)
        {
            // 删掉的是默认分区 → 指定一个新的默认分区。
            _layout.Fences[0].IsDefault = true;
            RefreshAllFences();
        }
        RequestSave();
    }

    // ==================== 文件分配与刷新 ====================

    private void ScanDesktop()
    {
        _allItems = _scanner.Scan();
        foreach (var item in _allItems)
            item.Icon = _iconProvider.GetIcon(item.FullPath);
    }

    /// <summary>路径规范化：统一分隔符为反斜杠，避免正/反斜杠差异导致归类匹配失败。</summary>
    private static string Norm(string p) =>
        p.Replace('/', '\\').TrimEnd('\\');

    private static bool SamePath(string a, string b) =>
        string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 返回某分区应显示的条目。默认分区 = 所有未归类到其它分区的桌面文件；
    /// 其它分区 = 自己 Items 里的路径对应的条目。
    /// </summary>
    public List<DesktopItem> GetItemsForFence(FenceLayout fence)
    {
        if (fence.IsDefault)
        {
            var claimed = _layout.Fences
                .Where(f => !f.IsDefault)
                .SelectMany(f => f.Items)
                .Select(Norm)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return _allItems.Where(i => !claimed.Contains(Norm(i.FullPath))).ToList();
        }

        var wanted = fence.Items.Select(Norm).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _allItems.Where(i => wanted.Contains(Norm(i.FullPath))).ToList();
    }

    // ==================== 里程碑 5B：拖放归类 ====================

    /// <summary>
    /// 把若干路径归类到目标分区。
    /// - 目标是默认分区（"桌面"）：等价于取消归类——从所有分区移除这些路径，
    ///   它们随即回到默认分区的"未归类"列表。
    /// - 目标是普通分区：先从所有其它分区移除，再加入目标，避免同一文件被重复归类。
    /// 只接受当前真实扫描到的桌面项路径，防止无关路径被写进布局文件。
    /// </summary>
    public void MovePathsToFence(IEnumerable<string> paths, FenceLayout target)
    {
        var desktopPaths = _allItems.Select(i => Norm(i.FullPath))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var valid = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            if (!string.IsNullOrWhiteSpace(p) && desktopPaths.Contains(Norm(p))
                && seen.Add(Norm(p)))
                valid.Add(p);
        }
        if (valid.Count == 0)
            return;

        var validNorm = valid.Select(Norm).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // 先从所有普通分区移除（跨分区移动 / 防止重复）。
        foreach (var fence in _layout.Fences)
        {
            if (fence.IsDefault)
                continue;
            fence.Items.RemoveAll(p => validNorm.Contains(Norm(p)));
        }

        // 目标是普通分区才加入；默认分区=取消归类，不加入。
        if (!target.IsDefault)
        {
            var already = target.Items.Select(Norm)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var p in valid)
            {
                if (already.Add(Norm(p)))
                    target.Items.Add(p);
            }
        }

        RequestSave();
        RefreshAllFences();
    }

    /// <summary>取消归类：把路径从所有普通分区移除，使其回到默认分区。</summary>
    public void UnclassifyPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        foreach (var fence in _layout.Fences)
        {
            if (fence.IsDefault)
                continue;
            fence.Items.RemoveAll(p => SamePath(p, path));
        }
        RequestSave();
        RefreshAllFences();
    }

    public void RefreshAllFences()
    {
        foreach (var win in _windows)
            win.RefreshItems();
    }

    // ==================== 里程碑 6：一键显隐 ====================

    /// <summary>当前是否有分区窗口可见。</summary>
    public bool AnyVisible => _windows.Any(w => w.IsVisible);

    /// <summary>切换所有分区的显隐；隐藏时保存一次布局，显示后重新压到底层。</summary>
    public void ToggleAll()
    {
        if (AnyVisible)
            HideAll();
        else
            ShowAll();
    }

    public void HideAll()
    {
        foreach (var win in _windows)
            win.Hide();
        RequestSave();
    }

    public void ShowAll()
    {
        foreach (var win in _windows)
        {
            win.Show();
            // Show 会激活窗口，重新压回底层，避免盖住其他程序。
            win.Dispatcher.BeginInvoke(new Action(() => win.PushToBottomPublic()));
        }
    }

    // ==================== 持久化与退出 ====================

    public void RequestSave()
    {
        if (_saveTimer is null)
            return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        // 关闭瞬间窗口句柄可能失效，显示器名以各窗口缓存为准（SyncLayout 已写入 Layout）。
        _layoutStore.Save(_layout);
    }

    public void ExitAll()
    {
        _watcher?.Dispose();
        _watcher = null;
        _saveTimer?.Stop();
        SaveNow();
        Application.Current.Shutdown();
    }
}
