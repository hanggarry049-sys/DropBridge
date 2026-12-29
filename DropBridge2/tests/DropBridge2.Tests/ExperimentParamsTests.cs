using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Lifecycle;
using DropBridge2.Core.Model;

namespace DropBridge2.Tests;

/// <summary>
/// v2.0 的"试验参数"：时间加速、删除区倍率、出生大小占比、扇区半径固定值、缝宽。
/// <para>
/// 分组理由：这些都是**组长用来自己调着看效果**的旋钮，行为必须可预测 ——
/// 调到 500 倍也只是"一次结算跨了几天"，不能把布局算坏。
/// </para>
/// </summary>
public class ExperimentParamsTests
{
    private static readonly SectorFrame Frame = new(Corner.TopLeft, 390, 0.22);

    private static BridgeItem Anchored(double x, double y, double r = 30)
        => new() { Path = @"C:\x", DisplayName = "x", Radius = r, X = x, Y = y };

    // —————————————————— 时间加速 ——————————————————

    /// <summary>时间加速 ×1 就是真实时间；×24 相当于"一次结算过了 24 倍时长"。</summary>
    [Fact]
    public void TimeWarp_MultipliesAging()
    {
        var plain = new AppSettings();
        var fast = new AppSettings { TimeWarp = 24 };

        var a = new List<BridgeItem> { Anchored(120, 120) };
        var b = new List<BridgeItem> { Anchored(120, 120) };

        SettleEngine.Settle(a, Frame, plain, TimeSpan.FromHours(1));
        SettleEngine.Settle(b, Frame, fast, TimeSpan.FromHours(1));

        double normalShrink = 30 - a[0].Radius;
        double fastShrink = 30 - b[0].Radius;

        Assert.Equal(plain.ShrinkPerHour, normalShrink, 4);
        Assert.Equal(normalShrink * 24, fastShrink, 3);
    }

    /// <summary>away = 0（加泡 / 整理）时加速无效 —— 那是"没有流逝时间"，不是"零小时"。</summary>
    [Fact]
    public void TimeWarp_DoesNotAgeWhenAwayIsZero()
    {
        var fast = new AppSettings { TimeWarp = 500 };
        var items = new List<BridgeItem> { Anchored(120, 120) };

        SettleEngine.Settle(items, Frame, fast, TimeSpan.Zero);

        Assert.Equal(30, items[0].Radius, 6);
    }

    /// <summary>旧漂移路径的单次位移有限，即使半径已最小也必须等球心抵达角落。</summary>
    [Fact]
    public void TimeWarp_DoesNotBypassCorner()
    {
        var fast = new AppSettings { TimeWarp = 200 };
        var items = new List<BridgeItem> { Anchored(120, 120, r: 20) };

        SettleOutcome outcome = SettleEngine.Settle(items, Frame, fast, TimeSpan.FromHours(1));

        Assert.Equal(fast.BubbleRadiusMin, Assert.Single(items).Radius);
        Assert.Empty(outcome.Removed);
    }

    /// <summary>加速同样作用于漂移，而且仍然受"单次最多 0.15×R_f"封顶。</summary>
    [Fact]
    public void TimeWarp_AmplifiesDriftButStillCapped()
    {
        // 关掉老化，只看漂移：18 DIP 的泡权重 +0.78（r < R0=32），朝角心吸
        var plain = new AppSettings { PauseAging = true };
        var fast = new AppSettings { PauseAging = true, TimeWarp = 100 };
        double cap = DriftCalculator.BudgetRatioOfRf * Frame.Rf;

        var slow = new List<BridgeItem> { Anchored(200, 200, r: 18) };
        var quick = new List<BridgeItem> { Anchored(200, 200, r: 18) };

        SettleEngine.Settle(slow, Frame, plain, TimeSpan.FromHours(1));
        SettleOutcome outcome = SettleEngine.Settle(quick, Frame, fast, TimeSpan.FromHours(1));

        double movedSlow = new Vec2(200, 200).DistanceTo(new Vec2(slow[0].X ?? 0, slow[0].Y ?? 0));
        double movedFast = new Vec2(200, 200).DistanceTo(new Vec2(quick[0].X ?? 0, quick[0].Y ?? 0));

        Assert.True(movedSlow > 0.5, $"基准漂移 {movedSlow:F2} 太小");
        Assert.True(movedFast > movedSlow * 3, $"加速后只挪了 {movedFast:F2}（基准 {movedSlow:F2}）");
        Assert.True(movedFast <= cap + 0.5, $"加速后 {movedFast:F2} 超过单次上限 {cap:F2}");
        Assert.True(outcome.NeedsReplay);
    }

    // —————————————————— 删除区倍率 ——————————————————

    [Fact]
    public void KillRadiusScale_DefaultIsBiggerThanSpec()
    {
        var s = new AppSettings();
        double spec = GeometryMath.KillRadius(14, 0.22);
        double actual = GeometryMath.KillRadius(14, 0.22, s.KillRadiusScale);

        Assert.Equal(1.8, s.KillRadiusScale, 9);
        Assert.True(actual > spec * 1.5, $"{actual:F1} 应明显大于基准 {spec:F1}");
    }

    // —————————————————— 出生大小 / 扇区半径 ——————————————————

    [Fact]
    public void NewBubbleRadius_FollowsSetting()
    {
        var s = new AppSettings { BubbleRadiusMin = 14, BubbleRadiusMax = 60, InitialRadiusRatio = 0.5 };
        Assert.Equal(37, s.NewBubbleRadius, 6);

        s.InitialRadiusRatio = 0.25;
        Assert.Equal(25.5, s.NewBubbleRadius, 6);      // v1.x 的老数字，仍可调回去
    }

    [Fact]
    public void FanRadiusFor_PrefersFixedValue()
    {
        var s = new AppSettings();
        Assert.Equal(390, s.FanRadiusFor(1920, 1040), 3);      // 按占比：0.375 × 1040

        s.FanRadiusFixed = 300;
        Assert.Equal(300, s.FanRadiusFor(1920, 1040), 3);      // 固定值优先
    }

    // —————————————————— 区间夹紧 ——————————————————

    [Fact]
    public void Normalize_ClampsExperimentKnobs()
    {
        var s = new AppSettings
        {
            InitialRadiusRatio = 5,
            FanRadiusFixed = 9999,
            KillRadiusScale = 99,
            TimeWarp = 9999,
            GapHalf = 99,
        };
        s.Normalize();

        Assert.Equal(0.95, s.InitialRadiusRatio, 9);
        Assert.Equal(600, s.FanRadiusFixed, 9);
        Assert.Equal(3.0, s.KillRadiusScale, 9);
        Assert.Equal(500, s.TimeWarp, 9);
        Assert.Equal(4, s.GapHalf, 9);
        Assert.Equal(400, AppSettings.HoverDelayMs);
    }

    /// <summary>固定半径填负数 / 0 都表示"按占比自动"，不能被夹到 150。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-50)]
    public void Normalize_FanRadiusFixedZeroMeansAuto(double value)
    {
        var s = new AppSettings { FanRadiusFixed = value };
        s.Normalize();

        Assert.Equal(0, s.FanRadiusFixed, 9);
        Assert.Equal(390, s.FanRadiusFor(1920, 1040), 3);
    }
}
