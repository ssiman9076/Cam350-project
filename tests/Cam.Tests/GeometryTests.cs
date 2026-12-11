using Cam.Core;
using Cam.Core.Model;

namespace Cam.Tests;

/// <summary>답을 아는 모양의 면적으로 그리기·합성이 맞는지 본다.</summary>
public class GeometryTests
{
    [Fact]
    public void CircleFlashArea()
        => TestUtil.NearArc(Math.PI * 0.5 * 0.5, TestUtil.AreaMm2(TestUtil.Mm("%ADD10C,1*%\nD10*\nX0Y0D03*")), Math.PI);

    [Fact]
    public void RectangleWithHole()
        => TestUtil.Near(2 * 1 - Math.PI * 0.2 * 0.2, TestUtil.AreaMm2(TestUtil.Mm("%ADD10R,2X1X0.4*%\nD10*\nX0Y0D03*")));

    [Fact]
    public void ObroundArea()
        => TestUtil.NearArc(2 * 1 + Math.PI * 0.5 * 0.5 - 1 * 1, TestUtil.AreaMm2(TestUtil.Mm("%ADD10O,2X1*%\nD10*\nX0Y0D03*")), Math.PI + 2);

    [Fact]
    public void HexagonArea()
        => TestUtil.Near(3 * Math.Sqrt(3) / 2 * 1 * 1, TestUtil.AreaMm2(TestUtil.Mm("%ADD10P,2X6*%\nD10*\nX0Y0D03*")), 1e-6);

    [Fact]
    public void RoundLineIsCapsule()
        => TestUtil.Near(10 * 0.2 + Math.PI * 0.1 * 0.1, TestUtil.AreaMm2(TestUtil.Mm("%ADD10C,0.2*%\nD10*\nX0Y0D02*\nG01X10000000D01*")));

    [Fact]
    public void SquareLineIsSweptRectangle()
        // 사각 애퍼처 1x1을 (0,0)→(3,4)로 끌면: 사각형 1 + 이동 방향 폭(|dx|·1 + |dy|·1) × ... = 1 + 3 + 4
        => TestUtil.Near(1 + 3 + 4, TestUtil.AreaMm2(TestUtil.Mm("%ADD10R,1X1*%\nD10*\nX0Y0D02*\nG01X3000000Y4000000D01*")), 1e-9);

    [Fact]
    public void HalfCircleArcBand()
    {
        // 반지름 5, 폭 0.2 반원 + 양 끝 반원 둘(= 원 하나)
        double expected = Math.PI * 5 * 0.2 + Math.PI * 0.1 * 0.1;
        TestUtil.Near(expected, TestUtil.AreaMm2(TestUtil.Mm("%ADD10C,0.2*%\nD10*\nG75*\nX5000000Y0D02*\nG03X-5000000Y0I-5000000J0D01*")));
    }

    [Fact]
    public void FullCircleArcIsRing()
    {
        double expected = Math.PI * (5.1 * 5.1 - 4.9 * 4.9);
        TestUtil.Near(expected, TestUtil.AreaMm2(TestUtil.Mm("%ADD10C,0.2*%\nD10*\nG75*\nX5000000Y0D02*\nG02I-5000000J0D01*")));
    }

    [Fact]
    public void ClockwiseAndCounterClockwiseCoverDifferentHalves()
    {
        string head = "%ADD10C,0.2*%\nD10*\nG75*\nX5000000Y0D02*\n";
        double ccw = TestUtil.AreaMm2(TestUtil.Mm(head + "G03X-5000000Y0I-5000000J0D01*\n%LPD*%"));
        // 같은 반원 띠에 반대 방향 원호를 음각으로 겹치면 끝 원만 남는다.
        double both = TestUtil.AreaMm2(TestUtil.Mm(head + "G03X-5000000Y0I-5000000J0D01*\n%LPC*%\nX5000000Y0D02*\nG02X-5000000Y0I-5000000J0D01*"));
        Assert.True(both > ccw * 0.9, "시계 방향 원호는 아래쪽 반원이라 위쪽 띠를 거의 지우지 않아야 한다");
    }

    [Fact]
    public void RegionWithArcEdge()
    {
        // 10x10 사각형 위에 반지름 5 반원 지붕
        string body = "G75*\nG36*\nX0Y0D02*\nG01X10000000D01*\nY10000000D01*\nG03X0Y10000000I-5000000J0D01*\nG01Y0D01*\nG37*";
        TestUtil.Near(100 + Math.PI * 25 / 2, TestUtil.AreaMm2(TestUtil.Mm(body)));
    }

    [Fact]
    public void CutInHoleIsEmpty()
        => TestUtil.Near(100 - 16, TestUtil.AreaMm2(CutIn()), 1e-9);

    private static Layer CutIn() => TestUtil.Mm(
        "G36*\nX0Y0D02*\nG01X10000000D01*\nY10000000D01*\nX0D01*\nY5000000D01*\nX3000000D01*\nY7000000D01*\nX7000000D01*\nY3000000D01*\nX3000000D01*\nY5000000D01*\nX0D01*\nY0D01*\nG37*");

    [Fact]
    public void ClearPolaritySubtractsOnlyEarlierObjects()
    {
        // 2x2 사각 → 음각 1x1 → 양각 0.5x0.5: 4 − 1 + 0.25
        Layer l = TestUtil.Mm("%ADD10R,2X2*%\n%ADD11R,1X1*%\n%ADD12R,0.5X0.5*%\nD10*\nX0Y0D03*\n%LPC*%\nD11*\nX0Y0D03*\n%LPD*%\nD12*\nX0Y0D03*");
        TestUtil.Near(4 - 1 + 0.25, TestUtil.AreaMm2(l), 1e-9);
    }

    [Fact]
    public void StepRepeatMultipliesArea()
    {
        Layer l = TestUtil.Mm("%ADD10R,1X1*%\n%SRX3Y2I5J5*%\nD10*\nX0Y0D03*\n%SR*%");
        Assert.Equal(1, l.Features.Count);
        TestUtil.Near(6, TestUtil.AreaMm2(l), 1e-9);
    }

    [Fact]
    public void BlockFlashReplaysContentWithTransform()
    {
        // 블록: 2x1 사각에 0.5x0.5 구멍(음각). 90° 회전해 두 번 플래시.
        Layer l = TestUtil.Mm("%ADD10R,2X1*%\n%ADD11R,0.5X0.5*%\n%ABD20*%\nD10*\nX0Y0D03*\n%LPC*%\nD11*\nX0Y0D03*\n%LPD*%\n%AB*%\nD20*\n%LR90*%\nX0Y0D03*\nX10000000Y0D03*");
        TestUtil.Near(2 * (2 - 0.25), TestUtil.AreaMm2(l), 1e-9);
        Assert.Equal(ApertureShape.Block, l.Apertures[20].Shape);
    }

    [Fact]
    public void RotationAndScaleTransformFlash()
    {
        Layer l = TestUtil.Mm("%ADD10R,2X1*%\n%LR45*%\n%LS2*%\nD10*\nX0Y0D03*");
        TestUtil.Near(4 * 2 * 1, TestUtil.AreaMm2(l), 1e-6);
    }

    [Fact]
    public void ThermalMacroArea()
    {
        // 바깥 1, 안쪽 0.6, 틈 0.2: 고리에서 십자 틈 4개를 뺀 면적은 고리 면적보다 작다.
        Layer l = TestUtil.Mm("%AMT*\n7,0,0,1,0.6,0.2,0*%\n%ADD10T*%\nD10*\nX0Y0D03*");
        double ring = Math.PI * (0.25 - 0.09);
        double area = TestUtil.AreaMm2(l);
        Assert.InRange(area, ring * 0.6, ring * 0.85);
    }

    [Fact]
    public void MacroExposureOffMakesHole()
    {
        Layer l = TestUtil.Mm("%AMD*\n1,1,$1,0,0*\n1,0,$2,0,0*%\n%ADD10D,1X0.5*%\nD10*\nX0Y0D03*");
        // 바깥 원은 작아지고 구멍도 작아져 오차가 양쪽으로 생긴다: 상대 0.1%.
        TestUtil.Near(Math.PI * (0.25 - 0.0625), TestUtil.AreaMm2(l), 1e-3);
    }
}
