using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace FolderFlix.Services;

public static class ThumbnailService
{
    public static string? Ensure(string videoPath, string cacheDir, string episodeKey)
    {
        if (string.IsNullOrWhiteSpace(videoPath) || !File.Exists(videoPath))
            return null;

        Directory.CreateDirectory(cacheDir);
        FileUtil.Unhide(cacheDir);

        var safeKey = string.Join("_", episodeKey.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
        var target = Path.Combine(cacheDir, $"thumb-{safeKey}.png");
        if (File.Exists(target) && new FileInfo(target).Length > 0)
        {
            FileUtil.Unhide(target);
            return target;
        }

        try
        {
            if (!TryExtract(videoPath, target))
                return null;
            return target;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryExtract(string videoPath, string target)
    {
        var hr = SHCreateItemFromParsingName(videoPath, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
        if (hr != 0 || factory is null)
            return false;

        var size = new SIZE { cx = 640, cy = 360 };
        factory.GetImage(size, SIIGBF.ResizeToFit | SIIGBF.BiggerSizeOk | SIIGBF.ThumbnailOnly, out var hbitmap);
        if (hbitmap == IntPtr.Zero)
            factory.GetImage(size, SIIGBF.ResizeToFit | SIIGBF.BiggerSizeOk, out hbitmap);
        if (hbitmap == IntPtr.Zero)
            return false;

        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hbitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var stream = File.Create(target);
            encoder.Save(stream);
            FileUtil.Unhide(target);
            return true;
        }
        finally
        {
            DeleteObject(hbitmap);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        string pszPath,
        IntPtr pbc,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        void GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [Flags]
    private enum SIIGBF
    {
        ResizeToFit = 0x00,
        BiggerSizeOk = 0x01,
        MemoryOnly = 0x02,
        IconOnly = 0x04,
        ThumbnailOnly = 0x08,
        InCacheOnly = 0x10
    }
}
