using EliTool.Core.Calc;

namespace EliTool.Tests;

public class UnitConversionServiceTests
{
    private static UnitConversionResult Convert(string input)
    {
        var status = UnitConversionService.TryConvert(input, out var result, out var error);
        Assert.Equal(UnitConversionStatus.Success, status);
        Assert.Null(error);
        Assert.NotNull(result);
        return result!;
    }

    private static void AssertClose(double expected, double actual, double tolerance = 1e-9)
    {
        var scale = Math.Max(1d, Math.Max(Math.Abs(expected), Math.Abs(actual)));
        Assert.True(Math.Abs(expected - actual) <= tolerance * scale, $"期望 {expected}，实际 {actual}");
    }

    private static void AssertValue(double expected, string? input, double tolerance = 1e-9)
    {
        var result = Convert(input!);
        AssertClose(expected, result.Value, tolerance);
    }

    private static void AssertFailure(string? input, UnitConversionStatus expected)
    {
        var status = UnitConversionService.TryConvert(input, out var result, out var error);
        Assert.Equal(expected, status);
        Assert.Null(result);
        if (expected != UnitConversionStatus.NotUnitConversion)
            Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData("1024 MB to GB", 1)]
    [InlineData("1 GiB to MB", 1024)]
    [InlineData("1 TB to GiB", 1024)]
    [InlineData("2048 kb to mb", 2)]
    [InlineData("1 kb to b", 1024)]
    [InlineData("1 KiB to KB", 1)]
    [InlineData("1 KB to KiB", 1)]
    [InlineData("1 MiB to KiB", 1024)]
    [InlineData("1 B to b", 1)]
    [InlineData("4096 MB to GB", 4)]
    [InlineData("1.5 GB to MB", 1536)]
    [InlineData("1 TiB to GiB", 1024)]
    public void Storage_Uses1024BasedUnits(string input, double expected)
    {
        AssertValue(expected, input);
    }

    [Fact]
    public void Storage_SymbolsAreReadable()
    {
        var result = Convert("1024 mb to gb");
        Assert.Equal("GB", result.ToUnit.Symbol);
        Assert.Equal("MB", result.FromUnit.Symbol);
        Assert.Equal("1 GB", result.DisplayText);
        Assert.Equal("1024 MB = 1 GB", result.EquationText);
        Assert.Equal(UnitCategory.Storage, result.ToUnit.Category);

        var kib = Convert("1 kib to b");
        Assert.Equal("KiB", kib.FromUnit.Symbol);
        Assert.Equal("1024", kib.ValueText);
        Assert.Equal("1024 B", kib.DisplayText);
    }

    [Theory]
    [InlineData("1 km to m", 1000)]
    [InlineData("1 m to cm", 100)]
    [InlineData("1 m to mm", 1000)]
    [InlineData("1 in to cm", 2.54)]
    [InlineData("1 ft to in", 12)]
    [InlineData("1 yd to ft", 3)]
    [InlineData("1 mi to km", 1.609344)]
    [InlineData("10 km to mi", 6.21371192237334)]
    [InlineData("1 kilometer to meters", 1000)]
    [InlineData("1 inch to cm", 2.54)]
    [InlineData("2 feet to inches", 24)]
    [InlineData("1 mile to yards", 1760)]
    public void Length_ConvertsCorrectly(string input, double expected)
    {
        AssertValue(expected, input);
    }

    [Theory]
    [InlineData("1 kg to g", 1000)]
    [InlineData("1 t to kg", 1000)]
    [InlineData("1 tonne to kg", 1000)]
    [InlineData("1 lb to oz", 16)]
    [InlineData("1 lb to g", 453.59237)]
    [InlineData("1 oz to g", 28.349523125)]
    [InlineData("1000 mg to g", 1)]
    [InlineData("2 kg to lb", 4.409245243697552)]
    public void Mass_ConvertsCorrectly(string input, double expected)
    {
        AssertValue(expected, input);
    }

    [Theory]
    [InlineData("1 h to min", 60)]
    [InlineData("1 d to h", 24)]
    [InlineData("1 d to s", 86400)]
    [InlineData("500 ms to s", 0.5)]
    [InlineData("90 s to min", 1.5)]
    [InlineData("2 min to s", 120)]
    [InlineData("1 day to hours", 24)]
    public void Time_ConvertsCorrectly(string input, double expected)
    {
        AssertValue(expected, input);
    }

    [Theory]
    [InlineData("0 C to K", 273.15)]
    [InlineData("32 F to C", 0)]
    [InlineData("100 C to F", 212)]
    [InlineData("212 F to C", 100)]
    [InlineData("0 K to C", -273.15)]
    [InlineData("273.15 K to C", 0)]
    [InlineData("-40 C to F", -40)]
    [InlineData("-40 F to C", -40)]
    [InlineData("0 C to F", 32)]
    [InlineData("32 F to K", 273.15)]
    [InlineData("373.15 K to F", 212)]
    [InlineData("0 K to F", -459.67)]
    [InlineData("-273.15 C to K", 0)]
    public void Temperature_UsesAffineFormulas(string input, double expected)
    {
        AssertValue(expected, input, 1e-9);
    }

    [Fact]
    public void CaseWhitespaceAndLongAliases_AreAccepted()
    {
        AssertValue(0, "  32   f   TO   c  ");
        AssertValue(0, "32 °F to °C");
        AssertValue(32, "0 celsius to fahrenheit");
        AssertValue(1000, "1 kilometre to metre");
        AssertValue(1000, "1 KILOMETER to METERS");
        AssertValue(1024, "1 gibibyte to mebibyte");
        AssertValue(1024, "1GiB to mb");
        AssertValue(1000, "1kg to g");
    }

    [Theory]
    [InlineData("10 km to mi")]
    [InlineData("10 km in mi")]
    [InlineData("10 km as mi")]
    [InlineData("10km to mi")]
    [InlineData("  10   KM   TO   MI  ")]
    public void ConnectorsAndWhitespace_AreFlexible(string input)
    {
        AssertValue(6.21371192237334, input);
    }

    [Fact]
    public void InchUnit_DoesNotConflictWithInConnector()
    {
        AssertValue(2.54, "1 in to cm");
        AssertValue(2.54, "1 in in cm");
        AssertValue(12, "1 ft in in");
        AssertValue(1, "1 in as in");
    }

    [Theory]
    [InlineData("10 km to kg")]
    [InlineData("10 C to m")]
    [InlineData("1 GB to min")]
    [InlineData("5 kg to s")]
    [InlineData("1 m to C")]
    public void CrossCategory_IsRejected(string input)
    {
        AssertFailure(input, UnitConversionStatus.IncompatibleCategory);
    }

    [Fact]
    public void CrossCategory_MessageNamesBothGroups()
    {
        var status = UnitConversionService.TryConvert("10 km to kg", out var result, out var error);
        Assert.Equal(UnitConversionStatus.IncompatibleCategory, status);
        Assert.Null(result);
        Assert.NotNull(error);
        Assert.Contains("长度", error);
        Assert.Contains("重量", error);
    }

    [Theory]
    [InlineData("10 km to lightyear")]
    [InlineData("10 USD to EUR")]
    [InlineData("10 m to m2")]
    [InlineData("10 m to kmph")]
    [InlineData("10 km to gallon")]
    public void UnknownUnits_AreRejected(string input)
    {
        AssertFailure(input, UnitConversionStatus.UnknownUnit);
    }

    [Theory]
    [InlineData("10 km to")]
    [InlineData("10 to km")]
    [InlineData("hello")]
    [InlineData("10 km mi")]
    [InlineData("2+2")]
    [InlineData("10 km to mi please")]
    [InlineData("km to mi")]
    [InlineData("10 km to mi!")]
    [InlineData("10 m2 to ft2 extra")]
    [InlineData("NaN m to km")]
    [InlineData("0xFF to dec")]
    [InlineData("0b1010 to hex")]
    [InlineData("0o17 to dec")]
    public void NonConversionInput_IsReportedAsNotUnitConversion(string input)
    {
        AssertFailure(input, UnitConversionStatus.NotUnitConversion);
    }

    [Fact]
    public void EmptyInput_IsReported()
    {
        foreach (var input in new string?[] { null, "", "   ", "\t\n" })
        {
            AssertFailure(input, UnitConversionStatus.Empty);
        }
    }

    [Fact]
    public void InvalidOrOverflowingNumbers_AreReported()
    {
        AssertFailure("1e999 km to mi", UnitConversionStatus.InvalidNumber);
        AssertFailure("1e308 km to m", UnitConversionStatus.Overflow);
    }

    [Fact]
    public void TooLongInput_IsRejected()
    {
        var tooLong = "1" + new string('0', UnitConversionService.MaxInputLength) + " m to km";
        Assert.True(tooLong.Length > UnitConversionService.MaxInputLength);
        AssertFailure(tooLong, UnitConversionStatus.TooLong);

        var fits = "1" + new string('0', UnitConversionService.MaxInputLength - 9) + " m to km";
        Assert.Equal(UnitConversionService.MaxInputLength, fits.Length);
        var status = UnitConversionService.TryConvert(fits, out _, out _);
        Assert.NotEqual(UnitConversionStatus.TooLong, status);
    }

    [Fact]
    public void ResultText_IsFormattedAndReadable()
    {
        var plain = Convert("1 km to m");
        Assert.Equal("1 km to m", plain.InputText);
        Assert.Equal(1d, plain.InputValue);
        Assert.Equal("km", plain.FromUnit.Symbol);
        Assert.Equal("m", plain.ToUnit.Symbol);
        Assert.Equal(UnitCategory.Length, plain.FromUnit.Category);
        Assert.Equal("1000", plain.ValueText);
        Assert.Equal("1000 m", plain.DisplayText);
        Assert.Equal("1 km = 1000 m", plain.EquationText);

        var temp = Convert("32 F to C");
        Assert.Equal("0", temp.ValueText);
        Assert.Equal("0 °C", temp.DisplayText);
        Assert.Equal("32 °F = 0 °C", temp.EquationText);

        Assert.Equal("273.15", Convert("0 C to K").ValueText);
        Assert.Equal("2.54", Convert("1 in to cm").ValueText);
        Assert.Equal("1.609344", Convert("1 mi to km").ValueText);
        Assert.Equal("1024 MB", Convert("1 GiB to MB").DisplayText);
        Assert.Equal("6.21371192237 mi", Convert("10 km to mi").DisplayText);
        Assert.Equal("0.0009765625", Convert("1 b to kb").ValueText);
        Assert.Equal("0.5 s", Convert("500 ms to s").DisplayText);
        Assert.Equal("273.15 K", Convert("0 C to K").DisplayText);
    }

    [Fact]
    public void NumericOverload_ConvertsAndValidates()
    {
        Assert.True(UnitConversionService.TryConvert(32d, "F", "C", out var temperature, out var temperatureError));
        Assert.Null(temperatureError);
        Assert.NotNull(temperature);
        AssertClose(0d, temperature!.Value);
        Assert.Equal("°C", temperature.ToUnit.Symbol);

        Assert.True(UnitConversionService.TryConvert(1d, "GiB", "MB", out var storage, out _));
        AssertClose(1024d, storage!.Value);

        Assert.True(UnitConversionService.TryConvert(10d, " km ", "mi", out var length, out _));
        AssertClose(6.21371192237334d, length!.Value);
        Assert.Equal("10 km to mi", length.InputText);

        Assert.False(UnitConversionService.TryConvert(double.NaN, "m", "km", out var nan, out var nanError));
        Assert.Null(nan);
        Assert.False(string.IsNullOrWhiteSpace(nanError));

        Assert.False(UnitConversionService.TryConvert(double.PositiveInfinity, "m", "km", out var infinity, out _));
        Assert.Null(infinity);

        Assert.False(UnitConversionService.TryConvert(1e308d, "km", "m", out var overflow, out var overflowError));
        Assert.Null(overflow);
        Assert.False(string.IsNullOrWhiteSpace(overflowError));

        Assert.False(UnitConversionService.TryConvert(1d, "m", "kg", out var cross, out var crossError));
        Assert.Null(cross);
        Assert.False(string.IsNullOrWhiteSpace(crossError));

        Assert.False(UnitConversionService.TryConvert(1d, "m", "nope", out _, out var unknownError));
        Assert.False(string.IsNullOrWhiteSpace(unknownError));

        Assert.False(UnitConversionService.TryConvert(1d, null, "m", out _, out _));
        Assert.False(UnitConversionService.TryConvert(1d, "m", null, out _, out _));
        Assert.False(UnitConversionService.TryConvert(1d, "   ", "m", out _, out _));
    }

    [Fact]
    public void Units_ExposeExpectedSymbolsAndGroups()
    {
        var symbols = UnitConversionService.Units.Select(unit => unit.Symbol).ToArray();
        Assert.Equal(31, symbols.Length);
        Assert.Equal(symbols.Length, symbols.Distinct().Count());

        foreach (var expected in new[]
        {
            "B", "KB", "KiB", "MB", "MiB", "GB", "GiB", "TB", "TiB",
            "mm", "cm", "m", "km", "in", "ft", "yd", "mi",
            "mg", "g", "kg", "t", "oz", "lb",
            "ms", "s", "min", "h", "d",
            "°C", "°F", "K"
        })
        {
            Assert.Contains(expected, symbols);
        }

        Assert.True(UnitConversionService.TryGetUnit("km", out var km));
        Assert.Equal(UnitCategory.Length, km!.Category);
        Assert.True(UnitConversionService.TryGetUnit("IN", out var inch));
        Assert.Equal(UnitCategory.Length, inch!.Category);
        Assert.Equal("in", inch.Symbol);
        Assert.True(UnitConversionService.TryGetUnit("celsius", out var celsius));
        Assert.Equal(UnitCategory.Temperature, celsius!.Category);
        Assert.True(UnitConversionService.TryGetUnit(" MIN ", out var minute));
        Assert.Equal(UnitCategory.Time, minute!.Category);
        Assert.True(UnitConversionService.TryGetUnit("t", out var tonne));
        Assert.Equal(UnitCategory.Mass, tonne!.Category);

        Assert.False(UnitConversionService.TryGetUnit("lightyear", out var unknown));
        Assert.Null(unknown);
        Assert.False(UnitConversionService.TryGetUnit(null, out _));
        Assert.False(UnitConversionService.TryGetUnit("   ", out _));
    }

    [Fact]
    public void CategoryDisplayNames_AreLocalised()
    {
        Assert.Equal("存储", UnitConversionService.GetCategoryDisplayName(UnitCategory.Storage));
        Assert.Equal("长度", UnitConversionService.GetCategoryDisplayName(UnitCategory.Length));
        Assert.Equal("重量", UnitConversionService.GetCategoryDisplayName(UnitCategory.Mass));
        Assert.Equal("时间", UnitConversionService.GetCategoryDisplayName(UnitCategory.Time));
        Assert.Equal("温度", UnitConversionService.GetCategoryDisplayName(UnitCategory.Temperature));
    }
}
