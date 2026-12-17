using System.Runtime.InteropServices;

namespace DesktopFence.Services.Interop;

/// <summary>
/// Shell 的 IShellItemImageFactory 接口封装。
/// 用它取到的图标与资源管理器一致（.lnk 会带小箭头叠加层、图片/视频会带缩略图），
/// 这是系统公开 COM 接口，不涉及 WorkerW/Progman 等非公开行为。
/// </summary>
internal static class ShellItemImageFactory
{
    private static readonly Guid IID_IShellItemImageFactory =
        new("bcc18b79-ba16-442f-80c4-8a59c30c463b");


    /// <summary>取图标的标志位（SIIGBF）。</summary>
    [Flags]
    private enum SiiGBF : uint
    {
        ResizeToFit = 0x00000000,   // 缩放到指定尺寸（默认）
        BiggerSizeOk = 0x00000001,  // 图标可放大到超过原始尺寸
        MemoryOnly = 0x00000002,
        IconOnly = 0x00000004,
        ThumbnailOnly = 0x00000008,
        InCacheOnly = 0x00000010
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size
    {
        public int Width;
        public int Height;
        public Size(int width, int height)
        {
            Width = width;
            Height = height;
        }
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    private interface IShellItemImageFactoryInternal
    {
        [PreserveSig]
        int GetImage(Size size, SiiGBF flags, out IntPtr hBitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out object ppv);

    [DllImport("gdi32.dll", PreserveSig = true)]
    private static extern bool DeleteObject(IntPtr hObject);

    /// <summary>
    /// 取指定路径的系统图标，返回 GDI 位图句柄（HBITMAP）。
    /// 调用方负责用 DeleteObject 释放返回的句柄。
    /// </summary>
    /// <returns>成功返回 HBITMAP；失败返回 IntPtr.Zero。</returns>
    public static IntPtr GetIconBitmap(string path, int size)
    {
        object? shellItemObj = null;
        IntPtr hBitmap = IntPtr.Zero;
        // COM 的 ref 参数需要可写副本，static readonly 字段不能直接作 ref。
        Guid iid = IID_IShellItemImageFactory;
        try
        {
            int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out shellItemObj);
            if (hr < 0 || shellItemObj is not IShellItemImageFactoryInternal factory)
                return IntPtr.Zero;

            // 取图标而非缩略图，并允许放大到目标尺寸，保证图标网格里大小一致。
            hr = factory.GetImage(new Size(size, size), SiiGBF.IconOnly | SiiGBF.BiggerSizeOk, out hBitmap);
            return hr >= 0 ? hBitmap : IntPtr.Zero;
        }
        catch (COMException)
        {
            return IntPtr.Zero;
        }
        finally
        {
            if (shellItemObj is not null)
                Marshal.ReleaseComObject(shellItemObj);
        }
    }

    /// <summary>释放 GetIconBitmap 返回的 HBITMAP。</summary>
    public static void ReleaseBitmap(IntPtr hBitmap)
    {
        if (hBitmap != IntPtr.Zero)
            DeleteObject(hBitmap);
    }
}
