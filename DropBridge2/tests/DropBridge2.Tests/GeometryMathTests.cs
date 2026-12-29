using DropBridge2.Core.Geometry;

namespace DropBridge2.Tests;

/// <summary>需求 §5 / §6 / FR-19 / FR-20 / FR-21 / FR-22 的标量公式。</summary>
public class GeometryMathTests
{
    // —————————————————— §5.2 簇半径 ——————————————————

    [Theory]
    [InlineData(1920, 1040, 0.375, 390)]   // 1080p 工作区
    [InlineData(2560, 1400, 0.375, 525)]   // 大屏默认占比可以越过旧上限
    [InlineData(800, 1280, 0.65, 520)]
    [InlineData(1920, 1040, 0.65, 600)]
    [InlineData(800, 600, 0.375, 225)]     // 小窗
    [InlineData(300, 300, 0.375, 150)]     // 小数被下限顶住
    [InlineData(4000, 4000, 0.52, 600)]    // 大屏被上限顶住
    public void FanRadius_MatchesSpec(double w, double h, double ratio, double expected)
        => Assert.Equal(expected, GeometryMath.FanRadius(w, h, ratio), 3);

    [Fact]
    public void Scale_IsRfOver300() => Assert.Equal(1.3, GeometryMath.Scale(390), 9);

    [Fact]
    public void SectorArea_QuarterCircle()
        => Assert.Equal(Math.PI * 390 * 390 / 4, GeometryMath.SectorArea(390), 6);

    // —————————————————— FR-05 / v1.4 出生半径 ——————————————————

    [Fact]
    public void InitialRadius_Is_Halfway_AtDefault()
        => Assert.Equal(37, GeometryMath.InitialRadius(14, 60), 9);   // v2.0: 0.5 → 14 + 46×0.5

    /// <summary>v2.0：出生大小成了可调参数（组长嫌 25.5 DIP 太小）。</summary>
    [Theory]
    [InlineData(0.10, 18.6)]
    [InlineData(0.25, 25.5)]
    [InlineData(0.50, 37.0)]
    [InlineData(0.90, 55.4)]
    public void InitialRadius_FollowsRatio(double ratio, double expected)
        => Assert.Equal(expected, GeometryMath.InitialRadius(14, 60, ratio), 6);

    /// <summary>
    /// v1.0~v1.3 的死循环回归测试：出生半径必须**严格大于**移除线，
    /// 否则"拖进来 → 下次结算 → 判定到寿 → 当场删掉"。
    /// </summary>
    [Theory]
    [InlineData(14, 60)]
    [InlineData(14, 44)]
    [InlineData(8, 24)]
    public void InitialRadius_MustExceedRemovalLine(double rMin, double rMax)
    {
        double born = GeometryMath.InitialRadius(rMin, rMax);
        Assert.True(born > rMin, $"出生半径 {born} 不大于移除线 {rMin} —— 新泡会被立刻删除");
        Assert.True(GeometryMath.CenterLimit(born, .22) > GeometryMath.CenterLimit(rMin, .22));
    }

    [Fact]
    public void GrowRadius_CapsAtMax()
    {
        Assert.Equal(57, GeometryMath.GrowRadius(54, 3, 60), 9);
        Assert.Equal(60, GeometryMath.GrowRadius(59, 3, 60), 9);
    }

    // —————————————————— FR-20 最小中心距 ——————————————————

    [Fact]
    public void MinDist_EqualSized_Is80Percent()
        => Assert.Equal(22.4, GeometryMath.MinDist(14, 14), 6);   // 0.8 × 28

    [Fact]
    public void MinDist_FarApart_UsesOverlapTerm()
        => Assert.Equal(59.2, GeometryMath.MinDist(14, 60), 6);   // 0.8 × 74

    [Fact]
    public void MinDist_HugeRatio_UsesAntiSwallowFloor()
        => Assert.Equal(93.76, GeometryMath.MinDist(8, 100), 6);  // 92 + 0.22 × 8

    // —————————————————— FR-21 墙限位 ——————————————————

    [Fact]
    public void CenterLimit_Presses22Percent()
        => Assert.Equal(10.92, GeometryMath.CenterLimit(14, 0.22), 6);

    [Fact]
    public void CenterLimit_NoPress_IsRadius()
        => Assert.Equal(14, GeometryMath.CenterLimit(14, 0), 9);

    // —————————————————— §5.3 移除靶 ——————————————————

    [Fact]
    public void KillRadius_Default_IsAbout11_6()
        => Assert.Equal(11.582, GeometryMath.KillRadius(14, 0.22), 3);

    /// <summary>核心断言：靶必须**小于**最小泡在角落压满墙时的中心距，否则一拣就误删。</summary>
    [Theory]
    [InlineData(14, 0.22)]
    [InlineData(14, 0.0)]
    [InlineData(14, 0.5)]
    [InlineData(8, 0.22)]
    [InlineData(24, 0.22)]
    public void KillRadius_NeverReachesMinLegalPosition(double rMin, double wallPress)
    {
        double kill = GeometryMath.KillRadius(rMin, wallPress);
        double nearest = GeometryMath.MinLegalCenterDistance(rMin, wallPress);

        if (kill >= GeometryMath.KillRadiusMax)
        {
            // 夹到上限时，隔离只能靠"角落禁用墙压"（§5.3 方案 2）兜着
            Assert.True(rMin >= 20, $"RMin={rMin} 的靶夹到 16 却不够隔离");
            return;
        }
        Assert.True(kill < nearest, $"Rkill={kill:F2} ≥ 最小合法中心距 {nearest:F2}");
    }

    /// <summary>v1.6：<c>Rkill</c> 不随 <c>R_f</c> 变 —— 原式乘 k 后 1440p 下会涨到 16/15.44 而失效。</summary>
    [Fact]
    public void KillRadius_IsIndependentOfFanRadius()
        => Assert.Equal(25.4558, GeometryMath.KillRadius(24, 0), 3);   // 0.75×√2×24

    /// <summary>v2.0：删除区大小成了可调倍率（默认 1.8 倍 ≈ 20.8 DIP）。</summary>
    [Theory]
    [InlineData(1.0, 11.582)]
    [InlineData(1.8, 20.848)]
    [InlineData(0.5, 8.0)]      // 夹到下限
    [InlineData(3.0, 34.747)]
    public void KillRadius_ScalesWithSetting(double scale, double expected)
        => Assert.Equal(expected, GeometryMath.KillRadius(14, 0.22, scale), 3);

    /// <summary>倍率有上限：再大也只到 40，不会把整个角落吞掉。</summary>
    [Fact]
    public void KillRadius_HardCappedAt40()
        => Assert.Equal(40, GeometryMath.KillRadius(24, 0, 10), 6);

    [Fact]
    public void KillRadius_ClampedTo8()
        => Assert.Equal(8, GeometryMath.KillRadius(8, 0.5), 6);

    // —————————————————— FR-19 有符号引力 ——————————————————

    [Theory]
    [InlineData(14, 1.2857)]
    [InlineData(24, 0.3333)]
    [InlineData(32, 0.0)]
    [InlineData(45, -0.2889)]
    [InlineData(60, -0.4667)]
    public void GravityWeight_SignTable(double r, double expected)
        => Assert.Equal(expected, GeometryMath.GravityWeight(r, 32, 1.3, -1.0), 4);

    /// <summary>验收 13b：32DIP 的泡不动；14DIP 向内；60DIP 向外。</summary>
    [Fact]
    public void GravityWeight_Directions()
    {
        Assert.Equal(0, GeometryMath.GravityWeight(32, 32, 1.3, -1.0), 9);
        Assert.True(GeometryMath.GravityWeight(14, 32, 1.3, -1.0) > 0);
        Assert.True(GeometryMath.GravityWeight(60, 32, 1.3, -1.0) < 0);
    }

    [Fact]
    public void GravityWeight_ClampsBothEnds()
    {
        Assert.Equal(1.3, GeometryMath.GravityWeight(8, 32, 1.3, -1.0), 9);    // 32/8−1 = 3 → 夹到 Win
        Assert.Equal(0, GeometryMath.GravityWeight(1000, 32, 1.3, 0), 9);      // 负侧被 Wout=0 夹平
        Assert.Equal(-0.68, GeometryMath.GravityWeight(100, 32, 1.3, -1.0), 9); // −0.68 未到 −1，不夹
    }

    [Fact]
    public void GravityWeight_WoutZero_DisablesOutwardPush()
        => Assert.Equal(0, GeometryMath.GravityWeight(60, 32, 1.3, 0), 9);

    // —————————————————— FR-22 容量预检 ——————————————————

    [Fact]
    public void Capacity_1080p_SixteenFreshBubbles_Fit()
    {
        double rf = 390;
        var radii = Enumerable.Repeat(GeometryMath.InitialRadius(14, 60), 15).ToList();
        Assert.True(GeometryMath.CapacityAllows(rf, radii, GeometryMath.InitialRadius(14, 60)));
    }

    [Fact]
    public void Capacity_1080p_SixteenFullBubbles_DoNotFit()
    {
        double rf = 390;
        var radii = Enumerable.Repeat(60.0, 15).ToList();
        Assert.False(GeometryMath.CapacityAllows(rf, radii, 60));
    }

    [Fact]
    public void Capacity_1366x768_SixteenAverage30_DoNotFit()
    {
        double rf = 270;   // §5.2 表：扇区 57,300，平均 30px 只能装 14.5 颗
        var radii = Enumerable.Repeat(30.0, 15).ToList();
        Assert.False(GeometryMath.CapacityAllows(rf, radii, 30));
    }

    [Fact]
    public void Capacity_UsesOwnFootprint_Not_PairwiseSum()
    {
        // 原式 4.4×Σ(rᵢ+r_new)² 会得到 183,110 > 107,513，与验收 #FR-22 冲突
        double rf = 390;
        double perBubble = GeometryMath.CapacityUsed(Array.Empty<double>(), 25.5);
        Assert.Equal(4.4 * 25.5 * 25.5, perBubble, 6);
        Assert.True(perBubble * 16 <= 0.9 * GeometryMath.SectorArea(rf));
    }
}
