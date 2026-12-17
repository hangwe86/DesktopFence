using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DesktopFence.Models;
using DesktopFence.Services;
using DesktopFence.Services.Interop;

namespace DesktopFence;

/// <summary>
/// 里程碑 5A：单个分区窗口。持有一份 FenceLayout 数据，所有交互只改自己这份数据，
/// 通过 manager 回调统一持久化。第一阶段单窗口的逻辑在这里原样保留。
/// </summary>
public partial class FenceWindow : Window
{
    private readonly FenceManager _manager;
    private readonly DesktopScanner _scanner;
    private readonly IconProvider _iconProvider;

    /// <summary>这个窗口对应的分区数据（由 manager 从布局里传进来，直接持有引用）。</summary>
    public FenceLayout Layout { get; }

    private DesktopItem? _contextItem;

    // 缩放手柄拖拽状态
    private bool _isResizing;
    private Point _resizeStartScreen;
    private double _startWidth;
    private double _startHeight;
    private bool _isDragging;

    // 拖放归类（5B）：拖动源状态。用 PreviewMouseDown 记起点，超过阈值才启动 DragDrop，
    // 避免和双击打开冲突。拖放数据用自定义格式携带桌面项完整路径。
    private Point _dragOrigin;
    private DesktopItem? _dragItem;
    private bool _dragPending;
    public const string DragFormat = "DesktopFence.DesktopItemPath";

    // 拖放目标：高亮边框，提示"松手即归类到本分区"。
    private bool _dropHover;

    // 常驻底层
    private bool _pushingBottom;
    private DispatcherTimer? _bottomTimer;
    private bool _restoringLayout;
    // 视图首次呈现并完成布局恢复前，禁止 SyncLayout 写回——否则 XAML 默认尺寸
    // (900x560) 和系统级联位置会通过 LocationChanged/SizeChanged 覆盖掉刚 Load 的布局，
    // 表现为"重开后记不住位置、又和别的分区重合"。
    private bool _viewReady;
    private string _lastKnownMonitorName = "";

    public FenceWindow(FenceLayout layout, FenceManager manager,
        DesktopScanner scanner, IconProvider iconProvider)
    {
        InitializeComponent();
        Layout = layout;
        _manager = manager;
        _scanner = scanner;
        _iconProvider = iconProvider;

        FenceNameText.Text = layout.Name;
        Title = $"桌面分区 - {layout.Name}";

        Loaded += FenceWindow_Loaded;
        SourceInitialized += FenceWindow_SourceInitialized;
        Activated += (_, _) => PushToBottom();
        Closed += (_, _) =>
        {
            _bottomTimer?.Stop();
            _bottomTimer = null;
        };
        LocationChanged += (_, _) => SyncLayoutFromWindow(alsoMonitor: true);
        SizeChanged += (_, _) => SyncLayoutFromWindow(alsoMonitor: false);
    }

    // ==================== 窗口生命周期 ====================

    private void FenceWindow_SourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        exStyle |= NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);

        // 位置/尺寸的恢复放到 Loaded 延后回调里做（见 FenceWindow_Loaded），
        // 避免在 XAML 默认尺寸应用完成前设置而被覆盖。

        PushToBottom();
        _bottomTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _bottomTimer.Tick += (_, _) => PushToBottom();
        _bottomTimer.Start();
    }

    private void FenceWindow_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshItems();

        // 注意：这里绝不能调用 RefreshMonitorInfo()。
        // 窗口刚 Show() 时还没应用保存的坐标，实际待在系统级联位置（几乎总是主屏）；
        // 此刻按"当前位置"取归属屏会把副屏分区改写成主屏，随后 ApplyLayoutToWindow
        // 用主屏工作区判定其副屏坐标越界，把它拉回主屏 → 多分区全部重合。
        // 归属屏只信 Layout 里保存的值（由 manager 启动前 NormalizeLayout 校正），
        // 等位置恢复完成后再刷新显示文本。

        // 关键：SourceInitialized 阶段设的位置/尺寸可能被 XAML 的 Width/Height 在
        // 首次布局时覆盖。这里在 Loaded 之后延后一拍，等 XAML 与首次测量全部完成，
        // 再恢复一次布局，确保生效。
        Dispatcher.BeginInvoke(new Action(() =>
        {
            // 延后一拍：此时 XAML 默认尺寸已应用完毕，再恢复布局不会被覆盖。
            ApplyLayoutToWindow();
            // 不再调用 MonitorHelper.EnsureVisible：正常启动时坐标已由 manager 的
            // NormalizeLayout 校正到各屏内；万一调用它会把窗口拉回主屏中央固定点，
            // 多个分区就会在同一点重合。拖动结束后的 EnsureVisible 仍保留（那是单窗口主动操作）。
            RefreshMonitorInfo();
            // 恢复完成后才打开写回闸门；之后用户的拖动/缩放才允许写回 Layout。
            _viewReady = true;
            SyncLayoutFromWindow(alsoMonitor: true);
            _manager.RequestSave();
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>把 Layout 数据应用到窗口（恢复布局）。</summary>
    private void ApplyLayoutToWindow()
    {
        if (Layout.Width <= 0 || Layout.Height <= 0)
            return;

        _restoringLayout = true;
        try
        {
            var monitor = MonitorHelper.FindByDeviceName(Layout.MonitorDeviceName)
                          ?? MonitorHelper.GetPrimaryMonitor();
            if (monitor is not null)
            {
                var area = monitor.WorkArea;
                Width = Math.Min(Layout.Width, area.Width);
                Height = Math.Min(Layout.Height, area.Height);

                // 以归属屏为准：坐标中心点仍在该屏工作区内 → 原样恢复，不打扰用户摆放。
                // 关键修复：越界时不再把每个分区都拉到"屏中央同一点"（那样多个分区会
                // 全部重叠），而是用 FindFreeSpot 在该屏找一个不与其它分区重叠的空位。
                double left = Layout.Left;
                double top = Layout.Top;
                double cx = left + Width / 2;
                double cy = top + Height / 2;
                if (cx < area.Left || cx > area.Right || cy < area.Top || cy > area.Bottom)
                {
                    var occupied = _manager.GetOccupiedRectsExcept(Layout, Layout.MonitorDeviceName);
                    (left, top) = FenceManager.FindFreeSpot(
                        area, Width, Height, occupied, Layout.Id);
                }
                Left = left;
                Top = top;
            }
            else
            {
                Width = Layout.Width;
                Height = Layout.Height;
                Left = Layout.Left;
                Top = Layout.Top;
            }
        }
        finally
        {
            _restoringLayout = false;
        }
    }

    /// <summary>把窗口当前位置/尺寸/归属屏写回 Layout，并请求保存。</summary>
    private void SyncLayoutFromWindow(bool alsoMonitor)
    {
        if (!_viewReady || _restoringLayout || _isDragging || _isResizing)
            return;

        // 关键：DragMove() 走 Win32 原生消息，WPF 的 Left/Top 依赖属性在拖动结束后
        // 可能仍是旧值。若用它保存，跨屏拖动后会出现"设备名=副屏、坐标=主屏"的矛盾，
        // 重启按旧坐标定位就回到主屏。这里改用 GetWindowRect 读真实物理位置，再经
        // WPF 官方 TransformFromDevice 换算成 DIP，确保坐标与设备名同源、都反映真实所在屏。
        var hwnd = new WindowInteropHelper(this).Handle;
        bool gotReal = false;
        if (hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(hwnd, out var r))
        {
            var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice;
            if (transform is not null)
            {
                var tl = transform.Value.Transform(new Point(r.Left, r.Top));
                var br = transform.Value.Transform(new Point(r.Right, r.Bottom));
                if (br.X > tl.X && br.Y > tl.Y)
                {
                    Layout.Left = tl.X;
                    Layout.Top = tl.Y;
                    Layout.Width = br.X - tl.X;
                    Layout.Height = br.Y - tl.Y;
                    gotReal = true;
                }
            }
        }
        if (!gotReal)
        {
            // 句柄/变换不可用时的兜底（窗口尚未呈现等极端情况）。
            Layout.Left = Left;
            Layout.Top = Top;
            Layout.Width = Width;
            Layout.Height = Height;
        }

        if (alsoMonitor)
        {
            var monitor = MonitorHelper.GetMonitorForWindow(this);
            if (monitor is not null)
            {
                _lastKnownMonitorName = monitor.DeviceName;
                Layout.MonitorDeviceName = monitor.DeviceName;
            }
        }
        _manager.RequestSave();
    }

    /// <summary>供 manager 在 ShowAll 后调用，确保重新显示的窗口立即沉到底层。</summary>
    public void PushToBottomPublic() => PushToBottom();

    private void PushToBottom()
    {
        if (_pushingBottom || _isDragging || _isResizing || _restoringLayout || !IsLoaded || !IsVisible)
            return;
        try
        {
            _pushingBottom = true;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_BOTTOM,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
        finally
        {
            _pushingBottom = false;
        }
    }

    private void RefreshMonitorInfo()
    {
        var monitor = MonitorHelper.GetMonitorForWindow(this);
        if (monitor is not null)
        {
            MonitorText.Text = $"{monitor.DeviceName}{(monitor.IsPrimary ? " · 主屏" : "")}";
            _lastKnownMonitorName = monitor.DeviceName;
            Layout.MonitorDeviceName = monitor.DeviceName;
        }
    }

    /// <summary>重新填充图标列表。默认分区显示所有未归类项，其它分区显示自己的 Items。</summary>
    public void RefreshItems()
    {
        var items = _manager.GetItemsForFence(Layout);
        ItemsGrid.ItemsSource = items;
        StatusText.Text = Layout.IsDefault
            ? $"{items.Count} 项 · 未归类"
            : $"{items.Count} 项";
    }

    // ==================== 拖动 / 缩放 ====================

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
            return;
        _isDragging = true;
        try
        {
            DragMove();
        }
        finally
        {
            _isDragging = false;
        }

        MonitorHelper.EnsureVisible(this);
        RefreshMonitorInfo();
        PushToBottom();
        // 拖动结束后同步归属屏（可能拖到了另一块屏）。
        SyncLayoutFromWindow(alsoMonitor: true);
    }

    private void ResizeGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isResizing = true;
        _resizeStartScreen = PointToScreen(e.GetPosition(this));
        _startWidth = ActualWidth;
        _startHeight = ActualHeight;
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void ResizeGrip_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isResizing)
            return;
        var current = PointToScreen(e.GetPosition(this));
        Width = Math.Max(MinWidth, _startWidth + (current.X - _resizeStartScreen.X));
        Height = Math.Max(MinHeight, _startHeight + (current.Y - _resizeStartScreen.Y));
    }

    private void ResizeGrip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isResizing)
            return;
        _isResizing = false;
        ((UIElement)sender).ReleaseMouseCapture();
        MonitorHelper.EnsureVisible(this);
        PushToBottom();
        SyncLayoutFromWindow(alsoMonitor: true);
    }

    // ==================== 分区管理 ====================

    private void NewFenceButton_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _manager.CreateFence();
    }

    private void CloseButton_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _manager.RemoveFence(this);
    }

    private void MenuRenameFence_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new RenameWindow(Layout.Name) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.NewName is not null
            && !string.Equals(dlg.NewName, Layout.Name, StringComparison.Ordinal))
        {
            Layout.Name = dlg.NewName;
            FenceNameText.Text = dlg.NewName;
            Title = $"桌面分区 - {dlg.NewName}";
            _manager.RequestSave();
        }
    }

    private void MenuDeleteFence_Click(object sender, RoutedEventArgs e) => _manager.RemoveFence(this);

    private void MenuExit_Click(object sender, RoutedEventArgs e) => _manager.ExitAll();

    // ==================== 文件项交互（沿用里程碑 3）====================

    private void Item_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount < 2)
            return;
        var item = (sender as FrameworkElement)?.DataContext as DesktopItem;
        if (item is not null)
            OpenItem(item);
        e.Handled = true;
    }

    private void Item_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        _contextItem = (sender as FrameworkElement)?.DataContext as DesktopItem;
        if (sender is FrameworkElement fe && fe.ContextMenu is not null)
        {
            foreach (var mi in fe.ContextMenu.Items.OfType<MenuItem>())
                mi.IsEnabled = _contextItem is not null;
        }
    }

    private static void OpenItem(DesktopItem item)
    {
        if (!File.Exists(item.FullPath) && !Directory.Exists(item.FullPath))
        {
            MessageBox.Show("该文件或文件夹已不存在。", "打开",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ShellService.Open(item.FullPath);
    }

    private void MenuOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_contextItem is not null)
            OpenItem(_contextItem);
    }

    private void MenuProperties_Click(object sender, RoutedEventArgs e)
    {
        if (_contextItem is null)
            return;
        if (!File.Exists(_contextItem.FullPath) && !Directory.Exists(_contextItem.FullPath))
        {
            MessageBox.Show("该文件或文件夹已不存在。", "属性",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ShellService.ShowProperties(_contextItem.FullPath);
    }

    private void MenuRename_Click(object sender, RoutedEventArgs e)
    {
        if (_contextItem is null)
            return;
        var oldPath = _contextItem.FullPath;
        if (!File.Exists(oldPath) && !Directory.Exists(oldPath))
        {
            MessageBox.Show("该文件或文件夹已不存在。", "重命名",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new RenameWindow(_contextItem.Name) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.NewName is null)
            return;
        if (string.Equals(dlg.NewName, _contextItem.Name, StringComparison.Ordinal))
            return;

        var parent = Path.GetDirectoryName(oldPath);
        if (string.IsNullOrEmpty(parent))
            return;
        var newPath = Path.Combine(parent, dlg.NewName);
        if (string.Equals(newPath, oldPath, StringComparison.OrdinalIgnoreCase))
            return;
        if (File.Exists(newPath) || Directory.Exists(newPath))
        {
            MessageBox.Show("已存在同名的文件或文件夹。", "重命名",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            if (Directory.Exists(oldPath))
                Directory.Move(oldPath, newPath);
            else
                File.Move(oldPath, newPath);
            _manager.RefreshAllFences();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"重命名失败：{ex.Message}", "重命名",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void MenuDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_contextItem is null)
            return;
        var answer = MessageBox.Show(
            $"确定要把「{_contextItem.Name}」移到回收站吗？\n（可以从回收站还原）",
            "删除", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            if (!ShellService.DeleteToRecycleBin(_contextItem.FullPath))
            {
                MessageBox.Show("删除失败，可能该文件正被其它程序占用。", "删除",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            _manager.RefreshAllFences();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"删除失败：{ex.Message}", "删除",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void MenuUnclassify_Click(object sender, RoutedEventArgs e)
    {
        if (_contextItem is not null)
            _manager.UnclassifyPath(_contextItem.FullPath);
    }

    // ==================== 拖放归类（里程碑 5B）====================

    /// <summary>
    /// PreviewMouseDown 记录拖动候选起点。用 Preview 是为了在 StackPanel 的
    /// MouseLeftButtonDown(双击) 之前拿到事件，两者靠移动阈值区分：不动=双击，移动=拖放。
    /// </summary>
    private void Item_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragItem = (sender as FrameworkElement)?.DataContext as DesktopItem;
        _dragOrigin = e.GetPosition(this);
        _dragPending = _dragItem is not null;
    }

    /// <summary>按住左键移动超过阈值 → 启动拖放，携带该项完整路径。</summary>
    private void Item_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragPending || _dragItem is null || e.LeftButton != MouseButtonState.Pressed)
            return;

        var current = e.GetPosition(this);
        if (Math.Abs(current.X - _dragOrigin.X) < 6 && Math.Abs(current.Y - _dragOrigin.Y) < 6)
            return;

        _dragPending = false; // 只启动一次
        var data = new DataObject();
        data.SetData(DragFormat, _dragItem.FullPath);
        DragDrop.DoDragDrop(this, data, DragDropEffects.Move);
        _dragItem = null;
    }

    // ==================== 拖放目标：接收文件/其它分区的项 ====================

    private void Content_DragEnter(object sender, DragEventArgs e) => UpdateDropEffect(e);

    private void Content_DragOver(object sender, DragEventArgs e) => UpdateDropEffect(e);

    private void UpdateDropEffect(DragEventArgs e)
    {
        // 接受两种数据：本程序分区项(自定义格式) 或 资源管理器/桌面拖来的文件(FileDrop)。
        bool acceptable = e.Data.GetDataPresent(DragFormat)
                          || e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = acceptable ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;

        if (acceptable && !_dropHover)
        {
            _dropHover = true;
            RootBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromArgb(0xFF, 0x4C, 0xAF, 0xFF));
            RootBorder.BorderThickness = new Thickness(2);
        }
    }

    private void Content_DragLeave(object sender, DragEventArgs e)
    {
        if (!_dropHover)
            return;
        // 只有当鼠标真正离开整个分区窗口时才取消高亮（子元素间移动会触发 DragLeave）。
        var pos = e.GetPosition(this);
        if (pos.X < 0 || pos.Y < 0 || pos.X > ActualWidth || pos.Y > ActualHeight)
            ResetDropHighlight();
    }

    private void Content_Drop(object sender, DragEventArgs e)
    {
        ResetDropHighlight();

        var paths = new List<string>();
        if (e.Data.GetDataPresent(DragFormat))
        {
            if (e.Data.GetData(DragFormat) is string one && !string.IsNullOrWhiteSpace(one))
                paths.Add(one);
        }
        else if (e.Data.GetDataPresent(DataFormats.FileDrop)
                 && e.Data.GetData(DataFormats.FileDrop) is string[] many)
        {
            paths.AddRange(many.Where(p => !string.IsNullOrWhiteSpace(p)));
        }

        if (paths.Count > 0)
            _manager.MovePathsToFence(paths, Layout);

        e.Handled = true;
    }

    private void ResetDropHighlight()
    {
        if (!_dropHover)
            return;
        _dropHover = false;
        RootBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(
            System.Windows.Media.Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
        RootBorder.BorderThickness = new Thickness(1);
    }
}
