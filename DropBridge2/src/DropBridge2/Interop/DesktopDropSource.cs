using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace DropBridge2.Interop;

[ComVisible(true), Guid("00000121-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IDropSource
{
    [PreserveSig] int QueryContinueDrag([MarshalAs(UnmanagedType.Bool)] bool escape, uint keys);
    [PreserveSig] int GiveFeedback(uint effect);
}

[ComVisible(true), Guid("0000012B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IDropSourceNotify
{
    [PreserveSig] int DragEnterTarget(IntPtr target);
    [PreserveSig] int DragLeaveTarget();
}

// OLE 每次拖放的允许操作是固定的。跨越桌面时在按住左键期间切换操作集，
// 松手时再检查一次，绝不把面向普通目录的复制或移动提交给桌面。
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
internal sealed class DesktopDropSource(bool linkOnly) : IDropSource, IDropSourceNotify
{
    internal const int Drop = 0x40100, Cancel = 0x40101, DefaultCursors = 0x40102;
    private const uint Left = 1, Right = 2, Shift = 4, Control = 8;
    private bool _desktopTarget;
    private uint _feedback;
    internal DragDropEffects Allowed(DragDropEffects effects) => linkOnly ? DragDropEffects.Link : effects;
    internal bool SwitchMode { get; private set; }
    internal bool ShortcutOnRelease { get; private set; }

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);

    internal static bool DesktopClass(string name) => name is "Progman" or "WorkerW";

    private static bool? DesktopWindow(IntPtr window)
    {
        var root = GetAncestor(window, 2); // GA_ROOT，排除普通资源管理器中的同名列表控件
        if (root == IntPtr.Zero) return null;
        var cls = new StringBuilder(48);
        if (NativeMethods.GetClassName(root,cls,cls.Capacity) == 0) return null;
        string name = cls.ToString();
        // 拖影窗口截获命中时，交给 OLE 的实际目标通知判断。
        return name == "SysDragImage" ? null : DesktopClass(name);
    }

    internal static bool? AtPointer()
    {
        if (!NativeMethods.GetCursorPos(out var point)) return null;
        var window = NativeMethods.WindowFromPoint(point);
        return window == IntPtr.Zero ? null : DesktopWindow(window);
    }

    public int DragEnterTarget(IntPtr target)
    {
        _desktopTarget = DesktopWindow(target) == true;
        return 0;
    }

    public int DragLeaveTarget()
    {
        _desktopTarget = false;
        _feedback = 0;
        return 0;
    }

    public int GiveFeedback(uint effect)
    {
        _feedback = effect;
        return DefaultCursors;
    }

    public int QueryContinueDrag(bool escape, uint keys) =>
        Decide(escape, keys, AtPointer(), _desktopTarget);

    internal int Decide(bool escape, uint keys, bool? desktop, bool desktopTarget)
    {
        if (escape || (keys & Right) != 0) return Cancel;
        if ((keys & Left) != 0)
        {
            // DragEnterTarget 有时比当前鼠标位置晚一帧。切换只跟随指针，松手再核对两者。
            if (desktop == null && !desktopTarget) return 0;
            if ((desktop ?? desktopTarget) == linkOnly) return 0;
            SwitchMode = true;
            return Cancel;
        }
        if (desktop == true || desktopTarget)
        {
            if (linkOnly && _feedback == (uint)DragDropEffects.Link && (keys & (Shift | Control)) == 0)
                return Drop;
            // 跨界同一帧就松手，或修饰键要求复制/移动。先取消 OLE，再只写快捷方式。
            ShortcutOnRelease = true;
            return Cancel;
        }
        return desktop.HasValue && !linkOnly ? Drop : Cancel;
    }
}
