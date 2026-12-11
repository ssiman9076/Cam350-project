using Cam.Core;
using Cam.Core.Geometry;
using Cam.Core.Model;

namespace Cam.Cli;

/// <summary>시험용 레이어를 코드로 만든다. 무작위 대신 고정 수열이라 결과가 항상 같다.</summary>
public static class SampleFactory
{
    public static Layer Big(int count)
    {
        var layer = new Layer { Name = "big", Unit = LengthUnit.Millimeter };
        layer.Apertures[10] = new Aperture { Number = 10, Shape = ApertureShape.Circle, SizeX = 10 * Units.PerMicrometer * 5 };
        layer.Apertures[11] = new Aperture { Number = 11, Shape = ApertureShape.Circle, SizeX = 100 * Units.PerMicrometer };
        layer.Apertures[12] = new Aperture { Number = 12, Shape = ApertureShape.Rectangle, SizeX = 300 * Units.PerMicrometer, SizeY = 200 * Units.PerMicrometer };
        layer.Apertures[13] = new Aperture { Number = 13, Shape = ApertureShape.Obround, SizeX = 400 * Units.PerMicrometer, SizeY = 200 * Units.PerMicrometer };
        FeatureStore f = layer.Features;
        f.Kind.EnsureCapacity(count);
        long pitch = 500 * Units.PerMicrometer;
        int side = (int)Math.Ceiling(Math.Sqrt(count));
        int n = 0;
        for (int row = 0; n < count; row++)
        {
            for (int col = 0; col < side && n < count; col++, n++)
            {
                long x = col * pitch, y = row * pitch;
                switch ((row * 7 + col) % 5)
                {
                    case 0:
                        f.AddLine(Polarity.Dark, 10, new Pt(x, y), new Pt(x + pitch, y), 0, 0);
                        break;
                    case 1:
                        f.AddArc(Polarity.Dark, 11, new Pt(x, y), new Pt(x + pitch / 2, y + pitch / 2), new Pt(x + pitch / 2, y), false, 0, 0);
                        break;
                    case 2:
                        f.AddFlash(Polarity.Dark, 12, new Pt(x, y), 0, 0);
                        break;
                    case 3:
                        f.AddFlash(Polarity.Dark, 13, new Pt(x, y), 0, 0);
                        break;
                    default:
                        long d = 160 * Units.PerMicrometer; // 1nm 격자 위, 반지름 d/2도 정확
                        f.AddRegion(Polarity.Dark,
                        [
                            [
                                new RegionVertex(x, y, 0, 0, SegmentKind.Start),
                                new RegionVertex(x + d, y, 0, 0, SegmentKind.Line),
                                new RegionVertex(x + d, y + d, 0, 0, SegmentKind.Line),
                                new RegionVertex(x, y + d, x + d / 2, y + d, SegmentKind.ArcCounterClockwise),
                                new RegionVertex(x, y, 0, 0, SegmentKind.Line),
                            ],
                        ], 0);
                        break;
                }
            }
        }
        return layer;
    }
}
