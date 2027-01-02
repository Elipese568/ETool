using EliTool.Core.Text;

namespace EliTool.Tests;

public class OcrTextFormatterTests
{
    // ---------- NormalizeLine：trim 与空白折叠 ----------

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   \t  ", "")]
    [InlineData("  hello  ", "hello")]
    [InlineData("hello   world", "hello world")]
    [InlineData("\thello\tworld\r\n", "hello world")]
    [InlineData("中文\u3000\u3000测试", "中文 测试")]
    [InlineData("a\u00A0b", "a b")]
    [InlineData("a\u200Bb", "a b")]
    public void NormalizeLine_TrimsAndCollapsesWhitespace(string? input, string expected)
    {
        Assert.Equal(expected, OcrTextFormatter.NormalizeLine(input));
    }

    // ---------- 空输入 / 空结果 ----------

    [Fact]
    public void Format_NullSource_ReturnsEmptyResult()
    {
        var result = OcrTextFormatter.Format(null);

        Assert.Equal(OcrFormatStatus.Empty, result.Status);
        Assert.True(result.IsEmpty);
        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(string.Empty, result.CopyText);
        Assert.Empty(result.Lines);
        Assert.Empty(result.Paragraphs);
        Assert.Equal(0, result.LineCount);
        Assert.Equal(0, result.ParagraphCount);
        Assert.Equal(0, result.CharacterCount);
        Assert.Equal(0, result.SourceLineCount);
        Assert.Equal(0, result.DroppedEmptyLineCount);
        Assert.False(result.WasTruncated);
    }

    [Fact]
    public void Format_EmptyOrWhitespaceOnlyLines_ReturnsEmptyAndCountsDropped()
    {
        var sources = new OcrLineSource?[]
        {
            null,
            new OcrLineSource(string.Empty),
            new OcrLineSource("   \t "),
            new OcrLineSource("\r\n")
        };

        var result = OcrTextFormatter.Format(sources);

        Assert.Equal(OcrFormatStatus.Empty, result.Status);
        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(4, result.SourceLineCount);
        Assert.Equal(4, result.DroppedEmptyLineCount);
        Assert.False(result.WasTruncated);
    }

    [Fact]
    public void Format_AllBlankWithBounds_StillEmpty()
    {
        var sources = new[]
        {
            new OcrLineSource("  ", 0, 0, 100, 20),
            new OcrLineSource("", 0, 100, 100, 20)
        };

        var result = OcrTextFormatter.Format(sources);

        Assert.True(result.IsEmpty);
        Assert.Equal(2, result.DroppedEmptyLineCount);
        Assert.Equal(0, result.ParagraphCount);
    }

    // ---------- 单行 / 多行 / 段落 ----------

    [Fact]
    public void Format_SingleLine_TrimsAndReturnsOneLine()
    {
        var result = OcrTextFormatter.Format(new[] { new OcrLineSource("  Hello   world  ") });

        Assert.Equal(OcrFormatStatus.Success, result.Status);
        Assert.False(result.IsEmpty);
        Assert.Equal("Hello world", result.Text);
        Assert.Equal("Hello world", result.CopyText);
        Assert.Equal(new[] { "Hello world" }, result.Lines);
        Assert.Equal(1, result.ParagraphCount);
        Assert.Equal(1, result.LineCount);
        Assert.Equal(1, result.SourceLineCount);
        Assert.Equal(0, result.DroppedEmptyLineCount);
    }

    [Fact]
    public void Format_MultipleLinesWithoutBounds_KeepsLinesInOneParagraph()
    {
        var result = OcrTextFormatter.Format(new[]
        {
            new OcrLineSource("第一行"),
            new OcrLineSource("第二行"),
            new OcrLineSource("第三行")
        });

        Assert.Equal("第一行\n第二行\n第三行", result.Text);
        Assert.Equal(1, result.ParagraphCount);
        Assert.Equal(3, result.LineCount);
        Assert.Equal(new[] { "第一行", "第二行", "第三行" }, result.Lines);
        Assert.Equal(3, result.SourceLineCount);
        Assert.False(result.WasTruncated);
    }

    [Fact]
    public void Format_BlankLineBetweenSources_IsDroppedButKeepsOtherLines()
    {
        var result = OcrTextFormatter.FormatLines(new[] { "first", "  ", "second", null, "third" });

        Assert.Equal("first\nsecond\nthird", result.Text);
        Assert.Equal(5, result.SourceLineCount);
        Assert.Equal(2, result.DroppedEmptyLineCount);
        Assert.Equal(3, result.LineCount);
    }

    [Fact]
    public void Format_LargeVerticalGap_StartsNewParagraph()
    {
        // 每行高 20，行间距 2 → 同一段；第三行与上一行间隙 60 > 0.85 * 20 → 新段落。
        var result = OcrTextFormatter.Format(new[]
        {
            new OcrLineSource("第一段第一行", 0, 0, 200, 20),
            new OcrLineSource("第一段第二行", 0, 22, 200, 20),
            new OcrLineSource("第二段", 0, 102, 200, 20)
        });

        Assert.Equal("第一段第一行\n第一段第二行\n\n第二段", result.Text);
        Assert.Equal(2, result.ParagraphCount);
        Assert.Equal(3, result.LineCount);
        Assert.Equal(2, result.Paragraphs[0].Lines.Count);
        Assert.Equal("第一段第一行\n第一段第二行", result.Paragraphs[0].Text);
        Assert.Equal("第二段", result.Paragraphs[1].Text);
    }

    [Fact]
    public void Format_SmallVerticalGap_StaysInSameParagraph()
    {
        var result = OcrTextFormatter.Format(new[]
        {
            new OcrLineSource("line one", 0, 0, 200, 20),
            new OcrLineSource("line two", 0, 24, 200, 20)
        });

        Assert.Equal(1, result.ParagraphCount);
        Assert.Equal("line one\nline two", result.Text);
    }

    [Fact]
    public void Format_LinesWithoutBounds_DoNotTriggerParagraphBreak()
    {
        var result = OcrTextFormatter.Format(new[]
        {
            new OcrLineSource("no bounds one"),
            new OcrLineSource("no bounds two", 0, 500, 0, 0),
            new OcrLineSource("no bounds three")
        });

        Assert.Equal(1, result.ParagraphCount);
        Assert.Equal("no bounds one\nno bounds two\nno bounds three", result.Text);
    }

    [Fact]
    public void Format_ParagraphGapRatio_ControlsSplitting()
    {
        var sources = new[]
        {
            new OcrLineSource("one", 0, 0, 100, 20),
            new OcrLineSource("two", 0, 25, 100, 20)
        };

        var sameParagraph = OcrTextFormatter.Format(sources, new OcrFormatOptions { ParagraphGapRatio = 0.5 });
        var split = OcrTextFormatter.Format(sources, new OcrFormatOptions { ParagraphGapRatio = 0.1 });

        Assert.Equal(1, sameParagraph.ParagraphCount);
        Assert.Equal(2, split.ParagraphCount);
        Assert.Equal("one\n\ntwo", split.Text);
    }

    [Fact]
    public void Format_InvalidGapRatio_FallsBackToDefault()
    {
        var sources = new[]
        {
            new OcrLineSource("one", 0, 0, 100, 20),
            new OcrLineSource("two", 0, 21, 100, 20)
        };

        foreach (var ratio in new[] { double.NaN, double.PositiveInfinity, -1.0 })
        {
            var result = OcrTextFormatter.Format(sources, new OcrFormatOptions { ParagraphGapRatio = ratio });

            Assert.Equal(1, result.ParagraphCount);
            Assert.Equal("one\ntwo", result.Text);
        }
    }

    [Fact]
    public void Format_OverlappingOrOutOfOrderBounds_DoesNotSplit()
    {
        var result = OcrTextFormatter.Format(new[]
        {
            new OcrLineSource("second visually", 0, 10, 100, 20),
            new OcrLineSource("first visually", 0, 0, 100, 20)
        });

        Assert.Equal(1, result.ParagraphCount);
        Assert.Equal("second visually\nfirst visually", result.Text);
    }

    // ---------- 段落内合并换行（可选） ----------

    [Fact]
    public void Format_MergeWrappedLines_JoinsChineseWithoutSpace()
    {
        var result = OcrTextFormatter.Format(
            new[]
            {
                new OcrLineSource("这是一段被自动换行的中文", 0, 0, 300, 20),
                new OcrLineSource("文字，应当直接相连。", 0, 22, 300, 20)
            },
            new OcrFormatOptions { MergeWrappedLines = true });

        Assert.Equal("这是一段被自动换行的中文文字，应当直接相连。", result.Text);
        Assert.Equal(1, result.LineCount);
        Assert.Equal(1, result.ParagraphCount);
    }

    [Fact]
    public void Format_MergeWrappedLines_JoinsEnglishWithSpace()
    {
        var result = OcrTextFormatter.Format(
            new[]
            {
                new OcrLineSource("The quick brown fox", 0, 0, 300, 20),
                new OcrLineSource("jumps over the lazy dog.", 0, 22, 300, 20)
            },
            new OcrFormatOptions { MergeWrappedLines = true });

        Assert.Equal("The quick brown fox jumps over the lazy dog.", result.Text);
        Assert.Equal(1, result.LineCount);
    }

    [Fact]
    public void Format_MergeWrappedLines_DoesNotMergeAcrossParagraphs()
    {
        var result = OcrTextFormatter.Format(
            new[]
            {
                new OcrLineSource("第一段", 0, 0, 300, 20),
                new OcrLineSource("第一段第二行", 0, 22, 300, 20),
                new OcrLineSource("第二段", 0, 120, 300, 20)
            },
            new OcrFormatOptions { MergeWrappedLines = true });

        Assert.Equal("第一段第一段第二行\n\n第二段", result.Text);
        Assert.Equal(2, result.ParagraphCount);
        Assert.Equal(2, result.LineCount);
    }

    [Fact]
    public void Format_MergeWrappedLines_MixedScriptBoundaryHasNoSpace()
    {
        var result = OcrTextFormatter.FormatLines(
            new[] { "使用 Windows", "11 系统" },
            new OcrFormatOptions { MergeWrappedLines = true });

        Assert.Equal("使用 Windows 11 系统", result.Text);

        var cjkBoundary = OcrTextFormatter.FormatLines(
            new[] { "Windows 系统", "设置" },
            new OcrFormatOptions { MergeWrappedLines = true });

        Assert.Equal("Windows 系统设置", cjkBoundary.Text);
    }

    // ---------- 截断保护 ----------

    [Fact]
    public void Format_MaxSourceLines_IgnoresExtraLinesAndMarksTruncated()
    {
        var sources = Enumerable.Range(1, 5).Select(i => new OcrLineSource($"line {i}")).ToArray();

        var result = OcrTextFormatter.Format(sources, new OcrFormatOptions { MaxSourceLines = 3 });

        Assert.Equal("line 1\nline 2\nline 3", result.Text);
        Assert.Equal(3, result.SourceLineCount);
        Assert.True(result.WasTruncated);
    }

    [Fact]
    public void Format_MaxSourceLinesExactCount_IsNotTruncated()
    {
        var sources = new[] { new OcrLineSource("a"), new OcrLineSource("b") };

        var result = OcrTextFormatter.Format(sources, new OcrFormatOptions { MaxSourceLines = 2 });

        Assert.Equal("a\nb", result.Text);
        Assert.False(result.WasTruncated);
    }

    [Fact]
    public void Format_MaxOutputCharacters_TruncatesAndMarksTruncated()
    {
        var sources = new[]
        {
            new OcrLineSource("abcdef"),
            new OcrLineSource("ghijkl")
        };

        var result = OcrTextFormatter.Format(sources, new OcrFormatOptions { MaxOutputCharacters = 9 });

        Assert.True(result.WasTruncated);
        Assert.Equal("abcdef\ngh", result.Text);
        Assert.Equal(9, result.CharacterCount);
        Assert.True(result.CharacterCount <= 9);
        Assert.Equal(new[] { "abcdef", "gh" }, result.Lines);
    }

    [Fact]
    public void Format_MaxOutputCharactersZero_ReturnsEmptyButFlagsTruncated()
    {
        var result = OcrTextFormatter.Format(
            new[] { new OcrLineSource("text") },
            new OcrFormatOptions { MaxOutputCharacters = 0 });

        Assert.True(result.IsEmpty);
        Assert.Equal(string.Empty, result.Text);
        Assert.True(result.WasTruncated);
        Assert.Equal(1, result.SourceLineCount);
    }

    [Fact]
    public void Format_NegativeLimits_AreTreatedAsZeroWithoutThrowing()
    {
        var result = OcrTextFormatter.Format(
            new[] { new OcrLineSource("text") },
            new OcrFormatOptions { MaxOutputCharacters = -5, MaxSourceLines = -1 });

        Assert.True(result.IsEmpty);
        Assert.True(result.WasTruncated);
        Assert.Equal(0, result.SourceLineCount);
    }

    // ---------- CopyAll 文本 ----------

    [Fact]
    public void GetCopyText_ReturnsExactFormattedText()
    {
        var result = OcrTextFormatter.Format(new[]
        {
            new OcrLineSource("第一行", 0, 0, 100, 20),
            new OcrLineSource("第二行", 0, 100, 100, 20)
        });

        Assert.Equal("第一行\n\n第二行", result.Text);
        Assert.Equal(result.Text, result.CopyText);
        Assert.Equal(result.Text, OcrTextFormatter.GetCopyText(result));
        Assert.Same(result.Text, OcrTextFormatter.GetCopyText(result));
    }

    [Fact]
    public void GetCopyText_NullOrEmptyResult_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, OcrTextFormatter.GetCopyText(null));

        var empty = OcrTextFormatter.Format(Array.Empty<OcrLineSource>());
        Assert.Equal(string.Empty, OcrTextFormatter.GetCopyText(empty));
    }

    [Fact]
    public void FormatLines_NullInput_ReturnsEmpty()
    {
        var result = OcrTextFormatter.FormatLines(null);

        Assert.True(result.IsEmpty);
        Assert.Equal(string.Empty, OcrTextFormatter.GetCopyText(result));
    }

    // ---------- 图片缩放规划 ----------

    [Theory]
    [InlineData(8192, 6144, 4096, 3072)]
    [InlineData(5000, 1000, 4096, 819)]
    [InlineData(4096, 4096, 4096, 4096)]
    [InlineData(1920, 1080, 1920, 1080)]
    [InlineData(400, 300, 400, 300)]
    public void OcrImageScaler_LargeOrNormalImages_KeepAspectWithinMaxEdge(int w, int h, int expectedW, int expectedH)
    {
        var plan = OcrImageScaler.Plan(w, h);

        Assert.True(plan.IsValid);
        Assert.Equal(w, plan.SourceWidth);
        Assert.Equal(h, plan.SourceHeight);
        Assert.Equal(expectedW, plan.TargetWidth);
        Assert.Equal(expectedH, plan.TargetHeight);
        Assert.True(Math.Max(plan.TargetWidth, plan.TargetHeight) <= OcrImageScaler.DefaultMaxEdge);
    }

    [Theory]
    [InlineData(300, 300, 600, 600)]
    [InlineData(399, 200, 798, 400)]
    [InlineData(100, 100, 200, 200)]
    [InlineData(50, 10, 200, 40)]
    [InlineData(20, 20, 40, 40)]
    [InlineData(10, 10, 40, 40)]
    public void OcrImageScaler_SmallImages_AreUpscaledBetweenTwoAndFourTimes(int w, int h, int expectedW, int expectedH)
    {
        var plan = OcrImageScaler.Plan(w, h);

        Assert.Equal(expectedW, plan.TargetWidth);
        Assert.Equal(expectedH, plan.TargetHeight);
        Assert.True(plan.NeedsScaling);
        Assert.True(plan.Scale >= 2.0);
        Assert.True(plan.Scale <= 4.0);
    }

    [Fact]
    public void OcrImageScaler_NoScalingPlan_ReportsNeedsScalingFalse()
    {
        var plan = OcrImageScaler.Plan(1920, 1080);

        Assert.False(plan.NeedsScaling);
        Assert.Equal(1.0, plan.Scale, 3);
    }

    [Fact]
    public void OcrImageScaler_InvalidDimensions_ReturnInvalidPlan()
    {
        foreach (var (w, h) in new[] { (0, 100), (100, 0), (-1, 100), (0, 0) })
        {
            var plan = OcrImageScaler.Plan(w, h);

            Assert.False(plan.IsValid);
            Assert.False(plan.NeedsScaling);
            Assert.Equal(1.0, plan.Scale, 3);
        }
    }

    [Fact]
    public void OcrImageScaler_CustomMaxEdge_IsRespected()
    {
        var plan = OcrImageScaler.Plan(2000, 1000, 500);

        Assert.Equal(500, plan.TargetWidth);
        Assert.Equal(250, plan.TargetHeight);
        Assert.True(plan.NeedsScaling);
    }

    [Fact]
    public void OcrImageScaler_VerySmallImage_CanStillBeBelowEngineMinimum()
    {
        var plan = OcrImageScaler.Plan(1, 1);

        Assert.Equal(4, plan.TargetWidth);
        Assert.Equal(4, plan.TargetHeight);
        Assert.True(Math.Min(plan.TargetWidth, plan.TargetHeight) < OcrImageScaler.MinimumEngineEdge);
    }
}
