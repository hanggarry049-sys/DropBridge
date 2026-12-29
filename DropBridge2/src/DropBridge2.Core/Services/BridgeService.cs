using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;

namespace DropBridge2.Core.Services;

/// <summary>添加被拒的原因（FR-05 / FR-22 / D8）。</summary>
public enum AddRejection
{
    None = 0,

    /// <summary>路径不存在或不是文件夹。</summary>
    NotFound,

    /// <summary>同一路径已在簇里 —— D8 推荐「忽略 + 让它脉冲一下」。</summary>
    Duplicate,

    /// <summary>已到 <c>MaxItems</c> 硬上限（FR-22 闸门 1）。</summary>
    MaxItems,

    /// <summary>容量装不下（FR-22 闸门 2）。</summary>
    Capacity,

    /// <summary>窗口太小（<c>R_f &lt; 240</c>），容量已经掉到 8 颗以下。</summary>
    WindowTooSmall,
}

public static class AddRejectionText
{
    public static string Describe(AddRejection reason) => reason switch
    {
        AddRejection.NotFound => "这个文件夹找不到了",
        AddRejection.Duplicate => "已经在角上了",
        AddRejection.MaxItems => "角上放不下更多了，先删几个",
        AddRejection.Capacity => "角上放不下更多了，先删几个",
        AddRejection.WindowTooSmall => "窗口太小，放大一点再拖入",
        _ => string.Empty,
    };
}

/// <summary>添加结果。</summary>
public readonly record struct AddResult(BridgeItem? Item, AddRejection Reason)
{
    public bool Ok => Reason == AddRejection.None;
}

/// <summary>目标路径消失之后条目发生了什么（FR-28）。</summary>
public enum DisappearAction
{
    /// <summary>没有这一条，或状态没变。</summary>
    None = 0,

    /// <summary>上层目录还在、目标没了 → 确实被删/搬走了 → **泡直接移除**。</summary>
    Removed,

    /// <summary>上层目录也不在了（拔盘 / 网络盘掉线）→ 只标灰，等它回来。</summary>
    MarkedMissing,

    /// <summary>路径又回来了 → 撤掉失效标记。</summary>
    Restored,
}

/// <summary>
/// Core 门面：条目集合 + 设置 + 一次结算。
/// <para>
/// UI 层只负责"拿起 / 放下 / 打开"，所有**规则**（重复、上限、容量、长大、结算顺序）都在这里，
/// 这样每条规则都能脱离 WPF 单测（NFR-10）。
/// </para>
/// </summary>
public sealed class BridgeService
{
    private readonly List<BridgeItem> _items = new();

    public BridgeService(AppSettings settings, SectorFrame frame)
    {
        Settings = settings;
        Frame = frame;
    }

    public AppSettings Settings { get; private set; }

    public SectorFrame Frame { get; set; }

    public IReadOnlyList<BridgeItem> Items => _items;

    /// <summary>换设置/换角落/改分辨率后同步坐标系（布局要跟着重算，见 FR-13）。</summary>
    public void UpdateFrame(SectorFrame frame)
    {
        Frame = frame;
        foreach (BridgeItem item in _items)
        {
            item.Radius = Math.Clamp(item.Radius, Settings.BubbleRadiusMin, Settings.BubbleRadiusMax);
        }
    }

    /// <summary>
    /// 设置面板点了确定：换掉设置对象，并把已有半径夹回新区间。
    /// <para>半径必须当场夹 —— 调小 <c>RMax</c> 之后，超出的泡若留着原尺寸，
    /// 下一次分离会按旧半径算，直接跟邻居穿模。</para>
    /// </summary>
    public void UpdateSettings(AppSettings settings, int radiusDelta = 0)
    {
        Settings = settings;
        foreach (BridgeItem item in _items)
        {
            item.Radius = BubbleSizing.Radius(item.Radius, settings, radiusDelta);
        }
    }

    public void ReplaceAll(IEnumerable<BridgeItem> items)
    {
        _items.Clear();
        _items.AddRange(items);
    }

    // —————————————————————————— 添加 ——————————————————————————

    /// <summary>只检查不修改：拖入时用来决定亮不亮扇区。</summary>
    public AddRejection CanAdd(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return AddRejection.NotFound;

        string normalized = NormalizePath(path);
        if (!Directory.Exists(normalized)) return AddRejection.NotFound;

        if (FindByPath(normalized) is not null) return AddRejection.Duplicate;

        if (_items.Count >= Settings.MaxItems) return AddRejection.MaxItems;

        double newRadius = Settings.NewBubbleRadius;
        if (!GeometryMath.CapacityAllows(Frame.Rf, _items.Select(i => i.Radius), newRadius))
        {
            return Frame.Rf < 240 ? AddRejection.WindowTooSmall : AddRejection.Capacity;
        }

        return AddRejection.None;
    }

    /// <summary>
    /// 加一条。
    /// <para>
    /// <paramref name="at"/> 给了就用它当**起始锚点**（拖入时鼠标松开的位置，局部坐标）——
    /// 泡就长在你放下的地方，随后的一次 <see cref="Settle"/>（<c>away = 0</c>）把它就地挤开。
    /// </para>
    /// <para>
    /// 不给锚点则**没有锚点**，靠紧接着的一次结算走 FR-14 的例外一步到位
    /// （按 w 分层找空位）—— 用户看到它直接出现在空位上，不用等它滑几天。
    /// </para>
    /// </summary>
    public AddResult Add(string path, Vec2? at = null)
    {
        AddRejection check = CanAdd(path);
        if (check != AddRejection.None) return new AddResult(null, check);

        string normalized = NormalizePath(path);
        var item = new BridgeItem
        {
            Path = normalized,
            DisplayName = FolderName(normalized),
            Radius = Settings.NewBubbleRadius,
            AddedAt = DateTime.Now,
        };

        if (at is not null)
        {
            // 落点可能在弧外（窗口比扇区大一圈）→ 投影进合法域，落在最近能待的地方
            Vec2 q = Frame.ClampInto(at.Value, item.Radius);
            item.X = q.X;
            item.Y = q.Y;
        }

        _items.Add(item);
        return new AddResult(item, AddRejection.None);
    }

    /// <summary>
    /// 批量添加（多选拖入，按顺序），受同一套上限/容量约束。
    /// <para>
    /// 多颗一起落在一个点上会重叠得没法解，所以按黄金角螺旋把它们错开在落点周围
    /// —— 后面的分离求解会顺手摊平。
    /// </para>
    /// </summary>
    public List<AddResult> AddMany(IEnumerable<string> paths, Vec2? at = null)
    {
        var results = new List<AddResult>();
        double r0 = Settings.NewBubbleRadius;
        int k = 0;

        foreach (string p in paths)
        {
            var result = Add(p, at is null ? null : SpreadSlot(at.Value, k, r0));
            results.Add(result);
            if (result.Ok) k++;
        }
        return results;
    }

    /// <summary>第 <paramref name="index"/> 颗的错开落点（黄金角螺旋，第 0 颗就是落点本身）。</summary>
    private static Vec2 SpreadSlot(Vec2 at, int index, double radius)
    {
        if (index == 0) return at;

        const double goldenAngle = 2.399963229728653;
        double ring = radius * 2.05 * Math.Ceiling(Math.Sqrt(index));
        double ang = index * goldenAngle;
        return new Vec2(at.X + ring * Math.Cos(ang), at.Y + ring * Math.Sin(ang));
    }

    // —————————————————————————— 打开 / 移除 ——————————————————————————

    /// <summary>
    /// 双击（FR-07）：半径 <c>+= GrowPerOpen</c>，封顶 <c>RMax</c>。
    /// **不推邻居、不立即重排** —— 挤出来的位置变化交给下一次结算。
    /// </summary>
    /// <returns>是否真的长大了（已在 RMax 时返回 false，UI 给自己一次 130ms 脉冲）。</returns>
    public bool GrowOnOpen(BridgeItem item)
    {
        double before = item.Radius;
        item.Radius = GeometryMath.GrowRadius(item.Radius, Settings.GrowPerOpen, Settings.BubbleRadiusMax);
        return item.Radius > before + 1e-9;
    }

    /// <summary>移除条目（只删记录，不动磁盘；FR-11）。</summary>
    public bool Remove(BridgeItem item) => _items.Remove(item);

    /// <summary>清空（托盘「清空」二确认之后；不动磁盘）。</summary>
    public void Clear() => _items.Clear();

    /// <summary>路径失效标记（SHChangeNotify 删除通知，FR-28）。</summary>
    public void MarkMissing(string path)
    {
        BridgeItem? item = FindByPath(path);
        if (item is not null) item.Missing = true;
    }

    /// <summary>
    /// 目标路径判断为"没了"之后的处理（拖出窗口搬走 / 外部删除，统一口径）。
    /// <para>
    /// 分两种情况，这是"泡到底该消失还是该变灰"的唯一判据：
    /// </para>
    /// <list type="bullet">
    /// <item><b>上层目录还在、目标没了</b> → 文件夹确实被删掉或搬走了，
    /// 留着这颗泡没有任何意义 → <see cref="DisappearAction.Removed"/>。</item>
    /// <item><b>上层目录也没了</b>（U 盘拔掉、网络盘掉线、上层被改名）→
    /// 东西可能还会回来 → <see cref="DisappearAction.MarkedMissing"/>，标灰等它。</item>
    /// </list>
    /// </summary>
    public DisappearAction HandleDisappeared(string path)
    {
        BridgeItem? item = FindByPath(path);
        if (item is null) return DisappearAction.None;

        // 还在（改名通知来晚了、跨盘"复制"其实没删源）：把灰撤掉
        if (Directory.Exists(item.Path))
        {
            if (!item.Missing) return DisappearAction.None;
            item.Missing = false;
            return DisappearAction.Restored;
        }

        string? parent = ParentDirectoryOf(item.Path);
        if (parent is not null && Directory.Exists(parent))
        {
            _items.Remove(item);
            return DisappearAction.Removed;
        }

        if (item.Missing) return DisappearAction.None;
        item.Missing = true;
        return DisappearAction.MarkedMissing;
    }

    /// <summary>父目录；盘根（<c>C:\</c>）没有父目录 → <c>null</c>。</summary>
    private static string? ParentDirectoryOf(string path)
    {
        try
        {
            string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string? dir = Path.GetDirectoryName(trimmed);
            return string.IsNullOrEmpty(dir) ? null : dir;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>改名跟随（SHChangeNotify 改名通知，FR-28）。</summary>
    public bool RenamePath(string oldPath, string newPath)
    {
        BridgeItem? item = FindByPath(oldPath);
        if (item is null) return false;
        item.Path = NormalizePath(newPath);
        item.DisplayName = FolderName(item.Path);
        item.Missing = false;
        return true;
    }

    /// <summary>
    /// 按磁盘实际状态校对（FR-28 兜底）。
    /// <para>
    /// 每次显示时跑一遍：目录监控漏掉的（拔盘、网络盘、重定向、休眠唤醒）都能自愈。
    /// 只是 16 次 <c>Directory.Exists</c>，比任何通知机制都便宜可靠。
    /// </para>
    /// <para>
    /// 判定跟 <see cref="HandleDisappeared"/> 同一口径：**上层目录还在、目标没了 → 移除**；
    /// 上层也没了 → 标灰等它回来；又出现了 → 撤掉灰。
    /// 「只标灰不移除」会让搬走的文件夹在角上留一颗永远擦不掉的灰影。
    /// </para>
    /// </summary>
    /// <returns>状态发生变化的条数（0 = 全对）。</returns>
    public int Revalidate()
    {
        var vanished = new List<BridgeItem>();
        int changed = 0;

        foreach (BridgeItem item in _items)
        {
            if (Directory.Exists(item.Path))
            {
                if (item.Missing) { item.Missing = false; changed++; }
                continue;
            }

            string? parent = ParentDirectoryOf(item.Path);
            if (parent is not null && Directory.Exists(parent))
            {
                vanished.Add(item);
                changed++;
            }
            else if (!item.Missing)
            {
                item.Missing = true;
                changed++;
            }
        }

        foreach (BridgeItem item in vanished) _items.Remove(item);
        return changed;
    }

    public BridgeItem? FindByPath(string path)
    {
        string normalized = NormalizePath(path);
        return _items.FirstOrDefault(i => string.Equals(NormalizePath(i.Path), normalized, StringComparison.OrdinalIgnoreCase));
    }

    // —————————————————————————— 结算 ——————————————————————————

    internal void AdvanceShake(TimeSpan effectiveTime, BridgeItem? held)
    {
        // 快进采用有效时间，独立于旧实验倍率和离线折扣。
        var clock = Settings.Clone();
        clock.TimeWarp = clock.OfflineShrinkFactor = 1;
        clock.NaturalFlow = true;
        clock.ReturnRate = 8;
        BubbleFlow.AdvanceLive(_items, Frame, clock, effectiveTime, held);
    }

    public SettleOutcome ArrangeAfterSettings() => BubbleSizing.Arrange(_items, Frame, Settings);

    public SettleOutcome Settle(TimeSpan away) => BubbleFlow.Advance(_items, Frame, Settings, away);

    /// <summary>托盘「整理排列」：清空锚点后按 w 分层重排（FR-25）。</summary>
    public SettleOutcome Tidy() => SettleEngine.TidyAll(_items, Frame, Settings);

    /// <summary>
    /// 容量够不够再加一颗 —— 界面提示用。返回还能加几颗（按新泡尺寸算）。
    /// </summary>
    public int HeadroomForNewBubble()
    {
        double newRadius = Settings.NewBubbleRadius;
        int byCapacity = GeometryMath.CapacityHeadroom(Frame.Rf, _items.Select(i => i.Radius), newRadius);
        int byCount = Settings.MaxItems - _items.Count;
        return Math.Max(0, Math.Min(byCapacity, byCount));
    }

    /// <summary>统一路径形态（去掉尾部分隔符；根目录 <c>C:\</c> 不动）。</summary>
    public static string FolderName(string path)
    {
        var name = Path.GetFileName(path);
        return string.IsNullOrEmpty(name) ? path : name;
    }

    /// <summary>按最后一次实际绘制的布局起步。只保存落位后的终点，回放可随时被下一次抓取打断。</summary>
    public SettleOutcome FinishDrag(ContactPreview preview, BridgeItem held, Vec2 point)
    {
        if (!_items.Contains(held)) return MotionPlan.FromDisplay(_items, preview.At);
        var visible = _items.ToDictionary(i => i, preview.At);
        preview.Move(point);
        preview.Commit(recover: true);
        var settled = PlaceAt(held, point);
        // 松手后回靠进红圈的邻球也要画到终点。
        var result = MotionPlan.FromDisplay(settled.Removed.Count == 0 ? _items : visible.Keys.ToArray(),
            item => visible[item]);
        result.Removed.AddRange(settled.Removed);
        result.MaxOverlap = settled.MaxOverlap;
        return result;
    }

    /// <summary>外部拖入和内部摆放共用一条落点规则。只让邻居让位，塞不下时才允许松动。</summary>
    public SettleOutcome PlaceAt(BridgeItem item, Vec2 point)
    {
        if (!_items.Contains(item)) return new SettleOutcome();
        var q = Frame.ClampInto(point, item.Radius);
        item.X = q.X;
        item.Y = q.Y;
        return SettleEngine.Settle(_items, Frame, Settings, TimeSpan.Zero, item);
    }

    public static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        string full = Path.GetFullPath(path.Trim());
        if (full.Length <= 3) return full;                       // C:\
        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
