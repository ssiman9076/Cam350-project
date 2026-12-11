using System.Collections.Immutable;

namespace Cam.Core.Model;

public enum ApertureShape : byte
{
    Circle = 0,
    Rectangle = 1,
    Obround = 2,
    Polygon = 3,
    Macro = 4,
    Block = 5,
}

/// <summary>
/// 애퍼처 정의(%AD, %AB). 크기는 내부 단위, 회전은 파일의 10진 값.
/// 매크로 인자는 파일 단위의 10진 값 그대로(매크로 안 식이 파일 단위로 계산되므로).
/// </summary>
public sealed class Aperture
{
    public required int Number { get; init; }

    public required ApertureShape Shape { get; init; }

    /// <summary>원: 지름. 사각·장원: 가로. 다각형: 외접원 지름.</summary>
    public long SizeX { get; init; }

    /// <summary>사각·장원: 세로.</summary>
    public long SizeY { get; init; }

    /// <summary>표준 애퍼처의 구멍 지름(0 = 없음).</summary>
    public long Hole { get; init; }

    /// <summary>다각형 꼭짓점 수(3~12).</summary>
    public int Vertices { get; init; }

    /// <summary>다각형 회전(도).</summary>
    public decimal Rotation { get; init; }

    public string? MacroName { get; init; }

    public ImmutableArray<decimal> MacroArgs { get; init; } = [];

    /// <summary>블록 애퍼처의 내용.</summary>
    public FeatureStore? Block { get; init; }

    /// <summary>애퍼처 속성(%TA) 묶음 번호.</summary>
    public int Attributes { get; init; }

    public bool IsStandard => Shape is ApertureShape.Circle or ApertureShape.Rectangle or ApertureShape.Obround or ApertureShape.Polygon;

    /// <summary>모양이 같은지(번호·속성 제외). 매크로는 이름과 인자로, 블록은 같은 객체인지로 본다.</summary>
    public bool SameGeometry(Aperture other) =>
        Shape == other.Shape &&
        SizeX == other.SizeX &&
        SizeY == other.SizeY &&
        Hole == other.Hole &&
        Vertices == other.Vertices &&
        Rotation == other.Rotation &&
        string.Equals(MacroName, other.MacroName, StringComparison.Ordinal) &&
        MacroArgs.SequenceEqual(other.MacroArgs);

    public override string ToString() => Shape switch
    {
        ApertureShape.Circle => $"D{Number} C {Units.ToMillimeters(SizeX):0.######}mm",
        ApertureShape.Rectangle => $"D{Number} R {Units.ToMillimeters(SizeX):0.######}x{Units.ToMillimeters(SizeY):0.######}mm",
        ApertureShape.Obround => $"D{Number} O {Units.ToMillimeters(SizeX):0.######}x{Units.ToMillimeters(SizeY):0.######}mm",
        ApertureShape.Polygon => $"D{Number} P {Units.ToMillimeters(SizeX):0.######}mm {Vertices} {Rotation}°",
        ApertureShape.Macro => $"D{Number} {MacroName}({string.Join(',', MacroArgs)})",
        _ => $"D{Number} 블록({Block?.Count ?? 0})",
    };
}
