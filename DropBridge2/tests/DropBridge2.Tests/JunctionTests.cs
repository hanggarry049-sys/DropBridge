using DropBridge2.Core.Geometry;
using DropBridge2.Core.Rendering;

namespace DropBridge2.Tests;

public partial class FlowTests
{
    private static Neighbour[] ThreeBubbles(double a, double b, double c)
    {
        double d = .8*(b+c), e = .8*(a+b), f = .8*(a+c);
        double x = (e*e+d*d-f*f)/(2*d), y = Math.Sqrt(e*e-x*x);
        return [new(new(150+x,200-y),a),new(new(150,200),b),new(new(150+d,200),c)];
    }

    [Theory]
    [InlineData(54,45,34,1.45)]
    [InlineData(62,39,29,.55)]
    [InlineData(62,39,29,0)]
    [InlineData(38,38,38,0)]
    public void JunctionStartsFlatAndHasContinuousCenter(double a,double b,double c,double gap)
    {
        var scene = ThreeBubbles(a,b,c);
        var cells = new SoftCell.Cluster();
        cells.Trace(scene,gap,new(0,0,400,400));
        AssertPaired(cells,scene,gap);
        for (int i=0;i<3;i++)
        {
            var path = cells[i].Segments;
            int start = path.FindIndex(s=>s.Peer>=0);
            if (path[(start+3)%path.Count].Peer<0) start = path.FindLastIndex(s=>s.Peer>=0);
            var p = path[start];
            var u = path[(start+1)%path.Count];
            var v = path[(start+2)%path.Count];
            Assert.True(u.IsCurve && v.IsCurve && path[(start+3)%path.Count].Peer>=0);
            Assert.True((u.Control1-p.To).WithLength(1).DistanceTo((u.Control2-p.To).WithLength(1)) < 1e-6, $"first {i}");
            Assert.True((v.Control2-v.To).WithLength(1).DistanceTo((v.Control1-v.To).WithLength(1)) < 1e-6, $"last {i}");
            Assert.True((u.To-u.Control2).DistanceTo(v.Control1-u.To) < 1e-6);
            Assert.True((u.Control1 - u.Control2*2 + u.To).DistanceTo(u.To - v.Control1*2 + v.Control2) < 1e-6);
        }
    }

    [Fact]
    public void OpeningAndClosingThirdContactKeepsBothSidesAligned()
    {
        var scene = ThreeBubbles(54,45,34);
        var cells = new SoftCell.Cluster();
        var start = scene[0];
        for (int step=0;step<=240;step++)
        {
            scene[0] = start with { Center = start.Center - new Vec2(0,step*.2) };
            cells.Trace(scene,.55,new(0,0,400,400));
            AssertPaired(cells,scene,.55);
            for (int i=0;i<3;i++)
            {
                Assert.True(CellGeometry.PointInPolygon(scene[i].Center,cells[i].Polygon));
                Assert.True(cells[i].Polygon.All(p=>p.DistanceTo(scene[i].Center) <= 1.081*scene[i].Radius));
            }
        }
    }
}
