using System.Globalization;
using System.Numerics;
using EliTool.Core.Numbers;

namespace EliTool.Tests;

public class NumberBaseConverterTests
{
    [Theory]
    [InlineData("255", 10, "255")]
    [InlineData("ff", 16, "255")]
    [InlineData("FF", 16, "255")]
    [InlineData("1010", 2, "10")]
    [InlineData("755", 8, "493")]
    [InlineData("1_000", 10, "1000")]
    [InlineData("-  FF ", 16, "-255")]
    [InlineData("-0", 10, "0")]
    public void TryParse_AcceptsSupportedSyntax(string text, int radix, string expected)
    {
        Assert.True(NumberBaseConverter.TryParse(text, radix, out var value, out var error));
        Assert.Null(error);
        Assert.Equal(BigInteger.Parse(expected, CultureInfo.InvariantCulture), value);
    }

    [Theory]
    [InlineData("", 10, NumberParseStatus.Empty)]
    [InlineData("   __ ", 10, NumberParseStatus.Empty)]
    [InlineData("-", 10, NumberParseStatus.Incomplete)]
    [InlineData("2", 2, NumberParseStatus.InvalidFormat)]
    [InlineData("G", 16, NumberParseStatus.InvalidFormat)]
    [InlineData("a", 10, NumberParseStatus.InvalidFormat)]
    [InlineData("+-5", 10, NumberParseStatus.InvalidFormat)]
    [InlineData("10", 3, NumberParseStatus.UnsupportedRadix)]
    public void TryParse_ReportsActionableFailure(string text, int radix, NumberParseStatus expectedStatus)
    {
        Assert.False(NumberBaseConverter.TryParse(text, radix, out var value, out var error, out var status));
        Assert.Equal(expectedStatus, status);
        Assert.Equal(BigInteger.Zero, value);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void TryParse_Null_IsEmpty()
    {
        Assert.False(NumberBaseConverter.TryParse(null, 10, out _, out _, out var status));
        Assert.Equal(NumberParseStatus.Empty, status);
    }

    [Theory]
    [InlineData(0, 2, "0")]
    [InlineData(255, 16, "FF")]
    [InlineData(-255, 2, "-11111111")]
    [InlineData(-10, 8, "-12")]
    public void ToBase_UsesUppercaseAndSignBeforeDigits(int value, int radix, string expected)
    {
        Assert.Equal(expected, NumberBaseConverter.ToBase(new BigInteger(value), radix));
    }

    [Fact]
    public void HugeInteger_RoundTripsInEverySupportedRadix()
    {
        var number = BigInteger.Parse("1" + new string('0', 200), CultureInfo.InvariantCulture);

        foreach (var radix in NumberBaseConverter.SupportedRadixes)
        {
            var text = NumberBaseConverter.ToBase(number, radix);
            Assert.True(NumberBaseConverter.TryParse(text, radix, out var parsed, out _));
            Assert.Equal(number, parsed);
        }
    }

    [Fact]
    public void TryConvert_GivesAllFourRepresentations()
    {
        Assert.True(NumberBaseConverter.TryConvert("1010", 2, out var conversion, out var error));
        Assert.Null(error);
        Assert.Equal(10, conversion.Value);
        Assert.Equal(2, conversion.InputRadix);
        Assert.Equal("1010", conversion.BinaryText);
        Assert.Equal("12", conversion.OctalText);
        Assert.Equal("10", conversion.DecimalText);
        Assert.Equal("A", conversion.HexadecimalText);
        Assert.Equal("12", conversion.GetText(8));
        Assert.Equal(string.Empty, conversion.GetText(3));
    }

    [Fact]
    public void TryConvert_InvalidInput_ReturnsDefault()
    {
        Assert.False(NumberBaseConverter.TryConvert("2", 2, out var conversion, out var error));
        Assert.Equal(default, conversion);
        Assert.NotNull(error);
    }

    [Fact]
    public void ToBase_UnsupportedRadix_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NumberBaseConverter.ToBase(BigInteger.One, 3));
    }
}
