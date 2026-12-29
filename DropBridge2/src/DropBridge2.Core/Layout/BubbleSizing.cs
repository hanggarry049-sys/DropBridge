using DropBridge2.Core.Geometry;
using DropBridge2.Core.Model;

namespace DropBridge2.Core.Layout;

/// <summary>半径上下限随设置保存。增量只对这次编辑的气泡应用一次。</summary>
public static class BubbleSizing
{
    public static double Radius(double original, AppSettings settings, int delta = 0)
    {
        double min = settings.BubbleRadiusMin, max = settings.BubbleRadiusMax;
        return Math.Clamp(Math.Clamp(original, min, max) + delta, min, max);
    }

    public static (int Min, int Max) DeltaLimits(IReadOnlyList<BridgeItem> items, AppSettings settings)
    {
        if (items.Count == 0) return (0, 0);
        double smallest = items.Min(i => Radius(i.Radius, settings));
        double largest = items.Max(i => Radius(i.Radius, settings));
        return ((int)Math.Floor(settings.BubbleRadiusMin - largest),
            (int)Math.Ceiling(settings.BubbleRadiusMax - smallest));
    }

    public static SettleOutcome Arrange(IList<BridgeItem> items, SectorFrame frame, AppSettings settings) =>
        SettleEngine.Settle(items, frame, settings, TimeSpan.Zero, adjusting: true);
}
