using DropBridge2.Core.Geometry;
using DropBridge2.Core.Model;

namespace DropBridge2.Core.Layout;

/// <summary>拖动期间的临时布局。只在释放时提交，取消或交给 Shell 时无需回滚。</summary>
public sealed class ContactPreview
{
    private readonly BridgeItem[] _items;
    private readonly int _pin;
    private readonly double[] _x, _y, _r;
    private readonly SectorFrame _frame;
    private readonly Vec2[] _anchors;
    private readonly Dictionary<BridgeItem, Pose> _poses = new();
    private readonly Vec2[] _previous;
    private Vec2 _target;

    public ContactPreview(IReadOnlyList<BridgeItem> items, BridgeItem held, SectorFrame frame,
                          Func<BridgeItem, Pose> current)
    {
        _items = items.ToArray();
        _frame = frame;
        _pin = Array.IndexOf(_items, held);
        _anchors = new Vec2[items.Count];
        _previous = new Vec2[items.Count];
        _x = new double[items.Count];
        _y = new double[items.Count];
        _r = new double[items.Count];
        for (int i = 0; i < _items.Length; i++)
        {
            var pose = current(_items[i]);
            _poses[_items[i]] = pose;
            _anchors[i] = pose.Center;
            _x[i] = pose.Center.X;
            _y[i] = pose.Center.Y;
            _r[i] = pose.Radius;
            if (i == _pin) _target = pose.Center;
        }
    }

    public Pose At(BridgeItem item) => _poses.GetValueOrDefault(item, Pose.Of(item));

    // 时间推进直接更新了模型。在当前让位基础上同步缩小和内移，不把手里的气泡拉回原位。
    public ContactPreview FollowFlow(IReadOnlyList<BridgeItem> live)
    {
        bool rebuild = live.Count != _items.Length;
        for (int i = 0; i < _items.Length; i++)
        {
            var item = _items[i];
            var next = Pose.Of(item);
            var p = new Vec2(_x[i], _y[i]);
            if (i != _pin) p += next.Center - _anchors[i];
            _anchors[i] = next.Center;
            _r[i] = next.Radius;
            var q = _frame.ClampInto(p, next.Radius);
            _x[i] = q.X;
            _y[i] = q.Y;
            _poses[item] = new(q, next.Radius);
            if (!rebuild && live[i] != item) rebuild = true;
        }
        if (!rebuild || _pin < 0) return this;
        return new ContactPreview(live, _items[_pin], _frame, At);
    }

    public void Move(Vec2 target)
    {
        if (_pin < 0) return;
        Vec2 start = _target;
        Vec2 goal = _frame.ClampInto(target, _r[_pin]);
        double travel = start.DistanceTo(goal);
        if (travel < .0001) return;
        _target = goal;
        // 微步按指针行程划分，不能按上一帧被挤开的球心划分，否则停住指针也会继续累积推力。
        int steps = Math.Clamp((int)Math.Ceiling(travel / 5), 1, 120);
        double distance = travel / steps;
        Vec2 direction = (goal - start) / travel;
        for (int step = 1; step <= steps; step++)
            Step(start + (goal - start) * (step / (double)steps), direction, distance);
        for (int i = 0; i < _items.Length; i++)
            _poses[_items[i]] = new(new(_x[i], _y[i]), _r[i]);
    }

    private void Step(Vec2 target, Vec2 direction, double distance)
    {
        const int pinnedPasses = 20;
        double limit = distance * 2.4;
        double slack = Math.Min(10, _r[_pin] * .28);
        double relax = 1 - Math.Exp(-distance / 27);
        for (int i = 0; i < _items.Length; ++i)
        {
            Vec2 current = _previous[i] = new Vec2(_x[i], _y[i]);
            Vec2 delta = i == _pin ? Limited(target - current, limit)
                : Limited((_anchors[i] - current) * relax, distance)
                    + SlideAlongWall(i, current, target, direction, distance);
            _x[i] += delta.X;
            _y[i] += delta.Y;
        }

        // 同一组坐标先固定抓取点，再把无法释放的压力分回手中的气泡。
        // 每轮都以微步开始时的位置限速，避免密集接触在一帧内把邻居弹出很远。
        for (int k = 0; k < pinnedPasses + 10; k++)
        {
            if (k == pinnedPasses + 4) UnblockCorner(target, direction, distance);
            bool protect = k >= pinnedPasses + 4;
            bool separated = LayoutSolver.SeparateOnce(_x, _y, _r, k < pinnedPasses ? _pin : -1, protect);
            // 提前让位也可能越过墙面，第一轮即使没有碰撞也要投影回扇区。
            if (!separated && k > 0) break;
            for (int i = 0; i < _items.Length; ++i)
            {
                var q = _frame.ClampInto(new Vec2(_x[i], _y[i]), _r[i]);
                if (!protect && i == _pin && (q - target).LengthSquared > slack * slack)
                    q = _frame.ClampInto(target + (q - target).WithLength(slack), _r[i]);
                q = _previous[i] + Limited(q - _previous[i], limit);
                _x[i] = q.X;
                _y[i] = q.Y;
            }
            if (!protect && LayoutSolver.MaxOverlap(_x, _y, _r) < .08) break;
        }
    }

    // 正面挤住墙角时，纯径向分离会一直把小球推回角点。沿最近的墙绕开，
    // 两边同样近时采用固定方向；不能挤穿第三颗气泡。
    private void UnblockCorner(Vec2 target, Vec2 direction, double distance)
    {
        if (direction.X > .1 || direction.Y > .1) return;
        for (int i = 0; i < _items.Length; ++i)
        {
            if (i == _pin) continue;
            Vec2 q = _previous[i];
            double contact = GeometryMath.MinDist(_r[_pin], _r[i]);
            if (q.Length > contact * 1.6 || q.DistanceTo(target) > contact - .15 * _r[i]) continue;
            bool alongX = q.X - target.X >= q.Y - target.Y;
            if ((alongX ? q.Y : q.X) > GeometryMath.CenterLimit(_r[i], _frame.WallPress) + .5) continue;
            var current = new Vec2(_x[i], _y[i]);
            var next = alongX ? current with { X = Math.Max(current.X, q.X + 2 * distance) }
                              : current with { Y = Math.Max(current.Y, q.Y + 2 * distance) };
            if (_frame.ArcSlack(next, _r[i]) < 0 || !HasRoom(i, next)) continue;
            var moved = q + Limited(next - q, 2.4 * distance);
            _x[i] = moved.X;
            _y[i] = moved.Y;
        }
    }

    private bool HasRoom(int i, Vec2 next)
    {
        for (int j = 0; j < _items.Length; j++)
        {
            if (i == j || j == _pin) continue;
            var min = GeometryMath.MinDist(_r[i], _r[j]);
            if ((next - _previous[j]).LengthSquared < min * min) return false;
        }
        return true;
    }

    private Vec2 SlideAlongWall(int i, Vec2 current, Vec2 target, Vec2 direction, double distance)
    {
        Vec2 offset = current - target;
        double contact = GeometryMath.MinDist(_r[_pin], _r[i]);
        if (offset.LengthSquared >= contact * contact * 2.25 ||
            direction.X * offset.X + direction.Y * offset.Y <= 0) return Vec2.Zero;

        var tangent = new Vec2(-direction.Y, direction.X);
        double side = tangent.X * offset.X + tangent.Y * offset.Y;
        double wall = Math.Min(Math.Min(current.X, current.Y) - GeometryMath.CenterLimit(_r[i], _frame.WallPress),
            _frame.ArcSlack(current, _r[i]));
        double amount = Math.Clamp(1 - wall / _r[i], 0, 1) * Math.Clamp((1.5 - offset.Length / contact) * 2.5, 0, 1);
        double bias = Math.Clamp(side / 9, -1, 1);
        // 沿角平分线正面挤住时，左右完全对称，需要一个稳定的绕行方向。
        if (Math.Abs(bias) < .1 && current.Length < _r[i] * 1.5)
            bias = _anchors[i].X >= _anchors[i].Y ? 1 : -1;
        return tangent * (distance * amount * bias * 2.1);
    }

    private static Vec2 Limited(Vec2 delta, double limit) =>
        delta.LengthSquared > limit * limit ? delta.WithLength(limit) : delta;

    // 松手时只回收一小段让位位移，给最终碰撞求解留出余量，不把新位置拉回旧锚点。
    public void Commit(bool recover = false)
    {
        for (int i = 0; i < _items.Length; ++i)
        {
            var item = _items[i];
            var center = _poses[item].Center;
            if (recover && i != _pin)
                center += Limited((_anchors[i] - center) * .55, _r[i] * .38);
            item.X = center.X;
            item.Y = center.Y;
        }
    }
}
