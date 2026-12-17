using System.Windows;
using System.Windows.Threading;
using DesktopFence.Services;

namespace DesktopFence;

/// <summary>
/// 应用入口。里程碑 5A 起不再用 StartupUri 单窗口，而是由 FenceManager
/// 按布局创建多个分区窗口。ShutdownMode=OnExplicitShutdown：关某个分区不等于退出程序。
/// </summary>
public partial class App : Application
{
    private FenceManager? _manager;
    private TrayService? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 全局异常处理：避免分区窗口静默崩溃。
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"程序遇到问题：{args.Exception.Message}", "桌面分区",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        _manager = new FenceManager();
        _manager.Start();

        // 里程碑 6：托盘常驻 + 全局热键。托盘失败不应影响分区主体功能。
        try
        {
            _tray = new TrayService(_manager);
            _tray.StartHotkey();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("TrayService init failed: " + ex.Message);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        base.OnExit(e);
    }
}
