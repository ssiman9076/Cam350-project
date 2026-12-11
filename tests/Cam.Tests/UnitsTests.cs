using Cam.Core;
using Cam.Core.Geometry;

namespace Cam.Tests;

public class UnitsTests
{
    [Theory]
    [InlineData(LengthUnit.Millimeter, 6, 100)]
    [InlineData(LengthUnit.Millimeter, 3, 100_000)]
    [InlineData(LengthUnit.Inch, 6, 2_540)]
    [InlineData(LengthUnit.Inch, 4, 254_000)]
    public void CoordinateFactorIsExact(LengthUnit unit, int dec, long factor)
        => Assert.Equal(factor, Units.CoordinateFactor(unit, dec));

    [Fact]
    public void SevenInchDecimalsAreStillIntegers() => Assert.Equal(254, Units.CoordinateFactor(LengthUnit.Inch, 7));

    [Theory]
    [InlineData("0.254", LengthUnit.Millimeter)]
    [InlineData("0.0001", LengthUnit.Inch)]
    [InlineData("25.4", LengthUnit.Millimeter)]
    [InlineData("1.234567", LengthUnit.Inch)]
    public void DecimalRoundTripIsExact(string text, LengthUnit unit)
    {
        decimal v = decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        long u = Units.FromDecimal(v, unit);
        Assert.True(Units.IsExact(v, unit));
        Assert.Equal(v, Units.ShortestDecimal(u, unit));
    }

    [Fact]
    public void ShortestDecimalFindsShortForm()
    {
        // 0.0393700787 inch = 1.0000000 mm 근처: 반올림된 내부 값에서 가장 짧은 표기를 찾는다.
        long u = Units.FromDecimal(0.0393700787m, LengthUnit.Inch);
        decimal back = Units.ShortestDecimal(u, LengthUnit.Inch);
        Assert.Equal(u, Units.FromDecimal(back, LengthUnit.Inch));
    }

    [Fact]
    public void SegmentCountDependsOnRadiusNotFixedAngle()
    {
        double tol = Units.DefaultTolerance;
        int small = ArcMath.SegmentCount(0.1 * Units.PerMillimeter, ArcMath.TwoPi, tol);
        int big = ArcMath.SegmentCount(50 * Units.PerMillimeter, ArcMath.TwoPi, tol);
        Assert.True(small < big, $"{small} < {big}");
        Assert.True(small < 360, "작은 원은 CAM350 1° 분할(360)보다 적어야 한다");
        // 큰 원도 처짐(sagitta)이 허용 오차 이하.
        double r = 50.0 * Units.PerMillimeter;
        double half = Math.PI / big;
        Assert.True(r * (1 - Math.Cos(half)) <= tol * 1.0001);
    }

    [Fact]
    public void SweepOfFullCircleIsTwoPi()
        => Assert.Equal(ArcMath.TwoPi, ArcMath.Sweep(new Pt(10, 0), new Pt(10, 0), new Pt(0, 0), true));
}
