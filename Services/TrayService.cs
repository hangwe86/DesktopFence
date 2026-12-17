using System.Drawing;
using System.Windows.Forms;
using System.Windows.Interop;
using DesktopFence.Services.Interop;

namespace DesktopFence.Services;

/// <summary>
/// 里程碑 6：系统托盘常驻 + 全局热键。
/// - 左键单击托盘 / Ctrl+Shift+D：一键显示或隐藏所有分区。
/// - 右键菜单：显示/隐藏、开机自启开关、退出。
/// WinForms 的 NotifyIcon 用于托盘；message-only 窗口承载 RegisterHotKey。
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly FenceManager _manager;
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _autostartItem;
    private HwndSource? _hotkeyHost;

    private const int HotkeyId = 0x4446; // 'DF'
    private const uint ToggleMods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT;
    private const uint ToggleVk = 0x44; // D

    public TrayService(FenceManager manager)
    {
        _manager = manager;

        _autostartItem = new ToolStripMenuItem("开机自启");
        _autostartItem.Click += (_, _) => ToggleAutoStart();

        var menu = new ContextMenuStrip();
        menu.Items.Add("显示 / 隐藏所有分区", null, (_, _) => _manager.ToggleAll());
        menu.Items.Add(_autostartItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => _manager.ExitAll());

        _tray = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "桌面分区（Ctrl+Shift+D 显隐）",
            Visible = true,
            ContextMenuStrip = menu
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                _manager.ToggleAll();
        };
        RefreshAutoStartState();
    }

    /// <summary>创建隐藏消息窗口并注册全局热键；失败不影响托盘其它功能。</summary>
    public void StartHotkey()
    {
        try
        {
            var p = new HwndSourceParameters("DesktopFenceHotkeyHost")
            {
                WindowStyle = 0,
                Width = 0,
                Height = 0,
                ParentWindow = new IntPtr(-3) // HWND_MESSAGE：消息窗口，不可见、不进任务栏
            };
            _hotkeyHost = new HwndSource(p);
            _hotkeyHost.AddHook(WndProc);
            bool ok = NativeMethods.RegisterHotKey(_hotkeyHost.Handle, HotkeyId, ToggleMods, ToggleVk);
            if (!ok)
                System.Diagnostics.Debug.WriteLine(
                    "RegisterHotKey failed, win32err=" +
                    System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("StartHotkey: " + ex.Message);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            _manager.ToggleAll();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private static Icon LoadIcon()
    {
        try
        {
            var icon = Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath);
            if (icon is not null)
                return icon;
        }
        catch { /* 提取失败用系统图标兜底 */ }
        return SystemIcons.Application;
    }

    private void RefreshAutoStartState()
    {
        _autostartItem.Checked = AutoStartService.IsEnabled;
    }

    private void ToggleAutoStart()
    {
        bool target = !AutoStartService.IsEnabled;
        bool ok = target ? AutoStartService.Enable() : AutoStartService.Disable();
        if (!ok)
        {
            MessageBox.Show(target ? "设置开机自启失败。" : "取消开机自启失败。",
                "桌面分区", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        RefreshAutoStartState();
    }

    public void Dispose()
    {
        if (_hotkeyHost is not null)
        {
            try { NativeMethods.UnregisterHotKey(_hotkeyHost.Handle, HotkeyId); }
            catch { /* 退出时句柄可能已失效 */ }
            _hotkeyHost.RemoveHook(WndProc);
            _hotkeyHost.Dispose();
            _hotkeyHost = null;
        }
        _tray.Visible = false;
        _tray.Dispose();
    }
}
