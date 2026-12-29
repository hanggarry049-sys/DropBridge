using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;

namespace DropBridge2.Tests;

public class SettingsPreviewTests
{
    private static readonly SectorFrame Frame = new(Corner.BottomRight, 390, .22);

    [Fact]
    public void RepeatedSeeksStartFromSnapshotAndNeverChangeLibrary()
    {
        var settings = new AppSettings { TimeWarp = 500 };
        var item = new BridgeItem { DisplayName = "图片", Path = @"D:\Pictures", X = 150, Y = 70, Radius = 37 };
        var scene = new SettingsPreviewScene([item]);
        var later = scene.Calculate(settings, Frame, false, 12).Single();
        Assert.NotSame(item, later);
        Assert.Equal(item.Path, later.Path);
        Assert.Equal(37 - 12 * settings.ShrinkPerHour, later.Radius, 7);
        Assert.Equal(500, settings.TimeWarp);
        Assert.Equal(37, item.Radius);
        Assert.Equal(150, item.X);
        item.Radius = 41;
        var still = settings.Clone();
        still.ReturnRate = 0;
        var minimum = scene.Calculate(still, Frame, false, 60).Single();
        Assert.Equal(14, minimum.Radius, 7);
        Assert.False(CornerZone.For(settings, Frame.WallPress).Contains(Pose.Of(minimum).Center));
        Assert.Empty(scene.Calculate(settings, Frame, false, 75));
        Assert.Equal(37, scene.Calculate(settings, Frame, false, 0).Single().Radius);
        Assert.Equal(Pose.Of(later), Pose.Of(scene.Calculate(settings, Frame, false, 12).Single()));
    }

    [Fact]
    public void EmptyLibraryUsesExamplesWithCurrentSizeAndOpenGrowth()
    {
        var scene = new SettingsPreviewScene([]);
        var settings = new AppSettings { InitialRadiusRatio = .3, GrowPerOpen = 1, MaxItems = 8 };
        var demo = scene.Calculate(settings, Frame, false, 0);
        Assert.Equal(8, demo.Count);
        Assert.Equal(settings.NewBubbleRadius, demo[0].Radius, 8);
        Assert.Equal(settings.NewBubbleRadius + 4, demo[1].Radius, 8);
        Assert.All(demo, item => Assert.Empty(item.Path));
        settings.PauseAging = true;
        settings.ReturnRate = 0;
        var later = scene.Calculate(settings, Frame, true, 60);
        Assert.Equal(demo.Select(i => i.Radius), later.Select(i => i.Radius));
    }

    [Fact]
    public void CurrentItemsMatchAppliedRadiusLimitsAndIgnoreLowerAdmissionCap()
    {
        var items = Enumerable.Range(0, 10).Select(i => new BridgeItem
            { Radius = i == 0 ? 70 : 16, X = i * 25, Y = i * 20 }).ToList();
        var scene = new SettingsPreviewScene(items);
        var settings = new AppSettings { MaxItems = 8, BubbleRadiusMin = 20, BubbleRadiusMax = 48 };
        var shown = scene.Calculate(settings, Frame, false, 0);
        Assert.Equal(10, shown.Count);
        Assert.Equal(48, shown[0].Radius);
        Assert.Equal(20, shown[1].Radius);
        Assert.Equal(70, items[0].Radius);
        Assert.Equal(8, scene.Calculate(settings, Frame, true, 0).Count);
    }

    [Theory]
    [InlineData(Corner.TopLeft, 150, 8, 100, 0)]
    [InlineData(Corner.TopRight, 470, 24, 32, .5)]
    [InlineData(Corner.BottomRight, 600, 14, 60, .22)]
    [InlineData(Corner.BottomLeft, 280, 18, 50, .2)]
    [InlineData(Corner.BottomRight, 360, 14, 60, .22)]
    public void PreviewPositionsRemainFinite(Corner corner, double radius, double min, double max, double press)
    {
        var settings = new AppSettings { BubbleRadiusMax = max, BubbleRadiusMin = min, WallPress = press };
        var scene = new SettingsPreviewScene([]);
        var frame = new SectorFrame(corner, radius, press);
        var demo = scene.Calculate(settings, frame, true, 3);
        Assert.NotEmpty(demo);
        foreach (var item in demo)
        {
            var p = Pose.Of(item);
            Assert.True(double.IsFinite(p.Center.Length));
            Assert.InRange(p.Radius, min, max);
        }
    }
}
