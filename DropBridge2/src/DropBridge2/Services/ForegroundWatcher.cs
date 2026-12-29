using System.Runtime.InteropServices;
using static DropBridge2.Interop.NativeMethods;

namespace DropBridge2.Services;

/// <summary>前台切换立即通知，AppHost 每 120ms 校对窗口状态与屏幕位置。</summary>
internal sealed class ForegroundWatcher : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    private delegate void WinEventProc(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
                                       int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    // 委托必须被字段引用住，否则 GC 回收后回调直接崩进程
    private readonly WinEventProc _callback;
    private IntPtr _hook;

    public ForegroundWatcher()
    {
        _callback = OnWinEvent;
    }

    /// <summary>前台窗口变了（在安装 hook 的线程上触发）。</summary>
    public event Action? ForegroundChanged;

    public void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero,
                                _callback, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    public void Stop()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
    }

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild,
                            uint thread, uint time)
    {
        if (idObject != 0) return;      // 只要窗口级事件
        ForegroundChanged?.Invoke();
    }

    public void Dispose() => Stop();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
                                                 WinEventProc lpfnWinEventProc, uint idProcess, uint idThread,
                                                 uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);
}
