using EliTool.Core.Text;

namespace EliTool.Tests;

public class LineTransformServiceTests
{
    [Fact]
    public void DeduplicateLines_KeepsFirstOccurrenceInOriginalOrder()
    {
        var result = LineTransformService.DeduplicateLines("b\na\nb\nc\na");

        Assert.Equal("b\na\nc", result.Output);
        Assert.Equal(LineTransformOperation.Deduplicate, result.Operation);
        Assert.Equal(5, result.InputLineCount);
        Assert.Equal(3, result.OutputLineCount);
        Assert.Equal(2, result.RemovedLineCount);
        Assert.False(result.HasTrailingNewline);
        Assert.True(result.IsChanged);
    }

    [Fact]
    public void DeduplicateLines_IsCaseSensitiveByDefault()
    {
        var result = LineTransformService.DeduplicateLines("Alpha\nalpha\nALPHA\nalpha");

        Assert.Equal("Alpha\nalpha\nALPHA", result.Output);
        Assert.Equal(4, result.InputLineCount);
        Assert.Equal(3, result.OutputLineCount);
        Assert.Equal(1, result.RemovedLineCount);
    }

    [Fact]
    public void DeduplicateLines_IgnoreCaseKeepsTheFirstSpelling()
    {
        var result = LineTransformService.DeduplicateLines("Alpha\nalpha\nALPHA\nalpha", ignoreCase: true);

        Assert.Equal("Alpha", result.Output);
        Assert.Equal(4, result.InputLineCount);
        Assert.Equal(1, result.OutputLineCount);
        Assert.Equal(3, result.RemovedLineCount);
    }

    [Fact]
    public void DeduplicateLines_KeepsEmptyLinesAsLines()
    {
        var result = LineTransformService.DeduplicateLines("a\n\nb\n\na\n");

        Assert.Equal("a\n\nb\n", result.Output);
        Assert.Equal(5, result.InputLineCount);
        Assert.Equal(3, result.OutputLineCount);
        Assert.Equal(2, result.RemovedLineCount);
        Assert.True(result.HasTrailingNewline);
    }

    [Fact]
    public void DeduplicateLines_TrailingNewlineIsATerminatorNotAnExtraLine()
    {
        var withNewline = LineTransformService.DeduplicateLines("a\nb\na\n");
        Assert.Equal("a\nb\n", withNewline.Output);
        Assert.Equal(3, withNewline.InputLineCount);
        Assert.Equal(2, withNewline.OutputLineCount);
        Assert.Equal(1, withNewline.RemovedLineCount);
        Assert.True(withNewline.HasTrailingNewline);

        var withoutNewline = LineTransformService.DeduplicateLines("a\nb\na");
        Assert.Equal("a\nb", withoutNewline.Output);
        Assert.False(withoutNewline.HasTrailingNewline);
    }

    [Fact]
    public void DeduplicateLines_DoesNotTrimLineContent()
    {
        var result = LineTransformService.DeduplicateLines("a\n a\na ");

        Assert.Equal("a\n a\na ", result.Output);
        Assert.Equal(0, result.RemovedLineCount);
        Assert.False(result.IsChanged);
    }

    [Fact]
    public void DeduplicateLines_WithoutDuplicatesIsUnchanged()
    {
        var result = LineTransformService.DeduplicateLines("one\ntwo");

        Assert.Equal("one\ntwo", result.Output);
        Assert.Equal(2, result.OutputLineCount);
        Assert.Equal(0, result.RemovedLineCount);
        Assert.False(result.IsChanged);
    }

    [Fact]
    public void DeduplicateLines_NormalizesCrLfAndCr()
    {
        var result = LineTransformService.DeduplicateLines("a\r\na\rb\r\na");

        Assert.Equal("a\nb", result.Output);
        Assert.Equal(4, result.InputLineCount);
        Assert.Equal(2, result.OutputLineCount);
        Assert.Equal(2, result.RemovedLineCount);
        Assert.False(result.HasTrailingNewline);
    }

    [Fact]
    public void DeduplicateLines_NewlineOnlyInputIsOneEmptyLine()
    {
        var single = LineTransformService.DeduplicateLines("\n");
        Assert.Equal("\n", single.Output);
        Assert.Equal(1, single.InputLineCount);
        Assert.Equal(1, single.OutputLineCount);
        Assert.Equal(0, single.RemovedLineCount);
        Assert.True(single.HasTrailingNewline);
        Assert.False(single.IsChanged);

        var doubled = LineTransformService.DeduplicateLines("\n\n");
        Assert.Equal("\n", doubled.Output);
        Assert.Equal(2, doubled.InputLineCount);
        Assert.Equal(1, doubled.OutputLineCount);
        Assert.Equal(1, doubled.RemovedLineCount);
        Assert.True(doubled.HasTrailingNewline);
    }

    [Fact]
    public void DeduplicateLines_ComparesOrdinalSoUnicodeFormsStayDistinct()
    {
        var result = LineTransformService.DeduplicateLines("caf\u00e9\ncafe\u0301\ncaf\u00e9");

        Assert.Equal("caf\u00e9\ncafe\u0301", result.Output);
        Assert.Equal(3, result.InputLineCount);
        Assert.Equal(2, result.OutputLineCount);
        Assert.Equal(1, result.RemovedLineCount);
    }

    [Fact]
    public void DeduplicateLines_EmptyOrNullInputHasNoLines()
    {
        foreach (var input in new string?[] { string.Empty, null })
        {
            var result = LineTransformService.DeduplicateLines(input);

            Assert.Equal(string.Empty, result.Output);
            Assert.Equal(0, result.InputLineCount);
            Assert.Equal(0, result.OutputLineCount);
            Assert.Equal(0, result.RemovedLineCount);
            Assert.False(result.HasTrailingNewline);
            Assert.False(result.IsChanged);
        }
    }

    [Fact]
    public void DeduplicateLines_CrLfOnlyChangeIsNotReportedAsChanged()
    {
        var result = LineTransformService.DeduplicateLines("a\r\nb\r\n");

        Assert.Equal("a\nb\n", result.Output);
        Assert.False(result.IsChanged);
    }

    [Fact]
    public void SortLines_UsesOrdinalOrderNotCultureOrNumericOrder()
    {
        var result = LineTransformService.SortLines("a\nB\nb\nA\n10\n2\n_\nZ");

        Assert.Equal("10\n2\nA\nB\nZ\n_\na\nb", result.Output);
        Assert.Equal(LineTransformOperation.Sort, result.Operation);
        Assert.Equal(8, result.InputLineCount);
        Assert.Equal(8, result.OutputLineCount);
        Assert.Equal(0, result.RemovedLineCount);
        Assert.False(result.HasTrailingNewline);
        Assert.True(result.IsChanged);
    }

    [Fact]
    public void SortLines_OrdinalOrderForNonAsciiText()
    {
        var result = LineTransformService.SortLines("z\n\u00e4\n\u4e2d\nA");

        Assert.Equal("A\nz\n\u00e4\n\u4e2d", result.Output);
    }

    [Fact]
    public void SortLines_SortsBlankLinesFirstAndPreservesTrailingNewline()
    {
        var result = LineTransformService.SortLines("b\n\na\n");

        Assert.Equal("\na\nb\n", result.Output);
        Assert.Equal(3, result.InputLineCount);
        Assert.Equal(3, result.OutputLineCount);
        Assert.True(result.HasTrailingNewline);
        Assert.True(result.IsChanged);
    }

    [Fact]
    public void SortLines_KeepsAllEmptyLines()
    {
        var result = LineTransformService.SortLines("\n\n");

        Assert.Equal("\n\n", result.Output);
        Assert.Equal(2, result.InputLineCount);
        Assert.Equal(2, result.OutputLineCount);
        Assert.True(result.HasTrailingNewline);
        Assert.False(result.IsChanged);
    }

    [Fact]
    public void SortLines_AlreadySortedOrEmptyInputIsUnchanged()
    {
        var sorted = LineTransformService.SortLines("a\nb");
        Assert.Equal("a\nb", sorted.Output);
        Assert.False(sorted.IsChanged);
        Assert.Equal(0, sorted.RemovedLineCount);

        foreach (var input in new string?[] { string.Empty, null })
        {
            var empty = LineTransformService.SortLines(input);
            Assert.Equal(string.Empty, empty.Output);
            Assert.Equal(0, empty.InputLineCount);
            Assert.Equal(0, empty.OutputLineCount);
            Assert.False(empty.HasTrailingNewline);
            Assert.False(empty.IsChanged);
        }
    }

    [Fact]
    public void SortLines_DoesNotTrimLineContent()
    {
        var result = LineTransformService.SortLines(" b\na\nA ");

        Assert.Equal(" b\nA \na", result.Output);
    }

    [Fact]
    public void SortLines_NormalizesCrLfAndCr()
    {
        var result = LineTransformService.SortLines("b\r\na\rb\r\n");

        Assert.Equal("a\nb\nb\n", result.Output);
        Assert.Equal(3, result.InputLineCount);
        Assert.Equal(3, result.OutputLineCount);
        Assert.True(result.HasTrailingNewline);
    }

    [Fact]
    public void SortLines_IsIdempotent()
    {
        var once = LineTransformService.SortLines("b\nA\na\n\n10\n2");
        var twice = LineTransformService.SortLines(once.Output);

        Assert.Equal(once.Output, twice.Output);
        Assert.False(twice.IsChanged);
    }

    [Theory]
    [InlineData("a\r\nb\rc\n", "a\nb\nc\n")]
    [InlineData("a\r\r\nb", "a\n\nb")]
    [InlineData("\r\n", "\n")]
    [InlineData("a\nb", "a\nb")]
    [InlineData("", "")]
    public void NormalizeNewlines_ConvertsCrLfAndCrToLf(string input, string expected)
    {
        Assert.Equal(expected, LineTransformService.NormalizeNewlines(input));
    }

    [Fact]
    public void NormalizeNewlines_NullBecomesEmpty()
    {
        Assert.Equal(string.Empty, LineTransformService.NormalizeNewlines(null));
    }

    [Fact]
    public void SplitLines_RecordsTrailingNewlineSeparatelyFromEmptyLines()
    {
        var empty = LineTransformService.SplitLines(string.Empty);
        Assert.Empty(empty.Lines);
        Assert.Equal(0, empty.LineCount);
        Assert.False(empty.HasTrailingNewline);
        Assert.Equal(string.Empty, empty.ToText());

        var oneTerminated = LineTransformService.SplitLines("a\n");
        Assert.Equal(new[] { "a" }, oneTerminated.Lines);
        Assert.Equal(1, oneTerminated.LineCount);
        Assert.True(oneTerminated.HasTrailingNewline);
        Assert.Equal("a\n", oneTerminated.ToText());

        var oneWithBlankLine = LineTransformService.SplitLines("a\n\n");
        Assert.Equal(new[] { "a", string.Empty }, oneWithBlankLine.Lines);
        Assert.Equal(2, oneWithBlankLine.LineCount);
        Assert.True(oneWithBlankLine.HasTrailingNewline);
        Assert.Equal("a\n\n", oneWithBlankLine.ToText());

        var newlineOnly = LineTransformService.SplitLines("\n");
        Assert.Equal(new[] { string.Empty }, newlineOnly.Lines);
        Assert.Equal(1, newlineOnly.LineCount);
        Assert.True(newlineOnly.HasTrailingNewline);
        Assert.Equal("\n", newlineOnly.ToText());
    }

    [Fact]
    public void SplitLines_NormalizesMixedLineEndings()
    {
        var split = LineTransformService.SplitLines("a\r\nb\rc");

        Assert.Equal(new[] { "a", "b", "c" }, split.Lines);
        Assert.False(split.HasTrailingNewline);
        Assert.Equal("a\nb\nc", split.ToText());
    }

    [Fact]
    public void SplitLines_NullIsEmpty()
    {
        var split = LineTransformService.SplitLines(null);

        Assert.Empty(split.Lines);
        Assert.False(split.HasTrailingNewline);
    }

    [Fact]
    public void JoinLines_JoinsWithLfAndOptionalTrailingNewline()
    {
        Assert.Equal("a\nb", LineTransformService.JoinLines(new[] { "a", "b" }));
        Assert.Equal("a\nb\n", LineTransformService.JoinLines(new[] { "a", "b" }, trailingNewline: true));
        Assert.Equal(string.Empty, LineTransformService.JoinLines(Array.Empty<string>(), trailingNewline: true));
        Assert.Throws<ArgumentNullException>(() => LineTransformService.JoinLines(null!));
    }

    [Fact]
    public void Transform_DispatchesToTheRequestedOperation()
    {
        const string input = "b\na\nb\nA\na";

        var deduplicated = LineTransformService.Transform(input, LineTransformOperation.Deduplicate);
        Assert.Equal(LineTransformService.DeduplicateLines(input).Output, deduplicated.Output);

        var sorted = LineTransformService.Transform(input, LineTransformOperation.Sort);
        Assert.Equal(LineTransformService.SortLines(input).Output, sorted.Output);

        var ignoreCase = LineTransformService.Transform("A\na\nA", LineTransformOperation.Deduplicate, ignoreCase: true);
        Assert.Equal("A", ignoreCase.Output);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            LineTransformService.Transform("a", (LineTransformOperation)99));
    }
}

public class IdentifierCaseServiceTests
{
    [Theory]
    [InlineData(IdentifierCaseStyle.Camel, "httpServer")]
    [InlineData(IdentifierCaseStyle.Pascal, "HttpServer")]
    [InlineData(IdentifierCaseStyle.Snake, "http_server")]
    [InlineData(IdentifierCaseStyle.Kebab, "http-server")]
    [InlineData(IdentifierCaseStyle.Constant, "HTTP_SERVER")]
    [InlineData(IdentifierCaseStyle.AsciiUpper, "HTTPSERVER")]
    [InlineData(IdentifierCaseStyle.AsciiLower, "httpserver")]
    public void TransformLines_HTTPServer_InEveryStyle(IdentifierCaseStyle style, string expected)
    {
        var result = IdentifierCaseService.TransformLines("HTTPServer", style);

        Assert.Equal(expected, result.Output);
        Assert.Equal(style, result.Style);
        Assert.Equal(1, result.LineCount);
        Assert.Equal(1, result.ChangedLineCount);
        Assert.True(result.IsChanged);
        Assert.False(result.HasTrailingNewline);
    }

    [Theory]
    [InlineData(IdentifierCaseStyle.Camel, "myHttpV2")]
    [InlineData(IdentifierCaseStyle.Pascal, "MyHttpV2")]
    [InlineData(IdentifierCaseStyle.Snake, "my_http_v_2")]
    [InlineData(IdentifierCaseStyle.Kebab, "my-http-v-2")]
    [InlineData(IdentifierCaseStyle.Constant, "MY_HTTP_V_2")]
    [InlineData(IdentifierCaseStyle.AsciiUpper, "MY-HTTP_V2")]
    [InlineData(IdentifierCaseStyle.AsciiLower, "my-http_v2")]
    public void TransformLines_MyHttpV2_InEveryStyle(IdentifierCaseStyle style, string expected)
    {
        Assert.Equal(expected, IdentifierCaseService.TransformLines("my-HTTP_v2", style).Output);
    }

    [Theory]
    [InlineData(IdentifierCaseStyle.Camel, "xmlHttpRequest")]
    [InlineData(IdentifierCaseStyle.Pascal, "XmlHttpRequest")]
    [InlineData(IdentifierCaseStyle.Snake, "xml_http_request")]
    [InlineData(IdentifierCaseStyle.Kebab, "xml-http-request")]
    [InlineData(IdentifierCaseStyle.Constant, "XML_HTTP_REQUEST")]
    public void TransformLines_AcronymRun_StartsTheNextWordAtItsLastUpperLetter(IdentifierCaseStyle style, string expected)
    {
        Assert.Equal(expected, IdentifierCaseService.TransformLines("XMLHttpRequest", style).Output);
    }

    [Fact]
    public void TransformLines_ConvertsEveryLine_AndPreservesIndentBlankLinesAndTrailingNewline()
    {
        var result = IdentifierCaseService.TransformLines(
            "  HTTPServer  \r\n\r\n\tmy-HTTP_v2\r\nplain_line\r\n",
            IdentifierCaseStyle.Snake);

        Assert.Equal("  http_server  \n\n\tmy_http_v_2\nplain_line\n", result.Output);
        Assert.Equal(4, result.LineCount);
        Assert.Equal(2, result.ChangedLineCount);
        Assert.True(result.HasTrailingNewline);
        Assert.True(result.IsChanged);
    }

    [Fact]
    public void TransformLines_NormalizesCrLfAndCrToLf()
    {
        var result = IdentifierCaseService.TransformLines("fooBar\r\nbazQux\rlastOne", IdentifierCaseStyle.Snake);

        Assert.Equal("foo_bar\nbaz_qux\nlast_one", result.Output);
        Assert.Equal(3, result.LineCount);
        Assert.Equal(3, result.ChangedLineCount);
        Assert.False(result.HasTrailingNewline);
    }

    [Fact]
    public void TransformLines_PreservesTrailingNewline()
    {
        var result = IdentifierCaseService.TransformLines("fooBar\n", IdentifierCaseStyle.Snake);

        Assert.Equal("foo_bar\n", result.Output);
        Assert.Equal(1, result.LineCount);
        Assert.True(result.HasTrailingNewline);
    }

    [Fact]
    public void TransformLines_EmptyLinesAndWhitespaceOnlyLinesStayUnchanged()
    {
        var result = IdentifierCaseService.TransformLines("fooBar\n\n   \n\t\n\u3000\nBazQux", IdentifierCaseStyle.Snake);

        Assert.Equal("foo_bar\n\n   \n\t\n\u3000\nbaz_qux", result.Output);
        Assert.Equal(6, result.LineCount);
        Assert.Equal(2, result.ChangedLineCount);
    }

    [Fact]
    public void TransformLines_LinesWithoutWordCharactersStayUnchanged()
    {
        var result = IdentifierCaseService.TransformLines("  ---  \n  __  \n...", IdentifierCaseStyle.Camel);

        Assert.Equal("  ---  \n  __  \n...", result.Output);
        Assert.Equal(3, result.LineCount);
        Assert.Equal(0, result.ChangedLineCount);
        Assert.False(result.IsChanged);
    }

    [Fact]
    public void TransformLines_EmptyOrNullInputHasNoLinesForEveryStyle()
    {
        foreach (var style in Enum.GetValues<IdentifierCaseStyle>())
        {
            foreach (var input in new string?[] { string.Empty, null })
            {
                var result = IdentifierCaseService.TransformLines(input, style);

                Assert.Equal(string.Empty, result.Output);
                Assert.Equal(0, result.LineCount);
                Assert.Equal(0, result.ChangedLineCount);
                Assert.False(result.HasTrailingNewline);
                Assert.False(result.IsChanged);
            }
        }
    }

    [Fact]
    public void TransformLines_UndefinedStyleThrows()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            IdentifierCaseService.TransformLines("fooBar", (IdentifierCaseStyle)99));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            IdentifierCaseService.ConvertLine("fooBar", (IdentifierCaseStyle)99));
    }

    [Theory]
    [InlineData("    HTTPServer   ", IdentifierCaseStyle.Snake, "    http_server   ")]
    [InlineData("\tfooBar\t", IdentifierCaseStyle.Snake, "\tfoo_bar\t")]
    [InlineData("\tfooBar\t", IdentifierCaseStyle.Camel, "\tfooBar\t")]
    [InlineData("  my-HTTP_v2  ", IdentifierCaseStyle.Constant, "  MY_HTTP_V_2  ")]
    [InlineData("  my-HTTP_v2  ", IdentifierCaseStyle.Kebab, "  my-http-v-2  ")]
    [InlineData("  foo bar  ", IdentifierCaseStyle.Camel, "  fooBar  ")]
    [InlineData("  foo bar  ", IdentifierCaseStyle.Pascal, "  FooBar  ")]
    [InlineData("\u3000fooBar\u3000", IdentifierCaseStyle.Snake, "\u3000foo_bar\u3000")]
    [InlineData("  fooBar", IdentifierCaseStyle.Snake, "  foo_bar")]
    [InlineData("fooBar  ", IdentifierCaseStyle.Snake, "foo_bar  ")]
    [InlineData("   ", IdentifierCaseStyle.Snake, "   ")]
    [InlineData("  ---  ", IdentifierCaseStyle.Snake, "  ---  ")]
    [InlineData("", IdentifierCaseStyle.Snake, "")]
    public void ConvertLine_PreservesIndentationAndTrailingWhitespace(string line, IdentifierCaseStyle style, string expected)
    {
        Assert.Equal(expected, IdentifierCaseService.ConvertLine(line, style));
    }

    [Fact]
    public void ConvertLine_NullReturnsEmpty()
    {
        Assert.Equal(string.Empty, IdentifierCaseService.ConvertLine(null, IdentifierCaseStyle.Snake));
    }

    [Fact]
    public void ConvertLine_AsciiStylesDoNotTrimOrReword()
    {
        Assert.Equal("  FOOBAR  ", IdentifierCaseService.ConvertLine("  fooBar  ", IdentifierCaseStyle.AsciiUpper));
        Assert.Equal("  foobar  ", IdentifierCaseService.ConvertLine("  fooBar  ", IdentifierCaseStyle.AsciiLower));
        Assert.Equal("  fooBar  ", IdentifierCaseService.ConvertLine("  fooBar  ", IdentifierCaseStyle.Camel));
    }

    [Theory]
    [InlineData("fooBarBaz", new[] { "foo", "Bar", "Baz" })]
    [InlineData("HTTPServer", new[] { "HTTP", "Server" })]
    [InlineData("XMLHttpRequest", new[] { "XML", "Http", "Request" })]
    [InlineData("parseURL", new[] { "parse", "URL" })]
    [InlineData("ABc", new[] { "A", "Bc" })]
    [InlineData("URL", new[] { "URL" })]
    [InlineData("my-HTTP_v2", new[] { "my", "HTTP", "v", "2" })]
    [InlineData("foo  bar", new[] { "foo", "bar" })]
    [InlineData("__foo--bar__", new[] { "foo", "bar" })]
    [InlineData("hello.world", new[] { "hello", "world" })]
    [InlineData("version2Beta", new[] { "version", "2", "Beta" })]
    [InlineData("v2", new[] { "v", "2" })]
    [InlineData("HTTP2Server", new[] { "HTTP", "2", "Server" })]
    [InlineData("2fast2furious", new[] { "2", "fast", "2", "furious" })]
    [InlineData("a12b", new[] { "a", "12", "b" })]
    [InlineData("\u7528\u6237ID", new[] { "\u7528\u6237", "ID" })]
    [InlineData("Caf\u00e9_au_lait", new[] { "Caf\u00e9", "au", "lait" })]
    [InlineData("\u00dcber\u00c4pfel", new[] { "\u00dcber", "\u00c4pfel" })]
    [InlineData("\ud840\udc00Foo", new[] { "\ud840\udc00", "Foo" })]
    [InlineData("cafe\u0301Bar", new[] { "cafe\u0301", "Bar" })]
    public void SplitWords_AppliesCaseAcronymSeparatorAndDigitBoundaries(string text, string[] expected)
    {
        Assert.Equal(expected, IdentifierCaseService.SplitWords(text));
    }

    [Fact]
    public void SplitWords_EmptyNullOrNoWordCharactersReturnsNoWords()
    {
        Assert.Empty(IdentifierCaseService.SplitWords(string.Empty));
        Assert.Empty(IdentifierCaseService.SplitWords(null));
        Assert.Empty(IdentifierCaseService.SplitWords("--- ___ ..."));
    }

    [Fact]
    public void TransformLines_NonAsciiLettersAreWordCharactersAndOnlyAsciiCaseChanges()
    {
        Assert.Equal("\u7528\u6237_id_\u540d\u79f0", IdentifierCaseService.ToSnakeCase("\u7528\u6237ID \u540d\u79f0").Output);
        Assert.Equal("\u7528\u6237Id\u540d\u79f0", IdentifierCaseService.ToCamelCase("\u7528\u6237ID \u540d\u79f0").Output);
        Assert.Equal("\u7528\u6237_ID_\u540d\u79f0", IdentifierCaseService.ToConstantCase("\u7528\u6237ID \u540d\u79f0").Output);
        Assert.Equal("caf\u00e9-au-lait", IdentifierCaseService.ToKebabCase("Caf\u00e9AuLait").Output);
        Assert.Equal("CAF\u00e9_AU_LAIT", IdentifierCaseService.ToConstantCase("Caf\u00e9_au_lait").Output);
        Assert.Equal("\u00dcber_cool", IdentifierCaseService.ToSnakeCase("\u00dcberCool").Output);
        Assert.Equal("\u00c9cole", IdentifierCaseService.ToSnakeCase("\u00c9COLE").Output);
        Assert.Equal("\ud840\udc00_foo", IdentifierCaseService.ToSnakeCase("\ud840\udc00Foo").Output);
        Assert.Equal("cafe\u0301_bar", IdentifierCaseService.ToSnakeCase("cafe\u0301Bar").Output);
    }

    [Fact]
    public void AsciiUpperAndLower_OnlyMapAsciiLetters()
    {
        Assert.Equal("ABCXYZ \u00e9\u00df\u00fc\u0130\u0131\u4e2d\u6587", IdentifierCaseService.ToAsciiUpperCase("abcXYZ \u00e9\u00df\u00fc\u0130\u0131\u4e2d\u6587").Output);
        Assert.Equal("abcxyz \u00c9\u1e9e\u00dc\u0130\u0131\u4e2d\u6587", IdentifierCaseService.ToAsciiLowerCase("ABCxyz \u00c9\u1e9e\u00dc\u0130\u0131\u4e2d\u6587").Output);
        Assert.Equal("STRA\u00dfE", IdentifierCaseService.ToAsciiUpperCase("stra\u00dfe").Output);
        Assert.Equal("\u0130stanbul", IdentifierCaseService.ToAsciiLowerCase("\u0130STANBUL").Output);
        Assert.Equal("\u00c9cole", IdentifierCaseService.ToAsciiLowerCase("\u00c9COLE").Output);
        Assert.Equal("  FOOBAR\t", IdentifierCaseService.ToAsciiUpperCase("  fooBar\t").Output);
        Assert.Equal("\u00ff-\u00e6-\u00df-\u4e2d\u6587-\ud83d\ude00", IdentifierCaseService.ToAsciiUpperCase("\u00ff-\u00e6-\u00df-\u4e2d\u6587-\ud83d\ude00").Output);
    }

    [Fact]
    public void AsciiCase_ChangedLineCountOnlyCountsLinesWithAsciiLettersToChange()
    {
        var result = IdentifierCaseService.ToAsciiUpperCase("a\nB\n1\n\u00e9\n\u4e2d\u6587");

        Assert.Equal("A\nB\n1\n\u00e9\n\u4e2d\u6587", result.Output);
        Assert.Equal(5, result.LineCount);
        Assert.Equal(1, result.ChangedLineCount);
    }

    [Theory]
    [InlineData(IdentifierCaseStyle.Camel)]
    [InlineData(IdentifierCaseStyle.Pascal)]
    [InlineData(IdentifierCaseStyle.Snake)]
    [InlineData(IdentifierCaseStyle.Kebab)]
    [InlineData(IdentifierCaseStyle.Constant)]
    [InlineData(IdentifierCaseStyle.AsciiUpper)]
    [InlineData(IdentifierCaseStyle.AsciiLower)]
    public void TransformLines_IsIdempotent(IdentifierCaseStyle style)
    {
        var once = IdentifierCaseService.TransformLines("  my-HTTP_v2\nfooBar_baz\n", style);
        var twice = IdentifierCaseService.TransformLines(once.Output, style);

        Assert.Equal(once.Output, twice.Output);
        Assert.Equal(0, twice.ChangedLineCount);
    }

    [Fact]
    public void ConvenienceMethods_MatchTheEnumBasedApi()
    {
        const string input = "HTTPServer";

        Assert.Equal(IdentifierCaseService.TransformLines(input, IdentifierCaseStyle.Camel).Output, IdentifierCaseService.ToCamelCase(input).Output);
        Assert.Equal(IdentifierCaseService.TransformLines(input, IdentifierCaseStyle.Pascal).Output, IdentifierCaseService.ToPascalCase(input).Output);
        Assert.Equal(IdentifierCaseService.TransformLines(input, IdentifierCaseStyle.Snake).Output, IdentifierCaseService.ToSnakeCase(input).Output);
        Assert.Equal(IdentifierCaseService.TransformLines(input, IdentifierCaseStyle.Kebab).Output, IdentifierCaseService.ToKebabCase(input).Output);
        Assert.Equal(IdentifierCaseService.TransformLines(input, IdentifierCaseStyle.Constant).Output, IdentifierCaseService.ToConstantCase(input).Output);
        Assert.Equal(IdentifierCaseService.TransformLines(input, IdentifierCaseStyle.AsciiUpper).Output, IdentifierCaseService.ToAsciiUpperCase(input).Output);
        Assert.Equal(IdentifierCaseService.TransformLines(input, IdentifierCaseStyle.AsciiLower).Output, IdentifierCaseService.ToAsciiLowerCase(input).Output);
        Assert.Equal("http_server", IdentifierCaseService.ToSnakeCase(input).Output);
    }
}
