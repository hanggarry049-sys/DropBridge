using DropBridge2.Core.Geometry;
using DropBridge2.Core.Model;

namespace DropBridge2.Tests;

/// <summary>需求 §5.1 象限坐标与硬约束。</summary>
public class SectorFrameTests
{
    private static readonly WorkAreaRect Work = new(0, 0, 1920, 1040);

    [Fact]
    public void Origin_EachCorner()
    {
        Assert.Equal(new Vec2(0, 0), new SectorFrame(Corner.TopLeft, 390, 0.22).Origin(Work));
        Assert.Equal(new Vec2(1920, 0), new SectorFrame(Corner.TopRight, 390, 0.22).Origin(Work));
        Assert.Equal(new Vec2(0, 1040), new SectorFrame(Corner.BottomLeft, 390, 0.22).Origin(Work));
        Assert.Equal(new Vec2(1920, 1040), new SectorFrame(Corner.BottomRight, 390, 0.22).Origin(Work));
    }

    /// <summary>无论哪个角，"向内为正"都成立：世界坐标往里走 → 局部坐标变大。</summary>
    [Theory]
    [InlineData(Corner.TopLeft, 100, 50)]
    [InlineData(Corner.TopRight, 1820, 50)]
    [InlineData(Corner.BottomLeft, 100, 990)]
    [InlineData(Corner.BottomRight, 1820, 990)]
    public void ToLocal_InwardIsPositive(Corner corner, double wx, double wy)
    {
        var frame = new SectorFrame(corner, 390, 0.22);
        Vec2 local = frame.ToLocal(new Vec2(wx, wy), frame.Origin(Work));
        Assert.Equal(100, local.X, 6);
        Assert.Equal(50, local.Y, 6);
    }

    [Fact]
    public void ToWorld_RoundTrips()
    {
        var frame = new SectorFrame(Corner.BottomRight, 390, 0.22);
        var world = new Vec2(1700, 800);
        Vec2 back = frame.ToWorld(frame.ToLocal(world, frame.Origin(Work)), frame.Origin(Work));
        Assert.Equal(world.X, back.X, 6);
        Assert.Equal(world.Y, back.Y, 6);
    }

    [Fact]
    public void ClampInto_PullsBackFromArc()
    {
        var frame = new SectorFrame(Corner.TopLeft, 390, 0.22);
        Vec2 q = frame.ClampInto(new Vec2(300, 300), 30);
        Assert.Equal(390 - 30 * .78, q.Length, 6);
        Assert.True(frame.IsLegal(q, 30));
    }

    [Fact]
    public void ClampInto_PushesInsideWalls()
    {
        var frame = new SectorFrame(Corner.TopLeft, 390, 0.22);
        Vec2 q = frame.ClampInto(new Vec2(-50, 10), 30);
        double limit = GeometryMath.CenterLimit(30, 0.22);   // 23.4
        Assert.Equal(limit, q.X, 6);
        Assert.Equal(limit, q.Y, 6);
    }

    [Fact]
    public void ClampInto_LeavesLegalPointUntouched()
    {
        var frame = new SectorFrame(Corner.TopLeft, 390, 0.22);
        var p = new Vec2(150, 90);
        Assert.Equal(p, frame.ClampInto(p, 25));
    }

    [Fact]
    public void IsBeyondArc_ThresholdIsRfMinusR()
    {
        var frame = new SectorFrame(Corner.TopLeft, 390, 0.22);
        Assert.False(frame.IsBeyondArc(new Vec2(300, 0), 60));  // 300 + 60 = 360 < 390
        Assert.True(frame.IsBeyondArc(new Vec2(340, 0), 60));   // 400 > 390
    }

    [Fact]
    public void ClampInto_ConvergesUnderTightSector()
    {
        // R_f 压到下限、泡压到上限：墙限位与弧会互相顶，必须仍落在合法域
        var frame = new SectorFrame(Corner.TopLeft, 150, 0.50);
        Vec2 q = frame.ClampInto(new Vec2(-100, -100), 60);
        Assert.True(q.Length + 60 <= 150 + 1e-6);
        Assert.True(q.X >= 0 && q.Y >= 0);
    }
}
