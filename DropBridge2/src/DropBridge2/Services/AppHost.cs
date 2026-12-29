using System.Windows;
using System.Windows.Threading;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Lifecycle;
using DropBridge2.Core.Interaction;
using DropBridge2.Core.Model;
using DropBridge2.Core.Persistence;
using DropBridge2.Core.Services;
using DropBridge2.Interop;
using DropBridge2.Views;

namespace DropBridge2.Services;

/// <summary>
/// 把各块拼起来的那一层：读盘 → 建窗口 → 结算 → 监听前台 → 托盘。
/// <para>
/// 显隐的唯一判据是**前台是不是资源管理器/桌面**（FR-01）。拖动期间抑制由状态机管，
/// 这一层不做判断。
/// </para>
/// </summary>
internal sealed partial class AppHost
{
    private readonly BridgeRepository _repo = new();

    private AppSettings _settings = new();
    private BridgeService? _service;
    private ClusterWindow? _window;
    private TrayIconHost? _tray;
    private ForegroundWatcher? _watcher;
    private PathWatcher? _pathWatch;

    private bool _userHidden;     // 托盘手动隐藏
    private bool _visible;
    private bool _stopped;
    private bool _canSave;
    private readonly DispatcherTimer _pulse = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly bool _forceShow = HasFlag("--show") || HasFlag("-show") || ArgValue("--idle=") is not null;
    private readonly bool _diagnostic = IsDiagnostic();
    private long _lastSave;
    private long _lastScreenCheck;
    private bool _settingsOpen;

    public static bool IsDiagnostic() =>
        new[] { "--shot=", "--shot-settings=", "--selftest=", "--proptest=", "--idle=" }.Any(a => ArgValue(a) is not null);

    public void Start()
    {
        // 诊断模式从第一行就与用户库隔离，连损坏备份、托盘和路径监听都不启动。
        List<BridgeItem> items = [];
        if (!_diagnostic)
        {
            _settings = _repo.LoadSettings(out _);
            items = _repo.LoadItems(out _);
            if (_settings.LastActiveTicks is null && items.Count > 0)
            {
                // 首次启动 2.1 时保留停用期间的快捷入口，留下一份不会被日常存盘轮换的备份。
                _repo.BackupBeforeUpgrade();
                _settings.LastSettledAt = null;
            }
        }
        else
        {
            _settings.FanRadiusFixed = 390;
            if (ArgValue("--idle=") is not null)
            {
                for (int i = 0; i < 16; i++)
                    items.Add(new BridgeItem { DisplayName = $"素材{i}", Radius = 28 + i % 5 });
            }
            else if (HasFlag("--rim-demo"))
            {
                _settings.FanRadiusFixed = 300;
                void Sample(string name, double r, double degrees, double distance)
                {
                    double a = degrees * Math.PI / 180;
                    items.Add(new BridgeItem { DisplayName = name, Radius = r,
                        X = Math.Cos(a)*distance, Y = Math.Sin(a)*distance });
                }
                Sample("项目", 59, 43, 160);
                Sample("合同", 46, 7, 271);
                Sample("参考", 38, 22, 275);
                Sample("设计", 45, 64, 270);
                Sample("素材", 34, 78, 280);
                Sample("归档", 28, 86, 282);
                Sample("图片", 35, 18, 104);
                Sample("文档", 38, 68, 106);
                Sample("灵感", 28, 46, 47);
            }
            else if (HasFlag("--corner-demo"))
            {
                items.Add(new BridgeItem { DisplayName = "图片", Radius = 14.2, X = 14, Y = 20 });
                items.Add(new BridgeItem { DisplayName = "文档", Radius = 14.2, X = 14, Y = 140 });
                items.Add(new BridgeItem { DisplayName = "灵感", Radius = 34, X = 32, Y = 72 });
                items.Add(new BridgeItem { DisplayName = "合同", Radius = 38, X = 80, Y = 31 });
                items.Add(new BridgeItem { DisplayName = "项目", Radius = 52, X = 122, Y = 118 });
            }
            else foreach (var name in new[] { "项目资料", "图片", "设计稿", "合同", "收件箱", "灵感", "归档" })
                items.Add(new BridgeItem { DisplayName = name, Radius = 24 + 5 * items.Count });
        }

        // 真正的 R_f 要等窗口拿到 hwnd 才知道；这里给个占位，Relayout 会覆盖
        var frame = new SectorFrame(_settings.Corner, 300, _settings.WallPress);
        _service = new BridgeService(_settings, frame);
        _service.ReplaceAll(items);

        _window = new ClusterWindow(_service);
        _window.ItemsChanged += SaveAll;
        _window.Rejected += OnRejected;
        if (_diagnostic)
        {
            if (ArgValue("--selftest=") is not null || ArgValue("--shot-settings=") is not null ||
                ArgValue("--shot=") is not null) _window.Opacity = 0;
            _window.Show();
            if (ArgValue("--idle=") is { } report)
            {
                _ = MeasureIdleAsync(_window, report);
                return;
            }
            _window.SettleAndShow(TimeSpan.Zero);
            SetupSnapshotIfRequested();
            return;
        }

        // 在真正需要显示之前不创建可见窗口，避免前台是别的应用时闪一帧。
        new System.Windows.Interop.WindowInteropHelper(_window).EnsureHandle();
        _service.UpdateSettings(_settings);
        _window.BeforeImport += () => Advance(ComputeAway());
        _window.FoldersImported += CaptureMissingIcons;

        _watcher = new ForegroundWatcher();
        _watcher.ForegroundChanged += OnForegroundChanged;
        _watcher.Start();

        _pathWatch = new PathWatcher(_service);
        _pathWatch.ItemsChanged += OnPathsChanged;
        _pathWatch.Sync();

        _tray = new TrayIconHost(Tidy, ShowSettings, ToggleVisible, ExitApp,
                                 () => new FlowPreview(_settings).Show(), ToggleAging, ClearItems, () => _service.Items.Count > 0);
        _tray.SetPaused(_settings.PauseAging);
        _pulse.Tick += (_, _) => Pulse();
        _canSave = true;
        UpdateVisibility();
        CaptureMissingIcons();
        _pulse.Start();
    }

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _pulse.Stop();
        _tray?.Dispose();
        _tray = null;

        _watcher?.Dispose();
        _watcher = null;

        _pathWatch?.Dispose();
        _pathWatch = null;

        SaveAll();
    }

    // —————————————————————————— 显隐 ——————————————————————————

    /// <summary>文件夹被改名 / 搬走 / 删掉：刷视图 + 存盘。</summary>
    private void OnPathsChanged()
    {
        if (_stopped || _window is null) return;
        _window.Render();
        SaveAll();
        CaptureMissingIcons();
    }

    private readonly HashSet<BridgeItem> _capturing = new();

    private bool _iconsChanged;

    // 新拖入、旧版本升级、离线目录重新可用。已有快照的条目永不刷新。
    private void CaptureMissingIcons()
    {
        if (_stopped || !_canSave || _service is null) return;
        foreach (var item in _service.Items)
            if (!item.Missing && string.IsNullOrEmpty(item.IconPng) && _capturing.Add(item))
                _ = CaptureOneAsync(item);
    }

    private async Task CaptureOneAsync(BridgeItem item)
    {
        try
        {
            var png = await ShellIcon.CaptureAsync(item.Path);
            if (png is null || _stopped || _service is null || !_service.Items.Contains(item)) return;
            item.IconPng = png;
            _iconsChanged = true;
        }
        catch (Exception ex) { Log.Error("捕获文件夹图标失败", ex); }
        finally { _capturing.Remove(item); }
    }

    private void OnForegroundChanged()
    {
        // 事件本身在 UI 线程（WINEVENT_OUTOFCONTEXT 走消息队列），排一下队更稳
        Application.Current?.Dispatcher.BeginInvoke(UpdateVisibility, DispatcherPriority.Background);
    }

    private void Pulse()
    {
        // 合并同一批到达的快照，避免一个慢速目录拖住其他气泡。
        if (_iconsChanged)
        {
            _iconsChanged = false;
            if (_visible) _window?.Render();
            SaveAll();
        }
        UpdateVisibility();
        if (!_visible || _window is null || _window.Busy || _settingsOpen) return;
        long now = Environment.TickCount64;
        if (now - _lastScreenCheck >= 500)
        {
            _lastScreenCheck = now;
            _window.CheckScreen();
        }
        if (_window.Pointing || _service is null || _service.Items.Count == 0) return;
        var elapsed = ComputeAway();
        if (elapsed.TotalSeconds < Math.Max(1, 60 / _settings.TimeWarp)) return;
        int count = _service.Items.Count;
        Advance(elapsed);
        if (count != _service.Items.Count || Environment.TickCount64 - _lastSave >= 300_000) SaveAll();
    }

    private void UpdateVisibility()
    {
        if (_stopped || _window is null) return;
        var kind = NativeMethods.Foreground();
        if (kind == ForegroundKind.MaximizedExplorer) { HideCluster(); return; }
        if (_window.Busy || _settingsOpen) return;
        bool desktop = kind == ForegroundKind.Desktop && _visible && NativeMethods.HasExplorer();
        if (ShellVisibility.Decide(kind, _visible, _userHidden, false, desktop, _forceShow)) ShowCluster();
        else HideCluster();
    }

    private void ShowCluster()
    {
        if (_window is null || _visible) return;
        _window.Relayout();
        if (_service!.Revalidate() > 0) CaptureMissingIcons();
        Advance(ComputeAway());
        _window.Show();
        _visible = true;
        _pathWatch?.Sync();
    }

    private void HideCluster()
    {
        if (_window is null || !_visible) return;
        _window.Hide();
        _visible = false;
        SaveAll();
    }

    private TimeSpan ComputeAway() => AwayClock.Elapsed(DateTimeOffset.Now,
        TimeSpan.FromMilliseconds(Environment.TickCount64), NativeMethods.ActiveTime(),
        _settings.LastSettledAt, _settings.LastActiveTicks, _settings.LastBoot);

    private void Advance(TimeSpan interval)
    {
        _window!.SettleAndShow(interval);
        _settings.LastSettledAt = DateTimeOffset.Now;
        _settings.LastActiveTicks = NativeMethods.ActiveTime().Ticks;
        _settings.LastBoot = _settings.LastSettledAt - TimeSpan.FromMilliseconds(Environment.TickCount64);
    }

    private void ToggleAging()
    {
        Advance(ComputeAway());
        _settings.PauseAging = !_settings.PauseAging;
        _tray?.SetPaused(_settings.PauseAging);
        SaveAll();
    }

    private void ClearItems()
    {
        if (_service is null || _window is null || _service.Items.Count == 0) return;
        if (MessageBox.Show($"移除全部 {_service.Items.Count} 个快捷入口？磁盘上的文件夹会保留。",
            "DropBridge2", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _service.Clear();
        _window.Tidy();
    }

    private void Tidy()
    {
        if (_window is null) return;
        _userHidden = false;
        _tray?.SetVisibleState(true);
        UpdateVisibility();
        _window.Tidy();
    }

    private void ToggleVisible()
    {
        _userHidden = !_userHidden;
        UpdateVisibility();
        _tray?.SetVisibleState(!_userHidden);
    }

    private void ShowSettings()
    {
        if (_window is null || _service is null) return;

        if (_settingsOpen) return;
        _settingsOpen = true;
        var dialog = new SettingsWindow(_settings, _service);
        try { if (dialog.ShowDialog() != true) return; }
        finally { _settingsOpen = false; }

        Advance(ComputeAway());
        dialog.Result.LastActiveTicks = _settings.LastActiveTicks;
        dialog.Result.LastBoot = _settings.LastBoot;
        dialog.Result.LastSettledAt = _settings.LastSettledAt;

        dialog.Result.Normalize();
        _settings = dialog.Result;
        _tray?.SetPaused(_settings.PauseAging);

        _service.UpdateSettings(_settings, dialog.RadiusDelta);
        _service.UpdateFrame(new SectorFrame(_settings.Corner, _service.Frame.Rf, _settings.WallPress));

        _window.ApplySettings();

        SaveAll();
    }

    private void OnRejected(string message)
        => _tray?.ShowBalloon("DropBridge2", message);

    private void ExitApp()
    {
        Application.Current?.Shutdown();
    }

    // —————————————————————————— 存盘 ——————————————————————————

    private void SaveAll()
    {
        if (!_canSave) return;
        if (_service is null || _settings is null) return;

        try
        {
            _repo.SaveItems(_service.Items);
            _repo.SaveSettings(_settings);
            _lastSave = Environment.TickCount64;
        }
        catch (Exception ex)
        {
            Log.Error("存盘失败", ex);
        }

        // 条目集合可能变了（加 / 删 / 改名），监控目录要跟着走
        _pathWatch?.Sync();
    }
}
