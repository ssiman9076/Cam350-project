using Cam.Core.Geometry;
using Cam.Core.Model;
using Clipper2Lib;

namespace Cam.Core.Render;

/// <summary>
/// 애퍼처·도형을 다각형(Clipper2 Paths64)으로 바꾼다. 원점 기준 모양을 만들고 위치로 옮긴다.
/// 원호는 허용 오차(Tolerance) 기준으로만 나눈다. 결과는 겹침이 정리된(합집합) 다각형이다.
/// </summary>
public sealed class ShapeBuilder
{
    private readonly Layer _layer;
    private readonly Dictionary<(int Aperture, int Xform), Paths64> _flashCache = [];
    private readonly Dictionary<(string Macro, string Args), Paths64> _macroCache = new();

    public ShapeBuilder(Layer layer, double tolerance = Units.DefaultTolerance)
    {
        _layer = layer;
        Tolerance = tolerance;
    }

    public double Tolerance { get; }

    /// <summary>계산 중 나온 경고(지원하지 않는 매크로 원시 도형 등).</summary>
    public List<string> Warnings { get; } = [];

    /// <summary>원점 기준 플래시 모양(애퍼처 변환 적용).</summary>
    public Paths64 FlashShape(int aperture, int xform)
    {
        if (_flashCache.TryGetValue((aperture, xform), out Paths64? cached))
        {
            return cached;
        }
        Aperture ap = GetAperture(aperture);
        Paths64 shape = ap.Shape switch
        {
            ApertureShape.Circle => WithHole(new Paths64 { ArcMath.Circle(0, 0, ap.SizeX / 2.0, Tolerance) }, ap.Hole),
            ApertureShape.Rectangle => WithHole(new Paths64 { Rect(ap.SizeX, ap.SizeY) }, ap.Hole),
            ApertureShape.Obround => WithHole(new Paths64 { Obround(ap.SizeX, ap.SizeY) }, ap.Hole),
            ApertureShape.Polygon => WithHole(new Paths64 { RegularPolygon(0, 0, ap.SizeX / 2.0, ap.Vertices, (double)ap.Rotation) }, ap.Hole),
            ApertureShape.Macro => MacroShape(ap),
            _ => [],
        };
        Xform x = _layer.Xforms[xform];
        if (!x.IsIdentity)
        {
            shape = Affine.FromXform(x).Apply(shape);
        }
        _flashCache[(aperture, xform)] = shape;
        return shape;
    }

    /// <summary>직선 그리기: 시작·끝에 놓인 애퍼처 모양의 볼록 껍질(원이면 캡슐).</summary>
    public Paths64 Line(Pt a, Pt b, int aperture, int xform)
    {
        Aperture ap = GetAperture(aperture);
        if (ap.Shape == ApertureShape.Circle)
        {
            double r = ap.SizeX / 2.0 * (double)_layer.Xforms[xform].Scale;
            return [Capsule(a, b, r)];
        }
        if (ap.Shape is ApertureShape.Macro or ApertureShape.Block)
        {
            Warnings.Add($"{ap} 로 그리기(D01)는 규격 밖입니다. 양 끝 모양의 볼록 껍질로 근사합니다.");
        }
        Paths64 shape = FlashShape(aperture, xform);
        var pts = new List<Point64>();
        foreach (Path64 p in shape)
        {
            foreach (Point64 q in p)
            {
                pts.Add(new Point64(q.X + a.X, q.Y + a.Y));
                pts.Add(new Point64(q.X + b.X, q.Y + b.Y));
            }
        }
        return pts.Count < 3 ? [] : [ArcMath.ConvexHull(pts)];
    }

    /// <summary>원호 그리기. 원 애퍼처면 정확한 고리 부채꼴 + 둥근 끝, 아니면 조각마다 껍질 합집합.</summary>
    public Paths64 Arc(Pt a, Pt b, Pt c, bool ccw, int aperture, int xform)
    {
        Aperture ap = GetAperture(aperture);
        double r = ArcMath.Distance(a, c);
        if (ap.Shape == ApertureShape.Circle)
        {
            double w = ap.SizeX / 2.0 * (double)_layer.Xforms[xform].Scale;
            if (w <= 0)
            {
                return [];
            }
            if (r > w)
            {
                return ArcBand(a, b, c, ccw, r, w);
            }
        }
        // 일반: 중심선을 나누고 조각마다 직선 그리기 후 합집합.
        var center = new Path64();
        ArcMath.AppendArc(center, a, b, c, ccw, Tolerance);
        var parts = new Paths64();
        for (int i = 1; i < center.Count; i++)
        {
            parts.AddRange(Line(new Pt(center[i - 1].X, center[i - 1].Y), new Pt(center[i].X, center[i].Y), aperture, xform));
        }
        return Clipper.Union(parts, FillRule.NonZero);
    }

    /// <summary>영역: 윤곽마다 원호를 나눠 다각형으로 만들고 합친다(잘라 들어간 구멍 포함).</summary>
    public Paths64 Region(FeatureStore store, int region)
    {
        int c0 = store.RegionContourStart[region];
        int cn = store.RegionContourCount[region];
        var all = new Paths64();
        for (int ci = c0; ci < c0 + cn; ci++)
        {
            int v0 = store.ContourVertexStart[ci];
            int vn = store.ContourVertexCount[ci];
            var path = new Path64(vn);
            Pt prev = default;
            for (int vi = v0; vi < v0 + vn; vi++)
            {
                RegionVertex v = store.GetVertex(vi);
                var p = new Pt(v.X, v.Y);
                if (v.Segment is SegmentKind.ArcClockwise or SegmentKind.ArcCounterClockwise)
                {
                    ArcMath.AppendArc(path, prev, p, new Pt(v.Cx, v.Cy), v.Segment == SegmentKind.ArcCounterClockwise, Tolerance, includeStart: false);
                }
                else
                {
                    path.Add(new Point64(p.X, p.Y));
                }
                prev = p;
            }
            if (path.Count >= 3)
            {
                all.AddRange(Clipper.Union([path], FillRule.NonZero));
            }
        }
        return all.Count <= 1 ? all : Clipper.Union(all, FillRule.NonZero);
    }

    public static Paths64 Translate(Paths64 shape, long dx, long dy)
    {
        if (dx == 0 && dy == 0)
        {
            return shape;
        }
        var result = new Paths64(shape.Count);
        foreach (Path64 p in shape)
        {
            var q = new Path64(p.Count);
            foreach (Point64 pt in p)
            {
                q.Add(new Point64(pt.X + dx, pt.Y + dy));
            }
            result.Add(q);
        }
        return result;
    }

    private Aperture GetAperture(int number) =>
        _layer.Apertures.TryGetValue(number, out Aperture? ap) ? ap : throw new InvalidOperationException($"정의되지 않은 애퍼처 D{number}");

    private Path64 Capsule(Pt a, Pt b, double r)
    {
        if (a == b)
        {
            return ArcMath.Circle(a.X, a.Y, r, Tolerance);
        }
        double ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
        var path = new Path64();
        ArcMath.AppendCircleArc(path, b.X, b.Y, r, ang - Math.PI / 2, Math.PI, Tolerance);
        ArcMath.AppendCircleArc(path, a.X, a.Y, r, ang + Math.PI / 2, Math.PI, Tolerance);
        return path;
    }

    /// <summary>반지름 r 원호를 폭 2w 원 애퍼처로 그린 모양(바깥 원호, 끝 반원, 안쪽 원호, 시작 반원).</summary>
    private Paths64 ArcBand(Pt a, Pt b, Pt c, bool ccw, double r, double w)
    {
        double sweep = ArcMath.Sweep(a, b, c, ccw);
        if (a == b)
        {
            var outer = ArcMath.Circle(c.X, c.Y, r + w, Tolerance);
            var inner = ArcMath.Circle(c.X, c.Y, r - w, Tolerance);
            inner.Reverse();
            return Clipper.Union([outer, inner], FillRule.NonZero);
        }
        double a0 = Math.Atan2(a.Y - c.Y, a.X - c.X);
        double a1 = Math.Atan2(b.Y - c.Y, b.X - c.X);
        if (!ccw)
        {
            // 시계 방향은 끝에서 시작으로 가는 반시계 원호와 같은 모양.
            (a0, a1) = (a1, a0);
            (a, b) = (b, a);
        }
        var path = new Path64();
        ArcMath.AppendCircleArc(path, c.X, c.Y, r + w, a0, sweep, Tolerance);
        ArcMath.AppendCircleArc(path, b.X, b.Y, w, a0 + sweep, Math.PI, Tolerance);
        ArcMath.AppendCircleArc(path, c.X, c.Y, r - w, a0 + sweep, -sweep, Tolerance);
        ArcMath.AppendCircleArc(path, a.X, a.Y, w, a0 + Math.PI, Math.PI, Tolerance);
        return Clipper.Union([path], FillRule.NonZero);
    }

    private static Path64 Rect(long w, long h)
    {
        long x = w / 2, y = h / 2;
        long x2 = w - x, y2 = h - y;
        return [new Point64(-x, -y), new Point64(x2, -y), new Point64(x2, y2), new Point64(-x, y2)];
    }

    private Path64 Obround(long w, long h)
    {
        var p = new Path64();
        if (w == h)
        {
            return ArcMath.Circle(0, 0, w / 2.0, Tolerance);
        }
        if (w > h)
        {
            double r = h / 2.0, d = (w - h) / 2.0;
            ArcMath.AppendCircleArc(p, d, 0, r, -Math.PI / 2, Math.PI, Tolerance);
            ArcMath.AppendCircleArc(p, -d, 0, r, Math.PI / 2, Math.PI, Tolerance);
        }
        else
        {
            double r = w / 2.0, d = (h - w) / 2.0;
            ArcMath.AppendCircleArc(p, 0, d, r, 0, Math.PI, Tolerance);
            ArcMath.AppendCircleArc(p, 0, -d, r, Math.PI, Math.PI, Tolerance);
        }
        return p;
    }

    private static Path64 RegularPolygon(double cx, double cy, double r, int n, double rotationDeg)
    {
        var p = new Path64(n);
        double rot = rotationDeg * Math.PI / 180;
        for (int i = 0; i < n; i++)
        {
            double a = rot + ArcMath.TwoPi * i / n;
            p.Add(new Point64(Math.Round(cx + r * Math.Cos(a)), Math.Round(cy + r * Math.Sin(a))));
        }
        return p;
    }

    private Paths64 WithHole(Paths64 shape, long hole)
    {
        if (hole <= 0)
        {
            return shape;
        }
        return Clipper.Difference(shape, [ArcMath.Circle(0, 0, hole / 2.0, Tolerance)], FillRule.NonZero);
    }

    // ---------- 매크로 ----------

    private Paths64 MacroShape(Aperture ap)
    {
        string key = string.Join(',', ap.MacroArgs);
        if (_macroCache.TryGetValue((ap.MacroName!, key), out Paths64? cached))
        {
            return cached;
        }
        if (!_layer.Macros.TryGetValue(ap.MacroName!, out ApertureMacro? macro))
        {
            throw new InvalidOperationException($"정의되지 않은 매크로 {ap.MacroName}");
        }
        double k = Units.PerUnit(_layer.Unit);
        Paths64 acc = [];
        foreach (MacroPrimitive prim in macro.Evaluate(ap.MacroArgs))
        {
            (Paths64 shape, bool exposureOn) = MacroPrimitiveShape(prim, k, macro.Name);
            if (shape.Count == 0)
            {
                continue;
            }
            acc = exposureOn ? Clipper.Union(acc, shape, FillRule.NonZero) : Clipper.Difference(acc, shape, FillRule.NonZero);
        }
        _macroCache[(ap.MacroName!, key)] = acc;
        return acc;
    }

    private (Paths64 Shape, bool On) MacroPrimitiveShape(MacroPrimitive prim, double k, string macroName)
    {
        decimal[] v = prim.Values;
        double V(int i) => i < v.Length ? (double)v[i] : 0;
        bool On() => v.Length == 0 || v[0] != 0m;
        double Rot(int i) => i < v.Length ? (double)v[i] : 0;
        switch (prim.Code)
        {
            case 1: // 원: 노출, 지름, 중심 x, y, [회전]
            {
                Path64 c = ArcMath.Circle(V(2) * k, V(3) * k, V(1) * k / 2, Tolerance);
                return (Rotate([c], Rot(4)), On());
            }
            case 2:
            case 20: // 벡터 선: 노출, 폭, 시작 x, y, 끝 x, y, 회전
            {
                double w = V(1) * k / 2;
                double sx = V(2) * k, sy = V(3) * k, ex = V(4) * k, ey = V(5) * k;
                double len = Math.Sqrt((ex - sx) * (ex - sx) + (ey - sy) * (ey - sy));
                if (len == 0 || w == 0)
                {
                    return ([], On());
                }
                double nx = -(ey - sy) / len * w, ny = (ex - sx) / len * w;
                Path64 p = [P(sx + nx, sy + ny), P(sx - nx, sy - ny), P(ex - nx, ey - ny), P(ex + nx, ey + ny)];
                return (Rotate(Clipper.Union([p], FillRule.NonZero), Rot(6)), On());
            }
            case 21: // 중심 사각형: 노출, 가로, 세로, 중심 x, y, 회전
            {
                double w = V(1) * k / 2, h = V(2) * k / 2, cx = V(3) * k, cy = V(4) * k;
                Path64 p = [P(cx - w, cy - h), P(cx + w, cy - h), P(cx + w, cy + h), P(cx - w, cy + h)];
                return (Rotate([p], Rot(5)), On());
            }
            case 22: // (옛) 왼쪽 아래 사각형: 노출, 가로, 세로, 왼쪽 아래 x, y, 회전
            {
                double w = V(1) * k, h = V(2) * k, x = V(3) * k, y = V(4) * k;
                Path64 p = [P(x, y), P(x + w, y), P(x + w, y + h), P(x, y + h)];
                return (Rotate([p], Rot(5)), On());
            }
            case 4: // 외곽선: 노출, n, (x, y)×(n+1), 회전
            {
                int n = (int)V(1);
                var p = new Path64(n + 1);
                for (int i = 0; i <= n; i++)
                {
                    p.Add(P(V(2 + 2 * i) * k, V(3 + 2 * i) * k));
                }
                return (Rotate(Clipper.Union([p], FillRule.NonZero), Rot(4 + 2 * n)), On());
            }
            case 5: // 다각형: 노출, 꼭짓점 수, 중심 x, y, 지름, 회전
            {
                Path64 p = RegularPolygon(V(2) * k, V(3) * k, V(4) * k / 2, Math.Max(3, (int)V(1)), 0);
                return (Rotate([p], Rot(5)), On());
            }
            case 6: // (옛) 모아레: 중심 x, y, 바깥 지름, 고리 두께, 간격, 최대 고리 수, 십자 두께, 십자 길이, 회전
            {
                double cx = V(0) * k, cy = V(1) * k, od = V(2) * k, t = V(3) * k, gap = V(4) * k, ct = V(6) * k / 2, cl = V(7) * k / 2;
                int rings = (int)V(5);
                var acc = new Paths64();
                double ro = od / 2;
                for (int i = 0; i < rings && ro > 0; i++)
                {
                    double ri = Math.Max(0, ro - t);
                    Path64 outer = ArcMath.Circle(cx, cy, ro, Tolerance);
                    acc.Add(outer);
                    if (ri > 0)
                    {
                        Path64 inner = ArcMath.Circle(cx, cy, ri, Tolerance);
                        inner.Reverse();
                        acc.Add(inner);
                    }
                    ro = ri - gap;
                }
                acc.Add([P(cx - cl, cy - ct), P(cx + cl, cy - ct), P(cx + cl, cy + ct), P(cx - cl, cy + ct)]);
                acc.Add([P(cx - ct, cy - cl), P(cx + ct, cy - cl), P(cx + ct, cy + cl), P(cx - ct, cy + cl)]);
                return (Rotate(Clipper.Union(acc, FillRule.NonZero), Rot(8)), true);
            }
            case 7: // 써멀: 중심 x, y, 바깥 지름, 안쪽 지름, 틈 두께, 회전
            {
                double cx = V(0) * k, cy = V(1) * k, ro = V(2) * k / 2, ri = V(3) * k / 2, g = V(4) * k / 2;
                Path64 outer = ArcMath.Circle(cx, cy, ro, Tolerance);
                Path64 inner = ArcMath.Circle(cx, cy, ri, Tolerance);
                Paths64 ring = Clipper.Difference([outer], [inner], FillRule.NonZero);
                double e = ro + 1;
                Paths64 cross =
                [
                    [P(cx - e, cy - g), P(cx + e, cy - g), P(cx + e, cy + g), P(cx - e, cy + g)],
                    [P(cx - g, cy - e), P(cx + g, cy - e), P(cx + g, cy + e), P(cx - g, cy + e)],
                ];
                return (Rotate(Clipper.Difference(ring, cross, FillRule.NonZero), Rot(5)), true);
            }
            default:
                Warnings.Add($"매크로 {macroName}: 지원하지 않는 원시 도형 코드 {prim.Code}를 건너뜁니다.");
                return ([], true);
        }
    }

    private static Point64 P(double x, double y) => new(Math.Round(x), Math.Round(y));

    private static Paths64 Rotate(Paths64 shape, double deg)
    {
        if (deg == 0)
        {
            return shape;
        }
        decimal d = (decimal)deg;
        return Affine.FromXform(new Xform(Mirror.None, d, 1m)).Apply(shape);
    }
}
