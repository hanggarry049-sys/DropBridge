using System.Text.Json;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;
using DropBridge2.Core.Services;

namespace DropBridge2.Tests;

public class BubbleSizingTests
{
    private static readonly SectorFrame Frame = new(Corner.TopLeft, 390, .22);
    private static BridgeItem[] Bubbles() =>
    [
        new() { Radius = 14, X = 50, Y = 50 },
        new() { Radius = 32.5, X = 60, Y = 160 },
        new() { Radius = 60, X = 154, Y = 60 }
    ];

    [Theory]
    [InlineData(7, 25, 39.5, 53)]
    [InlineData(-10, 18, 22.5, 43)]
    [InlineData(0, 18, 32.5, 53)]
    [InlineData(100, 53, 53, 53)]
    [InlineData(-100, 18, 18, 18)]
    public void PreviewMatchesOneTimeApplyAndRestart(int amount, double a, double b, double c)
    {
        var items = Bubbles();
        var settings = new AppSettings { BubbleRadiusMin = 18, BubbleRadiusMax = 53 };
        var preview = new SettingsPreviewScene(items);
        var first = preview.Calculate(settings,Frame,false,0,amount);
        var second = preview.Calculate(settings,Frame,false,0,amount);
        Assert.Equal(first.Select(Pose.Of),second.Select(Pose.Of));
        Assert.Equal(new[] { a,b,c }, first.Select(i=>i.Radius));
        Assert.Equal(32.5, items[1].Radius);
        var service = new BridgeService(new(),Frame);
        service.ReplaceAll(items);
        service.UpdateSettings(settings, amount);
        service.ArrangeAfterSettings();
        Assert.Equal(first.Select(Pose.Of),service.Items.Select(Pose.Of));
        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        restored.Normalize();
        service.UpdateSettings(restored);
        Assert.Equal(new[] { a,b,c }, service.Items.Select(i=>i.Radius));
        Assert.Equal(35.5, restored.NewBubbleRadius);
    }

    [Fact]
    public void DeltaStopsWhenEveryRadiusIsAtTheLimit()
    {
        var settings = new AppSettings();
        Assert.Equal((0,0), BubbleSizing.DeltaLimits([],settings));
        Assert.Equal((-46,46), BubbleSizing.DeltaLimits(Bubbles(),settings));
        Assert.Equal((0,46), BubbleSizing.DeltaLimits([new() {Radius=10}],settings));
        Assert.Equal((-46,0), BubbleSizing.DeltaLimits([new() {Radius=60}],settings));
        Assert.Equal((-19,28), BubbleSizing.DeltaLimits([new() {Radius=32.5}],settings));
    }

    [Fact]
    public void ExampleBubblesAreUnaffectedByCurrentBubbleDelta()
    {
        var preview = new SettingsPreviewScene(Bubbles());
        var normal = preview.Calculate(new(),Frame,true,0);
        var changed = preview.Calculate(new(),Frame,true,0,17);
        Assert.Equal(normal.Select(Pose.Of),changed.Select(Pose.Of));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    public void EnlargingCornerZoneDoesNotDeleteExistingBubbles(int min)
    {
        var service = new BridgeService(new(),Frame);
        service.ReplaceAll([new() { Radius=14, X=12, Y=12 },new() {Radius=22,X=44,Y=22}]);
        var settings = new AppSettings { BubbleRadiusMin=min };
        service.UpdateSettings(settings,-12);
        var arranged = service.ArrangeAfterSettings();
        Assert.Empty(arranged.Removed);
        Assert.Equal(2, service.Items.Count);
        var zone = CornerZone.For(settings,Frame.WallPress);
        Assert.All(service.Items,i=>Assert.False(zone.Contains(Pose.Of(i).Center)));
        Assert.Empty(service.Settle(TimeSpan.Zero).Removed);
        Assert.NotEmpty(service.Settle(TimeSpan.FromHours(10)).Removed);
    }
}
