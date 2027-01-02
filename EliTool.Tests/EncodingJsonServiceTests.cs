using System.Text;
using System.Text.Json;
using EliTool.Core.Text;
using Xunit;

namespace EliTool.Tests;

public class EncodingJsonServiceTests
{
    // ------------------------------------------------------------------ Base64

    [Theory]
    [InlineData("", "")]
    [InlineData("a", "YQ==")]
    [InlineData(" ", "IA==")]
    [InlineData("Hello, 世界!", "SGVsbG8sIOS4lueVjCE=")]
    [InlineData("😀", "8J+YgA==")]
    [InlineData("ETool 编码与 JSON", "RVRvb2wg57yW56CB5LiOIEpTT04=")]
    public void EncodeBase64_UsesStandardPaddedUtf8(string input, string expected)
    {
        var result = Base64UrlCodec.EncodeBase64(input);

        Assert.True(result.Success);
        Assert.Equal(expected, result.Value);
        Assert.Null(result.Error);
        Assert.Equal(input.Length == 0 ? TextCodecStatus.EmptyInput : TextCodecStatus.Success, result.Status);
    }

    [Theory]
    [InlineData("SGVsbG8sIOS4lueVjCE=", "Hello, 世界!")]
    [InlineData("SGVsbG8s\nIOS4lueVjCE=", "Hello, 世界!")]
    [InlineData("  SGVs\tbG8s\r\nIOS4lueVjCE=  ", "Hello, 世界!")]
    [InlineData("SGVsbG8s\u3000IOS4lueVjCE=", "Hello, 世界!")]
    [InlineData("5Lit5paH", "中文")]
    [InlineData("8J+YgA==", "😀")]
    public void DecodeBase64_IgnoresWhitespaceBeforeDecoding(string input, string expected)
    {
        var result = Base64UrlCodec.DecodeBase64(input);

        Assert.True(result.Success);
        Assert.Equal(TextCodecStatus.Success, result.Status);
        Assert.Equal(expected, result.Value);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData(new object[] { null })]
    [InlineData("")]
    [InlineData("   \t\r\n\u3000")]
    public void DecodeBase64_EmptyOrWhitespaceOnly_IsEmptyNotError(string? input)
    {
        var result = Base64UrlCodec.DecodeBase64(input);

        Assert.True(result.Success);
        Assert.Equal(TextCodecStatus.EmptyInput, result.Status);
        Assert.Equal(string.Empty, result.Value);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData(new object[] { null })]
    [InlineData("")]
    public void EncodeBase64_EmptyInput_ReturnsEmptyResult(string? input)
    {
        var result = Base64UrlCodec.EncodeBase64(input);

        Assert.True(result.Success);
        Assert.Equal(TextCodecStatus.EmptyInput, result.Status);
        Assert.Equal(string.Empty, result.Value);
    }

    [Theory]
    [InlineData("not base64!!")]
    [InlineData("SGVsbG8")]
    [InlineData("SGVsbG8===")]
    [InlineData("aGVsbG8_")]
    [InlineData("aGVs-bG8=")]
    [InlineData("====")]
    [InlineData("SGVsbG8=AAAA")]
    public void DecodeBase64_InvalidInput_ReturnsInvalidBase64(string input)
    {
        var result = Base64UrlCodec.DecodeBase64(input);

        Assert.False(result.Success);
        Assert.Equal(TextCodecStatus.InvalidBase64, result.Status);
        Assert.Equal(string.Empty, result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Theory]
    [InlineData("//4=")]
    [InlineData("wK8=")]
    [InlineData("7aCA")]
    [InlineData("5Lit5paH/w==")]
    public void DecodeBase64_InvalidUtf8Bytes_ReturnsInvalidUtf8WithoutReplacement(string input)
    {
        var result = Base64UrlCodec.DecodeBase64(input);

        Assert.False(result.Success);
        Assert.Equal(TextCodecStatus.InvalidUtf8, result.Status);
        Assert.Equal(string.Empty, result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.DoesNotContain("\uFFFD", result.Value);
    }

    [Theory]
    [InlineData("Hello, 世界!")]
    [InlineData("line1\nline2\t— “引号” & <tags>")]
    [InlineData("😀🚀")]
    public void Base64_RoundTripsText(string text)
    {
        var encoded = Base64UrlCodec.EncodeBase64(text);
        Assert.True(encoded.Success);

        var decoded = Base64UrlCodec.DecodeBase64(encoded.Value);
        Assert.True(decoded.Success);
        Assert.Equal(text, decoded.Value);
    }

    [Fact]
    public void Base64_UnpairedSurrogate_ReturnsInvalidUnicode()
    {
        var encoded = Base64UrlCodec.EncodeBase64("bad\uD800text");
        Assert.False(encoded.Success);
        Assert.Equal(TextCodecStatus.InvalidUnicode, encoded.Status);
        Assert.False(string.IsNullOrWhiteSpace(encoded.Error));
    }

    [Fact]
    public void Base64_OverLimitInput_ReturnsInputTooLong()
    {
        var input = new string('a', Base64UrlCodec.MaxInputCharacters + 1);

        var encoded = Base64UrlCodec.EncodeBase64(input);
        Assert.False(encoded.Success);
        Assert.Equal(TextCodecStatus.InputTooLong, encoded.Status);
        Assert.Equal(string.Empty, encoded.Value);
        Assert.False(string.IsNullOrWhiteSpace(encoded.Error));

        var decoded = Base64UrlCodec.DecodeBase64(input);
        Assert.False(decoded.Success);
        Assert.Equal(TextCodecStatus.InputTooLong, decoded.Status);
    }

    // ------------------------------------------------------------------ URL 编码

    [Theory]
    [InlineData("a b", "a%20b")]
    [InlineData("a+b", "a%2Bb")]
    [InlineData("AZaz09-_.~", "AZaz09-_.~")]
    [InlineData("!*'()", "%21%2A%27%28%29")]
    [InlineData("中文", "%E4%B8%AD%E6%96%87")]
    [InlineData("😀", "%F0%9F%98%80")]
    [InlineData("https://example.com/a?q=中&x=1", "https%3A%2F%2Fexample.com%2Fa%3Fq%3D%E4%B8%AD%26x%3D1")]
    [InlineData("line1\nline2", "line1%0Aline2")]
    public void EncodeUrl_KeepsOnlyRfc3986UnreservedAndUsesUppercaseHex(string input, string expected)
    {
        var result = Base64UrlCodec.EncodeUrl(input);

        Assert.True(result.Success);
        Assert.Equal(TextCodecStatus.Success, result.Status);
        Assert.Equal(expected, result.Value);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData(new object[] { null })]
    [InlineData("")]
    public void EncodeUrl_EmptyInput_ReturnsEmptyResult(string? input)
    {
        var result = Base64UrlCodec.EncodeUrl(input);

        Assert.True(result.Success);
        Assert.Equal(TextCodecStatus.EmptyInput, result.Status);
        Assert.Equal(string.Empty, result.Value);
    }

    [Fact]
    public void EncodeUrl_UnpairedSurrogate_ReturnsInvalidUnicode()
    {
        var result = Base64UrlCodec.EncodeUrl("bad\uDC00text");

        Assert.False(result.Success);
        Assert.Equal(TextCodecStatus.InvalidUnicode, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    // ------------------------------------------------------------------ URL 解码

    [Theory]
    [InlineData("a+b", "a b")]
    [InlineData("a%20b", "a b")]
    [InlineData("%E4%B8%AD%E6%96%87", "中文")]
    [InlineData("%e4%b8%ad", "中")]
    [InlineData("%2B+", "+ ")]
    [InlineData("100%25+100%", "100% 100%")]
    [InlineData("%ZZ %4 %", "%ZZ %4 %")]
    [InlineData("%%41", "%A")]
    [InlineData("中文 a+b", "中文 a b")]
    [InlineData("a%2fb", "a/b")]
    public void DecodeUrl_HandlesPercentAndPlusFormSemantics(string input, string expected)
    {
        var result = Base64UrlCodec.DecodeUrl(input);

        Assert.True(result.Success);
        Assert.Equal(TextCodecStatus.Success, result.Status);
        Assert.Equal(expected, result.Value);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData("%FF")]
    [InlineData("%E4%B8")]
    [InlineData("%C0%AF")]
    public void DecodeUrl_InvalidUtf8Bytes_AreReplacedWithReplacementCharacter(string input)
    {
        var result = Base64UrlCodec.DecodeUrl(input);

        Assert.True(result.Success);
        Assert.Equal(TextCodecStatus.Success, result.Status);
        Assert.Contains("\uFFFD", result.Value);
    }

    [Theory]
    [InlineData(new object[] { null })]
    [InlineData("")]
    public void DecodeUrl_EmptyInput_ReturnsEmptyResult(string? input)
    {
        var result = Base64UrlCodec.DecodeUrl(input);

        Assert.True(result.Success);
        Assert.Equal(TextCodecStatus.EmptyInput, result.Status);
        Assert.Equal(string.Empty, result.Value);
    }

    [Fact]
    public void UrlOperations_OverLimitInput_ReturnInputTooLong()
    {
        var input = new string('a', Base64UrlCodec.MaxInputCharacters + 1);

        Assert.Equal(TextCodecStatus.InputTooLong, Base64UrlCodec.EncodeUrl(input).Status);
        Assert.Equal(TextCodecStatus.InputTooLong, Base64UrlCodec.DecodeUrl(input).Status);

        var extracted = Base64UrlCodec.ExtractUrls(input);
        Assert.False(extracted.Success);
        Assert.Equal(TextCodecStatus.InputTooLong, extracted.Status);
        Assert.Empty(extracted.Urls);
        Assert.False(string.IsNullOrWhiteSpace(extracted.Error));
    }

    // ------------------------------------------------------------------ URL 提取

    [Fact]
    public void ExtractUrls_FindsHttpAndHttpsAndOutputsOnePerLine()
    {
        var result = Base64UrlCodec.ExtractUrls("链接：https://example.com/a?x=1，以及 http://example.org/b。");

        Assert.True(result.Success);
        Assert.Equal(TextCodecStatus.Success, result.Status);
        Assert.Equal(new[] { "https://example.com/a?x=1", "http://example.org/b" }, result.Urls);
        Assert.Equal("https://example.com/a?x=1\nhttp://example.org/b", result.Text);
        Assert.Equal(0, result.SkippedCount);
        Assert.False(result.LimitReached);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData("See https://example.com/x.,;", "https://example.com/x")]
    [InlineData("[x](https://example.com/a)", "https://example.com/a")]
    [InlineData("(https://example.com/a)", "https://example.com/a")]
    [InlineData("https://en.wikipedia.org/wiki/Foo_(bar)", "https://en.wikipedia.org/wiki/Foo_(bar)")]
    [InlineData("（https://example.com/a）", "https://example.com/a")]
    [InlineData("<https://example.com/a>", "https://example.com/a")]
    [InlineData("\"https://example.com/a\"", "https://example.com/a")]
    [InlineData("https://example.com/a?x=1&y=2", "https://example.com/a?x=1&y=2")]
    public void ExtractUrls_TrimsCommonTrailingPunctuationAndUnbalancedBrackets(string input, string expected)
    {
        var result = Base64UrlCodec.ExtractUrls(input);

        Assert.True(result.Success);
        Assert.Equal(new[] { expected }, result.Urls);
        Assert.Equal(expected, result.Text);
    }

    [Theory]
    [InlineData("xhttps://example.com/path")]
    [InlineData("1http://example.com/path")]
    [InlineData("ftp://example.com/file")]
    [InlineData("https:/example.com")]
    [InlineData("http://a.b")]
    [InlineData("https://")]
    [InlineData("nothing here")]
    public void ExtractUrls_IgnoresNonUrlsAndTooShortCandidates(string input)
    {
        var result = Base64UrlCodec.ExtractUrls(input);

        Assert.True(result.Success);
        Assert.Equal(TextCodecStatus.Success, result.Status);
        Assert.Empty(result.Urls);
        Assert.Equal(string.Empty, result.Text);
        Assert.Null(result.Error);
    }

    [Fact]
    public void ExtractUrls_AcceptsSchemeCaseInsensitivelyAndKeepsOriginalText()
    {
        var result = Base64UrlCodec.ExtractUrls("HTTP://Example.com/A and HtTpS://Example.org/B");

        Assert.Equal(new[] { "HTTP://Example.com/A", "HtTpS://Example.org/B" }, result.Urls);
    }

    [Fact]
    public void ExtractUrls_AllowsUrlDirectlyAfterChineseText()
    {
        var result = Base64UrlCodec.ExtractUrls("链接https://example.com/a，谢谢");

        Assert.Equal(new[] { "https://example.com/a" }, result.Urls);
    }

    [Fact]
    public void ExtractUrls_KeepsDuplicatesInOrder()
    {
        var result = Base64UrlCodec.ExtractUrls("https://a.com/x https://b.com/y https://a.com/x");

        Assert.Equal(new[] { "https://a.com/x", "https://b.com/y", "https://a.com/x" }, result.Urls);
    }

    [Theory]
    [InlineData(new object[] { null })]
    [InlineData("")]
    public void ExtractUrls_EmptyInput_ReturnsEmptyStatus(string? input)
    {
        var result = Base64UrlCodec.ExtractUrls(input);

        Assert.True(result.Success);
        Assert.Equal(TextCodecStatus.EmptyInput, result.Status);
        Assert.Empty(result.Urls);
        Assert.Equal(string.Empty, result.Text);
    }

    [Fact]
    public void ExtractUrls_SkipsCandidatesLongerThanTheLimit()
    {
        var longUrl = "https://example.com/" + new string('a', Base64UrlCodec.MaxExtractedUrlLength);
        var result = Base64UrlCodec.ExtractUrls(longUrl + " https://ok.example/x");

        Assert.True(result.Success);
        Assert.Equal(new[] { "https://ok.example/x" }, result.Urls);
        Assert.Equal(1, result.SkippedCount);
        Assert.False(result.LimitReached);
    }

    [Fact]
    public void ExtractUrls_StopsAtMaxCountAndFlagsLimitReached()
    {
        var builder = new StringBuilder();
        for (var i = 0; i <= Base64UrlCodec.MaxExtractedUrlCount; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            builder.Append("https://a.co/").Append(i);
        }

        var result = Base64UrlCodec.ExtractUrls(builder.ToString());

        Assert.True(result.Success);
        Assert.Equal(Base64UrlCodec.MaxExtractedUrlCount, result.Urls.Count);
        Assert.True(result.LimitReached);
        Assert.Equal(Base64UrlCodec.MaxExtractedUrlCount, result.Text.Split('\n').Length);
    }

    [Fact]
    public void ExtractUrls_ExactlyMaxCount_DoesNotFlagLimitReached()
    {
        var builder = new StringBuilder();
        for (var i = 0; i < Base64UrlCodec.MaxExtractedUrlCount; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            builder.Append("https://a.co/").Append(i);
        }

        var result = Base64UrlCodec.ExtractUrls(builder.ToString());

        Assert.Equal(Base64UrlCodec.MaxExtractedUrlCount, result.Urls.Count);
        Assert.False(result.LimitReached);
    }

    // ------------------------------------------------------------------ JSON

    [Fact]
    public void Beautify_UsesTwoSpaceIndentAndLfNewlines()
    {
        var result = JsonFormatService.Beautify("{\"b\":1,\"a\":[true,null,\"x\"]}");

        Assert.True(result.Success);
        Assert.Equal(TextCodecStatus.Success, result.Status);
        Assert.Null(result.Error);

        var expected = string.Join("\n", new[]
        {
            "{",
            "  \"b\": 1,",
            "  \"a\": [",
            "    true,",
            "    null,",
            "    \"x\"",
            "  ]",
            "}"
        });
        Assert.Equal(expected, result.Value);
        Assert.DoesNotContain("\r", result.Value);
    }

    [Fact]
    public void Minify_RemovesInsignificantWhitespace()
    {
        var result = JsonFormatService.Minify("{\n  \"b\" : 1,\n  \"a\" : [ 1, 2 ]\n}");

        Assert.True(result.Success);
        Assert.Equal("{\"b\":1,\"a\":[1,2]}", result.Value);
    }

    [Fact]
    public void Format_PreservesObjectKeyOrderIncludingDuplicates()
    {
        const string input = "{\"z\":1,\"a\":2,\"m\":{\"y\":3,\"b\":4},\"z\":5}";

        var compact = JsonFormatService.Minify(input);
        var pretty = JsonFormatService.Beautify(input);

        Assert.True(compact.Success);
        Assert.True(pretty.Success);
        Assert.Equal(input, compact.Value);
        Assert.True(pretty.Value.IndexOf("\"z\": 1", StringComparison.Ordinal) < pretty.Value.IndexOf("\"a\": 2", StringComparison.Ordinal));
        Assert.True(pretty.Value.IndexOf("\"a\": 2", StringComparison.Ordinal) < pretty.Value.IndexOf("\"m\": {", StringComparison.Ordinal));
        Assert.True(pretty.Value.IndexOf("\"y\": 3", StringComparison.Ordinal) < pretty.Value.IndexOf("\"b\": 4", StringComparison.Ordinal));
        Assert.True(pretty.Value.LastIndexOf("\"z\": 5", StringComparison.Ordinal) > pretty.Value.IndexOf("\"m\": {", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("123456789012345678901234567890123456789012345678901234567890")]
    [InlineData("-9876543210987654321098765432109876543210")]
    [InlineData("1.2345678901234567890123456789012345678901234567890123456789")]
    [InlineData("1E+2")]
    [InlineData("1e-400")]
    [InlineData("-0.0")]
    public void Format_PreservesNumericLiteralsExactly(string number)
    {
        var input = "{\"n\":" + number + "}";

        var compact = JsonFormatService.Minify(input);
        var pretty = JsonFormatService.Beautify(input);

        Assert.True(compact.Success);
        Assert.True(pretty.Success);
        Assert.Equal(input, compact.Value);
        Assert.Contains("\"n\": " + number, pretty.Value);
    }

    [Fact]
    public void Format_KeepsNonAsciiReadableAndEscapesControlCharacters()
    {
        var result = JsonFormatService.Minify("{\"name\":\"中文\",\"line\":\"a\\nb\"}");

        Assert.True(result.Success);
        Assert.Equal("{\"name\":\"中文\",\"line\":\"a\\nb\"}", result.Value);
    }

    [Fact]
    public void Format_DecodesUnicodeEscapesInStrings()
    {
        var result = JsonFormatService.Minify("{\"s\":\"\\u4e2d\\u6587\"}");

        Assert.True(result.Success);
        Assert.Equal("{\"s\":\"中文\"}", result.Value);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"a\":}")]
    [InlineData("{\"a\":1,}")]
    [InlineData("[1,2")]
    [InlineData("{\"a\":1} trailing")]
    [InlineData("{a:1}")]
    [InlineData("'single'")]
    [InlineData("NaN")]
    [InlineData("{\"a\":\"unterminated}")]
    public void Format_InvalidJson_ReturnsChineseErrorWithLocation(string input)
    {
        var result = JsonFormatService.Minify(input);

        Assert.False(result.Success);
        Assert.Equal(TextCodecStatus.InvalidJson, result.Status);
        Assert.Equal(string.Empty, result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.Contains("JSON", result.Error!);
        Assert.Contains("行", result.Error!);
    }

    [Fact]
    public void Format_DeeplyNestedJson_ReturnsInvalidJson()
    {
        var input = new string('[', 70) + new string(']', 70);

        var result = JsonFormatService.Minify(input);

        Assert.False(result.Success);
        Assert.Equal(TextCodecStatus.InvalidJson, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void Format_LoneSurrogateEscape_ReturnsErrorInsteadOfThrowing()
    {
        var result = JsonFormatService.Minify("{\"s\":\"\\uD800\"}");

        Assert.False(result.Success);
        Assert.Equal(TextCodecStatus.InvalidJson, result.Status);
        Assert.Equal(string.Empty, result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Theory]
    [InlineData(new object[] { null })]
    [InlineData("")]
    [InlineData("   \t\r\n ")]
    public void Format_EmptyOrWhitespaceOnly_ReturnsEmptyInput(string? input)
    {
        var pretty = JsonFormatService.Beautify(input);
        var compact = JsonFormatService.Minify(input);

        Assert.True(pretty.Success);
        Assert.True(compact.Success);
        Assert.Equal(TextCodecStatus.EmptyInput, pretty.Status);
        Assert.Equal(TextCodecStatus.EmptyInput, compact.Status);
        Assert.Equal(string.Empty, pretty.Value);
        Assert.Equal(string.Empty, compact.Value);
    }

    [Fact]
    public void Format_IgnoresSingleLeadingBom()
    {
        var result = JsonFormatService.Minify("\uFEFF{\"a\":1}");

        Assert.True(result.Success);
        Assert.Equal("{\"a\":1}", result.Value);
    }

    [Theory]
    [InlineData(" 42 ", "42")]
    [InlineData("\"text\"", "\"text\"")]
    [InlineData("true", "true")]
    [InlineData("null", "null")]
    [InlineData("{}", "{}")]
    [InlineData("[]", "[]")]
    [InlineData("{ \"a\" : { } }", "{\"a\":{}}")]
    public void Minify_HandlesPrimitivesAndEmptyContainers(string input, string expected)
    {
        var result = JsonFormatService.Minify(input);

        Assert.True(result.Success);
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void Beautify_IsIdempotentAndKeepsJsonSemantics()
    {
        const string input = "{\"b\":[1,{\"x\":\"中文\"}],\"a\":{\"n\":123456789012345678901234567890}}";

        var first = JsonFormatService.Beautify(input);
        Assert.True(first.Success);

        var second = JsonFormatService.Beautify(first.Value);
        Assert.True(second.Success);
        Assert.Equal(first.Value, second.Value);

        using var original = JsonDocument.Parse(input);
        using var formatted = JsonDocument.Parse(first.Value);
        Assert.True(JsonElement.DeepEquals(original.RootElement, formatted.RootElement));
    }

    [Fact]
    public void Format_OverLimitInput_ReturnsInputTooLong()
    {
        var input = new string(' ', JsonFormatService.MaxInputCharacters + 1);

        var result = JsonFormatService.Beautify(input);

        Assert.False(result.Success);
        Assert.Equal(TextCodecStatus.InputTooLong, result.Status);
        Assert.Equal(string.Empty, result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void TryFormat_ReportsSuccessAndFailure()
    {
        Assert.True(JsonFormatService.TryFormat("{\"a\":1}", true, out var value, out var error));
        Assert.Equal("{\n  \"a\": 1\n}", value);
        Assert.Null(error);

        Assert.False(JsonFormatService.TryFormat("{", false, out var badValue, out var badError));
        Assert.Null(badValue);
        Assert.False(string.IsNullOrWhiteSpace(badError));
    }
}
