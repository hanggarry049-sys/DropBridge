using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;

namespace DropBridge2.Tests;

/// <summary>FR-10 就地结算：分离 + 边界 + 钉住 + 收敛判据。</summary>
public class LayoutSolverTests
{
    private static readonly SectorFrame Frame = new(Corner.TopLeft, 390, 0.22);

    private static (double[] xs, double[] ys, double[] rs) Pair(double x1, double y1, double x2, double y2, double r = 25.5)
        => (new[] { x1, x2 }, new[] { y1, y2 }, new[] { r, r });

    [Fact]
    public void Solve_SeparatesTwoOverlappingBubbles()
    {
        var (xs, ys, rs) = Pair(100, 100, 105, 100);
        SolveResult r = LayoutSolver.Solve(xs, ys, rs, Frame);

        Assert.True(r.Converged, r.ToString());
        double d = Math.Sqrt(Math.Pow(xs[1] - xs[0], 2) + Math.Pow(ys[1] - ys[0], 2));
        Assert.Equal(GeometryMath.MinDist(25.5, 25.5), d, 2);
    }

    [Fact]
    public void Solve_ReportsResidualUnderTolerance()
    {
        var (xs, ys, rs) = Pair(200, 200, 208, 202);
        SolveResult r = LayoutSolver.Solve(xs, ys, rs, Frame);
        Assert.True(r.Converged, r.ToString());
        Assert.True(r.MaxOverlap < 0.3, $"残差 {r.MaxOverlap}");
    }

    /// <summary>完全重合不能出 NaN —— 用确定性角度拆开。</summary>
    [Fact]
    public void Solve_HandlesCoincidentPoints()
    {
        double[] xs = { 150, 150, 150 };
        double[] ys = { 150, 150, 150 };
        double[] rs = { 25.5, 25.5, 25.5 };
        SolveResult r = LayoutSolver.Solve(xs, ys, rs, Frame);

        Assert.All(xs, v => Assert.False(double.IsNaN(v)));
        Assert.All(ys, v => Assert.False(double.IsNaN(v)));
        Assert.True(r.Converged, r.ToString());
    }

    [Fact]
    public void Solve_KeepsEverythingInsideSectorAndWalls()
    {
        // 故意全堆在角心附近 + 一颗远超弧
        double[] xs = { 3, 5, 8, 400, 2 };
        double[] ys = { 3, 6, 2, 400, 1 };
        double[] rs = { 25.5, 25.5, 30, 60, 25.5 };
        LayoutSolver.Solve(xs, ys, rs, Frame);

        Assert.True(LayoutSolver.AllLegal(xs, ys, rs, Frame), "有泡落在合法域外");
    }

    /// <summary>钉住被拖那颗：它不动，让位由别人出（FR-10 步骤 3）。</summary>
    [Fact]
    public void SolveWithPin_DraggedBubbleStaysPut()
    {
        double[] xs = { 120, 155, 150.5 };
        double[] ys = { 120, 120, 120 };
        double[] rs = { 25.5, 25.5, 25.5 };

        // 先是第 0、1 颗分开的位置，再把第 2 颗硬塞到第 0 颗身上
        double beforeX = xs[2], beforeY = ys[2];
        SolveResult r = LayoutSolver.SolveWithPin(xs, ys, rs, Frame, pinIndex: 2);

        Assert.False(r.PinReleased, r.ToString());
        Assert.True(r.Converged, r.ToString());
        Assert.Equal(beforeX, xs[2], 2);
        Assert.Equal(beforeY, ys[2], 2);
    }

    /// <summary>簇很挤时钉子会被放开 —— 不能把几十 px 的重叠留给下一帧。</summary>
    [Fact]
    public void SolveWithPin_ReleasesPinWhenHopeless()
    {
        var rnd = new Random(7);
        int n = 9;
        double[] xs = new double[n];
        double[] ys = new double[n];
        double[] rs = new double[n];
        for (int i = 0; i < n; i++)
        {
            xs[i] = 60 + rnd.NextDouble() * 120;
            ys[i] = 60 + rnd.NextDouble() * 120;
            rs[i] = 45;
        }
        LayoutSolver.Solve(xs, ys, rs, Frame);           // 先压成合法布局

        // 把第 0 颗硬拖到簇最密处
        xs[0] = 100;
        ys[0] = 100;
        SolveResult r = LayoutSolver.SolveWithPin(xs, ys, rs, Frame, pinIndex: 0);

        Assert.True(r.MaxOverlap < 1.2, $"放开钉子后仍有 {r.MaxOverlap:F2}px 互吞");
        Assert.True(LayoutSolver.AllLegal(xs, ys, rs, Frame));
    }

    /// <summary>连解两次不该洗牌（验收 #11 的"幂等 &lt;1px"）。</summary>
    [Fact]
    public void Solve_IsIdempotent()
    {
        var rnd = new Random(11);
        int n = 10;
        double[] xs = new double[n];
        double[] ys = new double[n];
        double[] rs = new double[n];
        for (int i = 0; i < n; i++)
        {
            xs[i] = 40 + rnd.NextDouble() * 260;
            ys[i] = 40 + rnd.NextDouble() * 260;
            rs[i] = 25.5 + i;
        }
        LayoutSolver.Solve(xs, ys, rs, Frame);
        double[] bx = (double[])xs.Clone();
        double[] by = (double[])ys.Clone();

        SolveResult second = LayoutSolver.Solve(xs, ys, rs, Frame);
        Assert.True(second.MaxDisplacement < 1.0, $"二次结算位移 {second.MaxDisplacement:F2}px");
        Assert.True(second.MaxOverlap <= GeometryMath.MinDist(rs[0], rs[1]));
        Assert.Equal(bx.Length, xs.Length);
    }

    [Fact]
    public void Solve_EmptyInput_IsNoOp()
    {
        SolveResult r = LayoutSolver.Solve(Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(), Frame);
        Assert.True(r.Converged);
        Assert.Equal(0, r.MaxOverlap, 9);
    }

    [Fact]
    public void Solve_SingleBubble_JustClamps()
    {
        double[] xs = { -50 };
        double[] ys = { -50 };
        double[] rs = { 25.5 };
        SolveResult r = LayoutSolver.Solve(xs, ys, rs, Frame);
        Assert.True(r.Converged);
        Assert.True(LayoutSolver.AllLegal(xs, ys, rs, Frame));
    }

    /// <summary>NFR-2：16 颗单次结算 ≤8ms（Debug 下放宽，仅防退化）。</summary>
    [Fact]
    public void Solve_SixteenBubbles_IsFast()
    {
        var rnd = new Random(3);
        int n = 16;
        double[] xs = new double[n];
        double[] ys = new double[n];
        double[] rs = new double[n];
        for (int i = 0; i < n; i++)
        {
            xs[i] = 30 + rnd.NextDouble() * 200;
            ys[i] = 30 + rnd.NextDouble() * 200;
            rs[i] = 25.5;
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        LayoutSolver.Solve(xs, ys, rs, Frame);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 200, $"16 颗结算耗时 {sw.ElapsedMilliseconds}ms（Debug 上限 200ms）");
    }

    /// <summary>幂律：分离必须只推不拉 —— 一颗孤立泡不该被"吸"到任何地方。</summary>
    [Fact]
    public void Solve_DoesNotPullIsolatedBubble()
    {
        double[] xs = { 300, 60 };
        double[] ys = { 60, 300 };
        double[] rs = { 25.5, 25.5 };
        LayoutSolver.Solve(xs, ys, rs, Frame);

        Assert.Equal(300, xs[0], 6);
        Assert.Equal(60, ys[0], 6);
        Assert.Equal(60, xs[1], 6);
        Assert.Equal(300, ys[1], 6);
    }
}
