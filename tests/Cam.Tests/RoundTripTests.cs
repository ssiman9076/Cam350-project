using Cam.Cli;
using Cam.Core;
using Cam.Core.Model;
using Cam.Core.Render;
using Cam.Core.Verify;
using Cam.IO.Gerber;

namespace Cam.Tests;

/// <summary>읽기 → 쓰기 → 다시 읽기: 도형이 똑같고 모양 XOR이 0이어야 한다.</summary>
public class RoundTripTests
{
    public static TheoryData<string> Samples => new() { "basic_mm.gbr", "macros_inch.gbr", "blocks_sr_transforms.gbr", "legacy_rs274.gbr" };

    [Theory]
    [MemberData(nameof(Samples))]
    public void DefaultWriterIsLossless(string name) => AssertRoundTrip(GerberReader.ReadFile(TestUtil.Sample(name)), GerberWriteOptions.Default);

    [Theory]
    [MemberData(nameof(Samples))]
    public void CompactWriterIsLosslessAndSmaller(string name)
    {
        string path = TestUtil.Sample(name);
        Layer a = GerberReader.ReadFile(path);
        string text = AssertRoundTrip(a, GerberWriteOptions.Compact);
        Assert.True(text.Length < new FileInfo(path).Length, $"{text.Length} < {new FileInfo(path).Length}");
    }

    [Fact]
    public void CompactUsesOnlyNeededDecimals()
    {
        // 모든 좌표가 0.001mm 격자 → 소수 3자리면 충분
        Layer l = TestUtil.Mm("%ADD10C,0.1*%\nD10*\nX1234000Y-5000D03*");
        string text = GerberWriter.WriteString(l, GerberWriteOptions.Compact);
        Assert.Contains("%FSLAX23Y23*%", text, StringComparison.Ordinal);
        Assert.Contains("X1234Y-5D03*", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ArcsStayArcs()
    {
        Layer l = GerberReader.ReadFile(TestUtil.Sample("basic_mm.gbr"));
        string text = GerberWriter.WriteString(l);
        Assert.Contains("G02", text, StringComparison.Ordinal);
        Assert.Contains("G03", text, StringComparison.Ordinal);
    }

    [Fact]
    public void MillimeterToInchWhenExact()
    {
        // 0.0254mm 배수 좌표는 inch로도 정확하다.
        Layer l = TestUtil.Mm("%ADD10C,0.254*%\nD10*\nX2540000Y254000D03*");
        GerberWriteReport r;
        using (var ms = new MemoryStream())
        {
            r = GerberWriter.Write(l, ms, GerberWriteOptions.Default with { Unit = LengthUnit.Inch });
            Layer b = GerberReader.Read(ms.ToArray());
            Assert.True(LayerComparer.Compare(l, b).Same);
        }
        Assert.True(r.Exact);
    }

    [Fact]
    public void SubNanometerCoordinatesAreReportedAsRounded()
    {
        // 0.000000333mm는 어떤 거버 형식(소수 6자리)으로도 정확히 쓸 수 없다 → 반올림하고 알린다.
        var l = new Layer { Unit = LengthUnit.Millimeter };
        l.Apertures[10] = new Aperture { Number = 10, Shape = ApertureShape.Circle, SizeX = Units.PerMillimeter / 10 };
        l.Features.AddFlash(Polarity.Dark, 10, new Cam.Core.Geometry.Pt(Units.PerMillimeter / 3, 0), 0, 0);
        using var ms = new MemoryStream();
        GerberWriteReport r = GerberWriter.Write(l, ms);
        Assert.False(r.Exact);
        Assert.NotEmpty(r.Warnings);
        Assert.Equal(6, r.DecimalDigits);
    }

    [Fact]
    public void GeneratedLayerRoundTrips()
    {
        Layer a = SampleFactory.Big(20_000);
        AssertRoundTrip(a, GerberWriteOptions.Default, xor: false);
    }

    [Fact]
    public void ReaderIsDeterministic()
    {
        byte[] data = File.ReadAllBytes(TestUtil.Sample("basic_mm.gbr"));
        Assert.Equal(GerberWriter.WriteString(GerberReader.Read(data)), GerberWriter.WriteString(GerberReader.Read(data)));
    }

    private static string AssertRoundTrip(Layer a, GerberWriteOptions options, bool xor = true)
    {
        string text = GerberWriter.WriteString(a, options);
        Layer b = GerberReader.Read(text);
        Assert.Empty(b.Warnings);
        FeatureDiff fd = LayerComparer.Compare(a, b);
        Assert.True(fd.Same, string.Join("\n", fd.Details));
        if (xor)
        {
            GeometryDiff g = ImageCompare.Xor(new ImageRenderer(a).Render(), new ImageRenderer(b).Render());
            Assert.True(g.Same, $"XOR {g.DiffAreaMm2} mm²");
            Assert.True(g.AreaMm2 > 0);
        }
        return text;
    }
}
