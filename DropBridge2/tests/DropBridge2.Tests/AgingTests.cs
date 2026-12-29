using DropBridge2.Core.Lifecycle;
using DropBridge2.Core.Model;

namespace DropBridge2.Tests;

/// <summary>FR-17 半径即年龄 / FR-18 显示期间不老化。</summary>
public class AgingTests
{
    private static AppSettings Default() => new();

    [Fact]
    public void ShrinkPerHour_IsDerivedFromLifetime()
        => Assert.Equal(0.383333, Default().ShrinkPerHour, 5);   // (60−14)/(5×24)

    /// <summary>RMax 一变，速率自动跟着变 —— 不许手改。</summary>
    [Fact]
    public void ShrinkPerHour_FollowsRMax()
    {
        var s = new AppSettings { BubbleRadiusMax = 44 };
        Assert.Equal(0.25, s.ShrinkPerHour, 6);                   // (44−14)/120，v1.2 的老数字
    }

    [Fact]
    public void Advance_OneHour_OfflineFactor1()
    {
        var s = new AppSettings { OfflineShrinkFactor = 1 };
        Assert.Equal(29.6167, AgingCalculator.Advance(30, TimeSpan.FromHours(1), s), 4);
    }

    /// <summary>默认 <c>OfflineShrinkFactor = 0</c>：超过 60 秒的部分不再折算（关机三天不该吞图标）。</summary>
    [Fact]
    public void Advance_OneHour_OfflineFactor0_OnlyCounts60s()
    {
        var s = new AppSettings { OfflineShrinkFactor = 0 };     // 显式关掉折算才走这条路
        double expected = 30 - 0.383333 * (60.0 / 3600.0);
        Assert.Equal(expected, AgingCalculator.Advance(30, TimeSpan.FromHours(1), s), 4);
    }

    /// <summary>
    /// v1.7：默认**全额**（<c>OfflineShrinkFactor = 1</c>）。
    /// <para>
    /// 第一版默认 0，结果程序常驻时 <c>away</c> 普遍是几小时，全被折算成 60 秒 ——
    /// 5 天寿命实际变成"永远不变小"。"关机不算老化"由 UI 层按**开机时刻**处理，
    /// 不该在 Core 里用一个会把正常时长也吃掉的多余系数来兜。
    /// </para>
    /// </summary>
    [Fact]
    public void Advance_OneHour_DefaultCountsFullHour()
    {
        var s = new AppSettings();
        double expected = 30 - 0.383333 * 1.0;
        Assert.Equal(expected, AgingCalculator.Advance(30, TimeSpan.FromHours(1), s), 4);
    }

    /// <summary>
    /// v1.6：老化速率**与 <c>R_f</c> 无关**。半径是 DIP，不是视觉比例；
    /// 乘 <c>k</c> 会让同一条目在 1366×768 活 5.56 天、在 1440p 只活 3.19 天。
    /// </summary>
    [Fact]
    public void Advance_FiveDays_ConsumesWholeRange()
    {
        var s = new AppSettings { OfflineShrinkFactor = 1 };
        double r = 60;
        for (int d = 0; d < 5; d++) r = AgingCalculator.Advance(r, TimeSpan.FromHours(24), s);

        Assert.Equal(14, r, 3);   // (60 − 14) / 5 天，正好缩完一圈
    }

    [Fact]
    public void Advance_PauseAging_ChangesNothing()
    {
        var s = new AppSettings { PauseAging = true, OfflineShrinkFactor = 1 };
        Assert.Equal(30, AgingCalculator.Advance(30, TimeSpan.FromDays(30), s), 9);
    }

    [Fact]
    public void Advance_ZeroElapsed_ChangesNothing()
        => Assert.Equal(30, AgingCalculator.Advance(30, TimeSpan.Zero, Default()), 9);

    [Fact]
    public void Advance_ToThreshold_StopsShrinking()
    {
        var s = new AppSettings { OfflineShrinkFactor = 1 };
        double r = AgingCalculator.Advance(14.2, TimeSpan.FromHours(1), s);
        Assert.Equal(14, r);
        Assert.Equal(14, AgingCalculator.Advance(r, TimeSpan.FromDays(50), s));
    }

    /// <summary>新泡寿命 ≈ 30 小时（(25.5−14)/0.383）。</summary>
    [Fact]
    public void FreshBubble_LivesAbout30Hours()
    {
        var s = new AppSettings();
        Assert.Equal(30.0, AgingCalculator.HoursToMinimum(25.5, s), 1);
    }

    /// <summary>一次双击 ≈ 续命 8 小时（3 / 0.383）。</summary>
    [Fact]
    public void OneOpen_AddsAbout8Hours()
    {
        var s = new AppSettings();
        Assert.Equal(7.83, AgingCalculator.HoursPerOpen(s), 1);
    }
}
