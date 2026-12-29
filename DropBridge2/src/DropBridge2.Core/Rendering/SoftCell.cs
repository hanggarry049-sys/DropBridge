using DropBridge2.Core.Geometry;

namespace DropBridge2.Core.Rendering;

/// <summary>气泡圆盘、外弧圆盘与幂半平面求交。先内缩再滚圆，不对圆周采样点逐个倒角。</summary>
public static class SoftCell
{
    private const int OuterArc = -2;
    private const double Eps = 1e-7;
    private const double MaxGrowth = .08;
    private readonly record struct Plane(Vec2 N, double Cut, int Peer = -1);
    private readonly record struct Edge(Vec2 A, Vec2 B, Vec2 N, double Angle, int Peer,
                                        double LimitA, double LimitB, double TrimA = 0, double TrimB = 0)
    {
        public Vec2 Axis => new(-N.Y, N.X);
        public Vec2 Start(double fillet) => A + N * fillet + Axis * TrimA;
        public Vec2 End(double fillet) => B + N * fillet - Axis * TrimB;
    }

    public readonly record struct Segment(Vec2 To, double Radius, bool Large, Vec2 ArcCenter,
                                          int Peer = -1, Vec2 Control1 = default, Vec2 Control2 = default)
    {
        public bool IsCurve => Radius < 0;
    }

    // 每个窗口各自复用缓冲区，预览和桌面互不影响。
    private sealed class Profile
    {
        public Vec2 Center;
        public double Radius, Fillet;
        public Vec2 ArcOrigin;
        public double ArcRadius;
        public readonly List<Edge> Edges = new(8);
        public readonly List<Edge> LastEdges = new(8);
        public readonly Contour Path = new();
        public bool Changed;

        public void Reset(Vec2 center, double radius, double fillet)
        {
            Changed = Center != center || Radius != radius || Fillet != fillet;
            (Center, Radius, Fillet) = (center, radius, fillet);
            Edges.Clear();
        }
    }

    public sealed class Cluster
    {
        private readonly List<Profile> _cells = new();
        public Contour this[int index] => _cells[index].Path;

        public void Trace(ReadOnlySpan<Neighbour> scene, double gap, WallBounds walls)
        {
            while (_cells.Count < scene.Length) _cells.Add(new Profile());
            for (int i = 0; i < scene.Length; ++i)
                Prepare(scene[i], scene, gap, walls, _cells[i]);

            // 先取到两侧受墙和第三颗气泡限制后的直边，再在同一切向坐标中求交。
            for (int i = 0; i < scene.Length; ++i)
            {
                var profile = _cells[i];
                for (int j = 0; j < profile.Edges.Count; ++j)
                {
                    var edge = profile.Edges[j];
                    if (edge.Peer < 0) continue;
                    var other = _cells[edge.Peer];
                    int k = 0;
                    while (k < other.Edges.Count && other.Edges[k].Peer != i) k++;
                    if (k == other.Edges.Count)
                    {
                        // 对面已退化成弧，不能只在这一侧留下直边。
                        double t = Support(other, edge.N * -1, edge.Axis);
                        profile.Edges[j] = Trim(edge, t, t);
                    }
                    else if (i < edge.Peer)
                    {
                        var opposite = other.Edges[k];
                        var axis = edge.Axis;
                        // 两圆心连线垂直于切向，局部投影等价于投到同一世界坐标轴。
                        double lo = Math.Max(Dot(edge.A, axis), Dot(opposite.B, axis));
                        double hi = Math.Min(Dot(edge.B, axis), Dot(opposite.A, axis));
                        // 三球交汇处，两侧直边同步退让，给曲率变化留出长度。
                        double extra = Math.Min(Math.Max(0, hi-lo)*.21, Math.Min(profile.Fillet, other.Fillet)*.46);
                        if (extra > Eps)
                        {
                            lo += extra * Math.Min(Room(profile,j,true), Room(other,k,false));
                            hi -= extra * Math.Min(Room(profile,j,false), Room(other,k,true));
                        }
                        profile.Edges[j] = Trim(edge, lo, hi);
                        other.Edges[k] = Trim(opposite, -hi, -lo);
                    }
                }
            }
            for (int i = 0; i < scene.Length; i++) Render(_cells[i]);
        }
    }

    private static double Room(Profile p, int index, bool start)
    {
        var edges = p.Edges;
        Edge e = edges[index], neighbor = edges[(index + (start ? edges.Count-1 : 1)) % edges.Count];
        if (neighbor.Peer < 0 || neighbor.Peer == e.Peer) return 0;
        Vec2 point = start ? e.A : e.B;
        if (point.DistanceTo(start ? neighbor.B : neighbor.A) > Eps) return 0;
        double space = Math.Min(p.Radius - p.Fillet - point.Length, neighbor.A.DistanceTo(neighbor.B));
        return Math.Clamp(space / (.26 * p.Fillet), 0, 1);
    }

    private static Edge Trim(Edge edge, double lo, double hi)
    {
        double a = Dot(edge.A, edge.Axis), b = Dot(edge.B, edge.Axis);
        if (lo > hi) lo = hi = (lo + hi) * .5;
        return edge with { TrimA = Math.Clamp(lo, a, b) - a, TrimB = b - Math.Clamp(hi, a, b) };
    }

    private static double Support(Profile p, Vec2 n, Vec2 axis)
    {
        Vec2 probe = n * (p.Radius - p.Fillet);
        bool inside = p.ArcRadius == 0 || (probe - p.ArcOrigin).Length <= p.ArcRadius - p.Fillet + Eps;
        double best = double.NegativeInfinity, pos = 0;
        foreach (var e in p.Edges)
        {
            if (Dot(probe - e.A, e.N) > Eps) inside = false;
            Vec2 v = Dot(e.A, n) > Dot(e.B, n) ? e.A : e.B;
            if (Dot(v, n) <= best) continue;
            best = Dot(v, n);
            pos = Dot(v, axis);
        }
        return inside ? 0 : pos;
    }

    // 绘制使用直线、圆弧与切向过渡曲线。低密度采样仅供文字、图标位置及诊断使用。
    public sealed class Contour
    {
        public List<Segment> Segments { get; } = new(16);
        public List<Vec2> Polygon { get; } = new(56);
        public int Revision { get; private set; }
        public Vec2 Start { get; private set; }
        private Vec2 _last;

        internal void Clear()
        {
            Revision++;
            Segments.Clear();
            Polygon.Clear();
        }

        internal void Begin(Vec2 p)
        {
            Start = _last = p;
            Polygon.Add(p);
        }

        internal void Line(Vec2 to, int peer)
        {
            if (to.DistanceTo(_last) < Eps) return;
            Segments.Add(new(to, 0, false, default, peer));
            Polygon.Add(_last = to);
        }

        // 只在切点提前的一侧延展过渡，剩余圆弧保留原圆心和半径。
        internal void Join(Vec2 origin, Vec2 n1, Vec2 n2, double radius, double before, double after,
                           double limit1, double limit2)
        {
            Vec2 a = n1, b = n2;
            if (before > Eps)
            {
                a = Rotate(n1, limit1, 1);
                Curve(origin + a * radius, n1, a, radius, before, 0);
            }
            if (after > Eps) b = Rotate(n2, limit2, -1);
            Arc(origin, origin + b * radius, radius);
            if (after > Eps)
                Curve(origin + n2 * radius + new Vec2(-n2.Y, n2.X) * after, b, n2, radius, 0, after);
        }

        private static Vec2 Rotate(Vec2 n, double cos, double sign)
        {
            double sin = sign * Math.Sqrt(Math.Max(0, 1 - cos * cos));
            return new(n.X * cos - n.Y * sin, n.X * sin + n.Y * cos);
        }

        private void Curve(Vec2 to, Vec2 n1, Vec2 n2, double radius, double before, double after)
        {
            Vec2 t1 = new(-n1.Y, n1.X), t2 = new(-n2.Y, n2.X);
            double cosHalf = Math.Sqrt(Math.Clamp((1 + Dot(n1, n2)) * .5, 0, 1));
            double handle = 4.0 / 3 * radius * Math.Sqrt((1 - cosHalf) / (1 + cosHalf));
            Vec2 c1 = _last + t1 * (handle + .18 * before);
            Vec2 c2 = to - t2 * (handle + .18 * after);
            Bezier(c1,c2,to);
        }

        // 每个角用两段三次曲线，控制点都在两条接触线的延长线上。
        // 两端曲率为零。中点取内控制点的均值，外控制点比例 2k−1 使中点二阶导数连续。
        internal void Junction(Vec2 vertex, Vec2 to, Vec2 origin, Vec2 n1, Vec2 n2, double radius,
                               double before, double after, double weight)
        {
            Vec2 a = _last;
            const double k = .64;
            var p = a + (vertex-a)*k;
            var q = to + (vertex-to)*k;
            var c1 = a + (vertex-a)*(2*k-1);
            var c2 = to + (vertex-to)*(2*k-1);
            if (weight < 1)
            {
                // 接近第四条边或接触线即将消失，逐渐过渡回原有的内切圆角。
                var n = (n1+n2).WithLength(1);
                var tangent = new Vec2(-n.Y,n.X);
                var middle = origin + n*radius;
                double cos = Math.Sqrt(Math.Clamp((1+Dot(n1,n))*.5,0,1));
                double h = 4.0/3 * radius * Math.Sqrt((1-cos)/(1+cos));
                c1 = c1*weight + (a + new Vec2(-n1.Y,n1.X)*(h+.18*before))*(1-weight);
                c2 = c2*weight + (to - new Vec2(-n2.Y,n2.X)*(h+.18*after))*(1-weight);
                p = p*weight + (middle-tangent*h)*(1-weight);
                q = q*weight + (middle+tangent*h)*(1-weight);
            }
            Bezier(c1,p,(p+q)*.5);
            Bezier(q,c2,to);
        }

        private void Bezier(Vec2 c1, Vec2 c2, Vec2 to)
        {
            Segments.Add(new(to, -1, false, default, -1, c1, c2));
            for (int j = 1; j <= 8; j++)
            {
                double u = j / 8.0, v = 1 - u;
                Polygon.Add(_last * (v*v*v) + c1 * (3*v*v*u) + c2 * (3*v*u*u) + to * (u*u*u));
            }
            _last = to;
        }

        internal void Arc(Vec2 origin, Vec2 to, double radius)
        {
            if (to.DistanceTo(_last) < Eps) return;
            Vec2 a = _last - origin, b = to - origin;
            double turn = Math.Atan2(a.X * b.Y - a.Y * b.X, Dot(a, b));
            if (turn < 0) turn += Math.Tau;
            Segments.Add(new(to, radius, turn > Math.PI + Eps, origin));
            // 大半径外弧也要给内容布局留出准确的边界，弦高控制在 0.2 DIP 内。
            double step = radius > 50 ? Math.Sqrt(1.6 / radius) : .18;
            int count = Math.Max(1, (int)Math.Ceiling(turn / step));
            double cos = Math.Cos(turn / count), sin = Math.Sin(turn / count);
            for (int j = 1; j < count; j++)
            {
                a = new(a.X * cos - a.Y * sin, a.X * sin + a.Y * cos);
                Polygon.Add(origin + a);
            }
            Polygon.Add(_last = to);
        }
    }

    private static double Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;

    // 正常接触使用幂图根轴。极端半径差时只把分界线移到能保护小泡中心的位置。
    // 两侧互换后 t(a,b) + t(b,a) = d，缝宽由两边各退半缝得到。
    public static double Boundary(double a, double b, double d)
    {
        if (d <= Eps) return 0;
        double guard = Math.Min(.65, d / (a + b));
        return Math.Clamp((d * d + (a - b) * (a + b)) / (2 * d),
                          guard * a, Math.Max(guard * a, d - guard * b));
    }

    private static bool Nearby(Neighbour a, Neighbour b, double gap)
    {
        double reach = (1 + MaxGrowth) * (a.Radius + b.Radius) + 2 * gap;
        double d2 = (a.Center - b.Center).LengthSquared;
        return b.Radius >= .5 && d2 > Eps * Eps && d2 < reach * reach;
    }

    private static void Prepare(Neighbour cell, ReadOnlySpan<Neighbour> others, double gap,
                                WallBounds walls, Profile profile)
    {
        var (center, r) = cell;
        if (r < .5) { profile.Reset(center, 0, 0); return; }
        int size = others.Length + 4;
        Span<Plane> planes = size <= 72 ? stackalloc Plane[size] : new Plane[size];
        int count = 0;
        // 扇形仅有两条直墙。正方形的另两条边在弧外，不参与面积补偿。
        if (walls.ArcCenter is not { } origin)
        {
            planes[count++] = new(new(-1, 0), center.X - walls.Left);
            planes[count++] = new(new(1, 0), walls.Right - center.X);
            planes[count++] = new(new(0, -1), center.Y - walls.Top);
            planes[count++] = new(new(0, 1), walls.Bottom - center.Y);
        }
        else
        {
            planes[count++] = origin.X == walls.Left ? new(new(-1, 0), center.X - walls.Left)
                                                    : new(new(1, 0), walls.Right - center.X);
            planes[count++] = origin.Y == walls.Top ? new(new(0, -1), center.Y - walls.Top)
                                                   : new(new(0, 1), walls.Bottom - center.Y);
        }
        for (int index = 0; index < others.Length; index++)
        {
            var other = others[index];
            if (!Nearby(cell, other, gap)) continue;
            var delta = other.Center - center;
            double d = delta.Length;
            double cut = Boundary(r, other.Radius, d);
            // 极端挤压时两边共同收窄缝隙，保持接触面关于根轴对称。
            double inset = Math.Min(gap, .15 * Math.Min(r, other.Radius));
            inset = Math.Min(inset, .45 * Math.Min(cut, d - cut));
            planes[count++] = new(delta / d, cut - inset, index);
        }

        // 只把挤掉的面积补向空闲外缘，不改变根轴或持久化半径。
        double growth = 0, nearest = r;
        for (int i = 0; i < count; ++i)
        {
            double depth = Math.Max(0, 1 - planes[i].Cut / r);
            growth += depth * Math.Sqrt(depth);
            nearest = Math.Min(nearest, planes[i].Cut);
        }
        Vec2 arc = walls.ArcCenter.GetValueOrDefault() - center;
        double arcCut = double.PositiveInfinity;
        double reach = walls.ArcRadius - r * (1 + MaxGrowth);
        if (walls.ArcCenter.HasValue && arc.LengthSquared > reach * reach)
        {
            arcCut = walls.ArcRadius - arc.Length;
            double depth = Math.Max(0, 1 - arcCut / r);
            growth += depth * Math.Sqrt(depth);
            nearest = Math.Min(nearest, arcCut);
        }
        if (nearest <= Eps) { profile.Reset(center, 0, 0); return; }
        double radius = r * (1 + Math.Min(MaxGrowth, .37 * growth));
        double fillet = Math.Min(Math.Min(18, .43 * r), .85 * nearest);
        double inner = radius - fillet;
        profile.Reset(center, radius, fillet);
        bool onArc = arcCut < radius - Eps;
        profile.ArcOrigin = arc;
        profile.ArcRadius = onArc ? walls.ArcRadius : 0;
        double rim = walls.ArcRadius - fillet;
        var edges = profile.Edges;
        for (int i = 0; i < count; ++i)
        {
            var (normal, cut, peer) = planes[i];
            if (cut >= radius - Eps) continue;
            // 内缩直线与内圆的精确交弦，再按其他半平面缩短。
            Vec2 axis = new(-normal.Y, normal.X);
            double offset = cut - fillet;
            Vec2 anchor = normal * offset;
            double high = Math.Sqrt(Math.Max(0, inner * inner - offset * offset)), low = -high;
            if (onArc)
            {
                // 滚圆圆心必须同时位于内缩的扇区圆盘中。
                double along = Dot(arc, axis);
                double normalDistance = offset - Dot(arc, normal);
                double square = rim * rim - normalDistance * normalDistance;
                if (square <= 0) continue;
                double half = Math.Sqrt(square);
                low = Math.Max(low, along - half);
                high = Math.Min(high, along + half);
            }
            for (int j = 0; j < count && high > low + Eps; ++j)
            {
                if (i == j || planes[j].Cut >= radius) continue;
                double slope = Dot(planes[j].N, axis);
                double slack = planes[j].Cut - fillet - Dot(planes[j].N, anchor);
                if (Math.Abs(slope) < 1e-10)
                {
                    if (slack < -Eps || (Math.Abs(slack) <= Eps && j < i)) high = low;
                }
                else if (slope > 0) high = Math.Min(high, slack / slope);
                else low = Math.Max(low, slack / slope);
            }
            if (high - low <= Eps) continue;
            double angle = Math.Atan2(normal.Y, normal.X);
            int slot = edges.Count;
            while (slot > 0 && edges[slot - 1].Angle > angle) --slot;
            Vec2 a = anchor + axis * low, b = anchor + axis * high;
            // 用余弦保存过渡段的最大转角。相邻边各占至多半个角，外圆切点也不能越过。
            // 即使一条边刚好消失，仍按它离端点的距离逐渐放宽，避免圆角突然整段换形。
            double limitA = Math.Max(.45, offset / inner), limitB = limitA;
            for (int j = 0; j < count; j++)
            {
                if (i == j) continue;
                var plane = planes[j];
                double slope = Dot(plane.N, axis);
                if (Math.Abs(slope) < 1e-10) continue;
                double slack = plane.Cut - fillet - Dot(plane.N, slope < 0 ? a : b);
                if (slack > fillet) continue;
                double halfCos = Math.Sqrt(Math.Clamp((1 + Dot(normal, plane.N)) * .5, 0, 1));
                double bound = halfCos - Math.Max(0, slack) / fillet;
                if (slope < 0) limitA = Math.Max(limitA, bound);
                else limitB = Math.Max(limitB, bound);
            }
            if (onArc)
            {
                limitA = RimLimit(a - arc, normal, rim, fillet, limitA);
                limitB = RimLimit(b - arc, normal, rim, fillet, limitB);
            }
            edges.Insert(slot, new(a, b, normal, angle, peer, limitA, limitB));
        }
        if (onArc) AddRim(edges, planes[..count], arc, rim, inner, fillet);
    }

    private static double RimLimit(Vec2 v, Vec2 n, double rim, double fillet, double limit)
    {
        double len = v.Length;
        if (len <= rim - fillet || len <= Eps) return limit;
        double halfCos = Math.Sqrt(Math.Clamp((1 + Dot(n, v) / len) * .5, 0, 1));
        return Math.Max(limit, halfCos - Math.Max(0, rim - len) / fillet);
    }

    // 两个内缩圆相交得到候选弧。扣掉每个幂半平面遮住的区间，允许邻球把弧分成多段。
    private static void AddRim(List<Edge> edges, ReadOnlySpan<Plane> planes, Vec2 arc,
                               double rim, double inner, double fillet)
    {
        double d = arc.Length;
        double half = Math.Acos(Math.Clamp((d*d + rim*rim - inner*inner) / (2*d*rim), -1, 1));
        Vec2 radial = arc / -d;
        Vec2 tangent = new(-radial.Y, radial.X);
        Vec2 Normal(double t) => radial * Math.Cos(t) + tangent * Math.Sin(t);
        Span<(double Lo, double Hi)> ranges = planes.Length < 72
            ? stackalloc (double, double)[planes.Length + 1] : new (double, double)[planes.Length + 1];
        ranges[0] = (-half, half);
        int count = 1;
        foreach (var plane in planes)
        {
            if (plane.Cut - fillet >= inner) continue;
            double cos = (plane.Cut - fillet - Dot(arc, plane.N)) / rim;
            if (cos >= 1) continue;
            if (cos <= -1) return;
            double spread = Math.Acos(cos);
            double angle = Math.Atan2(Dot(plane.N, tangent), Dot(plane.N, radial));
            for (int k = -1; k <= 1; k++)
            {
                double lo = angle + k * Math.Tau - spread, hi = angle + k * Math.Tau + spread;
                if (lo >= half || hi <= -half) continue;
                for (int i = count - 1; i >= 0; i--)
                {
                    var (a,b) = ranges[i];
                    if (hi <= a || lo >= b) continue;
                    if (lo > a)
                    {
                        ranges[i] = (a,lo);
                        if (hi < b) ranges[count++] = (hi,b);
                    }
                    else if (hi < b) ranges[i] = (hi,b);
                    else ranges[i] = ranges[--count];
                }
            }
            if (count == 0) return;
        }

        for (int i = 0; i < count; i++)
        {
            var (a,b) = ranges[i];
            if ((b-a)*rim <= Eps) continue;
            Vec2 n = Normal((a+b)*.5);
            double angle = Math.Atan2(n.Y, n.X);
            int slot = edges.Count;
            while (slot > 0 && edges[slot-1].Angle > angle) --slot;
            edges.Insert(slot, new(arc + Normal(a)*rim, arc + Normal(b)*rim, n, angle, OuterArc, 1, 1));
        }
    }

    private static void Render(Profile profile)
    {
        var edges = profile.Edges;
        var last = profile.LastEdges;
        int n = edges.Count;
        bool changed = profile.Changed || last.Count != n;
        for (int i = 0; !changed && i < n; ++i) changed = edges[i] != last[i];
        if (!changed) return;
        last.Clear();
        last.AddRange(edges);
        var contour = profile.Path;
        contour.Clear();
        Vec2 center = profile.Center;
        double radius = profile.Radius, fillet = profile.Fillet, inner = radius - fillet;
        if (radius < .5) return;
        if (n == 0)
        {
            Vec2 v = new(radius, 0);
            contour.Begin(center + v);
            contour.Arc(center, center - v, radius);
            contour.Arc(center, center + v, radius);
            return;
        }

        Vec2 NormalAt(Edge e, Vec2 point) => e.Peer == OuterArc
            ? (point - profile.ArcOrigin) / (profile.ArcRadius - fillet) : e.N;
        var first = edges[0];
        contour.Begin(center + (first.Peer == OuterArc
            ? first.A + NormalAt(first, first.A) * fillet : first.Start(fillet)));
        for (int i = 0; i < n; ++i)
        {
            Edge edge = edges[i], next = edges[(i + 1) % n];
            Vec2 end = center + edge.B;
            Vec2 start = center + next.A;
            var from = NormalAt(edge, edge.B);
            var to = NormalAt(next, next.A);
            if (edge.Peer == OuterArc)
                contour.Arc(center + profile.ArcOrigin, end + from * fillet, profile.ArcRadius);
            else
                contour.Line(center + edge.End(fillet), edge.Peer);
            if (edge.B.DistanceTo(next.A) <= Eps)
            {
                // 直边交汇，共用一个圆心。内缩后消失的短边完全不参与构造。
                if (edge.Peer >= 0 && next.Peer >= 0 && Dot(from,to) > -.85)
                {
                    Vec2 vertex = edge.B + (from+to)*(fillet/(1+Dot(from,to)));
                    // 控制点限制在原圆与扇区内，避免向外鼓包。
                    double space = radius - vertex.Length;
                    if (profile.ArcRadius > 0)
                        space = Math.Min(space,profile.ArcRadius - (vertex-profile.ArcOrigin).Length);
                    foreach (var other in edges)
                        if (other.Peer != edge.Peer && other.Peer != next.Peer && other.Peer != OuterArc)
                            space = Math.Min(space,fillet - Dot(vertex-other.A,other.N));
                    double weight = Math.Min(Math.Clamp(space/(fillet*.18),0,1), Math.Min(Room(profile,i,false),
                        Room(profile,(i+1)%n,true)));
                    if (weight > Eps)
                    {
                        contour.Junction(center+vertex,center+next.Start(fillet),end,from,to,fillet,
                            edge.TrimB,next.TrimA,weight);
                        continue;
                    }
                }
                contour.Join(end, from, to, fillet, edge.TrimB, next.TrimA, edge.LimitB, next.LimitA);
            }
            else
            {
                // 两条直边之间仍有裸露的原圆弧，两端分别用内切圆接上。
                contour.Join(end, from, edge.B / inner, fillet, edge.TrimB, 0, edge.LimitB, 1);
                contour.Arc(center, center + next.A * (radius / inner), radius);
                contour.Join(start, next.A / inner, to, fillet, 0, next.TrimA, 1, next.LimitA);
            }
        }
    }
}
