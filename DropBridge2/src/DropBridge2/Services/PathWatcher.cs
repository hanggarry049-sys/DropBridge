using System.IO;
using System.Windows;
using System.Windows.Threading;
using DropBridge2.Core.Model;
using DropBridge2.Core.Services;

namespace DropBridge2.Services;

/// <summary>
/// 跟着文件夹走（FR-28）：同目录改名 → 改路径；移动走 / 被删 → 标失效。
/// <para>
/// <b>为什么不用 Shell 的 SHChangeNotifyRegister</b>：它要求 shell 侧建立全盘递归监控，
/// 实测（pidl=NULL + fRecursive）注册能成功、但一条消息都收不到 —— 全盘订阅在实际系统上不生效。
/// <see cref="FileSystemWatcher"/> 是纯托管的，只盯条目自己的父目录，行为确定、可测，
/// 代价是跨目录移动拿不到新位置（文件系统层面那就是「删除 + 创建」），只能标失效。
/// </para>
/// <para>
/// ⚠️ <b>FileSystemWatcher 的事件在 ThreadPool 线程上触发</b>，所有改动必须 marshal 回 UI 线程 ——
/// 直接在回调里碰 <c>BridgeService</c> 的条目 / 视图，轻则跨线程异常，重则整簇不更新还没人报错。
/// </para>
/// <para>
/// 另外还有一层兜底：每次显示时按 <c>Directory.Exists</c> 重新校对一遍
/// （<see cref="BridgeService.Revalidate"/>），watcher 漏掉的情况也能自愈。
/// </para>
/// </summary>
internal sealed class PathWatcher : IDisposable
{
    private readonly BridgeService _service;
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private bool _stopped;

    /// <summary>条目被改写或标失效（**在 UI 线程上触发**）。订阅方负责重渲染 + 存盘。</summary>
    public event Action? ItemsChanged;

    public PathWatcher(BridgeService service) => _service = service;

    /// <summary>当前盯着的父目录个数（诊断 / 冒烟测试用）。</summary>
    public int ParentCount => _watchers.Count;

    /// <summary>条目集合变了（加 / 删 / 改路径）之后调一次，按当前父目录重建监控。**必须在 UI 线程调**。</summary>
    public void Sync()
    {
        if (_stopped) return;

        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (BridgeItem item in _service.Items)
        {
            string? dir = ParentOf(item.Path);
            if (dir is not null) wanted.Add(dir);
        }

        // 先关掉不再需要的
        foreach (string gone in _watchers.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _watchers[gone].Dispose();
            _watchers.Remove(gone);
        }

        // 再补上新的
        foreach (string dir in wanted)
        {
            if (_watchers.ContainsKey(dir)) continue;

            try
            {
                var w = new FileSystemWatcher(dir)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                    InternalBufferSize = 32 * 1024,   // 大批量改名时别溢出
                };
                w.Renamed += OnRenamed;
                w.Deleted += OnDeleted;
                w.Created += OnCreated;
                w.Error += OnError;
                w.EnableRaisingEvents = true;
                _watchers[dir] = w;
            }
            catch (Exception ex)
            {
                // 目录不可访问（拔了盘、权限不足）：跳过，显示时的 Revalidate 兜底
                Log.Error($"监控 {dir} 失败", ex);
            }
        }
    }

    private static string? ParentOf(string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path.TrimEnd('\\', '/'));
            return string.IsNullOrEmpty(dir) ? null : dir;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>把动作排回 UI 线程 —— watcher 的回调在 ThreadPool 上，不能直接碰条目和视图。</summary>
    private void OnUi(Action action)
    {
        Dispatcher? d = Application.Current?.Dispatcher;
        if (d is null) return;

        if (d.CheckAccess()) action();
        else d.BeginInvoke(action, DispatcherPriority.Background);
    }

    // —————————————————————————— 事件 ——————————————————————————

    /// <summary>同目录改名 / 移动：新旧全路径都在手上，直接改（这是唯一能"跟上"的情形）。</summary>
    private void OnRenamed(object? sender, RenamedEventArgs e)
    {
        if (_stopped) return;
        string oldFull = e.OldFullPath;
        string newFull = e.FullPath;

        OnUi(() =>
        {
            if (_stopped) return;
            if (!_service.RenamePath(oldFull, newFull)) return;

            Log.Info($"改名跟随：{oldFull} → {newFull}");
            ItemsChanged?.Invoke();
            Sync();     // 路径变了，父目录可能也变了
        });
    }

    /// <summary>
    /// 删除。**不能立刻判** —— 某些卷上同目录改名会先来一条 Deleted 再来 Renamed，
    /// 抢跑就会把一颗好泡标成灰的。等 450ms 再看磁盘上还在不在。
    /// <para>
    /// 还在 → 当没发生（改名已由 <see cref="OnRenamed"/> 处理）；
    /// 上层目录还在、目标没了 → 真被删/搬走了，<b>泡直接消失</b>；
    /// 上层目录也不在（拔盘 / 网络盘）→ 标灰留着。
    /// </para>
    /// </summary>
    private void OnDeleted(object? sender, FileSystemEventArgs e)
    {
        if (_stopped) return;
        string path = e.FullPath;

        OnUi(() =>
        {
            if (_stopped) return;
            if (_service.FindByPath(path) is null) return;

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (_stopped) return;
                if (Directory.Exists(path)) return;                 // 其实是改名，Renamed 已经处理过

                DisappearAction action = _service.HandleDisappeared(path);
                if (action == DisappearAction.None) return;

                Log.Info(action == DisappearAction.Removed
                             ? $"目标已不存在，移除泡：{path}"
                             : $"路径失效：{path}");
                ItemsChanged?.Invoke();
            };
            timer.Start();
        });
    }

    /// <summary>同名目录又被创建出来（改名改回来、回收站还原）：把失效标记撤掉。</summary>
    private void OnCreated(object? sender, FileSystemEventArgs e)
    {
        if (_stopped) return;
        string path = e.FullPath;

        OnUi(() =>
        {
            if (_stopped) return;
            if (_service.FindByPath(path) is not { Missing: true } item) return;

            item.Missing = false;
            Log.Info($"路径恢复：{path}");
            ItemsChanged?.Invoke();
        });
    }

    /// <summary>缓冲区溢出 / 目录被删掉。重建一次，别让监控悄悄死掉。</summary>
    private void OnError(object? sender, ErrorEventArgs e)
    {
        if (_stopped) return;
        Exception ex = e.GetException();
        string message = $"目录监控出错：{ex.GetType().Name} {ex.Message}";

        OnUi(() =>
        {
            if (_stopped) return;
            Log.Error(message);
            if (sender is FileSystemWatcher failed && _watchers.TryGetValue(failed.Path, out var live)
                && ReferenceEquals(failed, live))
            {
                _watchers.Remove(failed.Path);
                failed.Dispose();
            }

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (_stopped) return;
                if (_service.Revalidate() > 0) ItemsChanged?.Invoke();
                Sync();
            };
            timer.Start();
        });
    }

    public void Dispose()
    {
        _stopped = true;

        foreach (FileSystemWatcher w in _watchers.Values)
        {
            try
            {
                w.EnableRaisingEvents = false;
                w.Dispose();
            }
            catch
            {
                // 关不掉也别在退出路径上抛
            }
        }
        _watchers.Clear();
    }
}
