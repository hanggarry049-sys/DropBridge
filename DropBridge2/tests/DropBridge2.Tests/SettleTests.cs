using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Lifecycle;
using DropBridge2.Core.Model;

namespace DropBridge2.Tests;

/// <summary>FR-13 ~ FR-15：显示结算的触发、顺序、预算与回放门限。</summary>
public class SettleTests
{
    private static readonly SectorFrame Frame = new(Corner.TopLeft, 390, 0.22);

    private static AppSettings Settings() => new();

    private static BridgeItem Item(string name, double radius, double? x = null, double? y = null) => new()
    {
        Id = name,
        DisplayName = name,
        Path = @"C:\demo\" + name,
        Radius = radius,
        X = x,
        Y = y,
    };

    /// <summary>
    /// v1.4 的核心回归：拖进来的新泡走完一次结算**必须还在列表里**。
    /// v1.0~v1.3 因为「出生半径 = RMin」+「≤ RMin 移除」，新泡一加入就被删。
    /// </summary>
    [Fact]
    public void Add_ThenSettle_StillInList()
    {
        var items = new List<BridgeItem>
        {
            Item("fresh", GeometryMath.InitialRadius(14, 60)),
        };

        SettleOutcome outcome = SettleEngine.Settle(items, Frame, Settings(), TimeSpan.Zero);

        Assert.Empty(outcome.Removed);
        Assert.Single(items);
        Assert.True(items[0].Radius > 14);
        Assert.True(items[0].HasAnchor, "结算后必须钉成锚点");
    }

    [Fact]
    public void Settle_KeepsMinimumOutsideCorner()
    {
        var s = Settings();
        s.OfflineShrinkFactor = 1;
        var items = new List<BridgeItem> { Item("soon", 14.2, 100, 100) };

        SettleOutcome outcome = SettleEngine.Settle(items, Frame, s, TimeSpan.FromHours(1));

        Assert.Empty(outcome.Removed);
        Assert.Equal(s.BubbleRadiusMin, Assert.Single(items).Radius);
    }

    /// <summary>away = 0 时，有锚点的泡一个字节都不许动（拖入新泡 / 删泡走这条）。</summary>
    [Fact]
    public void Settle_ZeroAway_DoesNotMoveAnchoredBubble()
    {
        var items = new List<BridgeItem> { Item("a", 30, 200, 200) };

        SettleEngine.Settle(items, Frame, Settings(), TimeSpan.Zero);

        Assert.Equal(200, items[0].X!.Value, 2);
        Assert.Equal(200, items[0].Y!.Value, 2);
    }

    [Fact]
    public void Settle_NewBubble_IsPlacedImmediately()
    {
        var items = new List<BridgeItem>
        {
            Item("a", 30, 200, 200),
            Item("b", GeometryMath.InitialRadius(14, 60)),
        };

        SettleOutcome outcome = SettleEngine.Settle(items, Frame, Settings(), TimeSpan.Zero);

        Assert.Equal(1, outcome.PlacementCount);
        Assert.True(items[1].HasAnchor);
        Assert.True(LayoutSolver.MaxOverlap(
            new[] { items[0].X!.Value, items[1].X!.Value },
            new[] { items[0].Y!.Value, items[1].Y!.Value },
            new[] { items[0].Radius, items[1].Radius }) < 1.2);
    }

    /// <summary>位移必须 ≤ 预算 <c>min(ReturnRate × 离开小时 × |w|, 0.15 R_f)</c>。</summary>
    [Fact]
    public void Settle_MovementStaysWithinBudget()
    {
        var s = Settings();
        var items = new List<BridgeItem> { Item("a", 25.5, 120, 120) };
        TimeSpan away = TimeSpan.FromHours(2);

        // 预算按**老化之后**的半径算（Settle 内部就是先老化再漂移，v1.7 默认全额折算）
        double rAged = AgingCalculator.Advance(25.5, away, s);
        double w = GeometryMath.GravityWeight(rAged, s.GravityZeroRadius, s.GravityWeightMax, s.GravityWeightMin);
        double budget = Math.Min(s.ReturnRate * away.TotalHours * Math.Abs(w), 0.15 * Frame.Rf);

        SettleOutcome outcome = SettleEngine.Settle(items, Frame, s, away);

        Assert.True(outcome.MaxDisplacement <= budget + 0.01,
            $"位移 {outcome.MaxDisplacement:F2}px 超出预算 {budget:F2}px");
        Assert.True(outcome.MaxDisplacement > 1, "两小时应该确实动了（否则是预算算成 0）");
    }

    /// <summary>验收 #11：间隔 1 分钟的两次结算，单颗位移 &lt; 0.2px —— 用户读作"什么都没发生"。</summary>
    [Fact]
    public void Settle_OneMinuteApart_MovesLessThanQuarterPixel()
    {
        var items = new List<BridgeItem>
        {
            Item("a", 25.5, 120, 120),
            Item("b", 30, 220, 150),
            Item("c", 40, 160, 250),
        };
        SettleEngine.Settle(items, Frame, Settings(), TimeSpan.Zero);

        SettleOutcome outcome = SettleEngine.Settle(items, Frame, Settings(), TimeSpan.FromMinutes(1));
        Assert.True(outcome.MaxDisplacement < 0.2, $"1 分钟位移 {outcome.MaxDisplacement:F3}px");
    }

    /// <summary>幂等：同一场景连算两次，位移 &lt; 1px。</summary>
    [Fact]
    public void Settle_TwiceIsIdempotent()
    {
        var items = new List<BridgeItem>
        {
            Item("a", 25.5, 120, 120),
            Item("b", 30, 220, 150),
            Item("c", 40, 160, 250),
            Item("d", 50, 90, 240),
        };
        SettleEngine.Settle(items, Frame, Settings(), TimeSpan.Zero);

        SettleOutcome second = SettleEngine.Settle(items, Frame, Settings(), TimeSpan.Zero);
        Assert.True(second.MaxDisplacement < 1.0, $"二次结算位移 {second.MaxDisplacement:F2}px");
    }

    /// <summary>小位移不播动画（FR-15）。</summary>
    [Fact]
    public void Settle_TinyMovement_DoesNotNeedReplay()
    {
        var items = new List<BridgeItem> { Item("a", 25.5, 120, 120) };
        SettleEngine.Settle(items, Frame, Settings(), TimeSpan.Zero);

        SettleOutcome outcome = SettleEngine.Settle(items, Frame, Settings(), TimeSpan.FromMinutes(1));
        Assert.False(outcome.NeedsReplay);
    }

    /// <summary>大位移要播（回放由 UI 按 NeedsReplay 决定）。</summary>
    [Fact]
    public void Settle_LargeMovement_NeedsReplay()
    {
        var items = new List<BridgeItem> { Item("a", 25.5, 300, 60) };
        // 1 天：老化掉 9.2px 还剩 16.3（> RMin 14，不会被移除），漂移预算撞 0.15×Rf=45 上限
        SettleOutcome outcome = SettleEngine.Settle(items, Frame, Settings(), TimeSpan.FromDays(1));

        Assert.True(outcome.NeedsReplay);
        Assert.True(outcome.MaxDisplacement > 0.5);
    }

    [Fact]
    public void TidyAll_ClearsAnchorsAndLayersEverything()
    {
        var items = new List<BridgeItem>
        {
            Item("a", 14.5, 300, 300),
            Item("b", 25, 310, 290),
            Item("c", 35, 80, 320),
            Item("d", 45, 320, 80),
            Item("e", 60, 60, 60),
        };
        SettleOutcome outcome = SettleEngine.TidyAll(items, Frame, Settings());

        Assert.Equal(5, outcome.PlacementCount);
        Assert.All(items, it => Assert.True(it.HasAnchor));

        double[] xs = items.Select(i => i.X!.Value).ToArray();
        double[] ys = items.Select(i => i.Y!.Value).ToArray();
        double[] rs = items.Select(i => i.Radius).ToArray();

        Assert.True(LayoutSolver.AllLegal(xs, ys, rs, Frame));
        Assert.True(LayoutMetrics.IsLayered(xs, ys, rs), "整理排列必须按 w 分层");
        Assert.True(LayoutMetrics.LayeringRho(xs, ys, rs) >= 0.55);
    }

    [Fact]
    public void Settle_EmptyList_ReturnsEmpty()
    {
        SettleOutcome outcome = SettleEngine.Settle(new List<BridgeItem>(), Frame, Settings(), TimeSpan.Zero);
        Assert.Empty(outcome.Removed);
        Assert.False(outcome.NeedsReplay);
    }
}
