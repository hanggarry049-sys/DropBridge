using DropBridge2.Core.Geometry;
using DropBridge2.Core.Lifecycle;
using DropBridge2.Core.Model;

namespace DropBridge2.Core.Layout;

/// <summary>
/// 一颗泡在本次结算里的移动（回放动画用）。
/// <para>
/// <see cref="From"/> 是**结算前**的位置（漂移之前）；<see cref="FromRadius"/> 是老化之后的半径
/// （老化是一步到位的，回放只演位置，FR-17/FR-15）。
/// </para>
/// </summary>
public readonly record struct BubbleMotion(BridgeItem Item, Vec2 From, Vec2 To, double FromRadius, double ToRadius)
{
    public double Displacement => From.DistanceTo(To);
}

/// <summary>一次显示结算的结果。</summary>
public sealed class SettleOutcome
{
    public int FlowSteps { get; set; }
    public Dictionary<BridgeItem, List<Pose>> Tracks { get; } = new();
    public List<BridgeItem> Removed { get; } = new();

    public List<BubbleMotion> Motions { get; } = new();

    /// <summary>本次结算的最大位移（px）。</summary>
    public double MaxDisplacement { get; set; }

    /// <summary>是否需要回放：位移 &lt; 0.5px 时直接跳位，不播动画（FR-15）。</summary>
    public bool NeedsReplay { get; set; }

    /// <summary>本次有多少颗是"无锚点"重新落位的。</summary>
    public int PlacementCount { get; set; }

    /// <summary>结算后的最大互吞量。</summary>
    public double MaxOverlap { get; set; }

    public override string ToString() =>
        $"移除 {Removed.Count} / 落位 {PlacementCount} / 最大位移 {MaxDisplacement:F2}px / " +
        $"互吞 {MaxOverlap:F2}px / {(NeedsReplay ? "要回放" : "直接跳位")}";
}

/// <summary>
/// 显示时的一次性结算（FR-13 核心）。顺序固定，不能换：
/// <code>
/// ① 老化（一次性，半径直接缩到位）
/// ② 漂移（按离开时长给预算；无锚点的泡改为一步到位）
/// ③ 分离 + 边界（贴角两条工作区边 + 扇区弧）
/// ④ 回放（位移 &gt; 0.5px 才演）
/// </code>
/// <para>
/// **显示期间不老化、不漂移、不跑帧**（FR-18）。全程只在这一次调用里算完。
/// </para>
/// </summary>
public static class SettleEngine
{
    /// <summary>回放门限：位移小于它就当"什么都没发生"（FR-15）。</summary>
    public const double ReplayThreshold = 0.5;

    /// <summary>
    /// 执行一次结算。<paramref name="away"/> = 距上次结算的时长；
    /// 拖入新泡 / 删泡 / 整理排列一律传 <see cref="TimeSpan.Zero"/>。
    /// </summary>
    public static SettleOutcome Settle(IList<BridgeItem> items, SectorFrame frame, AppSettings settings, TimeSpan away, BridgeItem? pin = null, bool adjusting = false)
    {
        var outcome = new SettleOutcome();
        if (items.Count == 0) return outcome;

        // ⓪ 时间加速（v2.0 试验参数）：把"离开了多久"乘上倍率再去老化/漂移。
        //    只影响这两条时间线，不影响布局收敛 —— 所以调到 500 倍也只是"一次结算跨了几天"。
        if (settings.TimeWarp > 1 && away > TimeSpan.Zero)
            away = TimeSpan.FromTicks((long)Math.Min(away.Ticks * settings.TimeWarp, TimeSpan.MaxValue.Ticks / 2));

        // 缩到最小后仍参与排布。未落位的入口不能将空坐标误当成角落。
        foreach (var item in items)
            item.Radius = AgingCalculator.Advance(item.Radius, away, settings);

        int n = items.Count;
        double[] fromX = new double[n];
        double[] fromY = new double[n];
        double[] xs = new double[n];
        double[] ys = new double[n];
        double[] rs = new double[n];
        double[] fromR = new double[n];
        bool[] hasAnchor = new bool[n];

        for (int i = 0; i < n; i++)
        {
            BridgeItem item = items[i];
            rs[i] = item.Radius;
            fromR[i] = item.Radius;
            hasAnchor[i] = item.HasAnchor;

            if (item.HasAnchor)
            {
                // 回放起点 = **结算前**的位置（漂移之前），不是漂移之后
                var anchor = new Vec2(item.X!.Value, item.Y!.Value);
                fromX[i] = anchor.X;
                fromY[i] = anchor.Y;

                // ② 漂移：有锚点的按离开时长给预算，沿"角心 ↔ 弧"连线挪一小段
                double w = GeometryMath.GravityWeight(item.Radius, settings.GravityZeroRadius,
                                                      settings.GravityWeightMax, settings.GravityWeightMin);
                Vec2 moved = DriftCalculator.Apply(anchor, item.Radius, w, away, frame, settings);
                xs[i] = moved.X;
                ys[i] = moved.Y;
            }
            else
            {
                // 无锚点：位置由系统给，交给落位器一步到位（③ 的一部分）
                xs[i] = 0;
                ys[i] = 0;
                fromX[i] = 0;
                fromY[i] = 0;
                outcome.PlacementCount++;
            }
        }

        // ③ 分离 + 边界（无锚点的先按 w 分层落位，再整体收一遍）
        if (outcome.PlacementCount > 0) PlacementSolver.Place(xs, ys, rs, hasAnchor, frame, settings);
        int index = pin is null ? -1 : items.IndexOf(pin);
        if (index >= 0)
            LayoutSolver.SolveWithPin(xs, ys, rs, frame, index);
        else
            LayoutSolver.Solve(xs, ys, rs, frame);

        var zone = CornerZone.For(settings, frame.WallPress);
        // 修改半径下限也会改变红圈。让被红圈覆盖的球心退到圈外，再解开相邻球。
        if (adjusting)
        {
            for (int i = 0; i < n; ++i)
            {
                var center = new Vec2(xs[i], ys[i]);
                if (!zone.Contains(center)) continue;
                var safe = zone.Origin + (center - zone.Origin).WithLength(zone.Radius + 2);
                xs[i] = safe.X;
                ys[i] = safe.Y;
                LayoutSolver.Solve(xs, ys, rs, frame, new SolveOptions { PinIndex = i });
            }
        }

        // 写回坐标（结算后的位置就是新锚点 —— 下一步从这儿继续漂）
        double maxDisp = 0;
        for (int i = 0; i < n; i++)
        {
            BridgeItem item = items[i];
            var from = new Vec2(fromX[i], fromY[i]);
            var to = new Vec2(xs[i], ys[i]);

            // 无锚点的泡不算位移（它是"凭空出现"，没有起点可言）
            double disp = hasAnchor[i] ? from.DistanceTo(to) : 0;
            if (disp > maxDisp) maxDisp = disp;

            outcome.Motions.Add(new BubbleMotion(item, hasAnchor[i] ? from : to, to, fromR[i], item.Radius));

            item.X = to.X;
            item.Y = to.Y;
        }

        for (int i = n - 1; i >= 0; i--)
        {
            if (adjusting || !zone.Contains(new Vec2(xs[i], ys[i]))) continue;
            outcome.Removed.Add(items[i]);
            items.RemoveAt(i);
        }
        outcome.MaxDisplacement = maxDisp;
        outcome.NeedsReplay = maxDisp >= ReplayThreshold;   // ④ 回放由 UI 按这个决定播不播
        outcome.MaxOverlap = LayoutSolver.MaxOverlap(xs, ys, rs);
        return outcome;
    }

    /// <summary>
    /// 托盘「整理排列」（FR-25）：清空全部锚点后按"无锚点"路径一次性重排。
    /// 这是"重置摆放"，不是"漂移十几像素"。
    /// </summary>
    public static SettleOutcome TidyAll(IList<BridgeItem> items, SectorFrame frame, AppSettings settings)
    {
        foreach (BridgeItem item in items) item.ClearAnchor();
        return Settle(items, frame, settings, TimeSpan.Zero);
    }
}
