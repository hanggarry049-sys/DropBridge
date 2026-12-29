using System.Diagnostics;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;
using Xunit.Abstractions;

namespace DropBridge2.Tests;

/// <summary>NFR-2 单次结算耗时（Debug 版仅记录，Release 版才作数）。</summary>
public class PerformanceTests
{
    private readonly ITestOutputHelper _out;

    public PerformanceTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Perf_SolveAndPlace_16Bubbles()
    {
        var frame = new SectorFrame(Corner.TopLeft, 390, 0.22);
        var rnd = new Random(42);

        var xs = new double[16];
        var ys = new double[16];
        var rs = new double[16];
        for (int i = 0; i < 16; i++)
        {
            xs[i] = 30 + rnd.NextDouble() * 220;
            ys[i] = 30 + rnd.NextDouble() * 220;
            rs[i] = 25.5;
        }

        // 预热
        for (int i = 0; i < 5; i++) LayoutSolver.Solve((double[])xs.Clone(), (double[])ys.Clone(), rs, frame);

        const int iters = 200;
        Stopwatch sw = Stopwatch.StartNew();
        for (int i = 0; i < iters; i++)
        {
            double[] cx = (double[])xs.Clone();
            double[] cy = (double[])ys.Clone();
            LayoutSolver.Solve(cx, cy, rs, frame);
        }
        sw.Stop();
        double solveMs = sw.Elapsed.TotalMilliseconds / iters;

        var anchored = new bool[16];
        sw.Restart();
        for (int i = 0; i < iters; i++)
        {
            double[] cx = new double[16];
            double[] cy = new double[16];
            Array.Fill(anchored, false);
            PlacementSolver.Place(cx, cy, rs, anchored, frame, new AppSettings());
        }
        sw.Stop();
        double placeMs = sw.Elapsed.TotalMilliseconds / iters;

        _out.WriteLine($"Solve 16 颗 = {solveMs:F3} ms/次（NFR-2 预算 8ms）");
        _out.WriteLine($"Place 16 颗 = {placeMs:F3} ms/次");
        _out.WriteLine($"几何总量 = {solveMs + placeMs:F3} ms/次");

        Assert.True(solveMs < 8, $"Solve 超过 NFR-2 的 8ms：{solveMs:F2}ms");
        Assert.True(placeMs < 20, $"Place 太慢：{placeMs:F2}ms");
    }

    [Fact]
    public void Perf_Settle16Bubbles()
    {
        var frame = new SectorFrame(Corner.TopLeft, 390, 0.22);
        var s = new AppSettings();
        var items = Enumerable.Range(0, 16).Select(i => new BridgeItem
        {
            Id = "b" + i, DisplayName = "b" + i, Path = @"C:\x\" + i,
            Radius = 25.5 + i, X = 100 + i * 5, Y = 100,
        }).ToList();

        SettleEngine.Settle(items, frame, s, TimeSpan.Zero);   // 预热

        const int iters = 100;
        Stopwatch sw = Stopwatch.StartNew();
        for (int i = 0; i < iters; i++) SettleEngine.Settle(items, frame, s, TimeSpan.FromMinutes(1));
        sw.Stop();

        double ms = sw.Elapsed.TotalMilliseconds / iters;
        _out.WriteLine($"Settle 16 颗 = {ms:F3} ms/次（含老化 + 漂移 + 分离）");
        Assert.True(ms < 16, $"Settle 超过 16ms：{ms:F2}ms");
    }
}
