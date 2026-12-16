namespace GoodPixel.Core.Geometry;

public readonly record struct Vec2(double X, double Y)
{
    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);

    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);

    public static Vec2 operator *(Vec2 a, double s) => new(a.X * s, a.Y * s);

    public double Length => Math.Sqrt((X * X) + (Y * Y));

    public static double Distance(Vec2 a, Vec2 b) => (a - b).Length;

    public static Vec2 Midpoint(Vec2 a, Vec2 b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y);
}

public readonly record struct GridCell(int X, int Y);
