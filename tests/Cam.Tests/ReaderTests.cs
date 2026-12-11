using Cam.Core;
using Cam.Core.Model;
using Cam.IO.Gerber;

namespace Cam.Tests;

public class ReaderTests
{
    [Fact]
    public void LeadingZeroOmissionAndNegativeCoordinates()
    {
        Layer l = TestUtil.Mm("%ADD10C,0.1*%\nD10*\nX-1500000Y250000D03*");
        FeatureView f = l.Features.Get(0);
        Assert.Equal(-150_000_000, f.X0); // -1.5 mm
        Assert.Equal(25_000_000, f.Y0); // 0.25 mm
    }

    [Fact]
    public void TrailingZeroOmissionPadsRight()
    {
        Layer l = GerberReader.Read("%FSTAX24Y24*%\n%MOIN*%\n%ADD10C,0.01*%\nD10*\nX01Y0025D03*\nM02*");
        FeatureView f = l.Features.Get(0);
        Assert.Equal(Units.PerInch, f.X0); // "01" → 010000 → 1.0000 in
        Assert.Equal(Units.PerInch / 4, f.Y0); // "0025" → 002500 → 2.4 형식 00.2500 → 0.25 in
    }

    [Fact]
    public void ModalCoordinatesKeepPreviousAxis()
    {
        Layer l = TestUtil.Mm("%ADD10C,0.1*%\nD10*\nX1000000Y2000000D02*\nG01X3000000D01*\nY4000000D01*");
        Assert.Equal(2, l.Features.Count);
        FeatureView b = l.Features.Get(1);
        Assert.Equal((300_000_000L, 200_000_000L, 300_000_000L, 400_000_000L), (b.X0, b.Y0, b.X1, b.Y1));
    }

    [Fact]
    public void SingleQuadrantArcFindsCenter()
    {
        // (0,1) → (1,0) 시계 방향, 중심은 (0,0). G74에서 I/J는 부호가 없다.
        Layer l = TestUtil.Mm("%ADD10C,0.1*%\nD10*\nG74*\nX0Y1000000D02*\nG02X1000000Y0I0J1000000D01*");
        FeatureView a = l.Features.Get(0);
        Assert.Equal((0L, 0L), (a.Cx, a.Cy));
        Assert.Empty(l.Warnings);
    }

    [Fact]
    public void MultiQuadrantArcUsesSignedOffsets()
    {
        Layer l = TestUtil.Mm("%ADD10C,0.1*%\nD10*\nG75*\nX1000000Y0D02*\nG03X-1000000Y0I-1000000J0D01*");
        FeatureView a = l.Features.Get(0);
        Assert.Equal((0L, 0L, true), (a.Cx, a.Cy, a.CounterClockwise));
    }

    [Fact]
    public void ApertureDefinitionsAreExact()
    {
        Layer l = TestUtil.Mm("%ADD10C,0.254X0.1*%\n%ADD11R,1.27X0.635*%\n%ADD12P,1.5X6X30X0.4*%");
        Assert.Equal(25_400_000, l.Apertures[10].SizeX);
        Assert.Equal(10_000_000, l.Apertures[10].Hole);
        Assert.Equal((127_000_000L, 63_500_000L), (l.Apertures[11].SizeX, l.Apertures[11].SizeY));
        Assert.Equal((6, 30m), (l.Apertures[12].Vertices, l.Apertures[12].Rotation));
    }

    [Fact]
    public void AttributesAttachToApertureAndObjects()
    {
        Layer l = TestUtil.Mm("%TA.AperFunction,SMDPad,CuDef*%\n%ADD10R,1X1*%\n%TD*%\n%TO.N,GND*%\n%TO.P,U1,3*%\nD10*\nX0Y0D03*\n%TD.N*%\nX1000000D03*");
        Assert.Equal("SMDPad,CuDef", string.Join(',', l.AttributeSets[l.Apertures[10].Attributes].Items[".AperFunction"]));
        AttributeSet first = l.AttributeSets[l.Features.Attributes[0]];
        AttributeSet second = l.AttributeSets[l.Features.Attributes[1]];
        Assert.Equal(2, first.Count);
        Assert.Equal("GND", first.Items[".N"][0]);
        Assert.Single(second.Items);
        Assert.True(second.Items.ContainsKey(".P"));
    }

    [Fact]
    public void MacroExpressionPrecedence()
    {
        var m = ApertureMacro.Parse("T", ["$3=$1+$2x2", "1,1,($1+$2)x2/4,$3,-$2"]);
        MacroPrimitive p = m.Evaluate([1m, 3m]).Single();
        Assert.Equal([1m, 2m, 7m, -3m], p.Values);
    }

    [Fact]
    public void UnclosedRegionIsClosedWithWarning()
    {
        Layer l = TestUtil.Mm("G36*\nX0Y0D02*\nG01X1000000D01*\nY1000000D01*\nG37*");
        Assert.Equal(1, l.Features.RegionCount);
        Assert.Contains(l.Warnings, w => w.Contains("닫히지 않은", StringComparison.Ordinal));
    }

    [Fact]
    public void BrokenCommandDoesNotStopReading()
    {
        Layer l = TestUtil.Mm("%ADD10C,0.1*%\nD10*\nX1A2D03*\nX1000000Y0D03*");
        Assert.Equal(1, l.Features.Count);
        Assert.NotEmpty(l.Warnings);
    }
}
