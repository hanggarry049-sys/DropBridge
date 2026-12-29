using DropBridge2.Core.Geometry;
using DropBridge2.Core.Interaction;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;
using DropBridge2.Core.Services;

namespace DropBridge2.Tests;

public class DragPolishTests
{
    private static readonly SectorFrame Frame = new(Corner.TopLeft, 300, .22);
    private static BridgeItem Ball(double x, double y, double r) => new() { X = x, Y = y, Radius = r };

    [Theory]
    [InlineData(11)]
    [InlineData(16)]
    [InlineData(24)]
    public void DenseDragLimitsEachStepAndNoLongerCreepsWhenStill(int n)
    {
        int[] sizes = [56,38,23,35,29,48,32,44,19,30,24];
        var frame = Frame with { Rf = n == 11 ? 300 : 400 };
        var items = Enumerable.Range(0,n).Select(i => new BridgeItem { Radius = n == 11 ? sizes[i] : 28 + i%5 }).ToList();
        SettleEngine.TidyAll(items, frame, new AppSettings());
        var held = items[n == 11 ? 5 : 0];
        var start = items.Select(Pose.Of).ToArray();
        var preview = new ContactPreview(items, held, frame, Pose.Of);
        Vec2 prior = new(201,112);
        preview.Move(prior);
        for (int step = 1; step <= 360; step++)
        {
            double t = step * Math.Tau / 360;
            Vec2 p = new(121 + 80 * Math.Cos(t),112 + 69 * Math.Sin(t * 2));
            var prev = items.Select(preview.At).ToArray();
            preview.Move(p);
            for (int i = 0; i < n; i++)
            {
                var pose = preview.At(items[i]);
                Assert.True(frame.IsLegal(pose.Center, pose.Radius));
                Assert.True(pose.Center.DistanceTo(prev[i].Center) <= 2.41 * p.DistanceTo(prior) + .001);
            }
            var last = items.Select(preview.At).ToArray();
            preview.Move(p);
            Assert.Equal(last,items.Select(preview.At));
            prior = p;
        }
        Assert.Equal(start, items.Select(Pose.Of));
    }

    [Fact]
    public void SlidingBeforeContactKeepsNeighborInsideWall()
    {
        var held = Ball(180, 80, 35);
        var neighbor = Ball(152, 19.5, 25);
        var drag = new ContactPreview([held, neighbor], held, Frame, Pose.Of);
        drag.Move(new(179, 79));
        var pose = drag.At(neighbor);
        Assert.True(Frame.IsLegal(pose.Center, pose.Radius, .001), pose.Center.ToString());
    }

    [Theory]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(48)]
    public void CornerHeadOnDoesNotCollapseOrPassThrough(int radius)
    {
        var big = Ball(130,130,48);
        var corner = Ball(radius * .78,radius * .78,radius);
        var drag = new ContactPreview([big,corner],big,Frame,Pose.Of);
        for (int i = 130; i >= 37; i--)
        {
            drag.Move(new(i,i));
            var d = drag.At(big).Center.DistanceTo(drag.At(corner).Center);
            Assert.True(d >= .60 * (48 + radius));
        }
        Assert.True(drag.At(corner).Center.X > corner.X + 5 || drag.At(corner).Center.Y > corner.Y + 5);
    }

    [Fact]
    public void LastPointerIsCommittedAndReplayStartsFromLastDrawnFrame()
    {
        var held = Ball(180,100,35);
        var other = Ball(100,100,25);
        var service = new BridgeService(new(),Frame);
        service.ReplaceAll([held,other]);
        var drag = new ContactPreview(service.Items,held,Frame,Pose.Of);
        drag.Move(new(106,100));
        var shown = service.Items.Select(drag.At).ToArray();
        var result = service.FinishDrag(drag,held,new(149,100));
        var motion = new MotionPlan(result,480,release:true);
        var end = service.Items.Select(Pose.Of).ToArray();
        Assert.Equal(new Vec2(149,100),end[0].Center);
        Assert.True(end[1].Center.X > shown[1].Center.X);
        Assert.True(result.MaxOverlap < .3);
        Assert.Equal(shown,service.Items.Select(i => motion.At(i,0)));
        Assert.InRange(motion.DurationMs,90,380);
        for (int k=0;k<2;k++)
            Assert.True(motion.At(service.Items[k],motion.DurationMs).Center.DistanceTo(end[k].Center) < .00001);
        Assert.Equal(end, service.Items.Select(Pose.Of));
    }

    [Fact]
    public void InterruptedAnimationPreservesVisibleRadiusAndCancelDoesNotCommit()
    {
        var held = Ball(180,100,45);
        var original = Pose.Of(held);
        var drag = new ContactPreview([held],held,Frame,_ => new Pose(new(135,100),32));
        drag.Move(new(150,100));
        Assert.Equal(32,drag.At(held).Radius);
        var motion = new MotionPlan(MotionPlan.FromDisplay([held],drag.At),480,true);
        Assert.Equal(drag.At(held),motion.At(held,0));
        Assert.Equal(original, motion.At(held,motion.DurationMs));
        Assert.Equal(original,Pose.Of(held));
    }

    [Fact]
    public void OnlyCrossingArcExportsOutsideRemovalZone()
    {
        var g = new DragGesture(new(240,35),new(211,45),20);
        g.Move(new(240,60));
        Assert.False(g.ShouldExport(Frame));
        g.Move(new Vec2(1,1).WithLength(300));
        Assert.False(g.ShouldExport(Frame));
        g.Move(new Vec2(1,1).WithLength(300.01));
        Assert.True(g.ShouldExport(Frame));
        g.Move(new(5,6));
        Assert.False(g.Remove);
        g.Move(new(34,5));
        Assert.True(g.Remove);
        Assert.False(g.ShouldExport(Frame));
    }

    [Fact]
    public void LegacyInteractionAndExperimentFlagsAreIgnored()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
            """{"ArcDrop":2,"ShowFanWhileDragging":false,"ShowMaximized":true,"HoverDelayMs":3000,"TimeWarp":500,"NaturalFlow":false,"ReturnRate":400,"BubbleOpacity":53}""")!;
        settings.Normalize();
        Assert.Equal(53, settings.BubbleOpacity);
        Assert.Equal(1, settings.TimeWarp);
        Assert.True(settings.NaturalFlow);
        Assert.Equal(8, settings.ReturnRate);
        Assert.False(ShellVisibility.Decide(ForegroundKind.MaximizedExplorer, true, false, true, true, true));
        var json = System.Text.Json.JsonSerializer.Serialize(settings);
        foreach (var field in new[] { "ArcDrop", "ShowFanWhileDragging", "ShowMaximized", "HoverDelayMs", "TimeWarp" })
            Assert.DoesNotContain(field, json);
    }
}
