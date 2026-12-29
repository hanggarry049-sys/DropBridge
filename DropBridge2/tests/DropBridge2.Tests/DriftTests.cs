using DropBridge2.Core.Geometry;
using DropBridge2.Core.Lifecycle;
using DropBridge2.Core.Model;

namespace DropBridge2.Tests;

/// <summary>FR-14 限速漂移 / FR-19 有符号方向。</summary>
public class DriftTests
{
    private static readonly SectorFrame Frame = new(Corner.TopLeft, 390, 0.22);

    private static AppSettings Default() => new();

    [Fact]
    public void Budget_IsRateTimesHoursTimesWeight()
    {
        // 8 px/h × 2h × 1.2857 = 20.57
        Assert.Equal(20.57, DriftCalculator.Budget(1.2857, TimeSpan.FromHours(2), Default(), 390), 2);
    }

    [Fact]
    public void Budget_CapsAt15PercentOfRf()
    {
        // 8 × 720h × 1.29 = 7430 → 封顶 0.15 × 390 = 58.5
        Assert.Equal(58.5, DriftCalculator.Budget(1.29, TimeSpan.FromHours(720), Default(), 390), 6);
    }

    [Fact]
    public void Budget_ZeroRate_LocksPosition()
    {
        var s = new AppSettings { ReturnRate = 0 };
        Assert.Equal(0, DriftCalculator.Budget(1.29, TimeSpan.FromDays(10), s, 390), 9);
    }

    [Fact]
    public void Apply_PositiveWeight_MovesTowardCorner()
    {
        var p = new Vec2(100, 100);                       // |q| = 141.42
        Vec2 moved = DriftCalculator.Apply(p, 25.5, 1.2857, TimeSpan.FromHours(2), Frame, Default());
        Assert.True(moved.Length < p.Length);
        Assert.Equal(141.42 - 20.57, moved.Length, 2);
    }

    [Fact]
    public void Apply_NegativeWeight_MovesOutward()
    {
        var p = new Vec2(200, 200);                       // |q| = 282.84，r=60 → 弧在 330
        Vec2 moved = DriftCalculator.Apply(p, 60, -0.47, TimeSpan.FromHours(10), Frame, Default());
        Assert.True(moved.Length > p.Length);
        Assert.Equal(282.84 + 37.6, moved.Length, 1);
    }

    [Fact]
    public void Apply_NegativeWeight_StopsAtArc()
    {
        var p = new Vec2(330, 0); // 刚好接触，继续外移会挤压
        Vec2 moved = DriftCalculator.Apply(p, 60, -0.47, TimeSpan.FromHours(100), Frame, Default());
        Assert.Equal(390 - 60 * .78, moved.Length, 6);
    }

    [Fact]
    public void Apply_PositiveWeight_StopsAtWalls()
    {
        var p = new Vec2(30, 30);                         // 已接近墙角极限
        Vec2 moved = DriftCalculator.Apply(p, 25.5, 1.2857, TimeSpan.FromHours(100), Frame, Default());
        double minLen = GeometryMath.CenterLimit(25.5, 0.22) * Math.Sqrt(2);
        Assert.Equal(minLen, moved.Length, 6);
    }

    /// <summary>验收 13b：<c>w = 0</c> 的泡一个字节都不动。</summary>
    [Fact]
    public void Apply_ZeroWeight_DoesNotMove()
    {
        var p = new Vec2(150, 90);
        Vec2 moved = DriftCalculator.Apply(p, 32, 0, TimeSpan.FromDays(30), Frame, Default());
        Assert.Equal(p.X, moved.X, 9);
        Assert.Equal(p.Y, moved.Y, 9);
    }

    [Fact]
    public void Apply_PreservesBearing()
    {
        var p = new Vec2(180, 60);                        // 方位角 atan2(60,180)
        Vec2 moved = DriftCalculator.Apply(p, 25.5, 1.2857, TimeSpan.FromHours(3), Frame, Default());
        Assert.Equal(Math.Atan2(p.Y, p.X), Math.Atan2(moved.Y, moved.X), 9);
    }
}
