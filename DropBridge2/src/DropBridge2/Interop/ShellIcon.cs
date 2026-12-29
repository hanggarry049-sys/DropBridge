using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static DropBridge2.Interop.NativeMethods;

namespace DropBridge2.Interop;

/// <summary>从 Windows Shell 捕获一次缩略图，取不到时使用该路径对应的系统图标。</summary>
internal static class ShellIcon
{
    private const int SizePx = 96;
    private static readonly SemaphoreSlim Workers = new(2);
    public static ImageSource Placeholder { get; } =
        Load("Folder", generic: true) ?? CreateFallback();

    public static async Task<string?> CaptureAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        await Workers.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                if (!Directory.Exists(path)) return null;
                var image = ShellImage(path) ?? Load(path);
                if (image is null) return null;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var buffer = new MemoryStream();
                encoder.Save(buffer);
                return Convert.ToBase64String(buffer.GetBuffer(), 0, (int)buffer.Length);
            }).ConfigureAwait(false);
        }
        catch (Exception) { return null; }
        finally { Workers.Release(); }
    }

    public static BitmapSource? Decode(string? png)
    {
        if (png is not { Length: > 0 and <= 131072 }) return null;
        try
        {
            var bytes = Convert.FromBase64String(png);
            // 先限制 PNG 头中的尺寸，避免损坏的条目触发大图解码。
            if (bytes.Length < 24 || System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16)) > 256 ||
                System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20)) > 256) return null;
            using var stream = new MemoryStream(bytes);
            var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var image = decoder.Frames[0];
            if (image.PixelWidth > 256 || image.PixelHeight > 256) return null;
            image.Freeze();
            return image;
        }
        catch (Exception) { return null; }
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, uint flags, out IntPtr bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, ImageBytes;
        public int XResolution, YResolution;
        public uint Used, Important;
    }

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bind, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? factory);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap,
        uint start, uint lines, [Out] byte[]? bits, ref BitmapInfo info, uint usage);

    private static BitmapSource? ShellImage(string path)
    {
        IShellItemImageFactory? factory = null;
        IntPtr handle = IntPtr.Zero, dc = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, iid, out factory) < 0 || factory is null) return null;
            // SIIGBF_RESIZETOFIT 允许资源管理器返回文件夹内容缩略图或专属图标。
            if (factory.GetImage(new NativeSize { Width = SizePx, Height = SizePx }, 0, out handle) < 0 ||
                handle == IntPtr.Zero) return null;
            dc = CreateCompatibleDC(IntPtr.Zero);
            var info = new BitmapInfo { Size = (uint)Marshal.SizeOf<BitmapInfo>() };
            if (dc == IntPtr.Zero || GetDIBits(dc, handle, 0, 0, null, ref info, 0) == 0) return null;
            int w = info.Width, h = Math.Abs(info.Height);
            if (w is < 1 or > SizePx || h is < 1 or > SizePx) return null;
            // 保留透明边缘。GDI 的普通位图转换可能把透明像素变成黑底。
            var pixels = new byte[w * h * 4];
            info = new BitmapInfo { Size = info.Size, Width = w, Height = -h, Planes = 1, BitCount = 32 };
            if (GetDIBits(dc, handle, 0, (uint)h, pixels, ref info, 0) != h) return null;
            bool alpha = false;
            for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] != 0) { alpha = true; break; }
            var image = BitmapSource.Create(w, h, 96, 96, alpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32,
                null, pixels, w * 4);
            image.Freeze();
            return image;
        }
        catch (Exception) { return null; }
        finally
        {
            if (dc != IntPtr.Zero) DeleteDC(dc);
            if (handle != IntPtr.Zero) DeleteObject(handle);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }

    private static ImageSource CreateFallback()
    {
        var shape = Geometry.Parse("M0,5 L14,5 L19,10 L40,10 L40,35 L0,35 Z");
        var image = new DrawingImage(new GeometryDrawing(Brushes.Goldenrod, null, shape));
        image.Freeze();
        return image;
    }

    private static BitmapSource? Load(string path, bool generic = false)
    {
        var info = new SHFILEINFO();
        uint flags = SHGFI_ICON | SHGFI_LARGEICON;
        if (generic) flags |= SHGFI_USEFILEATTRIBUTES;
        IntPtr h = SHGetFileInfo(path, generic ? FILE_ATTRIBUTE_DIRECTORY : 0, ref info,
            (uint)System.Runtime.InteropServices.Marshal.SizeOf<SHFILEINFO>(), flags);
        if (h == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;

        try
        {
            BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            DestroyIcon(info.hIcon);
        }
    }

    /// <summary>用系统默认操作打开目录。</summary>
    public static bool OpenFolder(string path)
        => Directory.Exists(path) && ShellExecuteW(IntPtr.Zero, "open", path, null, null, SW_SHOWNORMAL).ToInt64() > 32;
}
