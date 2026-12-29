using DropBridge2.Core.Geometry;
using DropBridge2.Core.Lifecycle;
using DropBridge2.Core.Model;

namespace DropBridge2.Core.Layout;

/// <summary>
/// 在角落局部坐标内按时间推进。每一小步先收缩，再沿接触面滑动，最后解墙和相邻泡的约束。
/// 回放保留经过的路径，避免两个交换位置的气泡直接穿过对方。
/// </summary>
public static class BubbleFlow
{
    private static readonly SolveOptions Relax = new() { Tolerance = 0.035, MaxIterations = 40 };

    public static SettleOutcome Advance(IList<BridgeItem> items, SectorFrame frame, AppSettings settings,
                                        TimeSpan elapsed) => Integrate(items, frame, settings, elapsed, true, null);

    // 摇晃逐帧绘制，跳过离线结算专用的路径和动画对象。
    internal static void AdvanceLive(IList<BridgeItem> items, SectorFrame frame, AppSettings settings, TimeSpan elapsed, BridgeItem? held)
        => Integrate(items, frame, settings, elapsed, false, held);

    private static SettleOutcome Integrate(IList<BridgeItem> items, SectorFrame frame, AppSettings settings,
                                           TimeSpan elapsed, bool replay, BridgeItem? held)
    {
        if (items.Count == 0 || elapsed <= TimeSpan.Zero || !settings.NaturalFlow)
            return SettleEngine.Settle(items, frame, settings, elapsed);

        if (items.Any(i => !i.HasAnchor))
            SettleEngine.Settle(items, frame, settings, TimeSpan.Zero);

        var result = new SettleOutcome();
        var zone = CornerZone.For(settings, frame.WallPress);
        var interval = TimeSpan.FromTicks((long)Math.Min(elapsed.Ticks * settings.TimeWarp,
                                                           TimeSpan.MaxValue.Ticks / 2));
        var starts = replay ? items.ToDictionary(i => i, i => Pose.Of(i)) : null;
        var loss = AgingCalculator.Shrink(interval, settings);
        // 很久没有上线时，限制数值积分的工作量，不限制实际老化量。
        double distance = Math.Min(frame.Rf * 2, settings.ReturnRate * interval.TotalHours);
        int steps = Math.Clamp((int)Math.Ceiling(Math.Max(distance / 2, Math.Min(100, loss))), 1, 480);
        var tracks = replay && steps > 1 ? items.ToDictionary(i => i, i => new List<Pose>(steps + 1) { starts![i] }) : null;
        int n = items.Count;
        double[] xs = new double[n], ys = new double[n], rs = new double[n];

        var solve = Relax;
        for (int step = 1; step <= steps; ++step)
        {
            for (int i = items.Count - 1; i >= 0; --i)
            {
                var item = items[i];
                double radius = starts != null ? starts[item].Radius - loss * step / steps
                                                : item.Radius - loss / steps;
                item.Radius = Math.Max(radius, settings.BubbleRadiusMin);
            }
            if (items.Count == 0) break;
            if (xs.Length != items.Count)
            {
                Array.Resize(ref xs, items.Count);
                Array.Resize(ref ys, items.Count);
                Array.Resize(ref rs, items.Count);
            }
            int first = FirstAtCorner(items, zone, settings.BubbleRadiusMin, held);
            for (int i = 0; i < items.Count; ++i)
            {
                var item = items[i];
                Vec2 p = new(item.X!.Value, item.Y!.Value);
                rs[i] = item.Radius;
                var v = Velocity(i, items, p, settings);
                // 贴墙压缩较大时，原有平衡点可能在删除区外。保留一小段向内的速度。
                if (i == first && p.Length > 0 && v.Length < .35) v = p.WithLength(-.35);
                var q = frame.ClampInto(p + v * (distance / steps), rs[i]);
                xs[i] = q.X;
                ys[i] = q.Y;
            }

            // 只保留最靠近角落的最小球本步自然流动的位置，防止外圈把它挤回去。
            // 其他球仍按接触约束让位，不会跳过球心检测。
            if (solve.PinIndex != first)
                solve = first < 0 ? Relax : new SolveOptions
                {
                    Tolerance = Relax.Tolerance, MaxIterations = Relax.MaxIterations, PinIndex = first
                };
            var solved = LayoutSolver.Solve(xs, ys, rs, frame, solve);
            result.MaxOverlap = solved.MaxOverlap;
            for (int i = 0; i < items.Count; ++i)
            {
                var item = items[i];
                item.X = xs[i];
                item.Y = ys[i];
                tracks?[item].Add(Pose.Of(item));
            }
            // 拖动时须等让位完成，再用实际显示的球心判断。普通结算在每个物理子步判断。
            if (held != null) continue;
            for (int i = items.Count - 1; i >= 0; --i)
            {
                if (!zone.Contains(new Vec2(xs[i], ys[i]))) continue;
                result.Removed.Add(items[i]);
                items.RemoveAt(i);
            }
            if (items.Count == 0) break;
        }

        if (starts == null) return result;
        result.FlowSteps = steps;
        foreach (var item in items.Concat(result.Removed))
        {
            var start = starts[item];
            var end = Pose.Of(item);
            var motion = new BubbleMotion(item, start.Center, end.Center, start.Radius, end.Radius);
            result.Motions.Add(motion);
            result.MaxDisplacement = Math.Max(result.MaxDisplacement, motion.Displacement);
            if (tracks != null) result.Tracks[item] = tracks[item];
        }
        result.NeedsReplay = result.MaxDisplacement >= SettleEngine.ReplayThreshold || loss >= 0.25;
        return result;
    }

    private static int FirstAtCorner(IList<BridgeItem> items, CornerZone zone, double minimum, BridgeItem? held)
    {
        int first = -1;
        double best = zone.Radius + minimum * 2;
        for (int i = 0; i < items.Count; ++i)
        {
            // 手中气泡的锚点只用于取消时回位，不能占据通往角落的位置。
            if (items[i] == held || items[i].Radius > minimum + 1e-6) continue;
            double d = Pose.Of(items[i]).Center.DistanceTo(zone.Origin);
            if (d >= best - 1e-6) continue;
            first = i;
            best = d;
        }
        return first;
    }

    private static Vec2 Velocity(int index, IList<BridgeItem> items, Vec2 p, AppSettings settings)
    {
        var r = items[index].Radius;
        var relative = r / settings.NewBubbleRadius;
        // 新泡也向内。小泡更快，接近角落时仍受墙面和其他气泡的约束。
        var speed = 0.24 + 1.46 / (1 + relative * relative * relative);
        // 给更小的泡留出内圈面积。按扇区面积折算半径，以软约束取代强制排座。
        // 没有更小的邻居时目标就是角点；相同大小的气泡不会互相排斥。
        double innerArea = 0;
        for (int j = 0; j < items.Count; ++j)
        {
            var neighbor = items[j];
            double share = Math.Clamp((r - neighbor.Radius) / (0.22 * r), 0, 1);
            innerArea += neighbor.Radius * neighbor.Radius * share;
        }
        double rest = Math.Sqrt(1.18 * r * r + 3.1 * innerArea);
        double pressure = Math.Clamp((rest - p.Length) / Math.Max(12, r * 0.55), -speed, 1.8);
        var velocity = p.WithLength(pressure);

        // 径向力在三颗以上相互顶住时会抵消。对逆序的接触对施加一对反向切向力，
        // 让小泡绕到靠角落的一侧，大泡同时让出通道。两者不交换坐标。
        for (int j = 0; j < items.Count; ++j)
        {
            var other = items[j];
            if (index == j || r == other.Radius) continue;
            Vec2 q = new(other.X!.Value, other.Y!.Value);
            bool small = r < other.Radius;
            Vec2 a = small ? p : q;
            Vec2 b = small ? q : p;
            double diff = Math.Abs(r - other.Radius);
            double size = Math.Min(r, other.Radius);
            double inversion = a.Length - b.Length;
            if (inversion < -size * 0.7) continue;
            Vec2 arm = a - b;
            double gap = arm.Length - GeometryMath.MinDist(r, other.Radius);
            if (gap >= size || arm.Length < 1e-6) continue;
            var tangent = new Vec2(-arm.Y, arm.X).WithLength(1);
            double side = b.X * tangent.X + b.Y * tangent.Y <= 0 ? 1 : -1;
            double strength = Math.Clamp(diff / (size * 0.5), 0, 1)
                * Math.Clamp(1 - gap / size, 0, 1)
                * Math.Clamp(0.7 + inversion / size, 0, 1);
            velocity += tangent * (side * strength * (small ? 2.6 : -1.8));
        }
        return velocity.Length > 2.7 ? velocity.WithLength(2.7) : velocity;
    }
}

public readonly record struct Pose(Vec2 Center, double Radius)
{
    public static Pose Of(BridgeItem item) => new(new(item.X ?? 0, item.Y ?? 0), item.Radius);
    public static Pose Lerp(Pose a, Pose b, double k) =>
        new(a.Center + (b.Center - a.Center) * k, a.Radius + (b.Radius - a.Radius) * k);
}
