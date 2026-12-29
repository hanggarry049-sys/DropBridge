using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;
using Xunit.Abstractions;

namespace DropBridge2.Tests;

/// <summary>诊断输出（不是断言，只为把布局质量打出来看）。</summary>
public class LayoutDiagnostics
{
    private readonly ITestOutputHelper _out;

    public LayoutDiagnostics(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Dump_TenMixedRadii()
    {
        var frame = new SectorFrame(Corner.TopLeft, 390, 0.22);
        var s = new AppSettings();
        int n = 10;
        double[] xs = new double[n], ys = new double[n], rs = new double[n];
        bool[] anchored = new bool[n];
        for (int i = 0; i < n; i++) rs[i] = 14 + (60 - 14) * i / (n - 1.0);

        PlacementSolver.Place(xs, ys, rs, anchored, frame, s);

        double rho = LayoutMetrics.LayeringRho(xs, ys, rs);
        _out.WriteLine($"ρ = {rho:F4}   平均圆心距 = {LayoutMetrics.MeanDistance(xs, ys):F1}   " +
                       $"最大互吞 = {LayoutSolver.MaxOverlap(xs, ys, rs):F2}px");

        var order = Enumerable.Range(0, n).OrderBy(i => rs[i]);
        foreach (int i in order)
        {
            double d = Math.Sqrt(xs[i] * xs[i] + ys[i] * ys[i]);
            double w = GeometryMath.GravityWeight(rs[i], s.GravityZeroRadius, s.GravityWeightMax, s.GravityWeightMin);
            _out.WriteLine($"r={rs[i],5:F1}  w={w,6:F3}  d={d,6:F1}  q=({xs[i],6:F1},{ys[i],6:F1})  弧余量={frame.ArcSlack(new Vec2(xs[i], ys[i]), rs[i]),6:F1}");
        }

        double[] s16 = Enumerable.Repeat(25.5, 16).ToArray();
        double[] x16 = new double[16], y16 = new double[16];
        bool[] a16 = new bool[16];
        PlacementSolver.Place(x16, y16, s16, a16, frame, s);
        _out.WriteLine($"16 颗 25.5：ρ={LayoutMetrics.LayeringRho(x16, y16, s16):F3}  " +
                       $"互吞={LayoutSolver.MaxOverlap(x16, y16, s16):F2}  合法={LayoutSolver.AllLegal(x16, y16, s16, frame)}");
    }
}
