using Cam.Core.Geometry;
using Cam.Core.Model;
using Clipper2Lib;

namespace Cam.Core.Render;

/// <summary>
/// 레이어를 최종 모양(극성 반영)으로 만든다. 도형을 그리는 순서대로 다각형으로 바꾸고,
/// 양각은 합치고 음각은 빼서 쌓는다. 반복 배열(%SR)과 블록 애퍼처(%AB)는 여기서만 풀어서 그린다.
/// </summary>
public sealed class ImageRenderer
{
    private readonly Layer _layer;
    private readonly ShapeBuilder _shapes;

    public ImageRenderer(Layer layer, double tolerance = Units.DefaultTolerance)
    {
        _layer = layer;
        _shapes = new ShapeBuilder(layer, tolerance);
    }

    public IReadOnlyList<string> Warnings => _shapes.Warnings;

    /// <summary>레이어 전체의 최종 모양.</summary>
    public Paths64 Render()
    {
        var composer = new Composer();
        Emit(_layer.Features, Affine.Identity, flip: false, composer);
        return composer.Finish();
    }

    /// <summary>도형 하나(반복·극성 무시)의 모양. 시험·선택 강조용.</summary>
    public Paths64 FeatureShape(FeatureStore store, int i)
    {
        var composer = new Composer();
        EmitFeature(store, i, Affine.Identity, false, composer, forceDark: true);
        return composer.Finish();
    }

    private void Emit(FeatureStore store, Affine transform, bool flip, Composer composer)
    {
        // 반복 배열 범위를 도형 번호로 찾기 쉽게 정리.
        var srByStart = new Dictionary<int, StepRepeat>();
        foreach (StepRepeat sr in store.StepRepeats)
        {
            srByStart[sr.FeatureStart] = sr;
        }
        int i = 0;
        while (i < store.Count)
        {
            if (srByStart.TryGetValue(i, out StepRepeat sr) && sr.FeatureCount > 0)
            {
                for (int iy = 0; iy < sr.Ny; iy++)
                {
                    for (int ix = 0; ix < sr.Nx; ix++)
                    {
                        Affine t = Affine.Translation(ix * (double)sr.Dx, iy * (double)sr.Dy).Then(transform);
                        for (int j = sr.FeatureStart; j < sr.FeatureStart + sr.FeatureCount; j++)
                        {
                            EmitFeature(store, j, t, flip, composer, forceDark: false);
                        }
                    }
                }
                i = sr.FeatureStart + sr.FeatureCount;
                continue;
            }
            EmitFeature(store, i, transform, flip, composer, forceDark: false);
            i++;
        }
    }

    private void EmitFeature(FeatureStore s, int i, Affine transform, bool flip, Composer composer, bool forceDark)
    {
        var kind = (FeatureKind)s.Kind[i];
        bool clear = !forceDark && (((Polarity)s.Polarity[i] == Polarity.Clear) ^ flip);
        var a = new Pt(s.X0[i], s.Y0[i]);
        switch (kind)
        {
            case FeatureKind.Flash:
            {
                if (!_layer.Apertures.TryGetValue(s.Aperture[i], out Aperture? ap))
                {
                    _shapes.Warnings.Add($"도형 #{i}: 정의되지 않은 애퍼처 D{s.Aperture[i]}를 건너뜁니다.");
                    return;
                }
                if (ap.Shape == ApertureShape.Block && ap.Block is not null)
                {
                    // 블록: 내용 도형을 하나씩 다시 그린다(음각 플래시면 내용 극성이 뒤집힌다).
                    Affine inner = Affine.FromXform(_layer.Xforms[s.Xform[i]]).Then(Affine.Translation(a.X, a.Y)).Then(transform);
                    Emit(ap.Block, inner, flip ^ ((Polarity)s.Polarity[i] == Polarity.Clear), composer);
                    return;
                }
                Paths64 shape = ShapeBuilder.Translate(_shapes.FlashShape(s.Aperture[i], s.Xform[i]), a.X, a.Y);
                composer.Add(transform.Apply(shape), clear);
                return;
            }
            case FeatureKind.Line when !_layer.Apertures.ContainsKey(s.Aperture[i]):
            case FeatureKind.Arc when !_layer.Apertures.ContainsKey(s.Aperture[i]):
                _shapes.Warnings.Add($"도형 #{i}: 정의되지 않은 애퍼처 D{s.Aperture[i]}를 건너뜁니다.");
                return;
            case FeatureKind.Line:
                composer.Add(transform.Apply(_shapes.Line(a, new Pt(s.X1[i], s.Y1[i]), s.Aperture[i], s.Xform[i])), clear);
                return;
            case FeatureKind.Arc:
                composer.Add(transform.Apply(_shapes.Arc(a, new Pt(s.X1[i], s.Y1[i]), new Pt(s.Cx[i], s.Cy[i]), (s.Flags[i] & FeatureStore.FlagCounterClockwise) != 0, s.Aperture[i], s.Xform[i])), clear);
                return;
            case FeatureKind.Region:
                composer.Add(transform.Apply(_shapes.Region(s, s.Region[i])), clear);
                return;
        }
    }

    /// <summary>같은 극성이 이어지는 동안 모았다가 한 번에 합치거나 뺀다.</summary>
    private sealed class Composer
    {
        private Paths64 _result = [];
        private readonly Paths64 _batch = [];
        private bool _batchClear;

        public void Add(Paths64 shape, bool clear)
        {
            if (shape.Count == 0)
            {
                return;
            }
            if (_batch.Count > 0 && clear != _batchClear)
            {
                Flush();
            }
            _batchClear = clear;
            _batch.AddRange(shape);
        }

        public Paths64 Finish()
        {
            Flush();
            return _result;
        }

        private void Flush()
        {
            if (_batch.Count == 0)
            {
                return;
            }
            _result = _batchClear
                ? Clipper.Difference(_result, _batch, FillRule.NonZero)
                : Clipper.Union(_result, _batch, FillRule.NonZero);
            _batch.Clear();
        }
    }
}
