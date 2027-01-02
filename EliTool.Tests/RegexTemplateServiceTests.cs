using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using EliTool.Core.Text;

namespace EliTool.Tests;

public class RegexTemplateServiceTests
{
    private static RegexTemplateResult ReplaceOk(
        string input,
        string pattern,
        string? replacement,
        RegexTemplateOptions options = default)
    {
        var result = RegexTemplateService.Replace(input, pattern, replacement, options);
        Assert.True(result.Success, result.Error);
        Assert.Equal(RegexTemplateStatus.Success, result.Status);
        Assert.Null(result.Error);
        return result;
    }

    private static RegexTemplateResult WrapOk(string input, string template, TemplateEscapeMode escapeMode = TemplateEscapeMode.None)
    {
        var result = RegexTemplateService.Wrap(input, template, escapeMode);
        Assert.True(result.Success, result.Error);
        Assert.Equal(RegexTemplateStatus.Success, result.Status);
        Assert.Null(result.Error);
        return result;
    }

    private static void AssertFailure(RegexTemplateResult result, RegexTemplateStatus status)
    {
        Assert.False(result.Success);
        Assert.Equal(status, result.Status);
        Assert.Equal(string.Empty, result.Output);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.Equal(0, result.MatchCount);
    }

    // ---------- 正则替换：基础行为 ----------

    [Fact]
    public void Replace_LiteralPattern_ReplacesEveryOccurrence()
    {
        var result = ReplaceOk("a-b-a", "a", "X");

        Assert.Equal("X-b-X", result.Output);
        Assert.Equal(2, result.MatchCount);
    }

    [Fact]
    public void Replace_NumberedCaptures_UseDotNetReplacementSyntax()
    {
        var result = ReplaceOk("foo-bar", "(\\w+)-(\\w+)", "$2/$1");

        Assert.Equal("bar/foo", result.Output);
        Assert.Equal(1, result.MatchCount);
        Assert.Equal("a[b]c", ReplaceOk("abc", "(b)", "[$1]").Output);
    }

    [Fact]
    public void Replace_NamedGroup_CanBeReferencedWithDollarBrace()
    {
        var result = ReplaceOk("foo-12", "(?<word>[a-z]+)-(?<num>\\d+)", "${num}:${word}");

        Assert.Equal("12:foo", result.Output);
        Assert.Equal("12:foo", ReplaceOk("foo-12", "(?<word>[a-z]+)-(?<num>\\d+)", "$2:$1").Output);
    }

    [Fact]
    public void Replace_ReplacementSpecialTokens_AreExpandedLikeDotNet()
    {
        Assert.Equal("a$c", ReplaceOk("abc", "b", "$$").Output);
        Assert.Equal("abc", ReplaceOk("abc", "b", "$&").Output);
        Assert.Equal("aac", ReplaceOk("abc", "b", "$`").Output);
        Assert.Equal("acc", ReplaceOk("abc", "b", "$'").Output);
        Assert.Equal("aabcc", ReplaceOk("abc", "b", "$_").Output);
        Assert.Equal("[b]", ReplaceOk("b", "(a)|(b)", "[$+]").Output);
    }

    [Fact]
    public void Replace_UnknownDollarReferences_AreEmittedLiterally()
    {
        Assert.Equal("a$xc", ReplaceOk("abc", "b", "$x").Output);
        Assert.Equal("a${nope}c", ReplaceOk("abc", "b", "${nope}").Output);
        Assert.Equal("a$10c", ReplaceOk("abc", "(b)", "$10").Output);
        Assert.Equal("a$c", ReplaceOk("abc", "b", "$").Output);
        Assert.Equal("a${c", ReplaceOk("abc", "b", "${").Output);
        Assert.Equal("a$$1c", ReplaceOk("abc", "b", "$$$1").Output);
    }

    [Fact]
    public void Replace_EmptyOrNullReplacement_DeletesAllMatches()
    {
        var withEmpty = ReplaceOk("a1b2", "\\d", "");
        Assert.Equal("ab", withEmpty.Output);
        Assert.Equal(2, withEmpty.MatchCount);

        var withNull = RegexTemplateService.Replace("a1b2", "\\d", null);
        Assert.True(withNull.Success, withNull.Error);
        Assert.Equal("ab", withNull.Output);
    }

    [Fact]
    public void Replace_ZeroLengthMatches_AdvanceLikeRegexReplace()
    {
        var zeroWidth = ReplaceOk("ba", "a*", "X");
        Assert.Equal(Regex.Replace("ba", "a*", "X"), zeroWidth.Output);
        Assert.Equal("XbXX", zeroWidth.Output);
        Assert.Equal(3, zeroWidth.MatchCount);

        var boundaries = ReplaceOk("ab cd", "\\b", "|");
        Assert.Equal("|ab| |cd|", boundaries.Output);
        Assert.Equal(4, boundaries.MatchCount);
    }

    [Fact]
    public void Replace_PreservesNewlinesAndUnicodeText()
    {
        Assert.Equal("你好!世界", ReplaceOk("你好🙂世界", "🙂", "!").Output);
        Assert.Equal("中文", ReplaceOk("中文123", "\\d+", "").Output);
        Assert.Equal("> a\r\n> b\n> c", ReplaceOk("a\r\nb\nc", "^", "> ", new RegexTemplateOptions(Multiline: true)).Output);
    }

    // ---------- 正则替换：选项 ----------

    [Fact]
    public void Replace_Options_IgnoreCase_Multiline_Singleline()
    {
        Assert.Equal("xx", ReplaceOk("abcABC", "abc", "x", new RegexTemplateOptions(IgnoreCase: true)).Output);
        Assert.Equal("xABC", ReplaceOk("abcABC", "abc", "x").Output);

        Assert.Equal("> a\n> b", ReplaceOk("a\nb", "^", "> ", new RegexTemplateOptions(Multiline: true)).Output);
        Assert.Equal("a\n> b", ReplaceOk("a\nb", "^b", "> b", new RegexTemplateOptions(Multiline: true)).Output);
        Assert.Equal("a\nb", ReplaceOk("a\nb", "^b", "> b").Output);

        Assert.Equal("x", ReplaceOk("a\nb", "a.b", "x", new RegexTemplateOptions(Singleline: true)).Output);
        Assert.Equal("a\nb", ReplaceOk("a\nb", "a.b", "x").Output);

        Assert.Equal("x", ReplaceOk("ab", "a b", "x", new RegexTemplateOptions(IgnorePatternWhitespace: true)).Output);
    }

    // ---------- 正则替换：错误与上限 ----------

    [Fact]
    public void Replace_EmptyOrNullInput_ReturnsEmptyStatus()
    {
        foreach (var input in new string?[] { null, string.Empty })
        {
            var result = RegexTemplateService.Replace(input, "a", "b");

            Assert.True(result.Success);
            Assert.True(result.IsEmpty);
            Assert.Equal(RegexTemplateStatus.EmptyInput, result.Status);
            Assert.Equal(string.Empty, result.Output);
            Assert.Null(result.Error);
        }
    }

    [Fact]
    public void Replace_EmptyOrNullPattern_ReturnsChineseError()
    {
        foreach (var pattern in new string?[] { null, string.Empty })
        {
            var result = RegexTemplateService.Replace("abc", pattern, "x");

            AssertFailure(result, RegexTemplateStatus.InvalidPattern);
            Assert.Contains("不能为空", result.Error);
        }
    }

    [Fact]
    public void Replace_InvalidPattern_ReturnsChineseError()
    {
        var result = RegexTemplateService.Replace("abc", "(", "x");

        AssertFailure(result, RegexTemplateStatus.InvalidPattern);
        Assert.Contains("正则表达式无效", result.Error);
    }

    [Fact]
    public void Replace_UnsupportedNonBacktrackingConstructs_ReturnUnsupportedPattern()
    {
        var patterns = new[]
        {
            "(?=a)",
            "(?<=a)b",
            "(a)\\1",
            "(?>a+)",
            "(a)(?(1)b|c)"
        };

        foreach (var pattern in patterns)
        {
            var result = RegexTemplateService.Replace("aa", pattern, "x");

            AssertFailure(result, RegexTemplateStatus.UnsupportedPattern);
            Assert.Contains("非回溯", result.Error);
        }
    }

    [Fact]
    public void Replace_TooLongInput_ReturnsInputTooLong()
    {
        var input = new string('a', RegexTemplateService.MaxInputLength + 1);

        var result = RegexTemplateService.Replace(input, "a", "b");

        AssertFailure(result, RegexTemplateStatus.InputTooLong);
        Assert.Contains("1,000,000", result.Error);
    }

    [Fact]
    public void Replace_TooLongPattern_ReturnsPatternTooLong()
    {
        var pattern = new string('a', RegexTemplateService.MaxPatternLength + 1);

        var result = RegexTemplateService.Replace("abc", pattern, "x");

        AssertFailure(result, RegexTemplateStatus.PatternTooLong);
        Assert.Contains("2,000", result.Error);
    }

    [Fact]
    public void Replace_TooLongReplacement_ReturnsReplacementTooLong()
    {
        var replacement = new string('x', RegexTemplateService.MaxReplacementLength + 1);

        var result = RegexTemplateService.Replace("abc", "a", replacement);

        AssertFailure(result, RegexTemplateStatus.ReplacementTooLong);
        Assert.Contains("10,000", result.Error);
    }

    [Fact]
    public void Replace_OutputTooLong_IsRejectedWithoutBuildingTheWholeResult()
    {
        var replacement = new string('x', 5_000);

        var result = RegexTemplateService.Replace(new string('a', 500), "a", replacement);

        AssertFailure(result, RegexTemplateStatus.OutputTooLong);
        Assert.Contains("2,000,000", result.Error);
    }

    [Fact]
    public void Replace_OutputTooLong_FromPrefixAndSuffixTokens_IsRejected()
    {
        // $` 与 $' 每次都会复制匹配前/后的原文；用短替换文本也能触发输出上限保护。
        var input = new string('a', 60_000);
        var replacement = "$`$'";

        var result = RegexTemplateService.Replace(input, "a", replacement);

        AssertFailure(result, RegexTemplateStatus.OutputTooLong);
    }

    [Fact]
    public void Replace_CatastrophicBacktrackingPattern_CompletesInLinearTime()
    {
        var input = new string('a', 5_000) + "X";
        var stopwatch = Stopwatch.StartNew();

        var result = RegexTemplateService.Replace(input, "^(a+)+$", "y");

        stopwatch.Stop();
        Assert.True(result.Success, result.Error);
        Assert.Equal(input, result.Output);
        Assert.Equal(0, result.MatchCount);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(5),
            $"非回溯引擎应在线性时间内完成，实际耗时 {stopwatch.Elapsed}。");
        Assert.InRange(RegexTemplateService.RegexTimeout, TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void Replace_LargeButAllowedInput_Works()
    {
        var input = new string('a', 200_000) + "-TOKEN";

        var result = ReplaceOk(input, "TOKEN", "done");

        Assert.Equal(1, result.MatchCount);
        Assert.Equal(200_005, result.Output.Length);
        Assert.EndsWith("-done", result.Output);
        Assert.StartsWith(new string('a', 100), result.Output);
    }

    // ---------- 模板包裹：基础行为 ----------

    [Fact]
    public void Wrap_TextPlaceholder_SubstitutesInput()
    {
        var result = WrapOk("hello", "```\n{{text}}\n```");

        Assert.Equal("```\nhello\n```", result.Output);
        Assert.Equal(0, result.MatchCount);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Wrap_MultipleTextPlaceholders_ReplaceAll()
    {
        Assert.Equal("[hi] and [hi]", WrapOk("hi", "[{{text}}] and [{{text}}]").Output);
        Assert.Equal("hihi", WrapOk("hi", "{{text}}{{text}}").Output);
    }

    [Fact]
    public void Wrap_TemplateWithoutOpeningBraces_IsUsedAsPrefix()
    {
        Assert.Equal("> x", WrapOk("x", "> ").Output);
        Assert.Equal("prefixx", WrapOk("x", "prefix").Output);
        Assert.Equal("a { b } c x", WrapOk("x", "a { b } c ").Output);
        Assert.Equal(" x", WrapOk("x", " ").Output);
    }

    [Fact]
    public void Wrap_EmptyInput_ReturnsEmptyStatus()
    {
        foreach (var input in new string?[] { null, string.Empty })
        {
            var result = RegexTemplateService.Wrap(input, "{{text}}");

            Assert.True(result.Success);
            Assert.True(result.IsEmpty);
            Assert.Equal(RegexTemplateStatus.EmptyInput, result.Status);
            Assert.Equal(string.Empty, result.Output);
            Assert.Null(result.Error);
        }

        // 空输入的判断优先于模板校验。
        Assert.Equal(RegexTemplateStatus.EmptyInput, RegexTemplateService.Wrap(string.Empty, string.Empty).Status);
    }

    [Fact]
    public void Wrap_EmptyTemplate_ReturnsEmptyTemplate()
    {
        foreach (var template in new string?[] { null, string.Empty })
        {
            var result = RegexTemplateService.Wrap("x", template);

            AssertFailure(result, RegexTemplateStatus.EmptyTemplate);
            Assert.Contains("模板", result.Error);
        }
    }

    [Fact]
    public void Wrap_UnknownPlaceholder_ReturnsInvalidTemplate()
    {
        var templates = new[] { "{{name}}", "{{ text }}", "{{}}", "{{Text}}", "{{text:upper}}", "{{1+1}}" };

        foreach (var template in templates)
        {
            var result = RegexTemplateService.Wrap("x", template);

            AssertFailure(result, RegexTemplateStatus.InvalidTemplate);
            Assert.Contains("只支持 {{text}}", result.Error);
        }

        Assert.Contains("{{name}}", RegexTemplateService.Wrap("x", "{{name}}").Error);
    }

    [Fact]
    public void Wrap_UnclosedPlaceholder_ReturnsInvalidTemplate()
    {
        foreach (var template in new[] { "abc {{text", "{{", "a {{text} b" })
        {
            var result = RegexTemplateService.Wrap("x", template);

            AssertFailure(result, RegexTemplateStatus.InvalidTemplate);
            Assert.Contains("没有闭合", result.Error);
        }
    }

    [Fact]
    public void Wrap_EscapedBraces_ProduceLiteralBraces()
    {
        // 模板含 {{，按占位符语法解析；转义后没有真正的占位符，所以不会再追加输入。
        Assert.Equal("{{text}}", WrapOk("hello", "{{{{text}}}}").Output);
        Assert.Equal("{{hello}}", WrapOk("hello", "{{{{{{text}}}}").Output);
        Assert.Equal("{{}}", WrapOk("hello", "{{{{}}}}").Output);
        Assert.Equal("{{", WrapOk("hello", "{{{{").Output);
        Assert.Equal("{{text}}", WrapOk("hello", "{{{{text}}").Output);
        Assert.Equal("a { b } c hello", WrapOk("hello", "a { b } c {{text}}").Output);
        Assert.Equal("hello}}", WrapOk("hello", "{{text}}}}").Output);
        Assert.Equal("{{x}}y", WrapOk("x", "{{{{{{text}}}}}}y").Output);
    }

    [Fact]
    public void Wrap_InputIsNotReparsedAsTemplate()
    {
        Assert.Equal("A{{text}}B", WrapOk("{{text}}", "A{{text}}B").Output);
        Assert.Equal("[{{7*7}}]", WrapOk("{{7*7}}", "[{{text}}]").Output);
        Assert.Equal("{{{{x}}}}", WrapOk("{{{{x}}}}", "{{text}}").Output);
    }

    // ---------- 模板包裹：转义、预设与上限 ----------

    [Fact]
    public void EscapeHtml_EscapesFiveSpecialCharacters_AndKeepsEverythingElse()
    {
        Assert.Equal(
            "&lt;a href=&quot;x&quot;&gt;Tom &amp; Jerry&#39;s&lt;/a&gt;",
            RegexTemplateService.EscapeHtml("<a href=\"x\">Tom & Jerry's</a>"));
        Assert.Equal("中文\n\t🙂", RegexTemplateService.EscapeHtml("中文\n\t🙂"));
        Assert.Equal(string.Empty, RegexTemplateService.EscapeHtml(null));
        Assert.Equal("&amp;amp;", RegexTemplateService.EscapeHtml("&amp;"));
    }

    [Fact]
    public void EscapeJsonString_EscapesQuotesBackslashControlsAndLoneSurrogates()
    {
        var expected = "\\\"" + "\\\\" + "\\b" + "\\f" + "\\n" + "\\r" + "\\t" + "\\u0000" + "\\u001f";
        Assert.Equal(expected, RegexTemplateService.EscapeJsonString("\"\\\b\f\n\r\t\0\u001f"));
        Assert.Equal("\\ud83d", RegexTemplateService.EscapeJsonString("\ud83d"));
        Assert.Equal("\\ude42", RegexTemplateService.EscapeJsonString("\ude42"));
        Assert.Equal("🙂", RegexTemplateService.EscapeJsonString("🙂"));
        Assert.Equal("中文", RegexTemplateService.EscapeJsonString("中文"));
        Assert.Equal(string.Empty, RegexTemplateService.EscapeJsonString(null));
    }

    [Fact]
    public void Wrap_WithEscapeMode_EscapesInputBeforeSubstitution()
    {
        Assert.Equal("<pre>&lt;x&gt;</pre>", WrapOk("<x>", "<pre>{{text}}</pre>", TemplateEscapeMode.Html).Output);
        Assert.Equal("<x>", WrapOk("<x>", "{{text}}", TemplateEscapeMode.None).Output);
        Assert.Equal("<pre>&lt;x&gt;", WrapOk("<x>", "<pre>", TemplateEscapeMode.Html).Output);
        Assert.Equal("\"a\\n\"", WrapOk("a\n", "\"{{text}}\"", TemplateEscapeMode.JsonString).Output);
    }

    [Fact]
    public void ApplyPreset_MarkdownFence_Quotes_Html_Json()
    {
        var fence = RegexTemplateService.GetPreset(TemplatePreset.MarkdownCodeFence);
        Assert.NotNull(fence);
        Assert.Equal("```\n{{text}}\n```", fence!.Template);
        Assert.Equal(TemplateEscapeMode.None, fence.EscapeMode);

        var fenced = RegexTemplateService.ApplyPreset("code", TemplatePreset.MarkdownCodeFence);
        Assert.True(fenced.Success, fenced.Error);
        Assert.Equal("```\ncode\n```", fenced.Output);

        Assert.Equal("\"hello\"", RegexTemplateService.ApplyPreset("hello", TemplatePreset.DoubleQuotes).Output);
        Assert.Equal("'hello'", RegexTemplateService.ApplyPreset("hello", TemplatePreset.SingleQuotes).Output);
        Assert.Equal(
            "a &lt; b &amp; &quot;c&quot; &#39;d&#39;",
            RegexTemplateService.ApplyPreset("a < b & \"c\" 'd'", TemplatePreset.HtmlEscape).Output);
        Assert.Equal(
            "\"a\\\"b\\\\c\\n\"",
            RegexTemplateService.ApplyPreset("a\"b\\c\n", TemplatePreset.JsonString).Output);
    }

    [Fact]
    public void ApplyPreset_JsonString_IsValidJson_AndRoundTrips()
    {
        var original = "a\"b\\c\n\t\r\b\f\u0001\u001f中文🙂";

        var result = RegexTemplateService.ApplyPreset(original, TemplatePreset.JsonString);

        Assert.True(result.Success, result.Error);
        Assert.StartsWith("\"", result.Output);
        Assert.EndsWith("\"", result.Output);
        Assert.Contains("🙂", result.Output);
        using var document = JsonDocument.Parse(result.Output);
        Assert.Equal(JsonValueKind.String, document.RootElement.ValueKind);
        Assert.Equal(original, document.RootElement.GetString());
        Assert.Equal(original, JsonSerializer.Deserialize<string>(result.Output));
    }

    [Fact]
    public void Presets_AreCompleteOrderedAndDescribed()
    {
        var presets = RegexTemplateService.Presets;

        Assert.Equal(5, presets.Count);
        Assert.Equal(
            new[]
            {
                TemplatePreset.MarkdownCodeFence,
                TemplatePreset.DoubleQuotes,
                TemplatePreset.SingleQuotes,
                TemplatePreset.HtmlEscape,
                TemplatePreset.JsonString
            },
            presets.Select(preset => preset.Preset).ToArray());
        Assert.All(presets, preset =>
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.Title));
            Assert.False(string.IsNullOrWhiteSpace(preset.Description));
            Assert.False(string.IsNullOrWhiteSpace(preset.Template));
        });
        Assert.Null(RegexTemplateService.GetPreset(TemplatePreset.Custom));
        Assert.Throws<ArgumentOutOfRangeException>(() => RegexTemplateService.ApplyPreset("x", TemplatePreset.Custom));
    }

    [Fact]
    public void Wrap_TooLongInput_TooLongTemplate_AndOutputTooLong_AreRejected()
    {
        AssertFailure(
            RegexTemplateService.Wrap(new string('a', RegexTemplateService.MaxInputLength + 1), "{{text}}"),
            RegexTemplateStatus.InputTooLong);
        AssertFailure(
            RegexTemplateService.Wrap("x", new string('a', RegexTemplateService.MaxTemplateLength + 1)),
            RegexTemplateStatus.TemplateTooLong);

        var repeatedPlaceholders = string.Concat(Enumerable.Repeat("{{text}}", 3));
        AssertFailure(
            RegexTemplateService.Wrap(new string('a', RegexTemplateService.MaxInputLength), repeatedPlaceholders),
            RegexTemplateStatus.OutputTooLong);

        // HTML 转义把每个 & 放大为 5 个字符，转义后的输入本身就会超过输出上限。
        AssertFailure(
            RegexTemplateService.Wrap(new string('&', 500_000), "{{text}}", TemplateEscapeMode.Html),
            RegexTemplateStatus.OutputTooLong);
    }

    [Fact]
    public void Limits_ArePositiveAndDocumented()
    {
        Assert.True(RegexTemplateService.MaxInputLength > 0);
        Assert.True(RegexTemplateService.MaxPatternLength > 0);
        Assert.True(RegexTemplateService.MaxReplacementLength > 0);
        Assert.True(RegexTemplateService.MaxTemplateLength > 0);
        Assert.True(RegexTemplateService.MaxOutputLength > 0);
        Assert.True(RegexTemplateService.MaxOutputLength >= RegexTemplateService.MaxInputLength);
    }
}
