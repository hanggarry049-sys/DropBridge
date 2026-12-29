using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;

namespace DropBridge2.Tests;

/// <summary>
/// 端到端行为模拟：老化 + 有符号引力合起来读作"年轮"——
/// 外圈最常用、内圈快消失（FR-19 / FR-17）。
/// </summary>
public class ScenarioTests
{
    private static readonly SectorFrame Frame = new(Corner.TopLeft, 390, 0.22);

    private static BridgeItem Bubble(string id, double radius, double? x = null, double? y = null) => new()
    {
        Id = id,
        DisplayName = id,
        Path = @"C:\demo\" + id,
        Radius = radius,
        X = x,
        Y = y,
    };

    private static double Dist(BridgeItem b) => Math.Sqrt(b.X!.Value * b.X!.Value + b.Y!.Value * b.Y!.Value);

    [Fact]
    public void SixtyPixelBubbleReachesMinimumInFiveDaysAndEntersCornerLater()
    {
        var s = new AppSettings();
        var item = Bubble("hot", 60, 150, 150);
        var items = new List<BridgeItem> { item };
        for (int day = 1; day <= 5; day++)
            SettleEngine.Settle(items, Frame, s, TimeSpan.FromDays(1));

        Assert.Equal(14, Assert.Single(items).Radius, 6);
        var zone = CornerZone.For(s, Frame.WallPress);
        Assert.False(zone.Contains(Pose.Of(item).Center));
        for (int i = 0; i < 10 && items.Count > 0; i++)
            SettleEngine.Settle(items, Frame, s, TimeSpan.FromDays(1));
        Assert.Empty(items);
        Assert.True(zone.Contains(Pose.Of(item).Center));
    }

    [Fact]
    public void FreshBubbleReachesMinimumButStaysUntilCorner()
    {
        // v2.0：出生半径 25.5 → 37，(37−14)/0.3833 ≈ 60 小时
        var s = new AppSettings { OfflineShrinkFactor = 1 };
        var items = new List<BridgeItem> { Bubble("fresh", GeometryMath.InitialRadius(14, 60), 120, 120) };

        Assert.Equal(37, items[0].Radius, 6);

        SettleEngine.Settle(items, Frame, s, TimeSpan.FromHours(24));
        Assert.Single(items);
        Assert.True(items[0].Radius < 30 && items[0].Radius > 20, $"24 小时后还剩 {items[0].Radius:F1}px");

        // 旧漂移单次位移有限，到达尺寸下限后仍在删除区外。
        SettleEngine.Settle(items, Frame, s, TimeSpan.FromHours(48));
        Assert.Equal(14, Assert.Single(items).Radius);
    }

    /// <summary>
    /// 年轮：60px 的泡受反向引力漂到扇区弧上；缩小到现在 w 转正，又自己往回漂。
    /// </summary>
    [Fact]
    public void BigBubble_GoesToArc_ThenDriftsBackAfterShrinking()
    {
        var s = new AppSettings { OfflineShrinkFactor = 1, LifetimeDays = 60 };
        var items = new List<BridgeItem> { Bubble("ring", 60, 150, 150) };

        for (int d = 0; d < 8; d++) SettleEngine.Settle(items, Frame, s, TimeSpan.FromHours(24));
        double outDist = Dist(items[0]);
        double outSlack = Frame.MaxCenterLength(items[0].Radius) - outDist;

        Assert.True(outSlack < 3, $"8 天后应贴在弧上，实际离弧还有 {outSlack:F1}px");
        Assert.True(items[0].Radius > 32, "此刻仍应大于 R0，w 仍为负");

        // 继续放到半径掉到 R0 以下（w 转正）
        while (items.Count > 0 && items[0].Radius > 26)
            SettleEngine.Settle(items, Frame, s, TimeSpan.FromHours(24));

        Assert.Single(items);
        for (int d = 0; d < 10; d++) SettleEngine.Settle(items, Frame, s, TimeSpan.FromHours(24));

        double backDist = Dist(items[0]);
        Assert.True(backDist < outDist - 10, $"w 转正后应往回漂：{outDist:F1} → {backDist:F1}");
    }

    /// <summary>重复显示结算不会让簇持续洗牌（验收 #11 的"之后零漂移"）。</summary>
    [Fact]
    public void RepeatedSettles_DoNotShuffleTheCluster()
    {
        var s = new AppSettings();
        var items = new List<BridgeItem>
        {
            Bubble("a", 60, 200, 180),
            Bubble("b", 45, 120, 240),
            Bubble("c", 34, 260, 110),
            Bubble("d", 25.5, 90, 130),
            Bubble("e", 18, 210, 260),
        };
        SettleEngine.Settle(items, Frame, s, TimeSpan.Zero);

        double[] bx = items.Select(i => i.X!.Value).ToArray();
        double[] by = items.Select(i => i.Y!.Value).ToArray();

        for (int i = 0; i < 20; i++) SettleEngine.Settle(items, Frame, s, TimeSpan.FromSeconds(1));

        for (int i = 0; i < items.Count; i++)
        {
            double moved = Math.Sqrt(Math.Pow(items[i].X!.Value - bx[i], 2) + Math.Pow(items[i].Y!.Value - by[i], 2));
            Assert.True(moved < 1.0, $"{items[i].Id} 在 20 次秒级结算里漂了 {moved:F2}px");
        }
    }

    /// <summary>删除一颗后，其余泡只解重叠，**不填洞**（FR-13 注）。</summary>
    [Fact]
    public void RemovingBubble_LeavesHoleInsteadOfRefilling()
    {
        var s = new AppSettings();
        var items = new List<BridgeItem>
        {
            Bubble("a", 40, 100, 100),
            Bubble("b", 40, 180, 100),
            Bubble("c", 40, 100, 180),
            Bubble("d", 40, 180, 180),
        };
        SettleEngine.Settle(items, Frame, s, TimeSpan.Zero);

        double[] othersX = items.Skip(1).Select(i => i.X!.Value).ToArray();
        double[] othersY = items.Skip(1).Select(i => i.Y!.Value).ToArray();

        items.RemoveAt(0);
        SettleOutcome outcome = SettleEngine.Settle(items, Frame, s, TimeSpan.FromMinutes(5));

        Assert.True(outcome.MaxDisplacement < 1.0, "删一颗不该让邻居搬家");
        for (int i = 0; i < items.Count; i++)
        {
            Assert.True(Math.Abs(items[i].X!.Value - othersX[i]) < 0.5,
                $"{items[i].Id} 横向挪了 {items[i].X!.Value - othersX[i]:F2}px");
            Assert.True(Math.Abs(items[i].Y!.Value - othersY[i]) < 0.5,
                $"{items[i].Id} 纵向挪了 {items[i].Y!.Value - othersY[i]:F2}px");
        }
    }
}
