using Cam.Core.Geometry;
using Clipper2Lib;

namespace Cam.Core.Verify;

/// <summary>두 최종 모양을 겹쳐 다른 부분(XOR)을 찾는다.</summary>
public static class ImageCompare
{
    public static GeometryDiff Xor(Paths64 a, Paths64 b, double areaToleranceMm2 = 0)
    {
        Paths64 diff = Clipper.Xor(a, b, FillRule.NonZero);
        double area = Math.Abs(Clipper.Area(diff));
        double mm2 = area / ((double)Units.PerMillimeter * Units.PerMillimeter);
        Box box = Box.Empty;
        foreach (Path64 p in diff)
        {
            foreach (Point64 q in p)
            {
                box = box.Include(q.X, q.Y);
            }
        }
        double areaA = Math.Abs(Clipper.Area(a)) / ((double)Units.PerMillimeter * Units.PerMillimeter);
        return new GeometryDiff(mm2, diff.Count, box, areaA, mm2 <= areaToleranceMm2);
    }
}

/// <summary>XOR 결과: 다른 면적(mm²), 조각 수, 다른 부분 범위, 기준 모양 면적(mm²), 같다고 볼 수 있는지.</summary>
public readonly record struct GeometryDiff(double DiffAreaMm2, int DiffPieces, Box DiffBounds, double AreaMm2, bool Same);
