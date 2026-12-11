using Cam.Core.Model;
using Clipper2Lib;

namespace Cam.Core.Geometry;

/// <summary>2차원 아핀 변환 (x', y') = (A·x + B·y + Tx, C·x + D·y + Ty).</summary>
public readonly record struct Affine(double A, double B, double C, double D, double Tx, double Ty)
{
    public static readonly Affine Identity = new(1, 0, 0, 1, 0, 0);

    public bool IsIdentity => A == 1 && B == 0 && C == 0 && D == 1 && Tx == 0 && Ty == 0;

    public static Affine Translation(double x, double y) => new(1, 0, 0, 1, x, y);

    /// <summary>
    /// 애퍼처 변환 → 행렬. 거버 규격 순서: 뒤집기(LM) → 회전(LR, 반시계) → 배율(LS).
    /// LM X = X 좌표 부호 반전, LM Y = Y 좌표 부호 반전.
    /// </summary>
    public static Affine FromXform(Xform x)
    {
        double mx = (x.Mirror & Mirror.X) != 0 ? -1 : 1;
        double my = (x.Mirror & Mirror.Y) != 0 ? -1 : 1;
        double rad = (double)x.Rotation * Math.PI / 180.0;
        double c = Math.Cos(rad);
        double s = Math.Sin(rad);
        // 정확한 직각 회전은 삼각함수 오차를 없앤다.
        if (x.Rotation % 90m == 0m)
        {
            int q = (int)(((x.Rotation / 90m) % 4 + 4) % 4);
            (c, s) = q switch { 0 => (1d, 0d), 1 => (0d, 1d), 2 => (-1d, 0d), _ => (0d, -1d) };
        }
        double k = (double)x.Scale;
        return new Affine(k * c * mx, -k * s * my, k * s * mx, k * c * my, 0, 0);
    }

    /// <summary>this를 먼저, 그다음 next를 적용하는 변환.</summary>
    public Affine Then(Affine next) => new(
        next.A * A + next.B * C,
        next.A * B + next.B * D,
        next.C * A + next.D * C,
        next.C * B + next.D * D,
        next.A * Tx + next.B * Ty + next.Tx,
        next.C * Tx + next.D * Ty + next.Ty);

    public bool Flips => A * D - B * C < 0;

    public Point64 Apply(Point64 p) => new(Math.Round(A * p.X + B * p.Y + Tx), Math.Round(C * p.X + D * p.Y + Ty));

    public Paths64 Apply(Paths64 paths)
    {
        if (IsIdentity)
        {
            return paths;
        }
        var result = new Paths64(paths.Count);
        foreach (Path64 path in paths)
        {
            var p = new Path64(path.Count);
            foreach (Point64 pt in path)
            {
                p.Add(Apply(pt));
            }
            if (Flips)
            {
                p.Reverse();
            }
            result.Add(p);
        }
        return result;
    }
}
