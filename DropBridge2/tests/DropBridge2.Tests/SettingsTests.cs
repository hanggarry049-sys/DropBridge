using DropBridge2.Core.Model;

namespace DropBridge2.Tests;

/// <summary>§8.1 默认值与区间夹紧。</summary>
public class SettingsTests
{
    [Theory]
    [InlineData(-6, 0)]
    [InlineData(116, 100)]
    public void NormalizeValidatesBubbleAppearance(int opacity, int expected)
    {
        var settings = new AppSettings { BubbleColor = 0xFFFFFFF, BubbleOpacity = opacity,
            Style = (BubbleStyle)30, LabelColor = (LabelTone)(-5) };
        settings.Normalize();
        Assert.Equal(AppSettings.DefaultBubbleColor, settings.BubbleColor);
        Assert.Equal(expected, settings.BubbleOpacity);
        Assert.Equal(BubbleStyle.Solid, settings.Style);
        Assert.Equal(LabelTone.Auto, settings.LabelColor);
    }

    [Fact]
    public void Defaults_MatchSpec()
    {
        var s = new AppSettings();
        Assert.Equal(Corner.TopLeft, s.Corner);
        Assert.Equal(14, s.BubbleRadiusMin);
        Assert.Equal(60, s.BubbleRadiusMax);
        Assert.Equal(3, s.GrowPerOpen);
        Assert.Equal(5, s.LifetimeDays);
        Assert.Equal(1.0, s.OfflineShrinkFactor);    // v1.7：默认全额，关机折算由 UI 按开机时刻处理
        Assert.Equal(0.375, s.FanRadiusRatio);
        Assert.Equal(0.22, s.WallPress);
        Assert.Equal(8, s.ReturnRate);               // 旧版下沉是 12，这里取更慢一档
        Assert.Equal(32, s.GravityZeroRadius);
        Assert.Equal(1.3, s.GravityWeightMax);
        Assert.Equal(-1.0, s.GravityWeightMin);
        Assert.Equal(480, s.SettleMs);
        Assert.Equal(16, s.MaxItems);
        Assert.True(s.FollowExplorerScreen);
        Assert.False(s.PauseAging);
        Assert.False(s.AutoStart);
    }

    [Fact]
    public void Normalize_ClampsRadiusRange()
    {
        var s = new AppSettings { BubbleRadiusMin = 2, BubbleRadiusMax = 500 };
        s.Normalize();
        Assert.Equal(8, s.BubbleRadiusMin);
        Assert.Equal(100, s.BubbleRadiusMax);
    }

    [Fact]
    public void Normalize_KeepsGapBetweenMinAndMax()
    {
        var s = new AppSettings { BubbleRadiusMin = 24, BubbleRadiusMax = 25 };
        s.Normalize();
        Assert.True(s.BubbleRadiusMax >= s.BubbleRadiusMin + 8);
    }

    [Fact]
    public void Normalize_ClampsMisc()
    {
        var s = new AppSettings
        {
            FanRadiusRatio = 0.9,
            WallPress = 0.8,
            ReturnRate = 999,
            GravityZeroRadius = 500,
            GravityWeightMax = 10,
            GravityWeightMin = -9,
            SettleMs = 5000,
            MaxItems = 99,
            LifetimeDays = 0,
            OfflineShrinkFactor = 3,
        };
        s.Normalize();
        Assert.Equal(0.65, s.FanRadiusRatio);
        Assert.Equal(0.50, s.WallPress);
        Assert.Equal(400, s.ReturnRate);           // v2.0 上限 24→400（试验要极端值）
        Assert.Equal(s.BubbleRadiusMax, s.GravityZeroRadius);   // 夹回 RMax
        Assert.Equal(3, s.GravityWeightMax);
        Assert.Equal(-3, s.GravityWeightMin);
        Assert.Equal(1000, s.SettleMs);
        Assert.Equal(24, s.MaxItems);
        Assert.Equal(1, s.LifetimeDays);
        Assert.Equal(1, s.OfflineShrinkFactor);
    }

    /// <summary><c>R0</c> 必须落在 (RMin, RMax) 内，否则外推/内吸整类失效（FR-19）。</summary>
    [Fact]
    public void Normalize_ForcesZeroRadiusIntoSafeRange()
    {
        var s = new AppSettings { GravityZeroRadius = 0 };
        s.Normalize();
        Assert.InRange(s.GravityZeroRadius, s.BubbleRadiusMin, s.BubbleRadiusMax);
    }
}
