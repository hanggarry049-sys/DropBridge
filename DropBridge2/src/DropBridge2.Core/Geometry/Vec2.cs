namespace DropBridge2.Core.Geometry;

/// <summary>二维点 / 向量，DIP。</summary>
public readonly record struct Vec2(double X, double Y)
{
    public static readonly Vec2 Zero = new(0, 0);

    public double Length => Math.Sqrt(X * X + Y * Y);

    public double LengthSquared => X * X + Y * Y;

    /// <summary>缩放/反向缩放到指定长度；零向量原样返回（不去猜方向）。</summary>
    public Vec2 WithLength(double length)
    {
        double len = Length;
        return len < 1e-12 ? Zero : new Vec2(X / len * length, Y / len * length);
    }

    public double DistanceTo(Vec2 other) => (this - other).Length;

    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);

    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);

    public static Vec2 operator *(Vec2 a, double k) => new(a.X * k, a.Y * k);

    public static Vec2 operator /(Vec2 a, double k) => new(a.X / k, a.Y / k);

    public override string ToString() => $"({X:F2}, {Y:F2})";
}
