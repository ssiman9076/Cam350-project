namespace Cam.Core;

/// <summary>파일이 쓰는 길이 단위.</summary>
public enum LengthUnit : byte
{
    Millimeter = 0,
    Inch = 1,
}

/// <summary>
/// 엔진 내부 길이 단위: 1 = 0.01nm (10 피코미터).
/// <para>
/// mm 소수 8자리, inch 소수 7자리까지 정수로 정확히 떨어진다
/// (1mm = 1e8, 1in = 2.54e9). 64비트 정수라 ±92,000km까지 담기고,
/// 1m 판넬(1e11)도 Clipper2 최대 좌표(약 4.6e18)보다 한참 작다.
/// </para>
/// </summary>
public static class Units
{
    public const long PerMillimeter = 100_000_000L;
    public const long PerInch = 2_540_000_000L;
    public const long PerMicrometer = 100_000L;
    public const long PerNanometer = 100L;

    /// <summary>계산·비교의 기본 허용 오차 0.1µm.</summary>
    public const long DefaultTolerance = 10_000L;

    public static long PerUnit(LengthUnit unit) => unit == LengthUnit.Inch ? PerInch : PerMillimeter;

    /// <summary>파일 단위의 10진 값 → 내부 단위. 정확히 떨어지지 않으면 가장 가까운 값(0.5는 0에서 먼 쪽).</summary>
    public static long FromDecimal(decimal value, LengthUnit unit)
    {
        decimal scaled = value * PerUnit(unit);
        return (long)decimal.Round(scaled, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>파일 단위의 10진 값 → 내부 단위가 정확히 떨어지는지.</summary>
    public static bool IsExact(decimal value, LengthUnit unit)
    {
        decimal scaled = value * PerUnit(unit);
        return scaled == decimal.Truncate(scaled);
    }

    /// <summary>내부 단위 → 파일 단위의 정확한 10진 값(inch는 무한소수가 될 수 있어 28자리에서 반올림).</summary>
    public static decimal ToDecimal(long units, LengthUnit unit) => (decimal)units / PerUnit(unit);

    public static double ToMillimeters(long units) => units / (double)PerMillimeter;

    public static long FromMillimeters(double mm) => (long)Math.Round(mm * PerMillimeter, MidpointRounding.AwayFromZero);

    /// <summary>
    /// 정수 좌표 N(소수 decimals자리 고정 소수점)을 내부 단위로 바꿀 때 곱하는 수.
    /// mm는 decimals ≤ 8, inch는 ≤ 7이면 정수로 정확하다.
    /// </summary>
    public static long CoordinateFactor(LengthUnit unit, int decimals)
    {
        long per = PerUnit(unit);
        long pow = Pow10(decimals);
        if (per % pow != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(decimals), $"소수 {decimals}자리는 {unit}에서 정확히 표현할 수 없습니다.");
        }
        return per / pow;
    }

    /// <summary>
    /// 같은 내부 값으로 되돌아오는 가장 짧은 10진 표현(파일 단위). 쓰기에서 애퍼처 크기 등에 쓴다.
    /// </summary>
    public static decimal ShortestDecimal(long units, LengthUnit unit, int maxDecimals = 12)
    {
        decimal exact = ToDecimal(units, unit);
        for (int d = 0; d <= maxDecimals; d++)
        {
            decimal candidate = decimal.Round(exact, d, MidpointRounding.AwayFromZero);
            if (FromDecimal(candidate, unit) == units)
            {
                return candidate;
            }
        }
        return decimal.Round(exact, maxDecimals, MidpointRounding.AwayFromZero);
    }

    public static long Pow10(int n)
    {
        if (n < 0 || n > 18)
        {
            throw new ArgumentOutOfRangeException(nameof(n));
        }
        long r = 1;
        for (int i = 0; i < n; i++)
        {
            r *= 10;
        }
        return r;
    }
}
