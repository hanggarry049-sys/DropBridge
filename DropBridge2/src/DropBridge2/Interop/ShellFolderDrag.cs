using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DropBridge2.Core.Model;
using DropBridge2.Services;
using ComData = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace DropBridge2.Interop;

/// <summary>通过和资源管理器相同的 Shell 数据对象传递目录。拖影、拖放提示和鼠标由 Shell 管理。</summary>
internal static class ShellFolderDrag
{
    private static readonly Guid DataHandler = new("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4");

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr context, in Guid handler, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out ComData data);
    }

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr bind, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    [DllImport("shell32.dll", ExactSpelling = true)]
    internal static extern int SHDoDragDrop(IntPtr window, [MarshalAs(UnmanagedType.Interface)] ComData data,
        [MarshalAs(UnmanagedType.Interface)] IDropSource source, DragDropEffects allowed, out DragDropEffects effect);

    internal static ComData CreateData(string path)
    {
        SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItem).GUID, out var item);
        try
        {
            item.BindToHandler(IntPtr.Zero, DataHandler, typeof(ComData).GUID, out var data);
            return data;
        }
        finally { Marshal.ReleaseComObject(item); }
    }

    internal static DragDropEffects Start(Visual owner, BridgeItem item, DragDropEffects allowed)
    {
        var path = item.Path;
        ComData data;
        try { data = CreateData(path); }
        catch (Exception ex) when (ex is COMException or InvalidCastException or NotSupportedException
                                      or System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 只有尚未交给系统时才能回退，绝不在取消、失败或松手后发起第二次拖放。
            Log.Error("Shell 无法创建目录对象，回退到文件路径拖放", ex);
            if (!CanStart()) return DragDropEffects.None;
            data = new DataObject(DataFormats.FileDrop, new[] { path });
        }
        try
        {
            if (!CanStart()) return DragDropEffects.None;
            var image = ShellIcon.Decode(item.IconPng);
            double dpi = VisualTreeHelper.GetDpi(owner).DpiScaleX;
            bool desktop = DesktopDropSource.AtPointer() == true;
            bool switching = false;
            while (true)
            {
                if (image != null) AttachImage(data, image, dpi);
                if (!CanStart())
                {
                    if (switching && desktop && !NativeMethods.EscapeDown() && DesktopDropSource.AtPointer() == true)
                        return CreateDesktopShortcut(path);
                    break;
                }
                var source = new DesktopDropSource(desktop);
                var mask = source.Allowed(allowed);
                int hr = SHDoDragDrop(IntPtr.Zero, data, source, mask, out var result);
                Marshal.ThrowExceptionForHR(hr);
                if (hr == DesktopDropSource.Drop) return result;
                if (hr != DesktopDropSource.Cancel || NativeMethods.EscapeDown()) break;
                if (source.ShortcutOnRelease) return CreateDesktopShortcut(path);
                if (!source.SwitchMode) break;
                switching = true;
                desktop = !desktop;
            }
            return DragDropEffects.None;
        }
        finally { if (Marshal.IsComObject(data)) Marshal.ReleaseComObject(data); }
    }

    private static DragDropEffects CreateDesktopShortcut(string path)
    {
        FolderShortcut.Create(path, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        return DragDropEffects.Link;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DragImage
    {
        internal int Width, Height, OffsetX, OffsetY;
        internal IntPtr Bitmap;
        internal uint ColorKey;
    }

    [ComImport, Guid("83E07D0D-0C5F-4163-BF1A-60B274051E40"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDragSourceHelper2
    {
        [PreserveSig] int InitializeFromBitmap(ref DragImage image, [MarshalAs(UnmanagedType.Interface)] ComData data);
        [PreserveSig] int InitializeFromWindow(IntPtr window, IntPtr point, [MarshalAs(UnmanagedType.Interface)] ComData data);
        [PreserveSig] int SetFlags(uint flags);
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, [In] int[] info, uint usage,
        out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);

    // 每次越弧只做一次，直接使用已有的目录快照。系统负责合成和跟随，不需要透明跟随窗口。
    internal static bool AttachImage(ComData data, BitmapSource image, double dpi)
    {
        IDragSourceHelper2? helper = null;
        IntPtr bitmap = IntPtr.Zero;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("4657278A-411B-11D2-839A-00C04FD918D0"))!;
            helper = (IDragSourceHelper2)Activator.CreateInstance(type)!;
            helper.SetFlags(1); // DSH_ALLOWDROPDESCRIPTIONTEXT
            var scale = Math.Clamp(Math.Round(64 * dpi), 32, 192) / Math.Max(image.PixelWidth, image.PixelHeight);
            var scaled = new TransformedBitmap(image, new ScaleTransform(scale, scale));
            // InitializeFromBitmap 自行预乘 alpha，因此传入直通 BGRA。
            var source = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int w = source.PixelWidth, h = source.PixelHeight;
            int[] header = [40, w, -h, 1 | (32 << 16), 0, 0, 0, 0, 0, 0];
            bitmap = CreateDIBSection(IntPtr.Zero, header, 0, out var bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero || bits == IntPtr.Zero) return false;
            source.CopyPixels(Int32Rect.Empty, bits, w * h * 4, w * 4);
            var drag = new DragImage
            {
                Width = w, Height = h, OffsetX = w / 2, OffsetY = h * 3 / 4,
                Bitmap = bitmap, ColorKey = 0xFFFFFFFF
            };
            if (helper.InitializeFromBitmap(ref drag, data) < 0) return false;
            bitmap = IntPtr.Zero; // 初始化成功后由 Shell 接管 HBITMAP。
            return true;
        }
        catch (Exception ex) { Log.Error("使用系统默认拖影", ex); return false; }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (helper is not null) Marshal.ReleaseComObject(helper);
        }
    }

    private static bool CanStart() => NativeMethods.LeftDown() && !NativeMethods.EscapeDown();
}
