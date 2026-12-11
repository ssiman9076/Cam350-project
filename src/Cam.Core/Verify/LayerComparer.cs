using Cam.Core.Model;

namespace Cam.Core.Verify;

/// <summary>
/// 두 레이어가 도형 단위로 똑같은지 본다: 단위와 무관한 내부 좌표, 애퍼처 모양, 매크로, 변환 값,
/// 속성 내용(번호가 아니라 내용), 영역 꼭짓점, 반복 배열까지. 다르면 처음 몇 곳을 알려준다.
/// </summary>
public static class LayerComparer
{
    public static FeatureDiff Compare(Layer a, Layer b, int maxReports = 20)
    {
        var diffs = new List<string>();
        void Report(string s)
        {
            if (diffs.Count < maxReports)
            {
                diffs.Add(s);
            }
        }

        // 파일 속성
        if (a.FileAttributes.Count != b.FileAttributes.Count)
        {
            Report($"파일 속성 수 {a.FileAttributes.Count} ≠ {b.FileAttributes.Count}");
        }
        else
        {
            for (int i = 0; i < a.FileAttributes.Count; i++)
            {
                if (a.FileAttributes[i].Key != b.FileAttributes[i].Key || !a.FileAttributes[i].Value.SequenceEqual(b.FileAttributes[i].Value))
                {
                    Report($"파일 속성 {i}: {a.FileAttributes[i].Key} ≠ {b.FileAttributes[i].Key}");
                }
            }
        }

        // 매크로
        foreach (string name in a.MacroOrder)
        {
            if (!b.Macros.TryGetValue(name, out ApertureMacro? mb))
            {
                Report($"매크로 {name} 없음");
                continue;
            }
            if (!a.Macros[name].BodyText.SequenceEqual(mb.BodyText))
            {
                Report($"매크로 {name} 본문 다름");
            }
        }

        // 애퍼처
        foreach ((int num, Aperture apA) in a.Apertures)
        {
            if (!b.Apertures.TryGetValue(num, out Aperture? apB))
            {
                Report($"D{num} 없음");
                continue;
            }
            if (!apA.SameGeometry(apB))
            {
                Report($"D{num} 모양 다름: {apA} ≠ {apB}");
            }
            if (!a.AttributeSets[apA.Attributes].Equals(b.AttributeSets[apB.Attributes]))
            {
                Report($"D{num} 속성 다름: [{a.AttributeSets[apA.Attributes]}] ≠ [{b.AttributeSets[apB.Attributes]}]");
            }
            if (apA.Block is not null)
            {
                if (apB.Block is null)
                {
                    Report($"D{num} 블록 내용 없음");
                }
                else
                {
                    CompareStores(a, b, apA.Block, apB.Block, $"D{num} 블록 ", Report);
                }
            }
        }
        if (b.Apertures.Count != a.Apertures.Count)
        {
            Report($"애퍼처 수 {a.Apertures.Count} ≠ {b.Apertures.Count}");
        }

        int featureDiffs = CompareStores(a, b, a.Features, b.Features, "", Report);
        return new FeatureDiff(diffs.Count == 0, a.Features.Count, featureDiffs, diffs);
    }

    private static int CompareStores(Layer la, Layer lb, FeatureStore a, FeatureStore b, string prefix, Action<string> report)
    {
        int count = 0;
        if (a.Count != b.Count)
        {
            report($"{prefix}도형 수 {a.Count} ≠ {b.Count}");
            count++;
        }
        int n = Math.Min(a.Count, b.Count);
        for (int i = 0; i < n; i++)
        {
            FeatureView fa = a.Get(i);
            FeatureView fb = b.Get(i);
            string? why = null;
            if (fa.Kind != fb.Kind)
            {
                why = $"종류 {fa.Kind} ≠ {fb.Kind}";
            }
            else if (fa.Polarity != fb.Polarity)
            {
                why = $"극성 {fa.Polarity} ≠ {fb.Polarity}";
            }
            else if (fa.Kind != FeatureKind.Region && fa.Aperture != fb.Aperture)
            {
                why = $"애퍼처 D{fa.Aperture} ≠ D{fb.Aperture}";
            }
            else if (fa.X0 != fb.X0 || fa.Y0 != fb.Y0 || fa.X1 != fb.X1 || fa.Y1 != fb.Y1)
            {
                why = $"좌표 ({fa.X0},{fa.Y0})-({fa.X1},{fa.Y1}) ≠ ({fb.X0},{fb.Y0})-({fb.X1},{fb.Y1})";
            }
            else if (fa.Kind == FeatureKind.Arc && (fa.Cx != fb.Cx || fa.Cy != fb.Cy || fa.CounterClockwise != fb.CounterClockwise))
            {
                why = $"원호 중심·방향 ({fa.Cx},{fa.Cy},{fa.CounterClockwise}) ≠ ({fb.Cx},{fb.Cy},{fb.CounterClockwise})";
            }
            else if (fa.Kind != FeatureKind.Region && !la.Xforms[fa.Xform].Equals(lb.Xforms[fb.Xform]))
            {
                why = $"변환 {la.Xforms[fa.Xform]} ≠ {lb.Xforms[fb.Xform]}";
            }
            else if (!la.AttributeSets[fa.Attributes].Equals(lb.AttributeSets[fb.Attributes]))
            {
                why = $"속성 [{la.AttributeSets[fa.Attributes]}] ≠ [{lb.AttributeSets[fb.Attributes]}]";
            }
            else if (fa.Kind == FeatureKind.Region)
            {
                why = CompareRegion(a, fa.Region, b, fb.Region);
            }
            if (why is not null)
            {
                report($"{prefix}도형 #{i} ({fa.Kind}): {why}");
                count++;
            }
        }
        if (!a.StepRepeats.SequenceEqual(b.StepRepeats))
        {
            report($"{prefix}반복 배열 다름: {a.StepRepeats.Count} ≠ {b.StepRepeats.Count}");
            count++;
        }
        return count;
    }

    private static string? CompareRegion(FeatureStore a, int ra, FeatureStore b, int rb)
    {
        int ca = a.RegionContourCount[ra], cb = b.RegionContourCount[rb];
        if (ca != cb)
        {
            return $"윤곽 수 {ca} ≠ {cb}";
        }
        for (int k = 0; k < ca; k++)
        {
            int ia = a.RegionContourStart[ra] + k, ib = b.RegionContourStart[rb] + k;
            int na = a.ContourVertexCount[ia], nb = b.ContourVertexCount[ib];
            if (na != nb)
            {
                return $"윤곽 {k} 꼭짓점 수 {na} ≠ {nb}";
            }
            int va = a.ContourVertexStart[ia], vb = b.ContourVertexStart[ib];
            for (int v = 0; v < na; v++)
            {
                RegionVertex x = a.GetVertex(va + v), y = b.GetVertex(vb + v);
                bool arc = x.Segment is SegmentKind.ArcClockwise or SegmentKind.ArcCounterClockwise;
                if (x.X != y.X || x.Y != y.Y || x.Segment != y.Segment || (arc && (x.Cx != y.Cx || x.Cy != y.Cy)))
                {
                    return $"윤곽 {k} 꼭짓점 {v}: {x} ≠ {y}";
                }
            }
        }
        return null;
    }
}

/// <summary>도형 비교 결과: 같은지, 도형 수, 다른 도형 수, 처음 몇 곳의 설명.</summary>
public sealed record FeatureDiff(bool Same, int FeatureCount, int DifferentFeatures, IReadOnlyList<string> Details);
