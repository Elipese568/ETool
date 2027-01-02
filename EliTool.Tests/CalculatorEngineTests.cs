using System.Numerics;
using EliTool.Core.Calc;
using EliTool.Core.Numbers;

namespace EliTool.Tests;

public class CalculatorEngineTests
{
    private static CalculatorResult Eval(string? expression)
    {
        var result = CalculatorEngine.Evaluate(expression);
        Assert.NotNull(result);
        return result;
    }

    private static CalculatorResult Success(string expression)
    {
        var result = Eval(expression);
        Assert.True(result.Success, $"“{expression}” 应计算成功，实际错误：{result.ErrorMessage}");
        return result;
    }

    private static double Number(string expression)
    {
        var result = Success(expression);
        Assert.True(result.HasNumericValue, $"“{expression}” 应带有数值结果。");
        return result.NumericValue;
    }

    private static void AssertClose(double expected, double actual, double tolerance = 1e-9)
    {
        var scale = Math.Max(1d, Math.Max(Math.Abs(expected), Math.Abs(actual)));
        Assert.True(
            Math.Abs(expected - actual) <= tolerance * scale,
            $"期望 {expected}，实际 {actual}");
    }

    private static CalculatorResult Failure(string expression, CalculatorErrorCode expected)
    {
        var result = Eval(expression);
        Assert.False(result.Success, $"“{expression}” 本应失败。");
        Assert.Equal(expected, result.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        return result;
    }

    [Theory]
    [InlineData("2+3*4", 14)]
    [InlineData("(2+3)*4", 20)]
    [InlineData("10-4-3", 3)]
    [InlineData("20/5/2", 2)]
    [InlineData("2^10", 1024)]
    [InlineData("2^3^2", 512)]
    [InlineData("2^(3^2)", 512)]
    [InlineData("(2^3)^2", 64)]
    [InlineData("-2^2", -4)]
    [InlineData("(-2)^2", 4)]
    [InlineData("2^-2", 0.25)]
    [InlineData("2*-3", -6)]
    [InlineData("+5", 5)]
    [InlineData("--4", 4)]
    [InlineData("2(3+4)", 14)]
    [InlineData("(2)(3)", 6)]
    [InlineData("(1+2)(3+4)", 21)]
    [InlineData("(2)3", 6)]
    [InlineData("2(3+4)^2", 98)]
    [InlineData("1/2(3+4)", 3.5)]
    public void Arithmetic_PrecedenceAndAssociativity(string expression, double expected)
    {
        AssertClose(expected, Number(expression));
    }

    [Fact]
    public void Constants_AreRecognised()
    {
        AssertClose(Math.PI, Number("pi"));
        AssertClose(Math.PI, Number("PI"));
        AssertClose(Math.Tau, Number("tau"));
        AssertClose(Math.E, Number("e"));
        AssertClose(Math.PI * 2, Number("2pi"));
        AssertClose(Math.PI * 2, Number("2 pi"));
        AssertClose(Math.PI * 2, Number("2π"));
        AssertClose(Math.Tau * 2, Number("2τ"));
        AssertClose(Math.E * 2, Number("2e"));
        AssertClose(2 + Math.PI, Number("2 + pi"));
    }

    [Theory]
    [InlineData("SQRT(16)", 4)]
    [InlineData("sqrt(16)", 4)]
    [InlineData("cbrt(27)", 3)]
    [InlineData("abs(-3.5)", 3.5)]
    [InlineData("sign(-3)", -1)]
    [InlineData("sign(0)", 0)]
    [InlineData("round(2.5)", 3)]
    [InlineData("round(-2.5)", -3)]
    [InlineData("round(2.4)", 2)]
    [InlineData("floor(-2.1)", -3)]
    [InlineData("ceil(-2.1)", -2)]
    [InlineData("trunc(-2.9)", -2)]
    [InlineData("sin(0)", 0)]
    [InlineData("cos(0)", 1)]
    [InlineData("tan(0)", 0)]
    [InlineData("sinh(0)", 0)]
    [InlineData("cosh(0)", 1)]
    [InlineData("tanh(0)", 0)]
    [InlineData("exp(0)", 1)]
    [InlineData("log(100)", 2)]
    [InlineData("log10(1000)", 3)]
    [InlineData("log2(1024)", 10)]
    [InlineData("pow(2,10)", 1024)]
    [InlineData("min(3,1,2)", 1)]
    [InlineData("max(3,1,2)", 3)]
    [InlineData("max(3, 7, 2) + min(4, 1)", 8)]
    public void Functions_ReturnExpectedValues(string expression, double expected)
    {
        AssertClose(expected, Number(expression));
    }

    [Fact]
    public void TrigonometricFunctions_UseRadians()
    {
        AssertClose(1d, Number("sin(pi/2)"), 1e-12);
        AssertClose(-1d, Number("cos(pi)"), 1e-12);
        AssertClose(Math.PI / 2d, Number("asin(1)"), 1e-12);
        AssertClose(0d, Number("acos(1)"), 1e-12);
        AssertClose(Math.PI / 4d, Number("atan(1)"), 1e-12);
        AssertClose(Math.PI / 4d, Number("atan2(1, 1)"), 1e-12);
        AssertClose(1d, Number("ln(e)"), 1e-12);

        // 90 弧度不是 90 度：结果应约为 0.894，而不是 1。
        AssertClose(0.8939966636005579d, Number("sin(90)"), 1e-9);
    }

    [Fact]
    public void Percent_And_PercentOf()
    {
        AssertClose(0.5d, Number("50%"));
        AssertClose(60d, Number("20% of 300"));
        AssertClose(60d, Number("20%of 300"));
        AssertClose(20d, Number("200 * 10%"));
        AssertClose(65d, Number("20% of 300 + 5"));
    }

    [Fact]
    public void Percent_InAdditionAndSubtraction_UsesLeftValueAsBase()
    {
        AssertClose(110d, Number("100 + 10%"));
        AssertClose(90d, Number("100 - 10%"));
        AssertClose(121d, Number("100 + 10% + 10%"));
        AssertClose(0.6d, Number("50% + 10%"));
        AssertClose(110d, Number("(100 + 10%)"));
    }

    [Theory]
    [InlineData("0x10", 16)]
    [InlineData("0b1010", 10)]
    [InlineData("0o17", 15)]
    [InlineData("0xFF + 1", 256)]
    [InlineData("0xff * 0b10", 510)]
    [InlineData("0o10 + 0x10", 24)]
    [InlineData("0b1 + 0b1", 2)]
    public void RadixLiterals_AreEvaluated(string expression, double expected)
    {
        AssertClose(expected, Number(expression));
    }

    [Theory]
    [InlineData("255 to hex", "0xFF")]
    [InlineData("255 to bin", "0b11111111")]
    [InlineData("255 to oct", "0o377")]
    [InlineData("255 to dec", "255")]
    [InlineData("255 TO HEX", "0xFF")]
    [InlineData("  255   in   hex  ", "0xFF")]
    [InlineData("255 as hex", "0xFF")]
    [InlineData("255 to hexadecimal", "0xFF")]
    [InlineData("255 to binary", "0b11111111")]
    [InlineData("0xFF to dec", "255")]
    [InlineData("0b1010 to dec", "10")]
    [InlineData("0o17 to dec", "15")]
    [InlineData("sqrt(16) to hex", "0x4")]
    [InlineData("10 to hex", "0xA")]
    [InlineData("(2+3)*4 to dec", "20")]
    [InlineData("2^64 to hex", "0x10000000000000000")]
    [InlineData("2^64 to bin", "0b10000000000000000000000000000000000000000000000000000000000000000")]
    public void RadixConversion_ProducesTargetAndBases(string expression, string expected)
    {
        var result = Success(expression);
        Assert.Equal(CalculationKind.Radix, result.Kind);
        Assert.Equal(expected, result.DisplayText);
        Assert.NotNull(result.TargetRadix);
        Assert.NotNull(result.Bases);
        Assert.NotNull(result.IntegerValue);
        Assert.Equal(result.DisplayText, result.Bases!.GetText(result.TargetRadix!.Value));
    }

    [Fact]
    public void RadixConversion_GoesBeyondUInt32()
    {
        var result = Success("2^64 to hex");
        Assert.Equal("0x10000000000000000", result.DisplayText);
        Assert.Equal(BigInteger.Parse("18446744073709551616"), result.IntegerValue!.Value);
        Assert.Equal(new BigInteger(ulong.MaxValue) + 1, result.Bases!.IntegerValue);
        Assert.Equal("18446744073709551616", result.Bases.DecimalText);
        Assert.Equal("0b10000000000000000000000000000000000000000000000000000000000000000", result.Bases.BinaryText);
        Assert.Equal("0o2000000000000000000000", result.Bases.OctalText);
    }

    [Fact]
    public void RadixConversion_UsesArbitraryPrecisionForLargeIntegerPowers()
    {
        var result = Success("2^100 to hex");
        var expected = "0x" + NumberBaseConverter.ToBase(BigInteger.Pow(2, 100), 16);

        Assert.Equal(expected, result.DisplayText);
        Assert.Equal(BigInteger.Pow(2, 100), result.IntegerValue!.Value);
        Assert.Equal(expected, result.Bases!.HexadecimalText);
    }

    [Theory]
    [InlineData("5/2 to hex", CalculatorErrorCode.RadixRequiresNonNegativeInteger)]
    [InlineData("-5 to hex", CalculatorErrorCode.RadixRequiresNonNegativeInteger)]
    [InlineData("1.5 to hex", CalculatorErrorCode.RadixRequiresNonNegativeInteger)]
    [InlineData("1/0 to hex", CalculatorErrorCode.DivisionByZero)]
    [InlineData("sqrt(-1) to hex", CalculatorErrorCode.DomainError)]
    [InlineData("foo to hex", CalculatorErrorCode.UnknownIdentifier)]
    [InlineData("255 to base64", CalculatorErrorCode.UnsupportedRadixTarget)]
    [InlineData("10 to cm", CalculatorErrorCode.UnsupportedRadixTarget)]
    public void RadixConversion_RejectsInvalidInput(string expression, CalculatorErrorCode expected)
    {
        Failure(expression, expected);
    }

    [Fact]
    public void IntegerResult_ExposesAuxiliaryBases()
    {
        var result = Success("1024");
        Assert.Equal(CalculationKind.Number, result.Kind);
        Assert.Equal("1024", result.DisplayText);
        Assert.Equal("1024 = 1024", result.EquationText);
        Assert.NotNull(result.Bases);
        Assert.Equal("1024", result.Bases!.DecimalText);
        Assert.Equal("0x400", result.Bases.HexadecimalText);
        Assert.Equal("0b10000000000", result.Bases.BinaryText);
        Assert.Equal("0o2000", result.Bases.OctalText);

        var power = Success("2^10");
        Assert.Equal("1024", power.DisplayText);
        Assert.NotNull(power.Bases);
        Assert.Equal("0x400", power.Bases!.HexadecimalText);
    }

    [Fact]
    public void NonIntegerResult_HasNoAuxiliaryBases()
    {
        var result = Success("1/2");
        Assert.False(result.HasBases);
        Assert.Null(result.Bases);
        Assert.Equal("0.5", result.DisplayText);
        Assert.Equal(0.5d, result.NumericValue);
    }

    [Fact]
    public void NegativeIntegerResult_HasNoUnsignedAuxiliaryBases()
    {
        var result = Success("-5");
        Assert.Equal("-5", result.DisplayText);
        Assert.False(result.HasBases);
        Assert.Null(result.Bases);
    }

    [Fact]
    public void EmptyInput_IsReportedAsEmptyHint()
    {
        foreach (var input in new string?[] { null, "", "   ", "\t\n" })
        {
            var result = Eval(input);
            Assert.False(result.Success);
            Assert.Equal(CalculationKind.Empty, result.Kind);
            Assert.Equal(CalculatorErrorCode.EmptyInput, result.ErrorCode);
            Assert.True(result.IsEmpty);
            Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        }
    }

    [Fact]
    public void ExpressionLengthLimit_IsEnforced()
    {
        var atLimit = new string('1', CalculatorEngine.MaxExpressionLength);
        Assert.True(CalculatorEngine.Evaluate(atLimit).Success);

        var tooLong = new string('1', CalculatorEngine.MaxExpressionLength + 1);
        Failure(tooLong, CalculatorErrorCode.ExpressionTooLong);

        // 去掉首尾空白后再计长度。
        Assert.True(CalculatorEngine.Evaluate("   " + atLimit + "   ").Success);
    }

    [Theory]
    [InlineData("1/0", CalculatorErrorCode.DivisionByZero)]
    [InlineData("0/0", CalculatorErrorCode.DivisionByZero)]
    [InlineData("1/(2-2)", CalculatorErrorCode.DivisionByZero)]
    [InlineData("sqrt(-1)", CalculatorErrorCode.DomainError)]
    [InlineData("ln(0)", CalculatorErrorCode.DomainError)]
    [InlineData("log(-1)", CalculatorErrorCode.DomainError)]
    [InlineData("log10(0)", CalculatorErrorCode.DomainError)]
    [InlineData("log2(-2)", CalculatorErrorCode.DomainError)]
    [InlineData("asin(2)", CalculatorErrorCode.DomainError)]
    [InlineData("acos(-2)", CalculatorErrorCode.DomainError)]
    [InlineData("(-8)^0.5", CalculatorErrorCode.DomainError)]
    [InlineData("1e308*10", CalculatorErrorCode.Overflow)]
    [InlineData("2^10000", CalculatorErrorCode.Overflow)]
    [InlineData("exp(1000)", CalculatorErrorCode.Overflow)]
    [InlineData("1e999", CalculatorErrorCode.Overflow)]
    [InlineData("foo(1)", CalculatorErrorCode.UnknownFunction)]
    [InlineData("foo", CalculatorErrorCode.UnknownIdentifier)]
    [InlineData("sqrt", CalculatorErrorCode.SyntaxError)]
    [InlineData("sqrt()", CalculatorErrorCode.WrongArgumentCount)]
    [InlineData("atan2(1)", CalculatorErrorCode.WrongArgumentCount)]
    [InlineData("pow(2)", CalculatorErrorCode.WrongArgumentCount)]
    [InlineData("min()", CalculatorErrorCode.WrongArgumentCount)]
    [InlineData("sqrt(4, 9)", CalculatorErrorCode.WrongArgumentCount)]
    [InlineData("2 3", CalculatorErrorCode.SyntaxError)]
    [InlineData("2 @ 3", CalculatorErrorCode.SyntaxError)]
    [InlineData("2+", CalculatorErrorCode.SyntaxError)]
    [InlineData("(2+3", CalculatorErrorCode.SyntaxError)]
    [InlineData("2+3)", CalculatorErrorCode.SyntaxError)]
    [InlineData("0x", CalculatorErrorCode.SyntaxError)]
    [InlineData("0b102", CalculatorErrorCode.SyntaxError)]
    [InlineData("0o8", CalculatorErrorCode.SyntaxError)]
    [InlineData("0xFG", CalculatorErrorCode.SyntaxError)]
    [InlineData("1..2", CalculatorErrorCode.SyntaxError)]
    public void InvalidExpressions_ReturnStructuredErrors(string expression, CalculatorErrorCode expected)
    {
        Failure(expression, expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("(")]
    [InlineData(")")]
    [InlineData("+")]
    [InlineData("-")]
    [InlineData("*")]
    [InlineData("/")]
    [InlineData("^")]
    [InlineData("%")]
    [InlineData("()")]
    [InlineData("2^^3")]
    [InlineData("sqrt(")]
    [InlineData("min(,1)")]
    [InlineData("max(1,)")]
    [InlineData("1,2")]
    [InlineData("...")]
    [InlineData("0xZZ")]
    [InlineData("1e99999999999999999999")]
    [InlineData("((((((((((2))))))))))")]
    [InlineData("2 + + + 3")]
    [InlineData("10 km to kg")]
    [InlineData("10 km to m2")]
    [InlineData("32 F to C")]
    [InlineData("10 km to mi")]
    public void Evaluate_NeverThrows(string expression)
    {
        var result = CalculatorEngine.Evaluate(expression);
        Assert.NotNull(result);
        if (!result.Success)
        {
            Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        }
    }

    [Fact]
    public void UnitConversion_IsDelegatedByEvaluate()
    {
        var result = Success("10 km to mi");
        Assert.Equal(CalculationKind.Unit, result.Kind);
        Assert.NotNull(result.UnitResult);
        Assert.Equal(UnitCategory.Length, result.UnitResult!.FromUnit.Category);
        AssertClose(6.21371192237334d, result.NumericValue, 1e-12);
        Assert.Equal("mi", result.UnitResult.ToUnit.Symbol);

        var temperature = Success("32 F to C");
        Assert.Equal(CalculationKind.Unit, temperature.Kind);
        Assert.Equal(0d, temperature.NumericValue);
        Assert.Equal("0 °C", temperature.DisplayText);
        Assert.Equal("32 °F = 0 °C", temperature.EquationText);
    }

    [Fact]
    public void CrossCategoryUnitConversion_ReturnsError()
    {
        var result = Failure("10 km to kg", CalculatorErrorCode.UnitConversionError);
        Assert.Equal(CalculationKind.Error, result.Kind);
        Assert.Null(result.UnitResult);
        Assert.Contains("长度", result.ErrorMessage);
        Assert.Contains("重量", result.ErrorMessage);
    }

    [Fact]
    public void TryEvaluate_MatchesEvaluate()
    {
        Assert.True(CalculatorEngine.TryEvaluate("1+1", out var good));
        Assert.True(good.Success);
        Assert.Equal(2d, good.NumericValue);

        Assert.False(CalculatorEngine.TryEvaluate("1/0", out var bad));
        Assert.False(bad.Success);
        Assert.Equal(CalculatorErrorCode.DivisionByZero, bad.ErrorCode);
    }
}
