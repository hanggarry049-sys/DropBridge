using DropBridge2.Core.Geometry;

namespace DropBridge2.Core.Rendering;

/// <summary>窗口内的直墙和可选的扇形外弧。独立矩形场景仍可只给出四边。</summary>
public readonly record struct WallBounds(double Left, double Top, double Right, double Bottom,
                                         Vec2? ArcCenter = null)
{
    public double ArcRadius => Right - Left;

    public static WallBounds Sector(Vec2 origin, SectorFrame frame)
    {
        var opposite = frame.ToWorld(new(frame.Rf, frame.Rf), origin);
        return new(Math.Min(origin.X, opposite.X), Math.Min(origin.Y, opposite.Y),
            Math.Max(origin.X, opposite.X), Math.Max(origin.Y, opposite.Y), origin);
    }
}

/// <summary>邻居：圆心 + 半径。</summary>
public readonly record struct Neighbour(Vec2 Center, double Radius);

/// <summary>软泡内容的定位与命中检测。</summary>
public static class CellGeometry
{
    /// <summary>面积质心 —— 内容锚点。不能用「最大内切圆心」：那个量对形状变化病态，
    /// 泡被压成细长条时最优点是一整条平坦脊，解会沿长轴游走（原型实测一帧蹿 39px）。</summary>
    public static Vec2 Centroid(IReadOnlyList<Vec2> pts)
    {
        int n = pts.Count;
        if (n == 0) return Vec2.Zero;
        double a2 = 0, cx = 0, cy = 0;
        for (int i = 0; i < n; i++)
        {
            Vec2 p = pts[i], q = pts[(i + 1) % n];
            double cr = p.X * q.Y - q.X * p.Y;
            a2 += cr;
            cx += (p.X + q.X) * cr;
            cy += (p.Y + q.Y) * cr;
        }
        if (Math.Abs(a2) < 1e-9)
        {
            double sx = 0, sy = 0;
            for (int i = 0; i < n; i++) { sx += pts[i].X; sy += pts[i].Y; }
            return new Vec2(sx / n, sy / n);
        }
        return new Vec2(cx / (3 * a2), cy / (3 * a2));
    }

    /// <summary>点到所有**边线段**的最短距离 —— 凸多边形内部即内切半径。
    /// 必须是到边而不是到顶点：被直线削过后最近点常在边中段，只看顶点会高估。</summary>
    public static double InsetAt(Vec2 p, IReadOnlyList<Vec2> pts)
    {
        int n = pts.Count;
        double min = double.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            Vec2 a = pts[i], b = pts[(i + 1) % n];
            double v = DistanceToSegment(p, a, b);
            if (v < min) min = v;
        }
        return double.IsInfinity(min) ? 0 : min;
    }

    public static double DistanceToSegment(Vec2 p, Vec2 a, Vec2 b)
    {
        double vx = b.X - a.X, vy = b.Y - a.Y;
        double l2 = vx * vx + vy * vy;
        double t = l2 > 0 ? ((p.X - a.X) * vx + (p.Y - a.Y) * vy) / l2 : 0;
        t = t < 0 ? 0 : (t > 1 ? 1 : t);
        double dx = p.X - (a.X + vx * t), dy = p.Y - (a.Y + vy * t);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public static bool PointInPolygon(Vec2 p, IReadOnlyList<Vec2> poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            Vec2 pi = poly[i], pj = poly[j];
            if ((pi.Y > p.Y) != (pj.Y > p.Y) &&
                p.X < (pj.X - pi.X) * (p.Y - pi.Y) / (pj.Y - pi.Y) + pi.X)
                inside = !inside;
        }
        return inside;
    }
}
