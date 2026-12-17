using System.IO;
using System.Reflection;

namespace DesktopFence.Services;

/// <summary>
/// 里程碑 6：开机自启。用户选定方案 = 在当前用户的"启动"文件夹放一个快捷方式，
/// 指向项目的 run.bat（它负责设置 DOTNET_ROOT 再启动 exe）。
/// 不写注册表、不碰系统目录；用户随时可到启动文件夹删掉该快捷方式取消自启。
/// </summary>
public static class AutoStartService
{
    private const string LinkName = "DesktopFence.lnk";

    private static string StartupFolder =>
        Environment.GetFolderPath(Environment.SpecialFolder.Startup);

    private static string LinkPath => Path.Combine(StartupFolder, LinkName);

    public static bool IsEnabled => File.Exists(LinkPath);

    /// <summary>从 exe 所在目录向上查找 run.bat（源码运行时 exe 在 bin/Debug/... 下）。</summary>
    private static string? FindRunBat()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "run.bat");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    public static bool Enable()
    {
        try
        {
            var bat = FindRunBat();
            if (bat is null)
                return false;

            Directory.CreateDirectory(StartupFolder);

            // 用 WScript.Shell COM 创建 .lnk —— .NET 8 内置 COM interop，无需额外引用。
            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
                return false;
            object shell = Activator.CreateInstance(shellType)!;
            object shortcut = shellType.InvokeMember(
                "CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                new object[] { LinkPath })!;

            SetProp(shortcut, "TargetPath", bat);
            SetProp(shortcut, "WorkingDirectory", Path.GetDirectoryName(bat)!);
            SetProp(shortcut, "Arguments", "");
            SetProp(shortcut, "Description", "DesktopFence 桌面分区工具");
            SetProp(shortcut, "WindowStyle", 7); // 7 = 最小化启动，避免 bat 黑窗闪现
            shellType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool Disable()
    {
        try
        {
            if (File.Exists(LinkPath))
                File.Delete(LinkPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void SetProp(object target, string name, object value) =>
        target.GetType().InvokeMember(name, BindingFlags.SetProperty, null, target,
            new object[] { value });
}
