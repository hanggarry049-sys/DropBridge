using DropBridge2.Core.Interaction;
using System.Runtime.InteropServices;
using System.Text;

namespace DropBridge2.Interop;

/// <summary>Win32 互操作。集中在这里，别散落到窗口代码里。</summary>
internal static class NativeMethods
{
    // —————————————————————————— 窗口样式 ——————————————————————————

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    internal static bool LeftDown() => GetAsyncKeyState(1) < 0;
    internal static bool MouseButtonDown() => GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0;
    internal static bool EscapeDown() => GetAsyncKeyState(27) < 0;

    [DllImport("kernel32.dll")]
    private static extern bool QueryUnbiasedInterruptTime(out long ticks);
    internal static TimeSpan ActiveTime() => QueryUnbiasedInterruptTime(out var ticks)
        ? TimeSpan.FromTicks(ticks) : TimeSpan.FromMilliseconds(Environment.TickCount64);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);

    internal static bool HasExplorer()
    {
        IntPtr w = IntPtr.Zero;
        while ((w = FindWindowEx(IntPtr.Zero, w, "CabinetWClass", null)) != IntPtr.Zero)
            if (IsWindowVisible(w) && !IsIconic(w)) return true;
        return false;
    }

    internal static ForegroundKind Foreground()
    {
        IntPtr w = GetForegroundWindow();
        if (w == IntPtr.Zero) return ForegroundKind.Other;
        GetWindowThreadProcessId(w, out var pid);
        if (pid == GetCurrentProcessId()) return ForegroundKind.Own;
        var name = new StringBuilder(64);
        GetClassName(w, name, name.Capacity);
        return name.ToString() switch
        {
            "CabinetWClass" or "ExploreWClass" => IsZoomed(w)
                ? ForegroundKind.MaximizedExplorer : ForegroundKind.Explorer,
            "Progman" or "WorkerW" => ForegroundKind.Desktop,
            _ => ForegroundKind.Other
        };
    }

    internal const int GWL_EXSTYLE = -20;

    internal const int WS_EX_TOPMOST = 0x00000008;
    internal const int WS_EX_TRANSPARENT = 0x00000020;
    internal const int WS_EX_TOOLWINDOW = 0x00000080;
    internal const int WS_EX_LAYERED = 0x00080000;
    internal const int WS_EX_NOACTIVATE = 0x08000000;

    internal const int WM_NCHITTEST = 0x0084;
    internal const int WM_MOUSEACTIVATE = 0x0021;
    internal const int WM_MOUSEMOVE = 0x0200;
    internal const int WM_MOUSELEAVE = 0x02A3;
    internal const int WM_DPICHANGED = 0x02E0;
    internal const int WM_SETTINGCHANGE = 0x001A;

    internal const int HTTRANSPARENT = -1;
    internal const int MA_NOACTIVATE = 3;

    internal const uint SWP_NOSIZE = 0x0001;
    internal const uint SWP_NOMOVE = 0x0002;
    internal const uint SWP_NOZORDER = 0x0004;
    internal const uint SWP_NOACTIVATE = 0x0010;
    /// <summary>不加 SWP_NOREDRAW 会闪一帧；需求 §4 明确用 <c>SWP_NOREDRAW</c>。</summary>
    internal const uint SWP_NOREDRAW = 0x0008;
    internal const uint SWP_FRAMECHANGED = 0x0020;
    internal const uint SWP_NOOWNERZORDER = 0x0200;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    internal static int GetExStyle(IntPtr hWnd)
        => IntPtr.Size == 8 ? (int)GetWindowLongPtr64(hWnd, GWL_EXSTYLE) : GetWindowLong32(hWnd, GWL_EXSTYLE);

    internal static void SetExStyle(IntPtr hWnd, int style)
    {
        if (IntPtr.Size == 8) SetWindowLongPtr64(hWnd, GWL_EXSTYLE, (IntPtr)style);
        else SetWindowLong32(hWnd, GWL_EXSTYLE, style);
    }

    internal static void AddExStyle(IntPtr hWnd, int flags) => SetExStyle(hWnd, GetExStyle(hWnd) | flags);

    internal static void RemoveExStyle(IntPtr hWnd, int flags) => SetExStyle(hWnd, GetExStyle(hWnd) & ~flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
                                             int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorPos(out POINT lpPoint);

    /// <summary>诊断用：把真实光标挪到指定屏幕像素（会产生真正的 WM_MOUSEMOVE）。</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetCursorPos(int x, int y);

    /// <summary>
    /// 屏幕点上真正吃鼠标的那个窗口（诊断用）。
    /// <para>
    /// 会跳过命中测试返回 <c>HTTRANSPARENT</c> 的窗口 —— 正好用来验证
    /// "空白处到底有没有穿透到后面的资源管理器"。
    /// </para>
    /// </summary>
    [DllImport("user32.dll")]
    internal static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetTopWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    internal const uint GW_HWNDNEXT = 2;

    /// <summary>`WS_EX_TRANSPARENT`：窗口不参与命中测试（提示窗通常带这个）。</summary>
    internal const int WS_EX_TRANSPARENT_BIT = 0x00000020;

    internal static void GetWindowRectSafe(IntPtr hwnd, out RECT rect)
    {
        if (!GetWindowRect(hwnd, out rect)) rect = default;
    }

    [DllImport("user32.dll")]
    internal static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    internal static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    internal const uint MONITOR_DEFAULTTONEAREST = 2;

    [DllImport("shcore.dll")]
    internal static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>MDT_EFFECTIVE_DPI</summary>
    internal const int MDT_EFFECTIVE_DPI = 0;

    // —————————————————————————— 打开文件夹 ——————————————————————————

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr ShellExecuteW(IntPtr hwnd, string? lpOperation, string lpFile,
                                               string? lpParameters, string? lpDirectory, int nShowCmd);

    internal const int SW_SHOWNORMAL = 1;

    // —————————————————————————— 图标 ——————————————————————————

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    internal const uint SHGFI_ICON = 0x000000100;
    internal const uint SHGFI_LARGEICON = 0x000000000;
    internal const uint SHGFI_SMALLICON = 0x000000001;
    internal const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    internal const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
                                                ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DestroyIcon(IntPtr hIcon);

    // —————————————————————————— 我们的进程 ——————————————————————————

    [DllImport("kernel32.dll")]
    internal static extern uint GetCurrentProcessId();

    /// <summary>
    /// 前台是不是"能用拖放的地方" —— 资源管理器窗口，或桌面本身。
    /// <para>
    /// 桌面两种情况：<c>Progman</c>（经典桌面）和 <c>WorkerW</c>（开了"显示桌面图标"时真正持有
    /// 图标层的那层）。只认 <c>CabinetWClass</c> 会导致回到桌面时簇消失 —— 而桌面恰恰是
    /// "把文件夹拖到角落"最常见的场合。
    /// </para>
    /// </summary>
    internal static bool IsShellForeground(out IntPtr hwnd)
    {
        hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;

        var sb = new StringBuilder(64);
        GetClassName(hwnd, sb, sb.Capacity);
        string cls = sb.ToString();
        return cls is "CabinetWClass" or "ExploreWClass" or "Progman" or "WorkerW";
    }

    /// <summary>前台窗口是不是我们自己的进程（点气泡时不要因此隐藏自己）。</summary>
    internal static bool IsOwnForeground()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid == GetCurrentProcessId();
    }
}
