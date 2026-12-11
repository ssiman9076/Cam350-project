using Cam.Core.Geometry;

namespace Cam.Core.Model;

/// <summary>
/// 한 이미지(레이어 또는 블록 애퍼처)의 도형을 열 단위로 저장한다.
/// 도형 1억 개를 객체 1억 개로 만들지 않기 위한 구조다. 순서 = 그리는 순서.
/// </summary>
public sealed class FeatureStore
{
    // 도형 열
    public readonly Column<byte> Kind = new();
    public readonly Column<byte> Polarity = new();
    public readonly Column<byte> Flags = new();
    public readonly Column<int> Aperture = new();
    public readonly Column<long> X0 = new();
    public readonly Column<long> Y0 = new();
    public readonly Column<long> X1 = new();
    public readonly Column<long> Y1 = new();
    public readonly Column<long> Cx = new();
    public readonly Column<long> Cy = new();
    public readonly Column<int> Xform = new();
    public readonly Column<int> Attributes = new();
    public readonly Column<int> Region = new();

    // 영역: 영역 → 윤곽 범위, 윤곽 → 꼭짓점 범위
    public readonly Column<int> RegionContourStart = new();
    public readonly Column<int> RegionContourCount = new();
    public readonly Column<int> ContourVertexStart = new();
    public readonly Column<int> ContourVertexCount = new();
    public readonly Column<long> VX = new();
    public readonly Column<long> VY = new();
    public readonly Column<long> VCx = new();
    public readonly Column<long> VCy = new();
    public readonly Column<byte> VSeg = new();

    /// <summary>반복 배열(%SR). 도형 범위를 원본 + 위치 목록으로 저장한다(풀어서 복사하지 않음).</summary>
    public readonly List<StepRepeat> StepRepeats = [];

    public const byte FlagCounterClockwise = 1;

    public int Count => Kind.Count;

    public int RegionCount => RegionContourStart.Count;

    public FeatureView Get(int i) => new(
        (FeatureKind)Kind[i],
        (Polarity)Polarity[i],
        Aperture[i],
        X0[i],
        Y0[i],
        X1[i],
        Y1[i],
        Cx[i],
        Cy[i],
        (Flags[i] & FlagCounterClockwise) != 0,
        Xform[i],
        Attributes[i],
        Region[i]);

    public int AddLine(Polarity polarity, int aperture, Pt a, Pt b, int xform, int attributes)
        => Add(FeatureKind.Line, polarity, aperture, a, b, default, false, xform, attributes, -1);

    public int AddArc(Polarity polarity, int aperture, Pt a, Pt b, Pt center, bool ccw, int xform, int attributes)
        => Add(FeatureKind.Arc, polarity, aperture, a, b, center, ccw, xform, attributes, -1);

    public int AddFlash(Polarity polarity, int aperture, Pt at, int xform, int attributes)
        => Add(FeatureKind.Flash, polarity, aperture, at, at, default, false, xform, attributes, -1);

    /// <summary>영역 추가. 윤곽 목록(각 윤곽은 첫 꼭짓점이 Start)을 받는다.</summary>
    public int AddRegion(Polarity polarity, IReadOnlyList<IReadOnlyList<RegionVertex>> contours, int attributes)
    {
        int region = RegionContourStart.Count;
        RegionContourStart.Add(ContourVertexStart.Count);
        RegionContourCount.Add(contours.Count);
        foreach (IReadOnlyList<RegionVertex> contour in contours)
        {
            ContourVertexStart.Add(VX.Count);
            ContourVertexCount.Add(contour.Count);
            foreach (RegionVertex v in contour)
            {
                VX.Add(v.X);
                VY.Add(v.Y);
                VCx.Add(v.Cx);
                VCy.Add(v.Cy);
                VSeg.Add((byte)v.Segment);
            }
        }
        Pt first = contours.Count > 0 && contours[0].Count > 0 ? new Pt(contours[0][0].X, contours[0][0].Y) : default;
        return Add(FeatureKind.Region, polarity, -1, first, first, default, false, 0, attributes, region);
    }

    public RegionVertex GetVertex(int index) => new(VX[index], VY[index], VCx[index], VCy[index], (SegmentKind)VSeg[index]);

    private int Add(FeatureKind kind, Polarity polarity, int aperture, Pt a, Pt b, Pt c, bool ccw, int xform, int attributes, int region)
    {
        Kind.Add((byte)kind);
        Polarity.Add((byte)polarity);
        Flags.Add(ccw ? FlagCounterClockwise : (byte)0);
        Aperture.Add(aperture);
        X0.Add(a.X);
        Y0.Add(a.Y);
        X1.Add(b.X);
        Y1.Add(b.Y);
        Cx.Add(c.X);
        Cy.Add(c.Y);
        Xform.Add(xform);
        Attributes.Add(attributes);
        Region.Add(region);
        return Kind.Count - 1;
    }
}

/// <summary>영역 윤곽 꼭짓점. 원호 변이면 Cx/Cy가 중심.</summary>
public readonly record struct RegionVertex(long X, long Y, long Cx, long Cy, SegmentKind Segment);

/// <summary>반복 배열 범위: FeatureStart부터 FeatureCount개를 Nx×Ny로, 간격 Dx/Dy(내부 단위)로 반복.</summary>
public readonly record struct StepRepeat(int FeatureStart, int FeatureCount, int Nx, int Ny, long Dx, long Dy);
