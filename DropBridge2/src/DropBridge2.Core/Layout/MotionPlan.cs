using DropBridge2.Core.Geometry;
using DropBridge2.Core.Model;

namespace DropBridge2.Core.Layout;

/// <summary>仅供显示的坐标快照。播放时绝不把中间帧写回条目。</summary>
public sealed class MotionPlan
{
    private readonly Dictionary<BridgeItem, BubbleMotion> _paths;
    private readonly Dictionary<BridgeItem, List<Pose>> _tracks;
    public double DurationMs { get; }
    private readonly bool _release;
    private readonly int _steps;
    private readonly IReadOnlyList<BridgeItem> _departing;
    private readonly List<BridgeItem> _replayItems = new();

    // 松开时的显示位置可能与已经提交的终点不同，尤其是最后一次 Move 还没画出的时候。
    public static SettleOutcome FromDisplay(IReadOnlyList<BridgeItem> items, Func<BridgeItem, Pose> visible)
    {
        var outcome = new SettleOutcome();
        foreach (var item in items)
        {
            var a = visible(item);
            var b = Pose.Of(item);
            var motion = new BubbleMotion(item, a.Center, b.Center, a.Radius, b.Radius);
            double distance = Math.Max(motion.Displacement, Math.Abs(a.Radius - b.Radius));
            outcome.MaxDisplacement = Math.Max(outcome.MaxDisplacement, distance);
            outcome.Motions.Add(motion);
        }
        outcome.NeedsReplay = outcome.MaxDisplacement >= SettleEngine.ReplayThreshold;
        return outcome;
    }

    public MotionPlan(SettleOutcome outcome, double durationMs, bool release = false)
    {
        _steps = outcome.FlowSteps;
        _departing = outcome.Removed;
        _tracks = outcome.Tracks;
        _paths = outcome.Motions.ToDictionary(m => m.Item);
        _release = release;
        DurationMs = release
            ? Math.Clamp(durationMs * (.28 + Math.Min(.55, outcome.MaxDisplacement / 240)), 90, 380)
            : Math.Clamp(durationMs * outcome.MaxDisplacement / 90, durationMs, Math.Max(760, durationMs));
    }

    private double Progress(double elapsedMs)
    {
        double t = Math.Clamp(elapsedMs / DurationMs, 0, 1);
        return _release ? t * (2 - t) : t * t * (3 - 2 * t);
    }

    // 已从数据中移除的气泡只在回放轨迹抵达角落前参与绘制。
    public IReadOnlyList<BridgeItem> VisibleItems(IReadOnlyList<BridgeItem> live, double elapsedMs)
    {
        if (_departing.Count == 0) return live;
        _replayItems.Clear();
        _replayItems.AddRange(live);
        double progress = Progress(elapsedMs);
        foreach (var item in _departing)
        {
            double arrival = _steps > 0 && _tracks.TryGetValue(item, out var track)
                ? (track.Count - 1d) / _steps : 1;
            if (progress < arrival) _replayItems.Add(item);
        }
        return _replayItems;
    }

    public Pose At(BridgeItem item, double elapsedMs)
    {
        if (!_paths.TryGetValue(item, out var motion)) return Pose.Of(item);
        double k = Progress(elapsedMs);
        if (_tracks.TryGetValue(item, out var track))
        {
            double pos = Math.Min(track.Count - 1, k * Math.Max(_steps, track.Count - 1));
            int a = (int)pos;
            return Pose.Lerp(track[a], track[Math.Min(a + 1, track.Count - 1)], pos - a);
        }
        return Pose.Lerp(new(motion.From, motion.FromRadius), new(motion.To, motion.ToRadius), k);
    }
}
