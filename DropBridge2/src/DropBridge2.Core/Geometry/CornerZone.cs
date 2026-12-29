using DropBridge2.Core.Model;

namespace DropBridge2.Core.Geometry;

/// <summary>球心坐标相对气泡布局原点，红圈圆心在工作区的实际角落。</summary>
public readonly record struct CornerZone(Vec2 Origin, double Radius)
{
    public const double Inset = 8;
    public static readonly Vec2 ScreenCorner = new(-Inset, -Inset);

    public static CornerZone For(AppSettings settings, double wallPress)
    {
        var radius = GeometryMath.KillRadius(settings.BubbleRadiusMin, wallPress, settings.KillRadiusScale);
        // 留白也占据屏幕空间。确保贴住两面墙的最小气泡能进入红圈。
        var nearest = Math.Sqrt(2) * (Inset + GeometryMath.CenterLimit(settings.BubbleRadiusMin, wallPress));
        return new(ScreenCorner, Math.Max(radius, nearest));
    }

    public bool Contains(Vec2 center)
    {
        var relative = center - Origin;
        return relative.X >= 0 && relative.Y >= 0 && relative.LengthSquared <= Radius * Radius + 1e-8;
    }
}
