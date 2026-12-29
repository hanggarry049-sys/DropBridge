using System.Windows;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Interaction;
using DropBridge2.Core.Services;
using DropBridge2.Interop;
using DropBridge2.Services;

namespace DropBridge2.Views;

internal sealed partial class ClusterWindow
{
    public event Action? ItemsChanged;
    public event Action? BeforeImport;
    public event Action? FoldersImported;
    public event Action<string>? Rejected;
    private string[]? _folders;
    private int _releasedTicks;

    // 空列表是明确的非文件夹载荷，null 表示 Shell 延迟提供，等 Drop 再读一次。
    internal static string[]? ReadFolders(IDataObject data)
    {
        try
        {
            if (!data.GetDataPresent(DataFormats.FileDrop)) return [];
            return data.GetData(DataFormats.FileDrop) is string[] paths
                ? paths.Where(System.IO.Directory.Exists).ToArray() : null;
        }
        catch (Exception ex)
        {
            Log.Error("读取拖入载荷失败", ex);
            return null;
        }
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        if (!Busy)
        {
            StopReplay();
            EndHover();
            _folders = ReadFolders(e.Data);
            _input.Fire(_folders is { Length: 0 } ? InteractionEvent.ExternalDragEnterOther
                                                  : InteractionEvent.ExternalDragEnterFolder);
            if (_input.IsPassThrough) PassThrough(true);
        }
        OnDragOver(sender, e);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var p = e.GetPosition(this);
        bool accept = _input.State == InteractionState.Armed && InFanQuarter(new Vec2(p.X, p.Y), _frame.Rf);
        e.Effects = accept ? e.AllowedEffects & DragDropEffects.Copy : DragDropEffects.None;
        SetDropArmed(accept);
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        // 切换 WS_EX_TRANSPARENT 本身会触发 Leave。按钮松开前保持穿透，避免反复截获。
        if (!_input.IsPassThrough) ResetDrop();
    }

    private void ResetDrop()
    {
        if (_input.IsPassThrough) PassThrough(false);
        _releasedTicks = 0;
        _folders = null;
        SetDropArmed(false);
        _input.Fire(InteractionEvent.ExternalDragLeave);
    }

    private void PassThrough(bool enable)
    {
        if (enable) NativeMethods.AddExStyle(_hwnd, NativeMethods.WS_EX_TRANSPARENT);
        else NativeMethods.RemoveExStyle(_hwnd, NativeMethods.WS_EX_TRANSPARENT);
        NativeMethods.SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0, NativeMethods.SWP_NOMOVE |
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOZORDER |
            NativeMethods.SWP_NOREDRAW);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        try
        {
            Point p = e.GetPosition(this);
            var dip = new Vec2(p.X, p.Y);
            if (_input.State != InteractionState.Armed || !InFanQuarter(dip, _frame.Rf)
                || !e.AllowedEffects.HasFlag(DragDropEffects.Copy)) return;
            var folders = _folders ?? ReadFolders(e.Data);
            if (folders is not { Length: > 0 }) return;
            var landed = ToLocal(dip);
            // 只给已有气泡结算上一次计时以来的时间，绝不把空窗期算给新泡。
            BeforeImport?.Invoke();
            var results = _service.AddMany(folders, landed);
            if (results.FirstOrDefault(r => r.Ok).Item is { } first)
            {
                _input.Fire(InteractionEvent.ExternalDrop);
                e.Effects = DragDropEffects.Copy;
                FoldersImported?.Invoke();
                ApplyDrop(first, landed);
            }
            var reason = results.FirstOrDefault(r => !r.Ok).Reason;
            if (reason != AddRejection.None) Rejected?.Invoke(AddRejectionText.Describe(reason));
        }
        finally { ResetDrop(); }
    }

    private void UpdateDropSurface(bool held)
    {
        if (held) _releasedTicks = 0;
        if (!held && _input.State == InteractionState.Armed)
        {
            // OLE 的 Drop 可能稍晚于物理松键。保留接收面，若取消时漏掉 Leave 再复位。
            if (++_releasedTicks < 3) return;
            ResetDrop();
        }
        if (!held && _input.IsPassThrough) ResetDrop();
        // 空闲时移走接收面，Windows 的分层窗按像素穿透。外部拖动才启用扇形接收面。
        bool listen = held && !IsDragging && !_input.IsPassThrough;
        _dropSurface.Visibility = listen ? Visibility.Visible : Visibility.Collapsed;
    }
}
