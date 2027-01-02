using EliTool.Core.Color;

namespace EliTool.Tests;

/// <summary>
/// T10 取色与色值转换的纯逻辑测试：八种格式、分量换算、取整规则、alpha、
/// CSS/HEX 解析正反例、BGRA 采样与 Stretch=Uniform 坐标映射。
/// </summary>
public class ColorFormatServiceTests
{
    private static RgbaColor Rgb(byte r, byte g, byte b, byte a = 255) => new(r, g, b, a);

    private static void AssertClose(double expected, double actual, double tolerance = 1e-9)
    {
        Assert.True(
            Math.Abs(expected - actual) <= tolerance,
            $"期望 {expected}，实际 {actual}（容差 {tolerance}）");
    }

    private static void AssertChannelsWithin(RgbaColor expected, RgbaColor actual, int tolerance = 1)
    {
        Assert.InRange(Math.Abs(expected.R - actual.R), 0, tolerance);
        Assert.InRange(Math.Abs(expected.G - actual.G), 0, tolerance);
        Assert.InRange(Math.Abs(expected.B - actual.B), 0, tolerance);
        Assert.Equal(expected.A, actual.A);
    }

    private static void AssertParseFail(string? input, string expectedFragment)
    {
        ColorParseResult result = CssColorParser.Parse(input!);
        Assert.False(result.Success, $"“{input}” 本应被拒绝，却解析得到 {result.Color}");
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage), "错误信息不能为空");
        Assert.Contains(expectedFragment, result.ErrorMessage, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- 八种格式

    [Fact]
    public void FormatAll_HasEightEntries_InReportedOrder()
    {
        RgbaColor color = Rgb(0x33, 0x66, 0x99);
        IReadOnlyList<ColorFormatEntry> entries = ColorFormatService.FormatAll(color);

        Assert.Equal(8, entries.Count);
        Assert.Equal(
            new[]
            {
                ColorFormatKind.Hex, ColorFormatKind.Rgb, ColorFormatKind.Rgba, ColorFormatKind.Hex0x,
                ColorFormatKind.Hsl, ColorFormatKind.Hsv, ColorFormatKind.Cmyk, ColorFormatKind.Dec
            },
            entries.Select(entry => entry.Kind).ToArray());
        Assert.Equal(
            new[] { "hex", "rgb", "rgba", "hex0x", "hsl", "hsv", "cmyk", "dec" },
            entries.Select(entry => entry.Key).ToArray());
        Assert.Equal(
            new[] { "HEX", "RGB", "RGBA", "HEX_0x", "HSL", "HSV", "CMYK", "DEC" },
            entries.Select(entry => entry.Label).ToArray());
        Assert.Equal(
            new[]
            {
                "#336699", "rgb(51, 102, 153)", "rgba(51, 102, 153, 1)", "0x336699FF",
                "hsl(210, 50%, 40%)", "hsv(210, 67%, 60%)", "cmyk(67%, 33%, 0%, 40%)", "862362111"
            },
            entries.Select(entry => entry.Value).ToArray());

        foreach (ColorFormatEntry entry in entries)
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Description));
            Assert.Equal(ColorFormatService.Format(color, entry.Kind), entry.Value);
        }
    }

    [Theory]
    [InlineData(255, 255, 255, 255, "#FFFFFF")]
    [InlineData(0, 0, 0, 255, "#000000")]
    [InlineData(255, 128, 0, 255, "#FF8000")]
    [InlineData(255, 128, 0, 128, "#FF800080")]
    [InlineData(255, 128, 0, 0, "#FF800000")]
    [InlineData(0, 0, 0, 0, "#00000000")]
    public void FormatHex_OpaqueUsesSixDigits_TranslucentAppendsAlpha(byte r, byte g, byte b, byte a, string expected)
    {
        Assert.Equal(expected, ColorFormatService.FormatHex(new RgbaColor(r, g, b, a)));
    }

    [Theory]
    [InlineData(255, "1")]
    [InlineData(0, "0")]
    [InlineData(254, "0.996")]
    [InlineData(128, "0.502")]
    [InlineData(127, "0.498")]
    [InlineData(64, "0.251")]
    [InlineData(1, "0.004")]
    public void FormatAlpha_UsesAtMostThreeDecimals(byte alpha, string expected)
    {
        Assert.Equal(expected, ColorFormatService.FormatAlpha(alpha));
    }

    [Fact]
    public void FormatRgba_AlphaThreeDecimals_RoundTripsEveryByte()
    {
        for (int alpha = 0; alpha <= 255; alpha++)
        {
            RgbaColor color = new(0xFF, 0x80, 0x00, (byte)alpha);
            string rgba = ColorFormatService.FormatRgba(color);
            ColorParseResult parsed = CssColorParser.Parse(rgba);
            Assert.True(parsed.Success, $"{rgba} 应能解析：{parsed.ErrorMessage}");
            Assert.Equal(color, parsed.Color);
        }
    }

    [Theory]
    [InlineData(255, 255, 255, 255, "0xFFFFFFFF", "4294967295")]
    [InlineData(0, 0, 0, 255, "0x000000FF", "255")]
    [InlineData(255, 128, 0, 255, "0xFF8000FF", "4286578943")]
    [InlineData(255, 128, 0, 128, "0xFF800080", "4286578816")]
    [InlineData(51, 102, 153, 128, "0x33669980", "862361984")]
    [InlineData(255, 128, 0, 0, "0xFF800000", "4286578688")]
    public void Hex0xAndDec_UseRrggbbaaPacking(byte r, byte g, byte b, byte a, string hex0x, string dec)
    {
        RgbaColor color = new(r, g, b, a);
        Assert.Equal(hex0x, ColorFormatService.FormatHex0x(color));
        Assert.Equal(dec, ColorFormatService.FormatDec(color));
        Assert.Equal(color.ToPackedRgba(), uint.Parse(dec));
        Assert.Equal(color, RgbaColor.FromPackedRgba(color.ToPackedRgba()));
    }

    [Fact]
    public void Format_AllKinds_AndInvalidKind()
    {
        RgbaColor color = Rgb(0xFF, 0x80, 0x00, 0x80);
        foreach (ColorFormatKind kind in Enum.GetValues<ColorFormatKind>())
        {
            Assert.False(string.IsNullOrWhiteSpace(ColorFormatService.Format(color, kind)));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.Format(color, (ColorFormatKind)999));
    }

    [Fact]
    public void TranslucentColor_KeepsAlphaInHexRgbaHex0xDecHslaHsva()
    {
        RgbaColor color = Rgb(0x33, 0x66, 0x99, 0x80);

        Assert.Equal("#33669980", ColorFormatService.FormatHex(color));
        Assert.Equal("rgb(51, 102, 153)", ColorFormatService.FormatRgb(color));
        Assert.Equal("rgba(51, 102, 153, 0.502)", ColorFormatService.FormatRgba(color));
        Assert.Equal("0x33669980", ColorFormatService.FormatHex0x(color));
        Assert.Equal("hsla(210, 50%, 40%, 0.502)", ColorFormatService.FormatHsl(color));
        Assert.Equal("hsva(210, 67%, 60%, 0.502)", ColorFormatService.FormatHsv(color));
        Assert.Equal("cmyk(67%, 33%, 0%, 40%)", ColorFormatService.FormatCmyk(color));
        Assert.Equal("862361984", ColorFormatService.FormatDec(color));
    }

    // ---------------------------------------------------------------- 已知颜色与取整

    [Fact]
    public void KnownColors_WhiteBlackGray()
    {
        RgbaColor white = Rgb(255, 255, 255);
        Assert.Equal("rgb(255, 255, 255)", ColorFormatService.FormatRgb(white));
        Assert.Equal("hsl(0, 0%, 100%)", ColorFormatService.FormatHsl(white));
        Assert.Equal("hsv(0, 0%, 100%)", ColorFormatService.FormatHsv(white));
        Assert.Equal("cmyk(0%, 0%, 0%, 0%)", ColorFormatService.FormatCmyk(white));
        Assert.Equal("rgba(255, 255, 255, 1)", ColorFormatService.FormatRgba(white));

        RgbaColor black = Rgb(0, 0, 0);
        Assert.Equal("rgb(0, 0, 0)", ColorFormatService.FormatRgb(black));
        Assert.Equal("hsl(0, 0%, 0%)", ColorFormatService.FormatHsl(black));
        Assert.Equal("hsv(0, 0%, 0%)", ColorFormatService.FormatHsv(black));
        Assert.Equal("cmyk(0%, 0%, 0%, 100%)", ColorFormatService.FormatCmyk(black));

        RgbaColor gray = Rgb(128, 128, 128);
        Assert.Equal("rgb(128, 128, 128)", ColorFormatService.FormatRgb(gray));
        Assert.Equal("hsl(0, 0%, 50%)", ColorFormatService.FormatHsl(gray));
        Assert.Equal("hsv(0, 0%, 50%)", ColorFormatService.FormatHsv(gray));
        Assert.Equal("cmyk(0%, 0%, 0%, 50%)", ColorFormatService.FormatCmyk(gray));
    }

    [Fact]
    public void KnownColors_PrimariesAndSecondary()
    {
        Assert.Equal("hsl(0, 100%, 50%)", ColorFormatService.FormatHsl(Rgb(255, 0, 0)));
        Assert.Equal("hsv(0, 100%, 100%)", ColorFormatService.FormatHsv(Rgb(255, 0, 0)));
        Assert.Equal("cmyk(0%, 100%, 100%, 0%)", ColorFormatService.FormatCmyk(Rgb(255, 0, 0)));

        Assert.Equal("hsl(120, 100%, 50%)", ColorFormatService.FormatHsl(Rgb(0, 255, 0)));
        Assert.Equal("hsv(120, 100%, 100%)", ColorFormatService.FormatHsv(Rgb(0, 255, 0)));
        Assert.Equal("cmyk(100%, 0%, 100%, 0%)", ColorFormatService.FormatCmyk(Rgb(0, 255, 0)));

        Assert.Equal("hsl(240, 100%, 50%)", ColorFormatService.FormatHsl(Rgb(0, 0, 255)));
        Assert.Equal("hsv(240, 100%, 100%)", ColorFormatService.FormatHsv(Rgb(0, 0, 255)));
        Assert.Equal("cmyk(100%, 100%, 0%, 0%)", ColorFormatService.FormatCmyk(Rgb(0, 0, 255)));

        Assert.Equal("hsl(60, 100%, 50%)", ColorFormatService.FormatHsl(Rgb(255, 255, 0)));
        Assert.Equal("hsl(180, 100%, 50%)", ColorFormatService.FormatHsl(Rgb(0, 255, 255)));
        Assert.Equal("hsl(300, 100%, 50%)", ColorFormatService.FormatHsl(Rgb(255, 0, 255)));
    }

    [Fact]
    public void FormatHslHsv_RoundsPercentages_HalfAwayFromZero()
    {
        // #336699：HSV S = 40/60 = 66.666…% → 67%；CMYK C/M 同理。
        RgbaColor color = Rgb(0x33, 0x66, 0x99);
        Assert.Equal("hsv(210, 67%, 60%)", ColorFormatService.FormatHsv(color));
        Assert.Equal("cmyk(67%, 33%, 0%, 40%)", ColorFormatService.FormatCmyk(color));
        Assert.Equal("hsl(210, 50%, 40%)", ColorFormatService.FormatHsl(color));

        // 分别验证各百分比通道的整数取整结果（.666… / .333… / 99.6% 等）。
        Assert.Equal("hsv(0, 100%, 100%)", ColorFormatService.FormatHsv(Rgb(255, 0, 0)));
        Assert.Equal("hsl(0, 0%, 0%)", ColorFormatService.FormatHsl(Rgb(1, 1, 1)));
        Assert.Equal("cmyk(0%, 0%, 0%, 100%)", ColorFormatService.FormatCmyk(Rgb(1, 1, 1)));
        Assert.Equal("hsv(0, 0%, 0%)", ColorFormatService.FormatHsv(Rgb(1, 1, 1)));

        // 色相 .7059 度 → 1 度；329.88 度 → 330 度。
        Assert.Equal("hsl(1, 100%, 50%)", ColorFormatService.FormatHsl(Rgb(255, 3, 0)));
        Assert.Equal("hsv(1, 100%, 100%)", ColorFormatService.FormatHsv(Rgb(255, 3, 0)));
        Assert.Equal("hsl(330, 100%, 50%)", ColorFormatService.FormatHsl(Rgb(255, 0, 128)));
    }

    [Fact]
    public void FormatHslHsv_RoundedHue360_WrapsToZero()
    {
        // #FF0001 的浮点色相约 359.7647°，整数取整为 360，应回绕为 0。
        RgbaColor color = Rgb(255, 0, 1);
        ColorHsl hsl = ColorFormatService.ToHslComponents(color);
        AssertClose(360d - 60d / 255d, hsl.Hue, 1e-9);
        Assert.Equal("hsl(0, 100%, 50%)", ColorFormatService.FormatHsl(color));
        Assert.Equal("hsv(0, 100%, 100%)", ColorFormatService.FormatHsv(color));
    }

    [Theory]
    [InlineData(0d, 0d, 50d, 128, 128, 128)]
    [InlineData(0d, 0d, 10d, 26, 26, 26)]
    [InlineData(0d, 0d, 30d, 77, 77, 77)]
    [InlineData(120d, 100d, 25d, 0, 128, 0)]
    [InlineData(0d, 100d, 50d, 255, 0, 0)]
    [InlineData(120d, 100d, 50d, 0, 255, 0)]
    [InlineData(240d, 100d, 50d, 0, 0, 255)]
    [InlineData(30d, 100d, 50d, 255, 128, 0)]
    [InlineData(360d, 100d, 50d, 255, 0, 0)]
    [InlineData(0d, 0d, 100d, 255, 255, 255)]
    [InlineData(360d, 100d, 0d, 0, 0, 0)]
    public void FromHsl_RoundsHalfwayAwayFromZero(double hue, double saturation, double lightness, int r, int g, int b)
    {
        RgbaColor color = ColorFormatService.FromHsl(hue, saturation, lightness);
        Assert.Equal(new RgbaColor((byte)r, (byte)g, (byte)b, 255), color);
    }

    [Fact]
    public void FromHsl_AndFromHsv_AndFromCmyk_KeepAlpha()
    {
        Assert.Equal(128, ColorFormatService.FromHsl(210, 50, 40, 128).A);
        Assert.Equal(128, ColorFormatService.FromHsv(210, 67, 60, 128).A);
        Assert.Equal(128, ColorFormatService.FromCmyk(67, 33, 0, 40, 128).A);
        Assert.Equal(Rgb(51, 102, 153, 128), ColorFormatService.FromHsl(210, 50, 40, 128));
        Assert.Equal(Rgb(255, 0, 0, 0), ColorFormatService.FromHsl(0, 100, 50, 0));
    }

    [Theory]
    [InlineData(0d, 100d, 100d, 255, 0, 0)]
    [InlineData(120d, 100d, 100d, 0, 255, 0)]
    [InlineData(240d, 100d, 100d, 0, 0, 255)]
    [InlineData(30d, 100d, 100d, 255, 128, 0)]
    [InlineData(0d, 0d, 100d, 255, 255, 255)]
    [InlineData(0d, 0d, 0d, 0, 0, 0)]
    [InlineData(360d, 100d, 100d, 255, 0, 0)]
    [InlineData(120d, 50d, 50d, 64, 128, 64)]
    public void FromHsv_KnownValues(double hue, double saturation, double value, int r, int g, int b)
    {
        Assert.Equal(new RgbaColor((byte)r, (byte)g, (byte)b, 255), ColorFormatService.FromHsv(hue, saturation, value));
    }

    [Fact]
    public void FromCmyk_KnownValues()
    {
        Assert.Equal(Rgb(255, 0, 0), ColorFormatService.FromCmyk(0, 100, 100, 0));
        Assert.Equal(Rgb(0, 255, 0), ColorFormatService.FromCmyk(100, 0, 100, 0));
        Assert.Equal(Rgb(0, 0, 0), ColorFormatService.FromCmyk(0, 0, 0, 100));
        Assert.Equal(Rgb(255, 255, 255), ColorFormatService.FromCmyk(0, 0, 0, 0));
        Assert.Equal(Rgb(255, 255, 0), ColorFormatService.FromCmyk(0, 0, 100, 0));
    }

    [Fact]
    public void ComponentConversions_KnownExactFractions()
    {
        ColorHsl hsl = ColorFormatService.ToHslComponents(Rgb(0x33, 0x66, 0x99));
        AssertClose(210d, hsl.Hue);
        AssertClose(50d, hsl.Saturation);
        AssertClose(40d, hsl.Lightness);

        ColorHsv hsv = ColorFormatService.ToHsvComponents(Rgb(0x33, 0x66, 0x99));
        AssertClose(210d, hsv.Hue);
        AssertClose(200d / 3d, hsv.Saturation);
        AssertClose(60d, hsv.Value);

        ColorCmyk cmyk = ColorFormatService.ToCmykComponents(Rgb(0x33, 0x66, 0x99));
        AssertClose(200d / 3d, cmyk.Cyan);
        AssertClose(100d / 3d, cmyk.Magenta);
        AssertClose(0d, cmyk.Yellow);
        AssertClose(40d, cmyk.Key);

        // 无色相的颜色（黑/白/灰）Hue 统一记为 0，S 为 0。
        foreach (RgbaColor gray in new[] { Rgb(0, 0, 0), Rgb(128, 128, 128), Rgb(255, 255, 255) })
        {
            ColorHsl grayHsl = ColorFormatService.ToHslComponents(gray);
            ColorHsv grayHsv = ColorFormatService.ToHsvComponents(gray);
            Assert.Equal(0d, grayHsl.Hue);
            Assert.Equal(0d, grayHsl.Saturation);
            Assert.Equal(0d, grayHsv.Hue);
            Assert.Equal(0d, grayHsv.Saturation);
        }

        ColorHsv whiteHsv = ColorFormatService.ToHsvComponents(Rgb(255, 255, 255));
        AssertClose(100d, whiteHsv.Value);
        ColorCmyk whiteCmyk = ColorFormatService.ToCmykComponents(Rgb(255, 255, 255));
        Assert.Equal(0d, whiteCmyk.Cyan);
        Assert.Equal(0d, whiteCmyk.Key);
        ColorCmyk blackCmyk = ColorFormatService.ToCmykComponents(Rgb(0, 0, 0));
        Assert.Equal(0d, blackCmyk.Cyan);
        Assert.Equal(0d, blackCmyk.Magenta);
        Assert.Equal(0d, blackCmyk.Yellow);
        Assert.Equal(100d, blackCmyk.Key);
    }

    [Fact]
    public void ComponentConversions_RoundTripWithinOneChannelStep()
    {
        RgbaColor[] samples =
        {
            Rgb(0x33, 0x66, 0x99), Rgb(0xFF, 0x80, 0x00), Rgb(0x80, 0x80, 0x80),
            Rgb(0x00, 0x00, 0x00), Rgb(0xFF, 0xFF, 0xFF), Rgb(0x12, 0x34, 0x56),
            Rgb(0xFE, 0xDC, 0xBA), Rgb(0x7F, 0x3A, 0x9C), Rgb(0x01, 0x02, 0x03),
            Rgb(0xFF, 0x00, 0x01, 0x80), Rgb(0x00, 0xFF, 0xFF, 0x7F)
        };

        foreach (RgbaColor sample in samples)
        {
            ColorHsl hsl = ColorFormatService.ToHslComponents(sample);
            AssertChannelsWithin(sample, ColorFormatService.FromHsl(hsl.Hue, hsl.Saturation, hsl.Lightness, sample.A));

            ColorHsv hsv = ColorFormatService.ToHsvComponents(sample);
            AssertChannelsWithin(sample, ColorFormatService.FromHsv(hsv.Hue, hsv.Saturation, hsv.Value, sample.A));

            ColorCmyk cmyk = ColorFormatService.ToCmykComponents(sample);
            AssertChannelsWithin(sample, ColorFormatService.FromCmyk(cmyk.Cyan, cmyk.Magenta, cmyk.Yellow, cmyk.Key, sample.A));
        }
    }

    [Fact]
    public void ComponentConversionEntryPoints_RejectOutOfRangeOrNonFinite()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromHsl(-0.001, 50, 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromHsl(360.001, 50, 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromHsl(0, -1, 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromHsl(0, 101, 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromHsl(0, 50, 100.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromHsl(double.NaN, 50, 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromHsl(0, double.PositiveInfinity, 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromHsv(361, 50, 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromHsv(0, 50, 101));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromHsv(0, double.NaN, 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromCmyk(-1, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromCmyk(0, 0, 0, 101));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorFormatService.FromCmyk(0, 0, double.NaN, 0));
    }

    // ---------------------------------------------------------------- 解析：合法样例

    [Theory]
    [InlineData("#abc", 0xAA, 0xBB, 0xCC, 0xFF)]
    [InlineData("#AbC", 0xAA, 0xBB, 0xCC, 0xFF)]
    [InlineData("#abcd", 0xAA, 0xBB, 0xCC, 0xDD)]
    [InlineData("#ff8000", 0xFF, 0x80, 0x00, 0xFF)]
    [InlineData("#FF800080", 0xFF, 0x80, 0x00, 0x80)]
    [InlineData("#00000000", 0x00, 0x00, 0x00, 0x00)]
    [InlineData("  #336699  ", 0x33, 0x66, 0x99, 0xFF)]
    [InlineData("0xFF8000", 0xFF, 0x80, 0x00, 0xFF)]
    [InlineData("0xFF8000FF", 0xFF, 0x80, 0x00, 0xFF)]
    [InlineData("0xFF800080", 0xFF, 0x80, 0x00, 0x80)]
    [InlineData("0x336699", 0x33, 0x66, 0x99, 0xFF)]
    [InlineData("0Xff800080", 0xFF, 0x80, 0x00, 0x80)]
    public void Parse_HexForms(string input, int r, int g, int b, int a)
    {
        ColorParseResult result = CssColorParser.Parse(input);
        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(string.Empty, result.ErrorMessage);
        Assert.Equal(new RgbaColor((byte)r, (byte)g, (byte)b, (byte)a), result.Color);
    }

    [Theory]
    [InlineData("rgb(255, 128, 0)", 255, 128, 0, 255)]
    [InlineData("rgb(255 128 0)", 255, 128, 0, 255)]
    [InlineData("rgba(255, 128, 0, 1)", 255, 128, 0, 255)]
    [InlineData("rgba(255, 128, 0, 0)", 255, 128, 0, 0)]
    [InlineData("rgba(255, 128, 0, 0.5)", 255, 128, 0, 128)]
    [InlineData("rgba(255, 128, 0, 50%)", 255, 128, 0, 128)]
    [InlineData("rgb(255 128 0 / 0.5)", 255, 128, 0, 128)]
    [InlineData("rgb(255 128 0 / 50%)", 255, 128, 0, 128)]
    [InlineData("rgba(255 128 0 / 25%)", 255, 128, 0, 64)]
    [InlineData("rgba(255 128 0 / 1)", 255, 128, 0, 255)]
    [InlineData("rgb(100% 0% 50%)", 255, 0, 128, 255)]
    [InlineData("rgb(100%, 0%, 50%)", 255, 0, 128, 255)]
    [InlineData("rgb(255 0% 0)", 255, 0, 0, 255)]
    [InlineData("rgb(127.5, 0, 0)", 128, 0, 0, 255)]
    [InlineData("rgb(254.4 0 0)", 254, 0, 0, 255)]
    [InlineData("rgb(.5 0 0)", 1, 0, 0, 255)]
    [InlineData("rgb(1e2 0 0)", 100, 0, 0, 255)]
    [InlineData("RGB(255 0 0)", 255, 0, 0, 255)]
    [InlineData("rgba(255 128 0)", 255, 128, 0, 255)]
    [InlineData("rgb(255, 128, 0, 0.5)", 255, 128, 0, 128)]
    [InlineData("rgba(255, 128, 0, 0.001)", 255, 128, 0, 0)]
    [InlineData("rgba(255, 128, 0, 0.999)", 255, 128, 0, 255)]
    [InlineData("rgb(255\t0\n0)", 255, 0, 0, 255)]
    [InlineData("rgb( 255   0   0 )", 255, 0, 0, 255)]
    public void Parse_RgbAndRgba_CommaSpaceSlashAndPercent(string input, int r, int g, int b, int a)
    {
        ColorParseResult result = CssColorParser.Parse(input);
        Assert.True(result.Success, $"{input} 应解析成功：{result.ErrorMessage}");
        Assert.Equal(new RgbaColor((byte)r, (byte)g, (byte)b, (byte)a), result.Color);
    }

    [Theory]
    [InlineData("hsl(0, 100%, 50%)", 255, 0, 0, 255)]
    [InlineData("hsl(210 50% 40%)", 51, 102, 153, 255)]
    [InlineData("hsl(210deg 50% 40%)", 51, 102, 153, 255)]
    [InlineData("hsl(210DEG, 50%, 40%)", 51, 102, 153, 255)]
    [InlineData("hsl(210 50% 40% / 0.5)", 51, 102, 153, 128)]
    [InlineData("hsla(210, 50%, 40%, 0.5)", 51, 102, 153, 128)]
    [InlineData("hsla(210 50% 40% / 50%)", 51, 102, 153, 128)]
    [InlineData("hsl(120 100% 25%)", 0, 128, 0, 255)]
    [InlineData("hsl(360 100% 50%)", 255, 0, 0, 255)]
    [InlineData("hsl(0 0% 50%)", 128, 128, 128, 255)]
    [InlineData("hsl(0 0% 10%)", 26, 26, 26, 255)]
    [InlineData("hsl(0.5turn 100% 50%)", 0, 255, 255, 255)]
    [InlineData("hsl(1turn 100% 50%)", 255, 0, 0, 255)]
    [InlineData("hsl(200grad 100% 50%)", 0, 255, 255, 255)]
    [InlineData("hsl(120 100% 50% / 25%)", 0, 255, 0, 64)]
    [InlineData("hsl(0, 0%, 0%, 0.25)", 0, 0, 0, 64)]
    [InlineData("hsl(120, 100%, 25%)", 0, 128, 0, 255)]
    [InlineData("hsla(240 100% 50% / 0)", 0, 0, 255, 0)]
    public void Parse_HslAndHsla_CommaSpaceSlashAndAngles(string input, int r, int g, int b, int a)
    {
        ColorParseResult result = CssColorParser.Parse(input);
        Assert.True(result.Success, $"{input} 应解析成功：{result.ErrorMessage}");
        Assert.Equal(new RgbaColor((byte)r, (byte)g, (byte)b, (byte)a), result.Color);
    }

    [Fact]
    public void TryParse_ReturnsColorAndEmptyErrorOnSuccess()
    {
        Assert.True(CssColorParser.TryParse("#33669980", out RgbaColor color, out string error));
        Assert.Equal(Rgb(0x33, 0x66, 0x99, 0x80), color);
        Assert.Equal(string.Empty, error);

        Assert.False(CssColorParser.TryParse("rgb(300, 0, 0)", out RgbaColor failed, out string failure));
        Assert.Equal(default, failed);
        Assert.Contains("超出范围", failure, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- 解析：拒绝非法/越界

    [Theory]
    [InlineData("", "请输入")]
    [InlineData("   ", "请输入")]
    [InlineData("#12", "HEX")]
    [InlineData("#12345", "HEX")]
    [InlineData("#1234567", "HEX")]
    [InlineData("#123456789", "HEX")]
    [InlineData("#GGGGGG", "HEX")]
    [InlineData("# 123", "HEX")]
    [InlineData("#FF8000 extra", "HEX")]
    [InlineData("0xF", "0x")]
    [InlineData("0x1234567", "0x")]
    [InlineData("0xGGGGGG", "0x")]
    [InlineData("123456", "无法识别")]
    [InlineData("FF8000", "无法识别")]
    [InlineData("red", "无法识别")]
    [InlineData("transparent", "无法识别")]
    [InlineData("cmyk(0%, 0%, 0%, 0%)", "无法识别")]
    [InlineData("hsv(0, 100%, 100%)", "无法识别")]
    [InlineData("rgb(255, 0, 0", "无法识别")]
    [InlineData("rgb (255, 0, 0)", "无法识别")]
    [InlineData("rgb(255, 0, 0) extra", "无法识别")]
    [InlineData("rgb(255, 0, 0))", "无法识别")]
    [InlineData("rgb()", "缺少")]
    [InlineData("rgb(255 0)", "参数")]
    [InlineData("rgb(255 0 0 0)", "参数")]
    [InlineData("rgb(255 0 0 /)", "参数")]
    [InlineData("rgb(255 0 0 / 0.5 / 1)", "参数")]
    [InlineData("rgb(255, 0, 0 / 1)", "参数")]
    [InlineData("rgb(255 0 0, 1)", "参数")]
    [InlineData("rgb(255, 0, 0, )", "参数")]
    [InlineData("rgb(255, 0, 0, 0.5, 0.5)", "参数")]
    [InlineData("rgb(255,,0)", "参数")]
    [InlineData("rgb(255, 0 0)", "参数")]
    [InlineData("rgb(1.2.3, 0, 0)", "RGB")]
    [InlineData("rgb(abc, 0, 0)", "RGB")]
    [InlineData("rgb(NaN 0 0)", "RGB")]
    [InlineData("rgb(0 0 0deg)", "RGB")]
    [InlineData("hsl(0 50%)", "参数")]
    [InlineData("hsl(0, 50%, 50%, 50%, 50%)", "参数")]
    [InlineData("hsl(0 50% 50% / 0.5 / 1)", "参数")]
    [InlineData("hsl(0, 50%, 50%, )", "参数")]
    [InlineData("hsl(0 50 50%)", "饱和度")]
    [InlineData("hsl(0 50% 50)", "亮度")]
    [InlineData("hsl(50% 50% 50%)", "色相")]
    [InlineData("hsl(abc 50% 50%)", "色相")]
    [InlineData("hsl(1e999 50% 50%)", "色相")]
    public void Parse_MalformedInputs_AreRejectedWithChineseErrors(string input, string expectedFragment)
    {
        AssertParseFail(input, expectedFragment);
    }

    [Fact]
    public void Parse_NullAndOverlongInputs_AreRejected()
    {
        AssertParseFail(null, "请输入");

        ColorParseResult atLimit = CssColorParser.Parse(new string(' ', CssColorParser.MaxInputLength + 20));
        Assert.False(atLimit.Success);
        Assert.Contains("请输入", atLimit.ErrorMessage, StringComparison.Ordinal);

        ColorParseResult overLimit = CssColorParser.Parse(new string('1', CssColorParser.MaxInputLength + 1));
        Assert.False(overLimit.Success);
        Assert.Contains("过长", overLimit.ErrorMessage, StringComparison.Ordinal);

        ColorParseResult huge = CssColorParser.Parse("#FF8000" + new string('0', 100_000));
        Assert.False(huge.Success);
        Assert.Contains("过长", huge.ErrorMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("rgb(300,0,0)", "RGB")]
    [InlineData("rgb(256 0 0)", "RGB")]
    [InlineData("rgb(-1, 0, 0)", "RGB")]
    [InlineData("rgb(255.01 0 0)", "RGB")]
    [InlineData("rgb(101%, 0%, 0%)", "RGB")]
    [InlineData("rgb(100.1% 0% 0%)", "RGB")]
    [InlineData("rgb(-0.1% 0% 0%)", "RGB")]
    [InlineData("rgba(0, 0, 0, 1.1)", "Alpha")]
    [InlineData("rgba(0, 0, 0, -0.1)", "Alpha")]
    [InlineData("rgba(0, 0, 0, 101%)", "Alpha")]
    [InlineData("rgb(0 0 0 / 1.01)", "Alpha")]
    [InlineData("rgb(0 0 0 / -0.01)", "Alpha")]
    [InlineData("rgb(0 0 0 / 100.1%)", "Alpha")]
    [InlineData("rgba(0, 0, 0, abc)", "Alpha")]
    [InlineData("hsl(361 100% 50%)", "色相")]
    [InlineData("hsl(-1 100% 50%)", "色相")]
    [InlineData("hsl(1.1turn 100% 50%)", "色相")]
    [InlineData("hsl(401grad 100% 50%)", "色相")]
    [InlineData("hsl(0 101% 50%)", "饱和度")]
    [InlineData("hsl(0 -1% 50%)", "饱和度")]
    [InlineData("hsl(0 50% 101%)", "亮度")]
    [InlineData("hsl(0 50% -1%)", "亮度")]
    [InlineData("hsl(0 50% 50% / 1.1)", "Alpha")]
    [InlineData("hsl(0, 50%, 50%, 101%)", "Alpha")]
    public void Parse_OutOfRangeValues_AreRejectedNotClamped(string input, string expectedFragment)
    {
        AssertParseFail(input, expectedFragment);
    }

    // ---------------------------------------------------------------- 格式往返

    [Fact]
    public void FormatThenParse_HexRgbaHex0x_ExactRoundTrip()
    {
        RgbaColor[] samples =
        {
            Rgb(255, 255, 255), Rgb(0, 0, 0), Rgb(128, 128, 128), Rgb(51, 102, 153),
            Rgb(255, 128, 0, 128), Rgb(255, 128, 0, 0), Rgb(0, 0, 0, 0), Rgb(255, 255, 255, 255)
        };

        foreach (RgbaColor sample in samples)
        {
            foreach (string text in new[]
            {
                ColorFormatService.FormatHex(sample),
                ColorFormatService.FormatRgba(sample),
                ColorFormatService.FormatHex0x(sample)
            })
            {
                ColorParseResult parsed = CssColorParser.Parse(text);
                Assert.True(parsed.Success, $"{text} 应能回读：{parsed.ErrorMessage}");
                Assert.Equal(sample, parsed.Color);
            }
        }
    }

    [Fact]
    public void FormatThenParse_RgbAndHsl_KnownColorsExactRoundTrip()
    {
        RgbaColor[] samples =
        {
            Rgb(255, 255, 255), Rgb(0, 0, 0), Rgb(128, 128, 128), Rgb(51, 102, 153),
            Rgb(255, 128, 0, 255), Rgb(51, 102, 153, 128), Rgb(255, 128, 0, 0), Rgb(0, 0, 0, 0)
        };

        foreach (RgbaColor sample in samples)
        {
            ColorParseResult fromHsl = CssColorParser.Parse(ColorFormatService.FormatHsl(sample));
            Assert.True(fromHsl.Success, $"HSL 文本 {ColorFormatService.FormatHsl(sample)} 应能解析：{fromHsl.ErrorMessage}");
            Assert.Equal(sample, fromHsl.Color);

            if (sample.A == 255)
            {
                ColorParseResult fromRgb = CssColorParser.Parse(ColorFormatService.FormatRgb(sample));
                Assert.True(fromRgb.Success, fromRgb.ErrorMessage);
                Assert.Equal(sample, fromRgb.Color);
            }
        }
    }

    // ---------------------------------------------------------------- BGRA 采样与坐标映射

    private static byte[] SampleBuffer() =>
    [
        10, 20, 30, 255,      // (0,0) → R=30, G=20, B=10, A=255
        0, 128, 255, 128,     // (1,0) → R=255, G=128, B=0, A=128
        1, 2, 3, 4,           // (0,1) → R=3, G=2, B=1, A=4
        255, 255, 255, 0      // (1,1) → 透明
    ];

    [Fact]
    public void SamplePixel_ReadsBgraInRowMajorOrder()
    {
        byte[] buffer = SampleBuffer();

        Assert.Equal(Rgb(30, 20, 10, 255), ColorImageSampler.SamplePixel(buffer, 2, 2, 0, 0));
        Assert.Equal(Rgb(255, 128, 0, 128), ColorImageSampler.SamplePixel(buffer, 2, 2, 1, 0));
        Assert.Equal(Rgb(3, 2, 1, 4), ColorImageSampler.SamplePixel(buffer, 2, 2, 0, 1));
        Assert.Equal(Rgb(255, 255, 255, 0), ColorImageSampler.SamplePixel(buffer, 2, 2, 1, 1));
    }

    [Fact]
    public void SamplePixel_UnpremultipliesWhenRequested()
    {
        // 预乘 BGRA：B'=25, G'=50, R'=100, A=128。
        byte[] premultiplied = [25, 50, 100, 128];
        RgbaColor straight = ColorImageSampler.SamplePixel(premultiplied, 1, 1, 0, 0, premultipliedAlpha: true);
        Assert.Equal((byte)round(100 * 255d / 128), straight.R);
        Assert.Equal((byte)round(50 * 255d / 128), straight.G);
        Assert.Equal((byte)round(25 * 255d / 128), straight.B);
        Assert.Equal(128, straight.A);
        Assert.Equal(Rgb(199, 100, 50, 128), straight);

        byte[] transparent = [255, 255, 255, 0];
        Assert.Equal(Rgb(0, 0, 0, 0), ColorImageSampler.SamplePixel(transparent, 1, 1, 0, 0, premultipliedAlpha: true));

        byte[] opaque = [10, 20, 30, 255];
        Assert.Equal(Rgb(30, 20, 10, 255), ColorImageSampler.SamplePixel(opaque, 1, 1, 0, 0, premultipliedAlpha: true));
    }

    private static int round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    [Fact]
    public void SamplePixel_RejectsInvalidDimensionsIndicesOrBuffer()
    {
        byte[] buffer = SampleBuffer();
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorImageSampler.SamplePixel(buffer, 0, 2, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorImageSampler.SamplePixel(buffer, 2, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorImageSampler.SamplePixel(buffer, 2, 2, -1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorImageSampler.SamplePixel(buffer, 2, 2, 2, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorImageSampler.SamplePixel(buffer, 2, 2, 0, 2));
        Assert.Throws<ArgumentException>(() => ColorImageSampler.SamplePixel(new byte[15], 2, 2, 0, 0));
    }

    [Fact]
    public void MapDisplayPoint_HandlesUniformLetterbox()
    {
        // 方形图在 200×200 中：无留边。
        Assert.True(ColorImageSampler.TryMapDisplayPointToPixel(0, 0, 200, 200, 100, 100, out int x, out int y));
        Assert.Equal((0, 0), (x, y));
        Assert.True(ColorImageSampler.TryMapDisplayPointToPixel(100, 100, 200, 200, 100, 100, out x, out y));
        Assert.Equal((50, 50), (x, y));
        Assert.True(ColorImageSampler.TryMapDisplayPointToPixel(199.9, 199.9, 200, 200, 100, 100, out x, out y));
        Assert.Equal((99, 99), (x, y));

        // 宽图 200×100 在 300×300 中：缩放到 300×150，上下各留 75。
        Assert.False(ColorImageSampler.TryMapDisplayPointToPixel(10, 74.9, 300, 300, 200, 100, out _, out _));
        Assert.True(ColorImageSampler.TryMapDisplayPointToPixel(10, 75, 300, 300, 200, 100, out x, out y));
        Assert.Equal((6, 0), (x, y));
        Assert.True(ColorImageSampler.TryMapDisplayPointToPixel(299.99, 224.99, 300, 300, 200, 100, out x, out y));
        Assert.Equal((199, 99), (x, y));
        Assert.False(ColorImageSampler.TryMapDisplayPointToPixel(10, 225.1, 300, 300, 200, 100, out _, out _));

        // 高图 100×200 在 400×300 中：缩放到 150×300，左右各留 125。
        Assert.False(ColorImageSampler.TryMapDisplayPointToPixel(124.9, 10, 400, 300, 100, 200, out _, out _));
        Assert.True(ColorImageSampler.TryMapDisplayPointToPixel(125, 10, 400, 300, 100, 200, out x, out y));
        Assert.Equal((0, 6), (x, y));
        Assert.True(ColorImageSampler.TryMapDisplayPointToPixel(274.99, 299.99, 400, 300, 100, 200, out x, out y));
        Assert.Equal((99, 199), (x, y));
        Assert.False(ColorImageSampler.TryMapDisplayPointToPixel(275.1, 10, 400, 300, 100, 200, out _, out _));

        // 右下边界上的点归入最后一个像素，不会越界。
        Assert.True(ColorImageSampler.TryMapDisplayPointToPixel(200, 200, 200, 200, 100, 100, out x, out y));
        Assert.Equal((99, 99), (x, y));
    }

    [Fact]
    public void MapDisplayPoint_RejectsInvalidGeometry()
    {
        Assert.False(ColorImageSampler.TryMapDisplayPointToPixel(0, 0, 0, 100, 10, 10, out _, out _));
        Assert.False(ColorImageSampler.TryMapDisplayPointToPixel(0, 0, 100, 0, 10, 10, out _, out _));
        Assert.False(ColorImageSampler.TryMapDisplayPointToPixel(0, 0, 100, 100, 0, 10, out _, out _));
        Assert.False(ColorImageSampler.TryMapDisplayPointToPixel(0, 0, 100, 100, 10, -1, out _, out _));
        Assert.False(ColorImageSampler.TryMapDisplayPointToPixel(double.NaN, 0, 100, 100, 10, 10, out _, out _));
        Assert.False(ColorImageSampler.TryMapDisplayPointToPixel(0, 0, double.PositiveInfinity, 100, 10, 10, out _, out _));
    }

    [Fact]
    public void MapPixelToDisplay_ReturnsPixelCenterIncludingLetterboxOffset()
    {
        // 方形：2 倍缩放，像素 (50,50) 的中心 → (101,101)。
        Assert.True(ColorImageSampler.TryMapPixelToDisplay(50, 50, 200, 200, 100, 100, out double cx, out double cy));
        AssertClose(101d, cx);
        AssertClose(101d, cy);

        // 宽图 200×100 在 300×300 中：scale=1.5，top=75。
        Assert.True(ColorImageSampler.TryMapPixelToDisplay(0, 0, 300, 300, 200, 100, out cx, out cy));
        AssertClose(0.75d, cx);
        AssertClose(75.75d, cy);
        Assert.True(ColorImageSampler.TryMapPixelToDisplay(199, 99, 300, 300, 200, 100, out cx, out cy));
        AssertClose(299.25d, cx);
        AssertClose(224.25d, cy);

        // 高图 100×200 在 400×300 中：scale=1.5，left=125。
        Assert.True(ColorImageSampler.TryMapPixelToDisplay(50, 100, 400, 300, 100, 200, out cx, out cy));
        AssertClose(200.75d, cx);
        AssertClose(150.75d, cy);

        Assert.False(ColorImageSampler.TryMapPixelToDisplay(-1, 0, 400, 300, 100, 200, out _, out _));
        Assert.False(ColorImageSampler.TryMapPixelToDisplay(100, 0, 400, 300, 100, 200, out _, out _));
        Assert.False(ColorImageSampler.TryMapPixelToDisplay(0, 0, double.NaN, 300, 100, 200, out _, out _));
        Assert.False(ColorImageSampler.TryMapPixelToDisplay(0, 0, 400, 300, 0, 200, out _, out _));
    }

    [Fact]
    public void DisplayToPixel_RoundTripsEveryPixelCenter_WithFractionalDisplaySize()
    {
        int[] pixelWidths = [1, 3, 17, 128];
        int[] pixelHeights = [1, 2, 11, 100];
        foreach (int pixelWidth in pixelWidths)
        {
            foreach (int pixelHeight in pixelHeights)
            {
                double displayWidth = pixelWidth * 1.37d + 13d;
                double displayHeight = pixelHeight * 0.83d + 7d;
                for (int y = 0; y < pixelHeight; y++)
                {
                    for (int x = 0; x < pixelWidth; x++)
                    {
                        Assert.True(ColorImageSampler.TryMapPixelToDisplay(
                            x, y, displayWidth, displayHeight, pixelWidth, pixelHeight, out double cx, out double cy));
                        Assert.True(ColorImageSampler.TryMapDisplayPointToPixel(
                            cx, cy, displayWidth, displayHeight, pixelWidth, pixelHeight, out int backX, out int backY),
                            $"像素 ({x},{y}) 的中心 ({cx},{cy}) 应能映射回源图。");
                        Assert.Equal((x, y), (backX, backY));
                    }
                }
            }
        }
    }
}
