using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace DropBridge2.Interop;

/// <summary>快速松手时的兜底。只生成指向原目录的 .lnk，重名时不覆盖。</summary>
internal static class FolderShortcut
{
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder path, int capacity, IntPtr findData, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    private static extern void SHParseDisplayName(string path, IntPtr context, out IntPtr pidl, uint mask, IntPtr attributes);

    private static IShellLinkW NewLink() =>
        (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(new("00021401-0000-0000-C000-000000000046"))!)!;

    internal static string Create(string folder, string destination)
    {
        if (!Path.IsPathFullyQualified(destination) || !Directory.Exists(destination) || !Directory.Exists(folder))
            throw new DirectoryNotFoundException();
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        if (name.Length == 0) name = "驱动器";
        string temp = Path.Combine(destination, $".{Guid.NewGuid():N}.tmp");
        var link = NewLink();
        try
        {
            SHParseDisplayName(folder,IntPtr.Zero,out var pidl,0,IntPtr.Zero);
            try { link.SetIDList(pidl); }
            finally { Marshal.FreeCoTaskMem(pidl); }
            ((IPersistFile)link).Save(temp, true);
            for (int i=1; ; i++)
            {
                var file = Path.Combine(destination, (i == 1 ? name : $"{name} ({i})") + ".lnk");
                try { File.Move(temp,file); return file; }
                catch (IOException) when (File.Exists(file) || Directory.Exists(file)) { }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(link);
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    internal static string ReadTarget(string file)
    {
        var link = NewLink();
        try
        {
            ((IPersistFile)link).Load(file, 0);
            var path = new System.Text.StringBuilder(32768);
            link.GetPath(path,path.Capacity,IntPtr.Zero,0);
            return path.ToString();
        }
        finally { Marshal.ReleaseComObject(link); }
    }
}
