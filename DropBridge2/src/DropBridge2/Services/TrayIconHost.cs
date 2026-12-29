using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using DropBridge2.Core.Persistence;

namespace DropBridge2.Services;

/// <summary>
/// 托盘图标（FR-27）。WPF 没有原生托盘，用 WinForms 的 <see cref="NotifyIcon"/>。
/// <para>菜单刻意短：这个程序平时不该被打开，托盘只用来兜底。</para>
/// </summary>
internal sealed class TrayIconHost : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly TrayMenu _menu;
    private bool _disposed;

    public TrayIconHost(Action onTidy, Action onSettings, Action onToggleVisible, Action onExit,
                        Action onPreview, Action onPause, Action onClear, Func<bool> hasItems)
    {
        _menu = new TrayMenu(onTidy, onSettings, onToggleVisible, onExit, onPreview,
            onPause, onClear, OpenDataFolder, hasItems);
        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "DropBridge2 · 角落气泡",
            Visible = true,
            ContextMenuStrip = _menu,
        };

        _icon.MouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) onToggleVisible(); };
    }

    public void SetPaused(bool paused) => _menu.SetPaused(paused);
    public void SetVisibleState(bool visible) => _menu.SetVisibleState(visible);

    public void ShowBalloon(string title, string text)
    {
        _icon.BalloonTipTitle = title;
        _icon.BalloonTipText = text;
        _icon.BalloonTipIcon = ToolTipIcon.Info;
        _icon.ShowBalloonTip(2600);
    }

    private static Icon LoadIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Resources/app.ico");
            System.Windows.Resources.StreamResourceInfo? info = System.Windows.Application.GetResourceStream(uri);
            if (info is not null) return new Icon(info.Stream);
        }
        catch (Exception ex)
        {
            Log.Error("托盘图标加载失败", ex);
        }

        return SystemIcons.Application;
    }

    private static void OpenDataFolder()
    {
        try
        {
            System.IO.Directory.CreateDirectory(DataPaths.Root);
            Interop.ShellIcon.OpenFolder(DataPaths.Root);
        }
        catch (Exception ex)
        {
            Log.Error("打开数据目录失败", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _icon.Visible = false;
        _menu.Dispose();
        _icon.Dispose();
    }
}
