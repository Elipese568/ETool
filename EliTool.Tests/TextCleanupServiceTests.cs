using EliTool.Core.Text;

namespace EliTool.Tests;

public class TextCleanupServiceTests
{
    private const string Fence = "\u0060\u0060\u0060";

    // ---------- 默认值 / 空输入 / 长度上限 ----------

    [Fact]
    public void Clean_DefaultOptions_OnlyTrimsOuterWhitespace()
    {
        var result = TextCleanupService.Clean("  \tHello   world  \n");

        Assert.Equal(TextCleanupStatus.Success, result.Status);
        Assert.True(result.IsSuccess);
        Assert.Equal("Hello   world", result.Text);
        Assert.Null(result.ErrorMessage);
        Assert.True(new TextCleanupOptions().TrimWhitespace);
        Assert.False(new TextCleanupOptions().MergeHardLineBreaks);
        Assert.False(new TextCleanupOptions().CollapseWhitespace);
        Assert.False(new TextCleanupOptions().NormalizePunctuation);
        Assert.False(new TextCleanupOptions().StripMarkdown);
    }

    [Fact]
    public void Clean_NullOrEmpty_ReturnsEmptyStatusAndZeroStatistics()
    {
        foreach (var input in new string?[] { null, string.Empty })
        {
            var result = TextCleanupService.Clean(input);

            Assert.Equal(TextCleanupStatus.Empty, result.Status);
            Assert.True(result.IsEmpty);
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Empty, result.Text);
            Assert.Null(result.ErrorMessage);
            Assert.Equal(TextStatistics.Empty, result.Statistics);
            Assert.Equal(0, result.Statistics.Words);
            Assert.Equal(0, result.Statistics.Lines);
        }
    }

    [Fact]
    public void Clean_WhitespaceOnly_IsSuccessWithEmptyOutput()
    {
        var result = TextCleanupService.Clean(" \t\r\n ");

        Assert.Equal(TextCleanupStatus.Success, result.Status);
        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(0, result.Statistics.Characters);
        Assert.Equal(0, result.Statistics.Lines);
    }

    [Fact]
    public void Clean_TooLong_ReturnsErrorInsteadOfThrowing()
    {
        var input = new string('a', TextCleanupService.MaxInputLength + 1);

        var result = TextCleanupService.Clean(input);

        Assert.Equal(TextCleanupStatus.InputTooLong, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(string.Empty, result.Text);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("超过", result.ErrorMessage);
    }

    [Fact]
    public void Clean_ExactlyAtMaxLength_Succeeds()
    {
        var input = new string('a', TextCleanupService.MaxInputLength);

        var result = TextCleanupService.Clean(input, new TextCleanupOptions { TrimWhitespace = false });

        Assert.Equal(TextCleanupStatus.Success, result.Status);
        Assert.Equal(TextCleanupService.MaxInputLength, result.Text.Length);
    }

    [Fact]
    public void Clean_OptionsNull_UsesDefaults()
    {
        var result = TextCleanupService.Clean("  abc  ", null);

        Assert.Equal("abc", result.Text);
    }

    [Fact]
    public void Clean_LineEndingsAreAlwaysNormalized()
    {
        var options = new TextCleanupOptions { TrimWhitespace = false };

        Assert.Equal("a\nb\nc", TextCleanupService.Clean("a\r\nb\rc", options).Text);
        Assert.Equal("  a  ", TextCleanupService.Clean("  a  ", options).Text);
    }

    // ---------- 去首尾空白 ----------

    [Theory]
    [InlineData("  hello  ", "hello")]
    [InlineData("\t\n hello \r\n", "hello")]
    [InlineData("\u3000全角空格\u3000", "全角空格")]
    [InlineData("hello", "hello")]
    [InlineData("   ", "")]
    public void Clean_TrimWhitespace_TrimsBothEnds(string input, string expected)
    {
        var options = new TextCleanupOptions { TrimWhitespace = true };

        Assert.Equal(expected, TextCleanupService.Clean(input, options).Text);
    }

    [Fact]
    public void Clean_TrimWhitespaceOff_KeepsOuterWhitespace()
    {
        var options = new TextCleanupOptions { TrimWhitespace = false };

        var result = TextCleanupService.Clean(" \t a \n", options);

        Assert.Equal(" \t a \n", result.Text);
    }

    // ---------- 压缩连续空白 ----------

    [Fact]
    public void CollapseWhitespace_CompressesSpacesAndTabsButKeepsNewlines()
    {
        var options = new TextCleanupOptions { TrimWhitespace = false, CollapseWhitespace = true };

        Assert.Equal("a b c", TextCleanupService.Clean("a   b\t\tc", options).Text);
        // 换行前的横向空白会被丢弃；换行后的行首连续空白压缩为一个空格。
        Assert.Equal("a\n b", TextCleanupService.Clean("a  \n  b", options).Text);
        Assert.Equal("a b\n\nc d", TextCleanupService.Clean("a  b\n\nc\t\td", options).Text);
    }

    [Fact]
    public void CollapseWhitespace_HandlesUnicodeSpaces()
    {
        Assert.Equal("a b", TextCleanupService.CollapseWhitespace("a\u3000\u00A0\u2003b"));
        Assert.Equal("a\nb", TextCleanupService.CollapseWhitespace("a\nb"));
    }

    // ---------- 硬折行 ----------

    [Theory]
    [InlineData("a\nb", "a b")]
    [InlineData("Hello\nworld", "Hello world")]
    [InlineData("你好\n世界", "你好世界")]
    [InlineData("Hello\n世界", "Hello世界")]
    [InlineData("你好\nworld", "你好world")]
    [InlineData("a-\nb", "ab")]
    [InlineData("hyphen-\nated", "hyphenated")]
    [InlineData("well-known\nterm", "well-known term")]
    [InlineData("中文-\n下一行", "中文-下一行")]
    public void MergeHardLineBreaks_JoinsSingleNewlines(string input, string expected)
    {
        Assert.Equal(expected, TextCleanupService.MergeHardLineBreaks(input));
    }

    [Fact]
    public void MergeHardLineBreaks_KeepsParagraphsAndCollapsesBlankRuns()
    {
        Assert.Equal("a\n\nb", TextCleanupService.MergeHardLineBreaks("a\n\nb"));
        Assert.Equal("a\n\nb", TextCleanupService.MergeHardLineBreaks("a\n\n\n\nb"));
        Assert.Equal("first line\n\nsecond paragraph continues", TextCleanupService.MergeHardLineBreaks("  first\n  line  \n\n\n second paragraph\n continues "));
    }

    [Fact]
    public void MergeHardLineBreaks_DoesNotJoinAcrossBlankLine()
    {
        Assert.Equal("word-\n\nnext", TextCleanupService.MergeHardLineBreaks("word-\n\nnext"));
        Assert.Equal("a\n\nb", TextCleanupService.MergeHardLineBreaks("\n\na\n\nb\n\n"));
    }

    [Fact]
    public void MergeHardLineBreaks_HyphenRules()
    {
        Assert.Equal("COVID19", TextCleanupService.MergeHardLineBreaks("COVID-\n19"));
        // 数字前的连字符不是英文软连字符：保留连字符，并按普通硬折行补一个空格。
        Assert.Equal("2019- 2020", TextCleanupService.MergeHardLineBreaks("2019-\n2020"));
        Assert.Equal("ab c", TextCleanupService.MergeHardLineBreaks("a-\nb c"));
    }

    [Fact]
    public void MergeHardLineBreaks_EnglishPunctuationBoundaries()
    {
        Assert.Equal("Hello, world!", TextCleanupService.MergeHardLineBreaks("Hello,\nworld!"));
        Assert.Equal("(note) here", TextCleanupService.MergeHardLineBreaks("(note)\nhere"));
        Assert.Equal("“quoted” word", TextCleanupService.MergeHardLineBreaks("“quoted”\nword"));
        Assert.Equal("well-known term", TextCleanupService.MergeHardLineBreaks("well-known\nterm"));
    }

    // ---------- 标点归一化 ----------

    [Fact]
    public void NormalizePunctuation_ChineseDominant_ConvertsAsciiToFullWidth()
    {
        var result = TextCleanupService.NormalizePunctuation("你好,世界!这是测试.工作(继续)");

        Assert.Equal("你好，世界！这是测试。工作（继续）", result);
    }

    [Fact]
    public void NormalizePunctuation_ChineseText_FullWidthPunctuationIsNotChanged()
    {
        const string input = "中文，标点！保持不变。";

        Assert.Equal(input, TextCleanupService.NormalizePunctuation(input));
    }

    [Fact]
    public void NormalizePunctuation_LatinDominant_ConvertsFullWidthToAscii()
    {
        var result = TextCleanupService.NormalizePunctuation("Hello，world！This is fine。Really？Yes；OK：done。（note）");

        Assert.Equal("Hello,world!This is fine.Really?Yes;OK:done.(note)", result);
    }

    [Fact]
    public void NormalizePunctuation_EnglishText_AsciiPunctuationIsNotChanged()
    {
        const string input = "Hello, world. The value is 1,234.56 at 12:30.";

        Assert.Equal(input, TextCleanupService.NormalizePunctuation(input));
    }

    [Fact]
    public void NormalizePunctuation_ChineseText_ProtectsThousandsDecimalAndTime()
    {
        const string input = "价格是 1,234.56 元，时间 12:30。";

        Assert.Equal(input, TextCleanupService.NormalizePunctuation(input));
    }

    [Fact]
    public void NormalizePunctuation_ChineseText_ConvertsSentencePunctuationAroundNumbers()
    {
        var result = TextCleanupService.NormalizePunctuation("时间12:30,价格3.14,共5.");

        Assert.Equal("时间12:30，价格3.14，共5。", result);
    }

    [Fact]
    public void NormalizePunctuation_ProtectsUrlsEmailsAndCodeSpans()
    {
        const string urlInput = "访问 https://example.com/a?x=1&y=2 看看。";
        Assert.Equal(urlInput, TextCleanupService.NormalizePunctuation(urlInput));

        const string emailInput = "联系 someone@example.com,谢谢.";
        Assert.Equal("联系 someone@example.com，谢谢。", TextCleanupService.NormalizePunctuation(emailInput));

        const string codeInput = "请用 \u0060a, b.\u0060 示例,谢谢.";
        Assert.Equal("请用 \u0060a, b.\u0060 示例，谢谢。", TextCleanupService.NormalizePunctuation(codeInput));
    }

    [Fact]
    public void NormalizePunctuation_NoClearMajority_LeavesTextAlone()
    {
        Assert.Equal("1,234.56 12:30", TextCleanupService.NormalizePunctuation("1,234.56 12:30"));
        Assert.Equal("ab,你好", TextCleanupService.NormalizePunctuation("ab,你好"));
    }

    [Fact]
    public void NormalizePunctuation_ProtectsEllipsisAbbreviationAndFileName()
    {
        const string input = "请读 readme.md 和 U.S. 文本...然后继续阅读.";

        Assert.Equal("请读 readme.md 和 U.S. 文本...然后继续阅读。", TextCleanupService.NormalizePunctuation(input));
    }

    [Fact]
    public void NormalizePunctuation_LatinDominant_ConvertsQuotesAndEnumerationComma()
    {
        Assert.Equal("He said \"hi\" and left; apples, pears.", TextCleanupService.NormalizePunctuation("He said “hi” and left； apples、 pears。"));
        Assert.Equal("don't", TextCleanupService.NormalizePunctuation("don’t"));
    }

    // ---------- Markdown / HTML ----------

    [Fact]
    public void StripMarkdown_HeadingsAndEmphasis()
    {
        const string input = "# Title\n\nThis is **bold** and *italic* and ***both***.";

        Assert.Equal("Title\n\nThis is bold and italic and both.", TextCleanupService.StripMarkdown(input));
    }

    [Fact]
    public void StripMarkdown_InlineCodeIsKeptWithoutBackticksAndNotFormatted()
    {
        const string input = "Use \u0060var x = 1;\u0060 now. \u0060**x**\u0060";

        Assert.Equal("Use var x = 1; now. **x**", TextCleanupService.StripMarkdown(input));
    }

    [Fact]
    public void StripMarkdown_FencedCodeKeepsContentAndDropsFenceLines()
    {
        var input = Fence + "csharp\nvar x = **1**;\n" + Fence + "\nAfter **bold**.";

        var result = TextCleanupService.StripMarkdown(input);

        Assert.Equal("var x = **1**;\nAfter bold.", result);
    }

    [Fact]
    public void StripMarkdown_LinksImagesAndAutolinks()
    {
        const string input = "[OpenAI](https://openai.com) and ![logo](logo.png) and <https://example.com>.";

        Assert.Equal("OpenAI and logo and https://example.com.", TextCleanupService.StripMarkdown(input));
    }

    [Fact]
    public void StripMarkdown_ListsBlockquotesAndTaskItems()
    {
        const string input = "- one\n- two\n\n> quote\n\n1. first\n2. second\n- [x] done";

        Assert.Equal("one\ntwo\n\nquote\n\nfirst\nsecond\ndone", TextCleanupService.StripMarkdown(input));
    }

    [Fact]
    public void StripMarkdown_ProtectsIntrawordUnderscoresAndUnpairedMarkers()
    {
        Assert.Equal("snake_case_name stays; gone.", TextCleanupService.StripMarkdown("snake_case_name stays; ~~gone~~."));
        Assert.Equal("2 * 3 * 4 stays", TextCleanupService.StripMarkdown("2 * 3 * 4 stays"));
        Assert.Equal("a_b_c", TextCleanupService.StripMarkdown("a_b_c"));
    }

    [Fact]
    public void StripMarkdown_RespectsBackslashEscapes()
    {
        Assert.Equal("*not italic* and 2 * 3", TextCleanupService.StripMarkdown("\\*not italic\\* and 2 * 3"));
    }

    [Fact]
    public void StripMarkdown_RemovesHtmlCommentsTagsAndDecodesEntities()
    {
        Assert.Equal("Hello bold & text.", TextCleanupService.StripMarkdown("Hello <!-- hidden --><b>bold</b> &amp; text."));
    }

    [Fact]
    public void StripMarkdown_ReferenceLinksAndDefinitions()
    {
        const string input = "[text][ref]\n\n[ref]: https://example.com";

        // StripMarkdown 本身不裁剪首尾空白；被移除的定义行留下空行，交由 Clean 的 TrimWhitespace 处理。
        Assert.Equal("text\n\n", TextCleanupService.StripMarkdown(input));
        Assert.Equal("text", TextCleanupService.Clean(input, new TextCleanupOptions { StripMarkdown = true }).Text);
    }

    [Fact]
    public void StripMarkdown_HeadingsWithClosingHashesAndBlockquoteHeading()
    {
        Assert.Equal("Title", TextCleanupService.StripMarkdown("## Title ##"));
        Assert.Equal("Quoted heading", TextCleanupService.StripMarkdown("> # Quoted heading"));
    }

    [Fact]
    public void StripMarkdown_CombinedWithHardLineMerge()
    {
        var options = new TextCleanupOptions
        {
            TrimWhitespace = true,
            MergeHardLineBreaks = true,
            StripMarkdown = true
        };

        const string input = "# 标题\n\n第一行\n第二行\n\n- item **bold**";

        var result = TextCleanupService.Clean(input, options);

        Assert.Equal("标题\n\n第一行第二行\n\nitem bold", result.Text);
    }

    [Fact]
    public void StripMarkdown_UnclosedFence_KeepsContent()
    {
        var input = Fence + "\ncode line\nmore code";

        Assert.Equal("code line\nmore code", TextCleanupService.StripMarkdown(input));
    }

    // ---------- 统计 ----------

    [Fact]
    public void CountStatistics_EmptyText_IsAllZero()
    {
        var stats = TextCleanupService.CountStatistics(string.Empty);
        var nullStats = TextCleanupService.CountStatistics(null);

        Assert.Equal(0, stats.Characters);
        Assert.Equal(0, stats.NonWhitespaceCharacters);
        Assert.Equal(0, stats.Words);
        Assert.Equal(0, stats.Lines);
        Assert.Equal(0, stats.Utf8Bytes);
        Assert.Equal(TextStatistics.Empty, stats);
        Assert.Equal(stats, nullStats);
        Assert.Equal(0, stats.Chars);
        Assert.Equal(0, stats.NoSpace);
        Assert.Equal(0, stats.Bytes);
    }

    [Fact]
    public void CountStatistics_MixedChineseEnglish_IsSelfConsistent()
    {
        const string input = "Hello, world!\n你好，世界！";

        var stats = TextCleanupService.CountStatistics(input);

        Assert.Equal(20, stats.Characters);
        Assert.Equal(18, stats.NonWhitespaceCharacters);
        Assert.Equal(6, stats.Words);
        Assert.Equal(2, stats.Lines);
        Assert.Equal(32, stats.Utf8Bytes);
        Assert.Equal(stats.Characters, stats.Chars);
        Assert.Equal(stats.NonWhitespaceCharacters, stats.NoSpace);
        Assert.Equal(stats.Utf8Bytes, stats.Bytes);
    }

    [Fact]
    public void CountStatistics_ChineseCharactersCountOneWordEach_LatinRunsCountOne()
    {
        Assert.Equal(5, TextCleanupService.CountStatistics("Hello世界2024年").Words);
        Assert.Equal(5, TextCleanupService.CountStatistics("don't state-of-the-art 3.14 1,234 12:30").Words);
        Assert.Equal(5, TextCleanupService.CountStatistics("我爱ETool编程").Words);
        Assert.Equal(2, TextCleanupService.CountStatistics("foo_bar").Words);
        Assert.Equal(0, TextCleanupService.CountStatistics("，。！？ …").Words);
    }

    [Fact]
    public void CountStatistics_CharactersAreUnicodeScalars_AndUtf8BytesReflectEncoding()
    {
        var stats = TextCleanupService.CountStatistics("😀");

        Assert.Equal(1, stats.Characters);
        Assert.Equal(1, stats.NonWhitespaceCharacters);
        Assert.Equal(4, stats.Utf8Bytes);
        Assert.Equal(0, stats.Words);
        Assert.Equal(1, stats.Lines);
    }

    [Fact]
    public void CountStatistics_WhitespaceAndNewlines()
    {
        var stats = TextCleanupService.CountStatistics("a b\tc\n");

        Assert.Equal(6, stats.Characters);
        Assert.Equal(3, stats.NonWhitespaceCharacters);
        Assert.Equal(3, stats.Words);
        Assert.Equal(1, stats.Lines);
        Assert.Equal(6, stats.Utf8Bytes);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("a", 1)]
    [InlineData("a\n", 1)]
    [InlineData("a\nb", 2)]
    [InlineData("\n", 1)]
    [InlineData("\n\n", 2)]
    [InlineData("a\n\nb", 3)]
    [InlineData("a\r\nb\r\n", 2)]
    [InlineData("a\rb", 2)]
    public void CountStatistics_LineCount(string input, int expectedLines)
    {
        Assert.Equal(expectedLines, TextCleanupService.CountStatistics(input).Lines);
    }

    [Fact]
    public void Clean_StatisticsMatchCleanedText()
    {
        var result = TextCleanupService.Clean("  a   b  ", new TextCleanupOptions { TrimWhitespace = true, CollapseWhitespace = true });

        Assert.Equal("a b", result.Text);
        var expectedStats = TextCleanupService.CountStatistics("a b");
        Assert.Equal(expectedStats.Characters, result.Statistics.Characters);
        Assert.Equal(expectedStats.NonWhitespaceCharacters, result.Statistics.NonWhitespaceCharacters);
        Assert.Equal(expectedStats.Words, result.Statistics.Words);
        Assert.Equal(expectedStats.Lines, result.Statistics.Lines);
        Assert.Equal(expectedStats.Utf8Bytes, result.Statistics.Utf8Bytes);
        Assert.Equal(expectedStats, result.Statistics);
        Assert.Equal(3, result.Statistics.Characters);
        Assert.Equal(2, result.Statistics.Words);
    }

    // ---------- 其它边界 ----------

    [Fact]
    public void Clean_AllOptionsEnabled_DoesNotBreakEnglishOrNumbers()
    {
        var options = new TextCleanupOptions
        {
            TrimWhitespace = true,
            MergeHardLineBreaks = true,
            CollapseWhitespace = true,
            NormalizePunctuation = true,
            StripMarkdown = true
        };

        const string input = "# Notes\n\nThe value is **1,234.56** at\n12:30.\n\n- keep this";

        var result = TextCleanupService.Clean(input, options);

        Assert.Equal("Notes\n\nThe value is 1,234.56 at 12:30.\n\nkeep this", result.Text);
    }

    [Fact]
    public void NormalizeLineEndings_HandlesNullAndAllLineEndings()
    {
        Assert.Equal(string.Empty, TextCleanupService.NormalizeLineEndings(null));
        Assert.Equal("a\nb\n", TextCleanupService.NormalizeLineEndings("a\r\nb\r"));
        Assert.Equal("a\nb", TextCleanupService.NormalizeLineEndings("a\nb"));
        Assert.Same("a\nb", TextCleanupService.NormalizeLineEndings("a\nb"));
    }
}
