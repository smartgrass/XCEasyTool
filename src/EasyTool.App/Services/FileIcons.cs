using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace EasyTool.App.Services;

/// <summary>
/// 取文件 / 文件夹 / 程序的真实图标（走 shell 的 jumbo 256 图标，取不到退回 32px）。
/// 快捷方式页想让「拖进来的豆包」显示豆包自己的图标，就靠这里。
/// </summary>
public static class FileIcons
{
    private const uint SHGFI_SYSICONINDEX = 0x000004000;
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const int SHIL_JUMBO = 0x4;
    private const int ILD_TRANSPARENT = 0x1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [ComImport]
    [Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageList
    {
        int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);

        int ReplaceIcon(int i, IntPtr hicon, ref int pi);

        int SetOverlayImage(int iImage, int iOverlay);

        int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);

        int AddMasked(IntPtr hbmImage, int crMask, ref int pi);

        int Draw(IntPtr pimldp);

        int Remove(int i);

        int GetIcon(int i, int flags, out IntPtr picon);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi,
        uint cbFileInfo, uint uFlags);

    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList ppv);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static readonly Dictionary<string, BitmapSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>取图标；取不到返回 null（调用方退化成分类图标）。</summary>
    public static BitmapSource? Load(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        var key = CacheKey(path);
        if (Cache.TryGetValue(key, out var cached)) return cached;

        var source = LoadJumbo(path) ?? LoadLarge(path);
        Cache[key] = source;
        return source;
    }

    /// <summary>改名 / 换路径后要重新取图标。</summary>
    public static void ClearCache() => Cache.Clear();

    private static string CacheKey(string path)
    {
        var ext = Path.GetExtension(path);

        // 程序、快捷方式、没有扩展名的（驱动器 / 文件夹）各是各的图标，按完整路径缓存
        if (string.IsNullOrEmpty(ext)) return path;

        if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".ico", StringComparison.OrdinalIgnoreCase))
            return path;

        return "ext:" + ext.ToLowerInvariant();
    }

    private static BitmapSource? LoadJumbo(string path)
    {
        try
        {
            var info = new SHFILEINFO();
            uint size = (uint)Marshal.SizeOf<SHFILEINFO>();
            if (SHGetFileInfo(path, 0, ref info, size, SHGFI_SYSICONINDEX) == IntPtr.Zero) return null;

            var iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
            if (SHGetImageList(SHIL_JUMBO, ref iid, out var list) != 0 || list == null) return null;

            if (list.GetIcon(info.iIcon, ILD_TRANSPARENT, out var handle) != 0 || handle == IntPtr.Zero) return null;

            try
            {
                return ToBitmapSource(handle);
            }
            finally
            {
                DestroyIcon(handle);
            }
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource? LoadLarge(string path)
    {
        try
        {
            var info = new SHFILEINFO();
            uint size = (uint)Marshal.SizeOf<SHFILEINFO>();
            if (SHGetFileInfo(path, 0, ref info, size, SHGFI_ICON | SHGFI_LARGEICON) == IntPtr.Zero ||
                info.hIcon == IntPtr.Zero)
                return null;

            try
            {
                return ToBitmapSource(info.hIcon);
            }
            finally
            {
                DestroyIcon(info.hIcon);
            }
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource ToBitmapSource(IntPtr handle)
    {
        var source = Imaging.CreateBitmapSourceFromHIcon(handle, Int32Rect.Empty,
            BitmapSizeOptions.FromEmptyOptions());
        source.Freeze();
        return source;
    }
}
