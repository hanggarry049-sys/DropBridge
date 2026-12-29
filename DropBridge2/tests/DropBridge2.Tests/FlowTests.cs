using DropBridge2.Core.Geometry;
using DropBridge2.Core.Interaction;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Lifecycle;
using DropBridge2.Core.Model;
using DropBridge2.Core.Persistence;
using DropBridge2.Core.Rendering;
using DropBridge2.Core.Services;

namespace DropBridge2.Tests;

public partial class FlowTests
{
    private static readonly SectorFrame Frame = new(Corner.TopLeft, 300, .22);
    private static BridgeItem Bubble(double x, double y, double radius) =>
        new() { X = x, Y = y, Radius = radius };
    private static double Dist(BridgeItem a) => Pose.Of(a).Center.Length;

    [Fact]
    public void FreshBubbleGoesInFromFirstHourAndKeepsAging()
    {
        var item = Bubble(180, 160, 37);
        var list = new List<BridgeItem> { item };
        var settings = new AppSettings();
        for (int i = 0; i < 56; i++)
        {
            var before = Pose.Of(item);
            BubbleFlow.Advance(list, Frame, settings, TimeSpan.FromHours(1));
            Assert.True(Dist(item) < before.Center.Length);
            Assert.Equal(before.Radius - settings.ShrinkPerHour, item.Radius, 7);
        }
        Assert.True(Dist(item) < 25);
        var zone = CornerZone.For(settings, Frame.WallPress);
        for (int i = 0; i < 18 && list.Count != 0; i++)
        {
            Assert.False(zone.Contains(Pose.Of(item).Center));
            BubbleFlow.Advance(list, Frame, settings, TimeSpan.FromHours(1));
        }
        Assert.Empty(list);
        Assert.True(zone.Contains(Pose.Of(item).Center));
    }

    [Fact]
    public void SmallBubbleCanGetAroundOneBlockingTheCorner()
    {
        var big = Bubble(42, 42, 52);
        var small = Bubble(156, 80, 24);
        var list = new List<BridgeItem> { big, small };
        var flow = BubbleFlow.Advance(list, Frame, new(), TimeSpan.FromHours(15));
        Assert.True(Dist(small) < Dist(big), $"small {Dist(small)}, big {Dist(big)}");
        Assert.True(Dist(small) < 38);
        var plan = new MotionPlan(flow, 1000);
        Assert.True(plan.DurationMs >= 1000);
        for (int i = 0; i <= 120; ++i)
        {
            var a = plan.At(small, plan.DurationMs * i / 120);
            var b = plan.At(big, plan.DurationMs * i / 120);
            Assert.True(a.Center.DistanceTo(b.Center) >= GeometryMath.MinDist(a.Radius, b.Radius) - .4);
        }
        Assert.Equal(Pose.Of(small), plan.At(small, plan.DurationMs));
    }

    [Theory]
    [InlineData(Corner.TopLeft)]
    [InlineData(Corner.TopRight)]
    [InlineData(Corner.BottomLeft)]
    [InlineData(Corner.BottomRight)]
    public void MixedClusterFlowsPastAnInitiallyBlockedCorner(Corner corner)
    {
        var frame = Frame with { Corner = corner };
        var items = new List<BridgeItem>
        {
            Bubble(46,46,52), Bubble(116,40,39), Bubble(41,119,43), Bubble(106,111,33),
            Bubble(160,90,23), Bubble(173,28,21), Bubble(29,179,27), Bubble(197,153,47),
            Bubble(126,198,27), Bubble(235,47,40), Bubble(53,244,38)
        };
        var settings = new AppSettings();
        BubbleFlow.Advance(items, frame, settings, TimeSpan.Zero);
        for (int i = 0; i < 96; ++i)
        {
            var outcome = BubbleFlow.Advance(items, frame, settings, TimeSpan.FromMinutes(10));
            Assert.InRange(outcome.MaxOverlap, 0, .5);
            Assert.All(items, it => Assert.True(frame.IsLegal(Pose.Of(it).Center, it.Radius)));
        }
        var rho = LayoutMetrics.LayeringRho(items.Select(i => i.X!.Value).ToArray(),
            items.Select(i => i.Y!.Value).ToArray(), items.Select(i => i.Radius).ToArray());
        Assert.True(rho > .55, $"rho={rho}");
        Assert.True(items.MinBy(Dist)!.Radius < 23);
        Assert.True(Dist(items[0]) > 100);
    }

    [Fact]
    public void PassingDragReleasesPressureWithoutScatteringNeighbors()
    {
        var held = Bubble(185, 100, 35);
        var passive = Bubble(100, 100, 25);
        var origin = Pose.Of(passive).Center;
        var preview = new ContactPreview([held, passive], held, Frame, Pose.Of);
        preview.Move(new(106,100));
        Assert.True(preview.At(passive).Center.DistanceTo(origin) > 40);
        preview.Move(new(194,100));
        Assert.True(preview.At(passive).Center.DistanceTo(origin) < 3);
        Assert.Equal(origin, Pose.Of(passive).Center);
    }

    [Fact]
    public void ContactPreviewDoesNotWriteAnchorsUntilCommit()
    {
        var held = Bubble(180, 120, 37);
        var passive = Bubble(100, 100, 24);
        var start = Pose.Of(passive);
        var preview = new ContactPreview([held, passive], held, Frame, Pose.Of);
        preview.Move(start.Center);
        Assert.Equal(start, Pose.Of(passive));
        Assert.True(preview.At(passive).Center.DistanceTo(start.Center) > 30);
        preview.Commit();
        Assert.Equal(preview.At(passive), Pose.Of(passive));
        Assert.Equal(start.Center, Pose.Of(held).Center);
    }

    [Fact]
    public void DropOnAnotherBubblePinsTheRequestedPoint()
    {
        var service = new BridgeService(new(), Frame);
        var target = Bubble(105, 120, 38);
        var item = Bubble(200, 125, 36);
        service.ReplaceAll([item, target]);
        var point = Pose.Of(target).Center;
        var result = service.PlaceAt(item, point);
        Assert.Equal(point, Pose.Of(item).Center);
        Assert.True(result.MaxOverlap < .4);
        Assert.True(result.NeedsReplay);
    }

    [Theory]
    [InlineData(60, 14)]
    [InlineData(100, 8)]
    [InlineData(42, 42)]
    [InlineData(15, 60)]
    public void RoundedCellsShareOneSeamWithoutSwallowingEachOther(double a, double b)
    {
        double d = GeometryMath.MinDist(a, b);
        double c1 = SoftCell.Boundary(a, b, d);
        double c2 = SoftCell.Boundary(b, a, d);
        Assert.Equal(d, c1 + c2, 6);
        Assert.True(c1 >= .65 * a && c2 >= .65 * b);
        var walls = new WallBounds(0, 0, 400, 400);
        Vec2 left = new(130, 150), right = new(130 + d, 150);
        var cell = Trace(new(left, a), [new(right, b)], 1, walls);
        var neighbor = Trace(new(right, b), [new(left, a)], 1, walls);
        Assert.True(CellGeometry.PointInPolygon(left, cell.Polygon));
        Assert.True(CellGeometry.PointInPolygon(right, neighbor.Polygon));
        Assert.Contains(cell.Segments, s => s.Radius > 0);
        var edge = Assert.Single(cell.Segments.Where(s => s.Peer >= 0));
        var opposite = Assert.Single(neighbor.Segments.Where(s => s.Peer >= 0));
        Assert.Equal(cell.Start.Y, opposite.To.Y, 6);
        Assert.Equal(edge.To.Y, neighbor.Start.Y, 6);
        Assert.True(neighbor.Polygon.Min(p => p.X) - cell.Polygon.Max(p => p.X) >= 1.99999);
        AssertTangents(cell);
        AssertTangents(neighbor);
    }

    private static SoftCell.Contour Trace(Neighbour cell, Neighbour[] scene, double gap, WallBounds walls)
    {
        var cluster = new SoftCell.Cluster();
        cluster.Trace([cell, ..scene], gap, walls);
        return cluster[0];
    }

    // 对实际画出的直线和圆弧验切线，连闭合处也检查。相邻切向量必须同向。
    private static void AssertTangents(SoftCell.Contour c)
    {
        Assert.True(c.Segments.Count >= 2);
        Vec2 from = c.Start, previous = default, first = default;
        for (int i = 0; i < c.Segments.Count; ++i)
        {
            var seg = c.Segments[i];
            Vec2 a, b;
            if (seg.IsCurve)
            {
                a = (seg.Control1 - from).WithLength(1);
                b = (seg.To - seg.Control2).WithLength(1);
                Assert.True(a.X * b.Y - a.Y * b.X >= -1e-7);
            }
            else if (seg.Radius == 0)
                a = b = (seg.To - from).WithLength(1);
            else
            {
                var u = from - seg.ArcCenter;
                var v = seg.To - seg.ArcCenter;
                Assert.Equal(seg.Radius, u.Length, 5);
                Assert.Equal(seg.Radius, v.Length, 5);
                a = new Vec2(-u.Y, u.X) / seg.Radius;
                b = new Vec2(-v.Y, v.X) / seg.Radius;
                if (seg.Large) Assert.True(u.X * v.Y - u.Y * v.X <= 1e-5);
            }
            if (i == 0) first = a;
            else Assert.True(a.DistanceTo(previous) < .00001);
            previous = b;
            from = seg.To;
        }
        Assert.True(from.DistanceTo(c.Start) < .00001);
        Assert.True(previous.DistanceTo(first) < .00001);
    }

    [Fact]
    public void PowerPlaneKeepsStraightContactAndRestoresExactFreeCircle()
    {
        Neighbour middle = new(new(120, 120), 40);
        var walls = new WallBounds(0, 0, 240, 240);
        var cell = Trace(middle, [new(new(56, 120), 40), new(new(184, 120), 40)], 1, walls);
        Assert.Equal(2, cell.Segments.Count(s => s.Radius == 0));
        Assert.Equal(151, cell.Polygon.Max(p => p.X), 6);
        Assert.Equal(89, cell.Polygon.Min(p => p.X), 6);
        Assert.True(cell.Polygon.Max(p => p.Y) > 162);
        AssertTangents(cell);
        cell = Trace(middle, [], 1, walls);
        Assert.Equal(2, cell.Segments.Count);
        Assert.All(cell.Polygon, pt => Assert.Equal(40, pt.DistanceTo(middle.Center), 6));
    }

    [Fact]
    public void UnequalRadiiUseRadicalAxisWhereNeitherCenterIsAtRisk()
    {
        // (64² + 44² − 36²)/(2×64) = 37，按半径比例分割会得到 35.2。
        Assert.Equal(37, SoftCell.Boundary(44, 36, 64), 8);
        var c = Trace(new(new(100, 100), 44), [new(new(164, 100), 36)], 1, new(0,0,240,240));
        var edge = Assert.Single(c.Segments.Where(s => s.Radius == 0));
        Assert.Equal(136, edge.To.X, 6);
        Assert.Equal(136, c.Start.X, 6);
        Assert.True(c.Start.DistanceTo(edge.To) > 15);
        AssertTangents(c);
    }

    private static (Vec2 Start, Vec2 End) Contact(SoftCell.Contour c, int peer)
    {
        var from = c.Start;
        foreach (var s in c.Segments)
        {
            if (s.Peer == peer) return (from, s.To);
            from = s.To;
        }
        throw new InvalidOperationException($"Missing contact with {peer}");
    }

    private static void AssertPaired(SoftCell.Cluster cluster, Neighbour[] scene, double gap)
    {
        for (int i = 0; i < scene.Length; i++)
        {
            var cell = cluster[i];
            if (cell.Segments.Count == 0) continue;
            AssertTangents(cell);
            foreach (var edge in cell.Segments)
            {
                int j = edge.Peer;
                if (j < 0) continue;
                var first = Contact(cell, j);
                var second = Contact(cluster[j], i);
                Vec2 normal = (scene[j].Center - scene[i].Center).WithLength(1);
                double half = Math.Min(gap, .15 * Math.Min(scene[i].Radius,scene[j].Radius));
                // 极度重叠时留缝上限由较小的可用空间决定。
                double distance = scene[i].Center.DistanceTo(scene[j].Center);
                double cut = SoftCell.Boundary(scene[i].Radius,scene[j].Radius,distance);
                Vec2 offset = normal * (2 * Math.Min(half, .45 * Math.Min(cut,distance-cut)));
                Assert.True(first.Start.DistanceTo(second.End - offset) < 1e-5, $"{i} {scene[i]} vs {j} {scene[j]} from {first.Start} to {second.End} offset {offset}");
                Assert.True(first.End.DistanceTo(second.Start - offset) < 1e-5);
                Assert.Equal(first.Start.DistanceTo(first.End), second.Start.DistanceTo(second.End), 5);
            }
        }
    }

    [Fact]
    public void ProjectAndInspirationShareBothEndpointsThroughoutDrag()
    {
        int[] sizes = [56,38,23,35,29,48,32,44,19,30,24];
        var items = sizes.Select(r => new BridgeItem { Radius = r }).ToList();
        SettleEngine.TidyAll(items, Frame, new AppSettings());
        var scene = items.Select(i => new Neighbour(Pose.Of(i).Center, i.Radius)).ToArray();
        var cluster = new SoftCell.Cluster();
        var walls = WallBounds.Sector(Vec2.Zero,Frame);
        cluster.Trace(scene, 1.45, walls);
        var edge = Contact(cluster[0], 1);
        Assert.InRange(edge.Start.DistanceTo(edge.End), 37, 39);
        AssertPaired(cluster,scene,1.45);
        var drag = new ContactPreview(items, items[5], Frame, Pose.Of);
        for (int step = 0; step <= 180; step++)
        {
            double t = Math.Tau * step / 180;
            drag.Move(new(125 + 73 * Math.Cos(t), 108 + 70 * Math.Sin(t)));
            for (int j = 0; j < scene.Length; ++j)
                scene[j] = new(drag.At(items[j]).Center, items[j].Radius);
            cluster.Trace(scene,1.45,walls);
            AssertPaired(cluster,scene,1.45);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1.45)]
    [InlineData(4)]
    public void PairedEdgesWorkAtAnyAngleAndWhenAContactDisappears(double gap)
    {
        var cluster = new SoftCell.Cluster();
        var walls = new WallBounds(0, 0, 480, 480);
        for (int i = 0; i < 360; ++i)
        {
            double t = i * Math.PI / 180;
            var delta = new Vec2(Math.Cos(t), Math.Sin(t)) * (84 + 15 * Math.Cos(3*t));
            var center = new Vec2(240,240);
            Neighbour[] scene = [new(center, 57), new(center+delta, 28), new(new(218,181), 19)];
            cluster.Trace(scene,gap,walls);
            AssertPaired(cluster,scene,gap);
        }
        cluster.Trace([new(new(130,110),43)],gap,walls);
        Assert.All(cluster[0].Segments, s => Assert.Equal(43, s.Radius, 6));
    }

    [Fact]
    public void RedundantShortEdgesDisappearWithoutKinksOrJumps()
    {
        var center = new Vec2(32, 32);
        var corner = new Neighbour(center, 40);
        double last = 0;
        var counts = new HashSet<int>();
        for (int k = 0; k <= 600; ++k)
        {
            var third = new Neighbour(center + new Vec2(1, 1).WithLength(56 + k * .06), 40);
            var c = Trace(corner, [new(new(96,32),40), new(new(32,96),40), third],
                          1.45, new(0,0,150,150));
            AssertTangents(c);
            counts.Add(c.Segments.Count(s => s.Radius == 0));
            Assert.True(CellGeometry.PointInPolygon(center, c.Polygon));
            Assert.All(c.Polygon, p => {
                Assert.InRange(p.X, -1e-7, 150);
                Assert.InRange(p.Y, -1e-7, 150);
            });
            double reach = c.Polygon.Max(p => p.X + p.Y);
            if (k != 0) Assert.True(Math.Abs(reach - last) < .22);
            last = reach;
        }
        Assert.Contains(4, counts);
        Assert.Contains(5, counts);
    }

    [Fact]
    public void MixedCrowdsHaveClosedSmoothContoursIndependentOfInputOrder()
    {
        var rng = new Random(1721);
        for (int trial = 0; trial < 1200; trial++)
        {
            double r = 8 + rng.NextDouble() * 92;
            var center = new Vec2(150, 150);
            var cell = new Neighbour(center, r);
            var scene = new Neighbour[rng.Next(1, 10)];
            for (int j = 0; j < scene.Length; ++j)
            {
                double angle = rng.NextDouble() * Math.Tau, b = 8 + 92 * rng.NextDouble();
                double d = GeometryMath.MinDist(r,b) + rng.NextDouble() * (r+b) * .25;
                scene[j] = new(center + new Vec2(Math.Cos(angle),Math.Sin(angle)) * d, b);
            }
            double gap = rng.NextDouble() * 4;
            var walls = new WallBounds(0,0,300,300);
            var c = Trace(cell,scene,gap,walls);
            AssertTangents(c);
            Assert.True(CellGeometry.PointInPolygon(center, c.Polygon));
            Assert.All(c.Polygon, p => Assert.True(p.DistanceTo(center) <= r * 1.081));
            Array.Reverse(scene);
            var reverse = Trace(cell,scene,gap,walls);
            Assert.True(CellGeometry.Centroid(c.Polygon).DistanceTo(CellGeometry.Centroid(reverse.Polygon)) < .001);
        }
    }

    [Theory]
    [InlineData(Corner.TopLeft)]
    [InlineData(Corner.TopRight)]
    [InlineData(Corner.BottomLeft)]
    [InlineData(Corner.BottomRight)]
    public void DragTransfersAtPointerArcAcrossAllDirections(Corner corner)
    {
        var frame = new SectorFrame(corner, 300, .22);
        var origin = frame.Origin(new WorkAreaRect(-1280, 20, 1280, 960));
        for (int degrees = 0; degrees <= 90; ++degrees)
        {
            double t = degrees * Math.PI / 180;
            var ray = new Vec2(Math.Cos(t),Math.Sin(t));
            foreach (double grab in new[] { -32, 0, 32 })
            {
                var gesture = new DragGesture(new(110,110), new(110+grab,110), 16, new(-8,-8));
                foreach (double distance in new[] { 299.99, 300, 300.01 })
                {
                    var mouse = frame.ToWorld(ray * distance, origin);
                    gesture.Move(frame.ToLocal(mouse,origin));
                    Assert.Equal(distance > 300, gesture.ShouldExport(frame));
                }
            }
        }
    }

    [Fact]
    public void NoRemovalWhenPressedInTargetUntilLeavingAndReturning()
    {
        var g = new DragGesture(new(10, 10), new(15, 15), 21);
        g.Move(new(14, 10));
        Assert.False(g.Remove);
        g.Move(new(45, 10));
        g.Move(new(8, 10));
        Assert.True(g.Remove);
        var click = new DragGesture(new(18, 13), new(18, 13), 21);
        click.Move(new(16, 12));
        Assert.False(click.Remove);
    }

    [Fact]
    public void ActiveClockExcludesSleepAndDealsWithReboot()
    {
        var now = DateTimeOffset.UtcNow;
        var uptime = TimeSpan.FromHours(9);
        var active = TimeSpan.FromHours(3);
        Assert.Equal(TimeSpan.FromHours(1), AwayClock.Elapsed(now, uptime, active, now.AddHours(-7),
            TimeSpan.FromHours(2).Ticks, now - uptime));
        Assert.Equal(active, AwayClock.Elapsed(now, uptime, active, now.AddDays(-2), 0, now.AddDays(-3)));
        Assert.Equal(TimeSpan.Zero, AwayClock.Elapsed(now, uptime, active, now.AddHours(2), 0, null));
    }

    [Theory]
    [InlineData(ForegroundKind.Desktop, true, true, true)]
    [InlineData(ForegroundKind.Desktop, true, false, false)]
    [InlineData(ForegroundKind.Desktop, false, true, false)]
    [InlineData(ForegroundKind.MaximizedExplorer, true, true, false)]
    [InlineData(ForegroundKind.Explorer, false, false, true)]
    [InlineData(ForegroundKind.Other, true, true, false)]
    public void ShellPolicy(ForegroundKind foreground, bool visible, bool hasExplorer, bool expected)
    {
        Assert.Equal(expected, ShellVisibility.Decide(foreground, visible, false, false, hasExplorer));
        Assert.Equal(visible && foreground != ForegroundKind.MaximizedExplorer, ShellVisibility.Decide(foreground, visible, false, true, hasExplorer));
        Assert.False(ShellVisibility.Decide(foreground, visible, true, false, hasExplorer));
    }

    [Fact]
    public void LockedDataNeverBecomesAnEmptyLibrary()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var repo = new BridgeRepository(dir.FullName);
            repo.SaveItems([new BridgeItem { Path = dir.FullName, Radius = 37 }]);
            using (File.Open(Path.Combine(dir.FullName,"items.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.ThrowsAny<IOException>(() => repo.LoadItems(out _));
            Assert.Single(repo.LoadItems(out _));
        }
        finally { dir.Delete(true); }
    }
}
