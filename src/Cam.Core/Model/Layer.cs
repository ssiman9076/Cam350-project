using Cam.Core.Geometry;

namespace Cam.Core.Model;

public enum LayerType : byte
{
    Unknown = 0,
    Signal,
    Plane,
    SolderMask,
    SilkScreen,
    Paste,
    Drill,
    Rout,
    Coverlay,
    Stiffener,
    Document,
    Outline,
}

public enum LayerSide : byte
{
    None = 0,
    Top,
    Bottom,
    Inner,
}

/// <summary>원본 파일의 좌표 형식(%FS). 다시 쓸 때 참고하지만, 쓰기는 필요한 소수 자리만 다시 고른다.</summary>
public readonly record struct CoordinateFormat(int IntegerDigits, int DecimalDigits);

/// <summary>
/// 레이어 = 거버 파일 하나에 해당하는 이미지. 애퍼처·매크로·변환·속성 표와 도형 저장소를 가진다.
/// </summary>
public sealed class Layer
{
    public string Name { get; set; } = "";

    public LayerType Type { get; set; }

    public LayerSide Side { get; set; }

    /// <summary>원본 파일 단위. 쓰기 기본값.</summary>
    public LengthUnit Unit { get; set; } = LengthUnit.Millimeter;

    public CoordinateFormat SourceFormat { get; set; } = new(4, 6);

    public SortedDictionary<int, Aperture> Apertures { get; } = [];

    public Dictionary<string, ApertureMacro> Macros { get; } = new(StringComparer.Ordinal);

    /// <summary>매크로 정의 순서(쓰기에서 원래 순서를 지킨다).</summary>
    public List<string> MacroOrder { get; } = [];

    public XformTable Xforms { get; } = new();

    public AttributeTable AttributeSets { get; } = new();

    /// <summary>파일 속성(%TF), 원래 순서대로.</summary>
    public List<KeyValuePair<string, string[]>> FileAttributes { get; } = [];

    public FeatureStore Features { get; } = new();

    /// <summary>읽기·계산 중 나온 경고. 원래 파일 위치와 함께.</summary>
    public List<string> Warnings { get; } = [];

    public void AddMacro(ApertureMacro macro)
    {
        if (!Macros.ContainsKey(macro.Name))
        {
            MacroOrder.Add(macro.Name);
        }
        Macros[macro.Name] = macro;
    }

    /// <summary>도형 중심선·꼭짓점 기준 범위(애퍼처 크기 미포함).</summary>
    public Box ComputeCenterlineBounds()
    {
        Box b = Box.Empty;
        FeatureStore f = Features;
        for (int i = 0; i < f.Count; i++)
        {
            b = b.Include(f.X0[i], f.Y0[i]).Include(f.X1[i], f.Y1[i]);
        }
        for (int i = 0; i < f.VX.Count; i++)
        {
            b = b.Include(f.VX[i], f.VY[i]);
        }
        return b;
    }
}

/// <summary>스텝(PCS, Array, Panel). 레이어 묶음 + 하위 스텝 배치.</summary>
public sealed class Step
{
    public string Name { get; set; } = "pcs";

    public List<Layer> Layers { get; } = [];

    public List<StepPlacement> Children { get; } = [];
}

public readonly record struct StepPlacement(string StepName, long X, long Y, decimal Rotation, bool Mirror);

/// <summary>작업 = 한 모델 전체.</summary>
public sealed class Job
{
    public string Name { get; set; } = "";

    public string Customer { get; set; } = "";

    public List<Step> Steps { get; } = [];
}
