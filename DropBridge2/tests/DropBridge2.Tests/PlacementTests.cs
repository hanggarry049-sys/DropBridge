using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;

namespace DropBridge2.Tests;

/// <summary>FR-14 例外 / FR-25「整理排列」：无锚点泡按 w 分层落位。</summary>
public class PlacementTests
{
    private static readonly SectorFrame Frame = new(Corner.TopLeft, 390, 0.22);

    private static AppSettings Settings() => new();

    private static (double[] xs, double[] ys, double[] rs, bool[] anchored) Blank(double[] radii)
    {
        int n = radii.Length;
        return (new double[n], new double[n], (double[])radii.Clone(), new bool[n]);
    }

    private static double[] LinearRadii(int n, double lo = 14, double hi = 60)
    {
        double[] r = new double[n];
        for (int i = 0; i < n; i++) r[i] = lo + (hi - lo) * i / (n - 1.0);
        return r;
    }

    [Fact]
    public void Place_TenMixedRadii_LayersByWeight()
    {
        var (xs, ys, rs, anchored) = Blank(LinearRadii(10));
        PlacementSolver.Place(xs, ys, rs, anchored, Frame, Settings());

        double rho = LayoutMetrics.LayeringRho(xs, ys, rs);
        Assert.True(rho >= 0.55, $"分层 ρ = {rho:F3}，低于验收线 0.55");
        Assert.True(LayoutMetrics.IsLayered(xs, ys, rs), "最大 3 颗没有比最小 3 颗更靠外");
        Assert.True(LayoutSolver.AllLegal(xs, ys, rs, Frame), "有泡落在扇区/墙外");
        Assert.True(LayoutSolver.MaxOverlap(xs, ys, rs) < 1.2, "落位后仍有明显互吞");
    }

    [Fact]
    public void Place_SixteenFreshBubbles_AllFit()
    {
        var (xs, ys, rs, anchored) = Blank(Enumerable.Repeat(25.5, 16).ToArray());
        PlacementSolver.Place(xs, ys, rs, anchored, Frame, Settings());

        Assert.True(LayoutSolver.AllLegal(xs, ys, rs, Frame));
        Assert.True(LayoutSolver.MaxOverlap(xs, ys, rs) < 1.2, $"16 颗互吞 {LayoutSolver.MaxOverlap(xs, ys, rs):F2}px");
    }

    [Fact]
    public void Place_BigBubblesSitFurtherOutThanSmallOnes()
    {
        var (xs, ys, rs, anchored) = Blank(new double[] { 14, 14, 60, 60 });
        PlacementSolver.Place(xs, ys, rs, anchored, Frame, Settings());

        double small = (Math.Sqrt(xs[0] * xs[0] + ys[0] * ys[0]) + Math.Sqrt(xs[1] * xs[1] + ys[1] * ys[1])) / 2;
        double big = (Math.Sqrt(xs[2] * xs[2] + ys[2] * ys[2]) + Math.Sqrt(xs[3] * xs[3] + ys[3] * ys[3])) / 2;
        Assert.True(big > small + 40, $"60px 平均 {big:F1}，14px 平均 {small:F1} —— 没拉开层");
    }

    /// <summary>已锚定的泡是"你放的位置"，落位时只能当障碍，不能被搬走。</summary>
    [Fact]
    public void Place_LeavesAnchoredBubblesAlone()
    {
        double[] xs = { 200, 100, 0, 0 };
        double[] ys = { 200, 100, 0, 0 };
        double[] rs = { 30, 30, 25.5, 25.5 };
        bool[] anchored = { true, true, false, false };

        PlacementSolver.Place(xs, ys, rs, anchored, Frame, Settings());

        Assert.Equal(200, xs[0], 2);
        Assert.Equal(200, ys[0], 2);
        Assert.Equal(100, xs[1], 2);
        Assert.Equal(100, ys[1], 2);
        Assert.True(LayoutSolver.AllLegal(xs, ys, rs, Frame));
    }

    /// <summary>落位是幂等的：已经全部有锚点时再调一次，一个字节都不该动。</summary>
    [Fact]
    public void Place_WithAllAnchored_DoesNotMove()
    {
        var (xs, ys, rs, anchored) = Blank(LinearRadii(6));
        PlacementSolver.Place(xs, ys, rs, anchored, Frame, Settings());
        double[] bx = (double[])xs.Clone();
        double[] by = (double[])ys.Clone();

        for (int i = 0; i < anchored.Length; i++) anchored[i] = true;
        PlacementSolver.Place(xs, ys, rs, anchored, Frame, Settings());

        for (int i = 0; i < xs.Length; i++)
        {
            Assert.Equal(bx[i], xs[i], 1);
            Assert.Equal(by[i], ys[i], 1);
        }
    }

    [Fact]
    public void Place_EmptyInput_DoesNotThrow()
    {
        PlacementSolver.Place(Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                              Array.Empty<bool>(), Frame, Settings());
    }

    [Fact]
    public void Rho_PerfectLayering_IsOne()
    {
        double[] xs = { 20, 40, 60, 80 };
        double[] ys = { 20, 40, 60, 80 };
        double[] rs = { 14, 24, 34, 44 };
        Assert.Equal(1.0, LayoutMetrics.LayeringRho(xs, ys, rs), 6);
    }

    [Fact]
    public void Rho_ReversedLayering_IsMinusOne()
    {
        double[] xs = { 80, 60, 40, 20 };
        double[] ys = { 80, 60, 40, 20 };
        double[] rs = { 14, 24, 34, 44 };
        Assert.Equal(-1.0, LayoutMetrics.LayeringRho(xs, ys, rs), 6);
    }
}
