using DropBridge2.Core.Geometry;
using static DropBridge2.Interop.NativeMethods;

namespace DropBridge2.Interop;

/// <summary>一个显示器的工作区（物理像素）+ 它的 DPI 缩放。</summary>
internal readonly record struct ScreenMetrics(IntPtr Monitor, RECT Work, double Scale)
{
    /// <summary>工作区短边，DIP。`R_f` 由它算。</summary>
    public double ShortSideDip => Math.Min(Work.Width, Work.Height) / Scale;

    /// <summary>工作区（DIP）。**只用来算尺寸，不要当作 WPF 的全局坐标** —— 多屏不同缩放时原点换算不成立。</summary>
    public WorkAreaRect WorkDip => new(Work.Left / Scale, Work.Top / Scale, Work.Width / Scale, Work.Height / Scale);

    public double WidthDip => Work.Width / Scale;
    public double HeightDip => Work.Height / Scale;
}

/// <summary>把"窗口该贴在哪个角的哪个位置"算成物理像素，绕开 WPF 的 DIP 换算。</summary>
internal static class ScreenResolver
{
    /// <summary>去掉任务栏后的工作区。</summary>
    public static ScreenMetrics WorkAreaOf(IntPtr hwnd)
    {
        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        return WorkAreaOfMonitor(monitor);
    }

    public static ScreenMetrics WorkAreaOfMonitor(IntPtr monitor)
    {
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi))
        {
            // 拿不到就退回主屏
            monitor = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTONEAREST);
            mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfo(monitor, ref mi);
        }

        double scale = 1.0;
        if (GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX > 0)
            scale = dpiX / 96.0;

        return new ScreenMetrics(monitor, mi.rcWork, scale);
    }

    /// <summary>
    /// 主屏 / 当前前台窗口所在屏。FR-04：跟随资源管理器，找不到就用主屏。
    /// <para>当前实现的取舍：只在**资源管理器是前台**时才换屏，其它时候留在原屏 —— 否则
    /// 用户一开浏览器簇就跳走，比不跟随更烦。跟到哪是"粘性"的。</para>
    /// </summary>
    public static ScreenMetrics PreferredScreen(IntPtr fallbackHwnd)
    {
        if (IsShellForeground(out IntPtr fg))
            return WorkAreaOf(fg);
        return WorkAreaOf(fallbackHwnd);
    }

    /// <summary>
    /// 窗口的物理矩形：以角心为中心，朝屏幕内铺开 <paramref name="reachDip"/>，
    /// 朝屏幕外多留 <paramref name="padDip"/> 装外投影（那部分在屏幕外，看不见，但不会被裁）。
    /// </summary>
    public static (int X, int Y, int W, int H) WindowRect(Core.Model.Corner corner, ScreenMetrics screen,
                                                         double reachDip, double padDip)
    {
        double s = screen.Scale;
        int reach = (int)Math.Ceiling(reachDip * s);
        int pad = (int)Math.Ceiling(padDip * s);

        return corner switch
        {
            Core.Model.Corner.TopLeft => (screen.Work.Left - pad, screen.Work.Top - pad, reach + pad, reach + pad),
            Core.Model.Corner.TopRight => (screen.Work.Right - reach, screen.Work.Top - pad, reach + pad, reach + pad),
            Core.Model.Corner.BottomLeft => (screen.Work.Left - pad, screen.Work.Bottom - reach, reach + pad, reach + pad),
            _ => (screen.Work.Right - reach, screen.Work.Bottom - reach, reach + pad, reach + pad),
        };
    }

    /// <summary>
    /// 角心在窗口内的位置（DIP）：朝屏幕外的两边各留一个 pad，朝屏幕内的两边铺满 <paramref name="reachDip"/>。
    /// 窗口边长 = reach + pad，所以窗口宽高减去 pad 就是 reach。
    /// </summary>
    public static Vec2 OriginInWindow(Core.Model.Corner corner, double reachDip, double padDip)
    {
        return corner switch
        {
            Core.Model.Corner.TopLeft => new Vec2(padDip, padDip),
            Core.Model.Corner.TopRight => new Vec2(reachDip, padDip),
            Core.Model.Corner.BottomLeft => new Vec2(padDip, reachDip),
            _ => new Vec2(reachDip, reachDip),
        };
    }
}
