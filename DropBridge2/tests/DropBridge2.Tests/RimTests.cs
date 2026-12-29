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
    [Theory]
    [InlineData(Corner.TopLeft)]
    [InlineData(Corner.TopRight)]
    [InlineData(Corner.BottomLeft)]
    [InlineData(Corner.BottomRight)]
    public void RimWidensThenReleasesAndDoesNotMovePointerBoundary(Corner corner)
    {
        var frame = Frame with { Corner = corner };
        var origin = frame.Origin(new(8,8,300,300));
        var walls = WallBounds.Sector(origin,frame);
        var cluster = new SoftCell.Cluster();
        var unit = new Vec2(1,1).WithLength(1);
        const double r = 50;
        double lastWidth = 0;
        for (int step=0;step<=110;step++)
        {
            var center = frame.ToWorld(unit*(250 + step*.1),origin);
            cluster.Trace([new(center,r)],1.45,walls);
            var c = cluster[0];
            AssertTangents(c);
            Assert.All(c.Polygon, p => Assert.True(p.DistanceTo(origin)<=300.00001));
            if (step == 0) { Assert.Equal(2,c.Segments.Count); continue; }
            var rim = Assert.Single(c.Segments.Where(s=>s.Radius==300));
            Assert.Equal(origin.X,rim.ArcCenter.X,6);
            Assert.Equal(origin.Y,rim.ArcCenter.Y,6);
            var width = c.Start.DistanceTo(rim.To);
            Assert.True(width > lastWidth);
            lastWidth = width;
        }
        Assert.True(lastWidth > 45);
        var free = new Neighbour(frame.ToWorld(unit*235,origin),r);
        cluster.Trace([free],1.45,walls);
        Assert.All(cluster[0].Segments,s=>Assert.Equal(r,s.Radius));
        var rev = cluster[0].Revision;
        cluster.Trace([free],1.45,walls);
        Assert.Equal(rev,cluster[0].Revision);
        var gesture = new DragGesture(unit*198,unit*215,25);
        gesture.Move(unit*300);
        Assert.False(gesture.ShouldExport(frame));
        gesture.Move(unit*300.01);
        Assert.True(gesture.ShouldExport(frame));
    }

    [Theory]
    [InlineData(150,8)]
    [InlineData(150,75)]
    [InlineData(300,100)]
    [InlineData(600,14)]
    public void SlidingToStraightWallKeepsSmoothContour(double rf, double r)
    {
        var frame = Frame with { Rf = rf };
        var walls = WallBounds.Sector(Vec2.Zero,frame);
        var cluster = new SoftCell.Cluster();
        for (int k=0; k<=360; k++)
        {
            var t = Math.PI*k/720;
            var p = frame.ClampInto(new Vec2(Math.Cos(t),Math.Sin(t))*rf,r);
            Assert.True(frame.IsLegal(p,r,1e-6));
            cluster.Trace([new(p,r)],1.45,walls);
            var c = cluster[0];
            AssertTangents(c);
            Assert.Contains(c.Segments,s=>s.Radius == rf);
            Assert.True(CellGeometry.PointInPolygon(p,c.Polygon));
            Assert.True(c.Polygon.All(v=>v.X>=-1e-5 && v.Y>=-1e-5 && v.Length<=rf+1e-5));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1.45)]
    [InlineData(4)]
    public void NeighborsKeepMatchingSeamsAgainstRim(double gap)
    {
        var walls = WallBounds.Sector(Vec2.Zero,Frame);
        var cluster = new SoftCell.Cluster();
        var scene = new Neighbour[5];
        double[] sizes = [54,22,43,32,60];
        for (int step=0;step<720;step++)
        {
            for (int j=0;j<scene.Length;j++)
            {
                double angle = .1 + j*.25 + .28*Math.Sin(step*.01);
                double distance = 300 - sizes[j]*(.85 + .16*Math.Sin(step*.06 + j));
                Vec2 p = Frame.ClampInto(new Vec2(Math.Cos(angle),Math.Sin(angle))*distance,sizes[j]);
                scene[j] = new(p,sizes[j]);
            }
            cluster.Trace(scene,gap,walls);
            AssertPaired(cluster,scene,gap);
            for (int j=0;j<scene.Length;j++)
            {
                var c = cluster[j];
                Assert.True(CellGeometry.PointInPolygon(scene[j].Center,c.Polygon));
                Assert.True(c.Polygon.All(p=>p.Length <= 300.0001), $"step {step} item {j}");
            }
        }
    }

    [Fact]
    public void CrowdedRimRemainsInsideSectorFromEveryCorner()
    {
        var rng = new Random(270);
        var cluster = new SoftCell.Cluster();
        for (int k = 0; k < 400; k++)
        {
            var frame = Frame with { Corner = (Corner)(k % 4), Rf = rng.Next(150,601) };
            var origin = frame.Origin(new(8,8,frame.Rf,frame.Rf));
            var walls = WallBounds.Sector(origin,frame);
            var items = Enumerable.Range(0, 6).Select(_ => {
                double radius = rng.Next(8,Math.Min(101,(int)(frame.Rf/4)));
                double angle = rng.NextDouble() * Math.PI / 2;
                var p = frame.ClampInto(new Vec2(Math.Cos(angle),Math.Sin(angle))*frame.Rf, radius);
                return Bubble(p.X,p.Y,radius);
            }).ToList();
            SettleEngine.Settle(items,frame,new(),TimeSpan.Zero);
            var scene = items.Select(i=>new Neighbour(frame.ToWorld(Pose.Of(i).Center,origin),i.Radius)).ToArray();
            double gap = k % 5;
            cluster.Trace(scene,gap,walls);
            AssertPaired(cluster,scene,gap);
            for (int j = 0; j < scene.Length; j++)
            {
                var contour = cluster[j];
                Assert.True(CellGeometry.PointInPolygon(scene[j].Center,contour.Polygon));
                Assert.True(contour.Polygon.All(p => p.DistanceTo(origin) <= frame.Rf + .001 &&
                    p.DistanceTo(scene[j].Center) <= scene[j].Radius*1.081), $"frame {k} item {j}");
            }
        }
    }
}
