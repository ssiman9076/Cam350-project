namespace Cam.Core.Model;

public enum FeatureKind : byte
{
    /// <summary>직선 그리기 (D01, G01).</summary>
    Line = 0,

    /// <summary>원호 그리기 (D01, G02/G03). 시작=끝이면 완전한 원.</summary>
    Arc = 1,

    /// <summary>플래시 (D03).</summary>
    Flash = 2,

    /// <summary>영역 (G36/G37). 윤곽은 RegionTable에.</summary>
    Region = 3,
}

public enum Polarity : byte
{
    Dark = 0,
    Clear = 1,
}

/// <summary>도형 한 개를 읽기 쉽게 꺼낸 값. 저장은 열 단위(FeatureStore)로 한다.</summary>
public readonly record struct FeatureView(
    FeatureKind Kind,
    Polarity Polarity,
    int Aperture,
    long X0,
    long Y0,
    long X1,
    long Y1,
    long Cx,
    long Cy,
    bool CounterClockwise,
    int Xform,
    int Attributes,
    int Region);

/// <summary>영역 윤곽의 변 종류. 각 꼭짓점은 "이 점까지 오는 변"의 종류를 가진다.</summary>
public enum SegmentKind : byte
{
    /// <summary>윤곽의 시작점.</summary>
    Start = 0,
    Line = 1,
    ArcClockwise = 2,
    ArcCounterClockwise = 3,
}
