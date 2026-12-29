namespace DropBridge2.Core.Lifecycle;

/// <summary>本次开机内用 Windows 非休眠时钟。旧快照和跨重启时只计本次开机后的时长。</summary>
public static class AwayClock
{
    public static TimeSpan Elapsed(DateTimeOffset now, TimeSpan uptime, TimeSpan active,
        DateTimeOffset? last, long? lastActiveTicks, DateTimeOffset? lastBoot)
    {
        if (last is null) return TimeSpan.Zero;
        TimeSpan elapsed = now - last.Value;
        if (elapsed <= TimeSpan.Zero || elapsed > TimeSpan.FromDays(400)) return TimeSpan.Zero;
        if (lastBoot is { } boot && lastActiveTicks is >= 0 && active.Ticks >= lastActiveTicks &&
            (now - uptime - boot).Duration() < TimeSpan.FromSeconds(5))
            return TimeSpan.FromTicks(Math.Min(elapsed.Ticks, active.Ticks - lastActiveTicks.Value));
        return elapsed < active ? elapsed : active;
    }
}
