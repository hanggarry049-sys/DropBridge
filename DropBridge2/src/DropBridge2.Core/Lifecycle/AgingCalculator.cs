using DropBridge2.Core.Model;

namespace DropBridge2.Core.Lifecycle;

/// <summary>只计算气泡缩小量。是否移除由布局落定后的球心位置决定。</summary>
public static class AgingCalculator
{
    /// <summary>离线折算的分界秒数：前 60 秒全额缩，之后按 <c>OfflineShrinkFactor</c> 折算。</summary>
    public const double FullRateSeconds = 60.0;

    public static double Advance(double radius, TimeSpan elapsed, AppSettings settings)
        => Math.Max(settings.BubbleRadiusMin, radius - Shrink(elapsed, settings));

    internal static double Shrink(TimeSpan elapsed, AppSettings settings)
    {
        if (settings.PauseAging || settings.ShrinkPerHour <= 0 || elapsed <= TimeSpan.Zero) return 0;
        double sec = elapsed.TotalSeconds;
        if (sec > FullRateSeconds) sec = FullRateSeconds + (sec - FullRateSeconds) * settings.OfflineShrinkFactor;
        return settings.ShrinkPerHour * (sec / 3600.0);
    }

    /// <summary>一次双击（<c>+GrowPerOpen</c>）能续多少小时 —— 默认 3 / 0.383 ≈ 7.8h（FR-17）。</summary>
    public static double HoursPerOpen(AppSettings settings)
        => settings.ShrinkPerHour <= 0 ? double.PositiveInfinity : settings.GrowPerOpen / settings.ShrinkPerHour;

    /// <summary>按当前半径估算缩到最小的时间，不代表进入移除区的时间。</summary>
    public static double HoursToMinimum(double radius, AppSettings settings)
        => settings.ShrinkPerHour <= 0
            ? double.PositiveInfinity
            : Math.Max(0, radius - settings.BubbleRadiusMin) / settings.ShrinkPerHour;
}
