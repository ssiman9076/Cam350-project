namespace Cam.Core.Geometry;

/// <summary>내부 단위(0.01nm) 정수 좌표.</summary>
public readonly record struct Pt(long X, long Y)
{
    public static Pt operator +(Pt a, Pt b) => new(a.X + b.X, a.Y + b.Y);
    public static Pt operator -(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);

    public override string ToString() => $"({Units.ToMillimeters(X):0.######}, {Units.ToMillimeters(Y):0.######}) mm";
}

/// <summary>정수 축 정렬 사각형. 비어 있으면 MinX &gt; MaxX.</summary>
public readonly record struct Box(long MinX, long MinY, long MaxX, long MaxY)
{
    public static readonly Box Empty = new(long.MaxValue, long.MaxValue, long.MinValue, long.MinValue);

    public bool IsEmpty => MinX > MaxX || MinY > MaxY;

    public long Width => IsEmpty ? 0 : MaxX - MinX;
    public long Height => IsEmpty ? 0 : MaxY - MinY;

    public Box Include(long x, long y) => new(Math.Min(MinX, x), Math.Min(MinY, y), Math.Max(MaxX, x), Math.Max(MaxY, y));

    public Box Include(Box b) => b.IsEmpty ? this : IsEmpty ? b : new(Math.Min(MinX, b.MinX), Math.Min(MinY, b.MinY), Math.Max(MaxX, b.MaxX), Math.Max(MaxY, b.MaxY));

    public Box Inflate(long d) => IsEmpty ? this : new(MinX - d, MinY - d, MaxX + d, MaxY + d);

    public bool Intersects(Box b) => !IsEmpty && !b.IsEmpty && MinX <= b.MaxX && b.MinX <= MaxX && MinY <= b.MaxY && b.MinY <= MaxY;
}
