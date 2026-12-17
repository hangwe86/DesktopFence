using DesktopFence.Services.Interop;

namespace DesktopFence.Services;

/// <summary>
/// 系统层：Shell 操作封装。全部使用公开 Shell API，遵循文档的安全边界：
/// 删除一律走回收站（FOF_ALLOWUNDO），绝不永久删除。
/// </summary>
public static class ShellService
{
    /// <summary>用系统默认程序打开文件或文件夹（与双击资源管理器里的项一致）。</summary>
    public static void Open(string path)
    {
        NativeMethods.ShellExecute(IntPtr.Zero, "open", path,
            null, null, NativeMethods.SW_SHOWNORMAL);
    }

    /// <summary>弹出系统"属性"对话框。</summary>
    public static void ShowProperties(string path)
    {
        NativeMethods.ShellExecute(IntPtr.Zero, "properties", path,
            null, null, NativeMethods.SW_SHOWNORMAL);
    }

    /// <summary>
    /// 把文件或文件夹移入回收站。返回是否成功。
    /// 确认框由调用方（UI 层）负责，这里只用 FOF_NOCONFIRMATION 避免二次弹窗。
    /// </summary>
    public static bool DeleteToRecycleBin(string path)
    {
        var op = new NativeMethods.SHFILEOPSTRUCTW
        {
            hwnd = IntPtr.Zero,
            wFunc = NativeMethods.FO_DELETE,
            // SHFileOperation 要求 pFrom 以两个 null 结尾；LPWStr 编组会自动补一个，
            // 所以这里手动拼一个 \0。
            pFrom = path + "\0",
            pTo = null,
            fFlags = NativeMethods.DELETE_TO_RECYCLE_FLAGS,
        };

        int result = NativeMethods.SHFileOperation(ref op);
        // 返回 0 且用户未中止才算删除成功。
        return result == 0 && !op.fAnyOperationsAborted;
    }
}
