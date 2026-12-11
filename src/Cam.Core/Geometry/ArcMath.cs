using Clipper2Lib;

namespace Cam.Core.Geometry;

/// <summary>
/// 원호 계산. 원호는 저장·출력 때는 쪼개지 않고, 불리언·오프셋처럼 선분이 필요한 계산 직전에만
/// "허용 오차" 기준으로 나눈다(CAM350의 각도 고정 분할과 달리 원 크기와 상관없이 오차가 같다).
/// </summary>
public static class ArcMath
{
    public const double TwoPi = Math.PI * 2;

    /// <summary>
    /// 반지름 r, 휩쓴 각 sweep(라디안)을 허용 오차 tol 이하로 나누는 조각 수.
    /// n = 올림(sweep ÷ 2·acos(1 − tol/r)). 원 한 바퀴는 최소 8조각.
    /// </summary>
    public static int SegmentCount(double radius, double sweep, double tolerance)
    {
        if (radius <= 0 || sweep <= 0)
        {
            return 1;
        }
        double step = tolerance >= radius ? Math.PI / 2 : 2 * Math.Acos(1 - tolerance / radius);
        int n = (int)Math.Ceiling(sweep / step - 1e-9);
        int min = (int)Math.Ceiling(sweep / (TwoPi / 8) - 1e-9);
        return Math.Clamp(Math.Max(n, min), 1, 1 << 20);
    }

    /// <summary>시작·끝·중심·방향으로 휩쓴 각(0 초과 2π 이하). 시작 = 끝이면 완전한 원(2π).</summary>
    public static double Sweep(Pt start, Pt end, Pt center, bool ccw)
    {
        if (start == end)
        {
            return TwoPi;
        }
        double a0 = Math.Atan2(start.Y - center.Y, start.X - center.X);
        double a1 = Math.Atan2(end.Y - center.Y, end.X - center.X);
        double s = ccw ? a1 - a0 : a0 - a1;
        while (s <= 0)
        {
            s += TwoPi;
        }
        while (s > TwoPi)
        {
            s -= TwoPi;
        }
        return s;
    }

    /// <summary>
    /// 원호 위 점들(시작·끝 정확히 포함). 시작·끝 반지름이 조금 다르면 그 사이를 고르게 잇는다.
    /// includeStart = false면 시작점을 빼고 넣는다(윤곽을 이어 붙일 때).
    /// </summary>
    public static void AppendArc(Path64 path, Pt start, Pt end, Pt center, bool ccw, double tolerance, bool includeStart = true)
    {
        double r0 = Distance(start, center);
        double r1 = start == end ? r0 : Distance(end, center);
        double sweep = Sweep(start, end, center, ccw);
        int n = SegmentCount(Math.Max(r0, r1), sweep, tolerance);
        double a0 = Math.Atan2(start.Y - center.Y, start.X - center.X);
        double dir = ccw ? 1 : -1;
        if (includeStart)
        {
            path.Add(new Point64(start.X, start.Y));
        }
        for (int i = 1; i < n; i++)
        {
            double t = (double)i / n;
            double a = a0 + dir * sweep * t;
            double r = r0 + (r1 - r0) * t;
            path.Add(new Point64(center.X + Math.Round(r * Math.Cos(a)), center.Y + Math.Round(r * Math.Sin(a))));
        }
        if (start != end || !includeStart)
        {
            path.Add(new Point64(end.X, end.Y));
        }
    }

    /// <summary>중심 c, 반지름 r, 각 a0에서 a0+sweep까지(라디안, 반시계 +) 점들.</summary>
    public static void AppendCircleArc(Path64 path, double cx, double cy, double r, double a0, double sweep, double tolerance)
    {
        int n = SegmentCount(r, Math.Abs(sweep), tolerance);
        for (int i = 0; i <= n; i++)
        {
            double a = a0 + sweep * i / n;
            path.Add(new Point64(Math.Round(cx + r * Math.Cos(a)), Math.Round(cy + r * Math.Sin(a))));
        }
    }

    public static Path64 Circle(double cx, double cy, double r, double tolerance)
    {
        int n = SegmentCount(r, TwoPi, tolerance);
        var p = new Path64(n);
        for (int i = 0; i < n; i++)
        {
            double a = TwoPi * i / n;
            p.Add(new Point64(Math.Round(cx + r * Math.Cos(a)), Math.Round(cy + r * Math.Sin(a))));
        }
        return p;
    }

    public static double Distance(Pt a, Pt b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>볼록 껍질(단조 사슬). 반시계 방향으로 돌려준다.</summary>
    public static Path64 ConvexHull(List<Point64> points)
    {
        points.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        var hull = new List<Point64>(points.Count * 2);
        for (int pass = 0; pass < 2; pass++)
        {
            int start = hull.Count;
            IEnumerable<Point64> seq = pass == 0 ? points : Enumerable.Reverse(points);
            foreach (Point64 p in seq)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], p) <= 0)
                {
                    hull.RemoveAt(hull.Count - 1);
                }
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        return new Path64(hull);
    }

    private static double Cross(Point64 o, Point64 a, Point64 b) => ((double)a.X - o.X) * ((double)b.Y - o.Y) - ((double)a.Y - o.Y) * ((double)b.X - o.X);
}
