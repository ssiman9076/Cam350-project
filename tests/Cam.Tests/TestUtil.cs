using Cam.Core;
using Cam.Core.Model;
using Cam.Core.Render;
using Cam.IO.Gerber;
using Clipper2Lib;

namespace Cam.Tests;

internal static class TestUtil
{
    public const double Mm2 = (double)Units.PerMillimeter * Units.PerMillimeter;

    public static string RepoRoot()
    {
        string? d = AppContext.BaseDirectory;
        while (d is not null && !File.Exists(Path.Combine(d, "CamEngine.slnx")))
        {
            d = Path.GetDirectoryName(d);
        }
        return d ?? throw new InvalidOperationException("저장소 루트를 찾지 못했습니다.");
    }

    public static string Sample(string name) => Path.Combine(RepoRoot(), "samples", name);

    /// <summary>mm 4.6 형식 머리말을 붙인 거버 본문.</summary>
    public static Layer Mm(string body) => GerberReader.Read("%FSLAX46Y46*%\n%MOMM*%\n" + body + "\nM02*\n");

    public static double AreaMm2(Layer layer, double tolerance = Units.DefaultTolerance)
        => Math.Abs(Clipper.Area(new ImageRenderer(layer, tolerance).Render())) / Mm2;

    /// <summary>
    /// 원호를 나눈 다각형은 실제보다 조금 작다. 그 차이는 둘레(mm) × 허용 오차(0.1µm = 1e-4mm)를 넘지 않는다.
    /// </summary>
    public static void NearArc(double expected, double actual, double perimeterMm)
    {
        double bound = perimeterMm * (Units.DefaultTolerance / (double)Units.PerMillimeter);
        Assert.True(actual <= expected + 1e-12 && expected - actual <= bound, $"기대 {expected}, 실제 {actual}, 허용 {bound}");
    }

    /// <summary>원호가 없거나 오차를 따로 다루는 모양의 상대 오차 비교.</summary>
    public static void Near(double expected, double actual, double relative = 1e-4)
        => Assert.True(Math.Abs(expected - actual) <= Math.Abs(expected) * relative + 1e-12, $"기대 {expected}, 실제 {actual}");
}
