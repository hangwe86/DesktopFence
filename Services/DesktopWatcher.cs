using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace DesktopFence.Services;

/// <summary>
/// 系统层：监听用户桌面与公共桌面的变化，300ms 防抖后回调刷新。
/// 只关心"结构变化"（新建/删除/重命名），不监听内容 Changed——
/// 否则一个正在下载的文件会每写一次就触发刷新，导致列表抖动。
/// </summary>
public sealed class DesktopWatcher : IDisposable
{
    private readonly FileSystemWatcher[] _watchers;
    private readonly DispatcherTimer _debounceTimer;
    private readonly Action _onChanged;
    private bool _disposed;

    public DesktopWatcher(Action onChanged)
    {
        _onChanged = onChanged;
        _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _debounceTimer.Tick += DebounceTimer_Tick;

        var paths = new[]
        {
            DesktopScanner.UserDesktopPath,
            DesktopScanner.PublicDesktopPath
        };

        var list = new List<FileSystemWatcher>();
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p) || !Directory.Exists(p))
                continue;

            var w = new FileSystemWatcher(p)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                IncludeSubdirectories = false,
            };
            w.Created += OnFsEvent;
            w.Deleted += OnFsEvent;
            w.Renamed += OnFsEvent; // RenamedEventArgs 继承自 FileSystemEventArgs，签名兼容
            w.Error += (_, _) => ScheduleRefresh(); // 监听异常时也尝试刷新恢复
            w.EnableRaisingEvents = true;
            list.Add(w);
        }
        _watchers = list.ToArray();
    }

    private void DebounceTimer_Tick(object? sender, EventArgs e)
    {
        _debounceTimer.Stop();
        if (!_disposed)
            _onChanged();
    }

    private void OnFsEvent(object sender, FileSystemEventArgs e) => ScheduleRefresh();

    /// <summary>
    /// FileSystemWatcher 的事件来自后台线程，必须切回 UI 线程操作 DispatcherTimer。
    /// 300ms 内多次事件会被合并成一次刷新。
    /// </summary>
    private void ScheduleRefresh()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
            return;
        dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposed)
                return;
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }));
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _debounceTimer.Stop();
        foreach (var w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
    }
}
