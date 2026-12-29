using DropBridge2.Core.Geometry;
using DropBridge2.Core.Interaction;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;
using DropBridge2.Core.Services;

namespace DropBridge2.Tests;

public class CornerRemovalTests
{
    private static readonly SectorFrame Frame = new(Corner.TopLeft, 300, .22);
    private static BridgeItem Ball(double x, double y, double r = 14) => new() { X = x, Y = y, Radius = r };

    [Theory]
    [InlineData(Corner.TopLeft)]
    [InlineData(Corner.TopRight)]
    [InlineData(Corner.BottomLeft)]
    [InlineData(Corner.BottomRight)]
    public void VisibleCornerAndCenterUseIdenticalBoundary(Corner corner)
    {
        var frame = Frame with { Corner = corner };
        var settings = new AppSettings();
        var zone = CornerZone.For(settings, frame.WallPress);
        var vertex = frame.Origin(new WorkAreaRect(-1450,40,1200,900));
        var origin = frame.ToWorld(new Vec2(CornerZone.Inset,CornerZone.Inset),vertex);
        var nearest = frame.ClampInto(Vec2.Zero,settings.BubbleRadiusMin);
        var screen = frame.ToWorld(nearest,origin);
        Assert.True(zone.Contains(nearest));
        Assert.Equal(zone.Radius,screen.DistanceTo(vertex),6);
        Assert.False(zone.Contains(nearest + new Vec2(.001,0)));
        var g = new DragGesture(new(110,105), new(100,100),zone.Radius,zone.Origin);
        g.Move(nearest + g.Grab + new Vec2(.001,0));
        Assert.False(g.Remove);
        g.Move(nearest + g.Grab);
        Assert.True(g.Remove);
    }

    [Fact]
    public void MinimumSizeSurvivesLongAgingAndCanGrowOutsideZone()
    {
        var service = new BridgeService(new AppSettings { ReturnRate = 0 },Frame);
        var item = Ball(160,150,14.1);
        service.ReplaceAll([item]);
        var outcome = service.Settle(TimeSpan.FromDays(100));
        Assert.Empty(outcome.Removed);
        Assert.Equal(14,Assert.Single(service.Items).Radius);
        service.UpdateSettings(service.Settings.Clone());
        Assert.Equal(14,item.Radius);
        Assert.True(service.GrowOnOpen(item));
        Assert.Equal(17,item.Radius);
    }

    [Fact]
    public void PositionAloneDecidesRemovalAfterLayout()
    {
        var settings = new AppSettings { KillRadiusScale = 3 };
        var zone = CornerZone.For(settings,Frame.WallPress);
        var big = Ball(15,15,18);
        var small = Ball(100,90);
        var items = new List<BridgeItem> { big,small };
        var result = SettleEngine.Settle(items, Frame, settings,TimeSpan.Zero);
        Assert.Same(big,Assert.Single(result.Removed));
        Assert.True(zone.Contains(Pose.Of(big).Center));
        Assert.Same(small,Assert.Single(items));
    }

    [Fact]
    public void DragUsesVisibleCenterNotStoredAnchor()
    {
        var service = new BridgeService(new(),Frame);
        var held = Ball(11,11,14.05);
        var other = Ball(140,120);
        service.ReplaceAll([held,other]);
        var drag = new ContactPreview(service.Items,held,Frame,Pose.Of);
        drag.Move(new(105,80));
        var boost = new ShakeBoost();
        for (int i=0; i<=8; i++)
            boost.Sample(new(105+i%2*28,80),i*120,Frame,service.Settings,false);
        drag = boost.AdvanceDrag(service,drag,held,new(105,80));
        Assert.Equal(14,held.Radius);
        Assert.True(CornerZone.For(service.Settings,.22).Contains(Pose.Of(held).Center));
        Assert.False(CornerZone.For(service.Settings,.22).Contains(drag.At(held).Center));
        Assert.Contains(held,service.Items);
        service.FinishDrag(drag,held,new(120,90));
        Assert.Contains(held,service.Items);
    }

    [Fact]
    public void ShakingOnlyClearsTheMinimumBubbleThatArrivesAtTheCorner()
    {
        var service = new BridgeService(new(),Frame);
        var held = Ball(160,120,40);
        var near = Ball(14,20,14.2);
        var far = Ball(25,195,14.2);
        service.ReplaceAll([held,near,far]);
        var zone = CornerZone.For(service.Settings,Frame.WallPress);
        var drag = new ContactPreview(service.Items,held,Frame,Pose.Of);
        var boost = new ShakeBoost();
        bool bothSmall = false;
        for (int k=0; k<=40; k++)
        {
            var point = new Vec2(160+k%2*28,120);
            boost.Sample(point,k*140,Frame,service.Settings,false);
            drag = boost.AdvanceDrag(service,drag,held,point);
            drag.Move(point);
            Assert.Contains(far,service.Items);
            Assert.False(zone.Contains(drag.At(far).Center));
            if (!service.Items.Contains(near)) break;
            Assert.False(zone.Contains(drag.At(near).Center));
            bothSmall |= near.Radius == 14 && far.Radius == 14;
        }
        Assert.True(bothSmall);
        Assert.DoesNotContain(near,service.Items);
        Assert.True(zone.Contains(Pose.Of(near).Center));
    }

    [Fact]
    public void HeldBubblesOldPositionDoesNotReserveTheCorner()
    {
        var service = new BridgeService(new(),Frame);
        var held = Ball(11,11,14.05);
        var next = Ball(12,45);
        service.ReplaceAll([held,next]);
        var drag = new ContactPreview(service.Items,held,Frame,Pose.Of);
        var boost = new ShakeBoost();
        for (int k=0; k<80 && service.Items.Contains(next); k++)
        {
            var point = new Vec2(135+k%2*28,120);
            boost.Sample(point,k*140,Frame,service.Settings,false);
            drag = boost.AdvanceDrag(service,drag,held,point);
            drag.Move(point);
        }
        Assert.Same(held,Assert.Single(service.Items));
        Assert.False(CornerZone.For(service.Settings,Frame.WallPress).Contains(drag.At(held).Center));
    }

    [Fact]
    public void ReplayRetainsSmallBubbleUntilCenterReachesTheCorner()
    {
        var item = Ball(94,92);
        var items = new List<BridgeItem> { item };
        var outcome = BubbleFlow.Advance(items,Frame,new(),TimeSpan.FromHours(32));
        Assert.Same(item,Assert.Single(outcome.Removed));
        Assert.Empty(items);
        var motion = new MotionPlan(outcome,480);
        var zone = CornerZone.For(new(),.22);
        Assert.Contains(item,motion.VisibleItems(items,0));
        for (int k=0;k<=100;k++)
        {
            double t = motion.DurationMs*k/100;
            Assert.Equal(!zone.Contains(motion.At(item,t).Center),motion.VisibleItems(items,t).Contains(item));
        }
        Assert.True(zone.Contains(Pose.Of(item).Center));
    }

    [Fact]
    public void SeveralMinimumBubblesCanReachCornerOneAtATime()
    {
        var settings = new AppSettings();
        var items = new List<BridgeItem> { Ball(12,50),Ball(50,12),Ball(76,76) };
        var zone = CornerZone.For(settings,.22);
        for (int step=0;step<300 && items.Count>0;step++)
        {
            var result = BubbleFlow.Advance(items,Frame,settings,TimeSpan.FromMinutes(30));
            Assert.All(result.Removed,item=>Assert.True(zone.Contains(Pose.Of(item).Center)));
            Assert.All(items,item=>Assert.False(zone.Contains(Pose.Of(item).Center)));
        }
        Assert.True(items.Count==0,string.Join(", ",items.Select(i=>Pose.Of(i).Center)));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(16)]
    [InlineData(24)]
    public void PackedMinimumSizesEventuallyClearThroughTheZone(int count)
    {
        var settings = new AppSettings();
        var zone = CornerZone.For(settings,.22);
        var items = Enumerable.Range(0,count).Select(i => Ball(40 + i%5 * 23,44 + i/5 * 23)).ToList();
        for (int i=0; i<360 && items.Count>0; i++)
        {
            var result = BubbleFlow.Advance(items,Frame,settings,TimeSpan.FromHours(1));
            Assert.All(result.Removed,item=>Assert.True(zone.Contains(Pose.Of(item).Center)));
            Assert.All(items,item=>Assert.False(zone.Contains(Pose.Of(item).Center)));
        }
        Assert.True(items.Count==0,string.Join(", ",items.Take(5).Select(i=>Pose.Of(i).Center)));
    }
}
