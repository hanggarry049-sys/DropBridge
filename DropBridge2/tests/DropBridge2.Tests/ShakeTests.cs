using DropBridge2.Core.Geometry;
using DropBridge2.Core.Interaction;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;
using DropBridge2.Core.Services;

namespace DropBridge2.Tests;

public sealed class ShakeTests
{
    private static readonly SectorFrame Frame = new(Corner.TopLeft, 300, .22);
    private static BridgeItem Ball(int x, int y, double radius) => new() { X = x, Y = y, Radius = radius };

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(90)]
    [InlineData(135)]
    public void SmallShakesAreContinuousAtAnyAngle(int degrees)
    {
        var detector = new ShakeGesture();
        var settings = new AppSettings();
        double angle = degrees * Math.PI / 180;
        int first = 0, second = 0;
        for (int i = 0; i <= 200; i++)
        {
            var p = new Vec2(120,120) + new Vec2(Math.Cos(angle), Math.Sin(angle)) * (12 * Math.Cos(i * Math.PI / 10));
            int delta = detector.Sample(p, i * 16, Frame, settings, false);
            if (i <= 100) first += delta;
            else second += delta;
        }
        Assert.InRange(first, 950, 1400);
        Assert.InRange(second, 1450, 1650);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    public void FirstHalfStrokeCanStartAtTheMidpoint(int period)
    {
        var detector = new ShakeGesture();
        var settings = new AppSettings();
        int active = 0;
        for (int ms=0; ms<=2000; ms+=period)
        {
            var point = new Vec2(120 + 11 * Math.Sin(ms * Math.PI / 160), 115);
            active += detector.Sample(point, ms, Frame, settings, false);
        }
        Assert.InRange(active, 1250, 1650);
    }

    [Theory]
    [InlineData(10, 120, false, true, false)]
    [InlineData(68, 400, false, true, false)]
    [InlineData(68, 120, true, true, false)]
    [InlineData(68, 120, false, false, false)]
    [InlineData(68, 120, false, true, true)]
    [InlineData(250, 120, false, true, false)]
    public void IgnoresJitterSlowDisabledPausedRemovalOrOutside(int amount, int interval, bool pause, bool enabled, bool removal)
    {
        var detector = new ShakeGesture();
        var settings = new AppSettings { PauseAging = pause, ShakeToAge = enabled };
        for (int i = 0; i < 22; i++)
            Assert.Equal(0, detector.Sample(new(110 + i%2 * amount,100), i * interval, Frame, settings, removal));
    }

    [Fact]
    public void FastLongArcDoesNotAge()
    {
        var detector = new ShakeGesture();
        for (int i = 0; i <= 100; i++)
        {
            double a = i * Math.PI / 200;
            Assert.Equal(0,detector.Sample(new(280*Math.Cos(a),280*Math.Sin(a)), i*7, Frame, new(), false));
        }
    }

    [Fact]
    public void OneDragCanPauseAndResumeWithoutChargingTheGap()
    {
        var settings = new AppSettings { TimeWarp = 500, OfflineShrinkFactor = 0 };
        var service = new BridgeService(settings, Frame);
        var held = Ball(180, 80, 42);
        var passive = Ball(60, 160, 35);
        service.ReplaceAll([held,passive]);
        var boost = new ShakeBoost();
        var layout = new ContactPreview(service.Items, held, Frame, Pose.Of);
        for (int run = 0; run < 2; run++)
        {
            int start = run * 20000;
            for (int i = 0; i < 13; i++)
            {
                var p = new Vec2(180 + 22 * (i%2), 80);
                boost.Sample(p, start + i * 100, Frame, settings, false);
                bool advanced = boost.Advance(service);
                Assert.Equal(i >= 3, advanced);
                if (advanced) layout = layout.FollowFlow(service.Items);
                layout.Move(p);
                Assert.Equal(held.Radius, layout.At(held).Radius);
                Assert.Equal(passive.Radius, layout.At(passive).Radius);
            }
            double hours = (run + 1) * ShakeBoost.HoursPerSecond;
            Assert.Equal(42 - hours * settings.ShrinkPerHour, held.Radius, 7);
            Assert.Equal(35 - hours * settings.ShrinkPerHour, passive.Radius, 7);
            Assert.True(Pose.Of(passive).Center.Length < new Vec2(60,160).Length);
            boost.Animate(start + 1200, true);
            Assert.True(boost.Vibrating);
            boost.Sample(new(180,80), start + 1800, Frame, settings, false);
            Assert.False(boost.Advance(service));
            boost.Animate(start + 1800, true);
            Assert.False(boost.Vibrating);
        }
        double expected = held.Radius;
        service.FinishDrag(layout,held,new(164,102));
        Assert.Equal(expected,held.Radius);
        Assert.Equal(500,settings.TimeWarp);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SmallBubblesOutsideCornerSurviveShaking(bool expireHeld)
    {
        var settings = new AppSettings();
        var service = new BridgeService(settings, Frame);
        var held = Ball(200, 115, expireHeld ? 14.1 : 40);
        var other = Ball(50, 115, expireHeld ? 40 : 14.1);
        service.ReplaceAll([held,other]);
        var boost = new ShakeBoost();
        var layout = new ContactPreview(service.Items, held, Frame, Pose.Of);
        for (int i = 0; i <= 8; ++i)
            boost.Sample(new(180 + 24 * (i%2),100), i * 140, Frame, settings, false);
        Assert.True(boost.Advance(service));
        Assert.Equal(2, service.Items.Count);
        Assert.Equal(settings.BubbleRadiusMin, (expireHeld ? held : other).Radius);
        var survivor = expireHeld ? other : held;
        layout = layout.FollowFlow(service.Items);
        layout.Move(new(160,60));
        Assert.Equal(survivor.Radius,layout.At(survivor).Radius);
        Assert.True(survivor.Radius < 40);
        Assert.False(boost.Advance(service));
    }

    [Fact]
    public void LiveFlowMatchesOrdinaryAgingIncludingCornerRemoval()
    {
        BridgeItem[] Setup() => [Ball(145,110,40), Ball(120,60,25), Ball(11,11,14.1)];
        var service = new BridgeService(new(),Frame);
        service.ReplaceAll(Setup());
        var expected = Setup().ToList();
        var boost = new ShakeBoost();
        for (int k = 0; k < 13; k++)
            boost.Sample(new(110 + k%2 * 28,100), k * 100, Frame, service.Settings, false);
        Assert.True(boost.Advance(service));
        BubbleFlow.Advance(expected,Frame,new AppSettings(),TimeSpan.FromHours(ShakeBoost.HoursPerSecond));
        Assert.Equal(expected.Count, service.Items.Count);
        for (int i=0; i<expected.Count; ++i)
        {
            Assert.Equal(expected[i].Radius, service.Items[i].Radius, 8);
            Assert.True(Pose.Of(expected[i]).Center.DistanceTo(Pose.Of(service.Items[i]).Center) < .001);
        }
    }
}
