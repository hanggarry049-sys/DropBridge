using DropBridge2.Core.Model;

namespace DropBridge2.Core.Geometry;

/// <summary>工作区矩形（已扣除任务栏），DIP。Core 不引 WPF，自己带一个。</summary>
public readonly record struct WorkAreaRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>
/// 以角心为原点、"向内为正"的象限坐标系（需求 §5.1）。
/// <code>
/// sx = 角在右侧 ? -1 : +1  ;  sy = 角在下方 ? -1 : +1
/// u  = sx × (p.x − O.x)     ;  v = sy × (p.y − O.y)
/// </code>
/// 所有几何运算都在局部坐标里做，只在渲染/命中测试时才转回世界坐标。
/// </summary>
public readonly record struct SectorFrame(Corner Corner, double Rf, double WallPress)
{
    /// <summary>朝角内侧的 x 方向符号。</summary>
    public double Sx => Corner is Corner.TopRight or Corner.BottomRight ? -1 : 1;

    /// <summary>朝角内侧的 y 方向符号。</summary>
    public double Sy => Corner is Corner.BottomLeft or Corner.BottomRight ? -1 : 1;

    /// <summary>按工作区与 `FanRadiusRatio` 建坐标系（§5.2）。</summary>
    public static SectorFrame FromWorkArea(Corner corner, WorkAreaRect work, double fanRadiusRatio)
        => new(corner, GeometryMath.FanRadius(work.Width, work.Height, fanRadiusRatio), 0.22);

    /// <summary>按工作区与设置建坐标系（`WallPress` 取设置值）。</summary>
    public static SectorFrame FromWorkArea(Corner corner, WorkAreaRect work, double fanRadiusRatio, double wallPress)
        => new(corner, GeometryMath.FanRadius(work.Width, work.Height, fanRadiusRatio), wallPress);

    /// <summary>世界坐标下的角心。</summary>
    public Vec2 Origin(WorkAreaRect work) => Corner switch
    {
        Corner.TopLeft => new Vec2(work.X, work.Y),
        Corner.TopRight => new Vec2(work.Right, work.Y),
        Corner.BottomLeft => new Vec2(work.X, work.Bottom),
        _ => new Vec2(work.Right, work.Bottom),
    };

    /// <summary>世界 → 局部。</summary>
    public Vec2 ToLocal(Vec2 world, Vec2 origin) => new(Sx * (world.X - origin.X), Sy * (world.Y - origin.Y));

    /// <summary>局部 → 世界。</summary>
    public Vec2 ToWorld(Vec2 local, Vec2 origin) => new(origin.X + Sx * local.X, origin.Y + Sy * local.Y);

    // 外弧与直墙采用相同的可压入比例，最终可见轮廓由 SoftCell 约束到弧内。
    public double MaxCenterLength(double r) => Math.Max(0, Rf - GeometryMath.CenterLimit(r, WallPress));

    public Vec2 ClampInto(Vec2 local, double r)
    {
        double maxLen = MaxCenterLength(r);
        double limit = Math.Min(GeometryMath.CenterLimit(r, WallPress), maxLen / Math.Sqrt(2));
        var p = new Vec2(Math.Max(limit, local.X), Math.Max(limit, local.Y));
        if (p.LengthSquared <= maxLen * maxLen) return p;
        p = p.WithLength(maxLen);
        if (p.X >= limit && p.Y >= limit) return p;
        // 同时碰到弧和直墙时直接取交点，避免反复投影后还留在弧外。
        double end = Math.Sqrt(Math.Max(0, maxLen * maxLen - limit * limit));
        return p.X < limit ? new(limit, end) : new(end, limit);
    }

    /// <summary>是否越出扇区弧（FR-12 拖出判定用；不含墙）。</summary>
    public bool IsBeyondArc(Vec2 local, double r) => local.Length + r > Rf + 1e-6;

    /// <summary>到扇区弧的余量（正 = 还在里面）。</summary>
    public double ArcSlack(Vec2 local, double r) => MaxCenterLength(r) - local.Length;

    /// <summary>局部坐标是否满足全部硬约束（含容差）。</summary>
    public bool IsLegal(Vec2 local, double r, double tol = 0.5)
    {
        if (ArcSlack(local, r) < -tol) return false;
        double limit = GeometryMath.CenterLimit(r, WallPress) - tol;
        return local.X >= limit && local.Y >= limit;
    }
}
