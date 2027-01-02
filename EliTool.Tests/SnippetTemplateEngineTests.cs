using System.Globalization;
using System.Reflection;
using EliTool.Core.Text;

namespace EliTool.Tests;

public class SnippetTemplateEngineTests
{
    private static readonly DateTimeOffset FixedLocalNow = new(2026, 3, 5, 9, 7, 8, TimeSpan.FromHours(8));
    private const string FixedUserName = "t9-tester";
    private const string FixedClipboard = "  第一行\n第二行  ";
    private const string FixedGuidText = "12345678-1234-4abc-8def-0123456789ab";

    private static SnippetExpansionContext CreateContext(string? clipboard = null, string? userName = null) => new()
    {
        LocalNow = FixedLocalNow,
        UserName = userName ?? FixedUserName,
        ClipboardText = clipboard ?? string.Empty,
        UuidFactory = () => Guid.Parse(FixedGuidText)
    };

    private static SnippetExpansionResult Expand(string? template, SnippetExpansionContext? context = null) =>
        SnippetTemplateEngine.Expand(template, context ?? CreateContext());

    private static string Text(string template, SnippetExpansionContext? context = null)
    {
        var result = Expand(template, context);
        Assert.True(result.Success, $"“{template}” 应展开成功，实际状态 {result.Status}：{result.ErrorMessage}");
        return result.Text;
    }

    private static int PrimaryCursor(string template, SnippetExpansionContext? context = null)
    {
        var result = Expand(template, context);
        Assert.True(result.Success, result.ErrorMessage);
        Assert.NotNull(result.CursorPosition);
        return result.CursorPosition!.Value;
    }

    private static void AssertFailed(SnippetExpansionResult result, SnippetExpansionStatus expectedStatus)
    {
        Assert.Equal(expectedStatus, result.Status);
        Assert.False(result.Success);
        Assert.Equal(string.Empty, result.Text);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Empty(result.CursorPositions);
        Assert.Null(result.CursorPosition);
        Assert.Empty(result.UnknownTokens);
    }

    [Theory]
    [InlineData("{{date}}", "2026-03-05")]
    [InlineData("{{date_compact}}", "20260305")]
    [InlineData("{{date_slash}}", "2026/03/05")]
    [InlineData("{{time}}", "09:07")]
    [InlineData("{{time_sec}}", "09:07:08")]
    [InlineData("{{datetime}}", "2026-03-05 09:07")]
    [InlineData("{{weekday}}", "星期四")]
    [InlineData("{{year}}", "2026")]
    [InlineData("{{year2}}", "26")]
    [InlineData("{{month}}", "03")]
    [InlineData("{{month_num}}", "3")]
    [InlineData("{{day}}", "05")]
    [InlineData("{{day_num}}", "5")]
    [InlineData("{{timestamp}}", "1772672828")]
    [InlineData("{{user}}", FixedUserName)]
    [InlineData("{{uuid}}", FixedGuidText)]
    [InlineData("{{clipboard}}", FixedClipboard)]
    [InlineData("{{clipboard_trim}}", "第一行\n第二行")]
    public void Tokens_UseInjectedFixedContext(string template, string expected)
    {
        Assert.Equal(expected, Text(template, CreateContext(clipboard: FixedClipboard)));
    }

    [Fact]
    public void Timestamp_UsesUnixSecondsFromInjectedLocalNow()
    {
        Assert.Equal("1772672828", Text("{{timestamp}}"));
        Assert.Equal(FixedLocalNow.ToUnixTimeSeconds(), long.Parse(Text("{{timestamp}}"), CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("{{date+7}}", "2026-03-12")]
    [InlineData("{{date+7d}}", "2026-03-12")]
    [InlineData("{{date-1}}", "2026-03-04")]
    [InlineData("{{date-1d}}", "2026-03-04")]
    [InlineData("{{date+0}}", "2026-03-05")]
    [InlineData("{{date+30}}", "2026-04-04")]
    [InlineData("{{date+300}}", "2026-12-30")]
    [InlineData("{{date+365}}", "2027-03-05")]
    [InlineData("{{date_compact-1}}", "20260304")]
    [InlineData("{{date_slash+7}}", "2026/03/12")]
    [InlineData("{{datetime+1}}", "2026-03-06 09:07")]
    [InlineData("{{weekday+7}}", "星期四")]
    [InlineData("{{year+365}}", "2027")]
    [InlineData("{{year2+365}}", "27")]
    [InlineData("{{month+30}}", "04")]
    [InlineData("{{month_num+30}}", "4")]
    [InlineData("{{day+30}}", "04")]
    [InlineData("{{day_num+30}}", "4")]
    public void DateOffsets_AreAppliedBeforeFormatting(string template, string expected)
    {
        Assert.Equal(expected, Text(template));
    }

    [Fact]
    public void DateOffset_CrossesLeapDay()
    {
        var leap = new SnippetExpansionContext
        {
            LocalNow = new DateTimeOffset(2024, 2, 28, 23, 30, 0, TimeSpan.FromHours(8))
        };
        Assert.Equal("2024-02-29", Text("{{date+1}}", leap));
        Assert.Equal("2024-03-01", Text("{{date+2}}", leap));
        Assert.Equal("2023-02-28", Text("{{date-365}}", leap));
        Assert.Equal("星期三", Text("{{weekday}}", leap));
    }

    [Fact]
    public void DateOffset_AtLimitIsAccepted()
    {
        var result = Expand("{{date+36500}}");
        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(
            FixedLocalNow.AddDays(SnippetTemplateEngine.MaxDateOffsetDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            result.Text);
        Assert.True(Expand("{{date-36500}}").Success);
    }

    [Theory]
    [InlineData("{{date+36501}}")]
    [InlineData("{{date-36501}}")]
    [InlineData("{{date+999999999999999999999}}")]
    [InlineData("{{weekday+40000d}}")]
    public void DateOffset_OutOfRange_ReturnsInvalidDateOffset(string template)
    {
        AssertFailed(Expand(template), SnippetExpansionStatus.InvalidDateOffset);
    }

    [Fact]
    public void CustomDateFormat_FormatsDateAndTime()
    {
        Assert.Equal("2026年3月5日", Text("{{date:yyyy年M月d日}}"));
        Assert.Equal("2026/03/12", Text("{{date+7d:yyyy/MM/dd}}"));
        Assert.Equal("2026-03-05 09:07:08", Text("{{datetime:yyyy-MM-dd HH:mm:ss}}"));
        Assert.Equal("2026-03-12", Text("{{date+7d:yyyy-MM-dd}}"));
        Assert.Equal("Thursday", Text("{{date:dddd}}"));
    }

    [Theory]
    [InlineData("{{date:q}}")]
    [InlineData("{{datetime:q}}")]
    public void InvalidDateFormat_ReturnsInvalidDateFormat(string template)
    {
        AssertFailed(Expand(template), SnippetExpansionStatus.InvalidDateFormat);
    }

    [Fact]
    public void DateFormat_TooLong_ReturnsInvalidDateFormat()
    {
        var format = new string('y', SnippetTemplateEngine.MaxDateFormatLength + 1);
        AssertFailed(Expand("{{date:" + format + "}}"), SnippetExpansionStatus.InvalidDateFormat);
    }

    [Fact]
    public void UnknownTokens_ArePreservedAndReportedOnce()
    {
        var template = "Hello {{name}}! {{name}} {{DATE}} {{ date }} {{date+abc}} {{date:}} {{}}";
        var result = Expand(template);

        Assert.True(result.Success);
        Assert.Equal(template, result.Text);
        Assert.Equal(
            new[] { "{{name}}", "{{DATE}}", "{{ date }}", "{{date+abc}}", "{{date:}}", "{{}}" },
            result.UnknownTokens);
        Assert.True(result.HasUnknownTokens);
        Assert.False(result.HasCursor);
        Assert.Empty(result.CursorPositions);
    }

    [Fact]
    public void TokensWithoutCustomFormatSupport_AreUnknownAndPreserved()
    {
        var result = Expand("{{year:yyyy}} {{time+1}} {{cursor+1}} {{uuid:x}}");
        Assert.True(result.Success);
        Assert.Equal("{{year:yyyy}} {{time+1}} {{cursor+1}} {{uuid:x}}", result.Text);
        Assert.Equal(4, result.UnknownTokens.Count);
        Assert.False(result.HasCursor);
    }

    [Fact]
    public void UnclosedToken_IsLeftLiteral_WithoutWarning()
    {
        var result = Expand("A {{date B");
        Assert.True(result.Success);
        Assert.Equal("A {{date B", result.Text);
        Assert.Empty(result.UnknownTokens);
    }

    [Fact]
    public void AdjacentTokens_AreBothExpanded()
    {
        Assert.Equal("2026-03-0509:07", Text("{{date}}{{time}}"));
    }

    [Fact]
    public void Cursor_IsRemoved_AndPositionIsRecorded()
    {
        var result = Expand("console.log({{cursor}});");
        Assert.True(result.Success);
        Assert.Equal("console.log();", result.Text);
        Assert.Equal(new[] { 12 }, result.CursorPositions);
        Assert.Equal(12, result.CursorPosition!.Value);
        Assert.True(result.HasCursor);
        Assert.Empty(result.UnknownTokens);
    }

    [Fact]
    public void MultipleCursors_AreAllRemoved_AndAllPositionsReported()
    {
        var result = Expand("A{{cursor}}B{{cursor}}C");
        Assert.True(result.Success);
        Assert.Equal("ABC", result.Text);
        Assert.Equal(new[] { 1, 2 }, result.CursorPositions);
        Assert.Equal(1, result.CursorPosition!.Value);
        Assert.Equal(2, result.CursorPositions.Count);
    }

    [Fact]
    public void Cursor_AtEdges_AndAroundAstralCharacters_UsesUtf16Offsets()
    {
        Assert.Equal(0, PrimaryCursor("{{cursor}}x"));
        Assert.Equal(1, PrimaryCursor("x{{cursor}}"));

        var emoji = Expand("😀{{cursor}}");
        Assert.True(emoji.Success);
        Assert.Equal("😀", emoji.Text);
        Assert.Equal(2, emoji.CursorPosition!.Value);

        var none = Expand("plain");
        Assert.True(none.Success);
        Assert.Null(none.CursorPosition);
        Assert.Empty(none.CursorPositions);
        Assert.False(none.HasCursor);
    }

    [Fact]
    public void Cursor_TokenOnly_ProducesEmptyTextWithCursorAtZero()
    {
        var result = Expand("{{cursor}}");
        Assert.True(result.Success);
        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(new[] { 0 }, result.CursorPositions);
    }

    [Fact]
    public void ClipboardTokens_UseOnlyInjectedText()
    {
        var context = CreateContext(clipboard: "  第一行\n第二行  ");
        Assert.Equal("  第一行\n第二行  ", Text("{{clipboard}}", context));
        Assert.Equal("第一行\n第二行", Text("{{clipboard_trim}}", context));
        Assert.Equal(string.Empty, Text("{{clipboard}}", CreateContext(clipboard: string.Empty)));
        Assert.Equal(string.Empty, Text("{{clipboard_trim}}", CreateContext(clipboard: " \t\r\n ")));
    }

    [Fact]
    public void ClipboardContent_IsNotRecursivelyExpanded()
    {
        var context = CreateContext(clipboard: "{{date}} {{cursor}} {{clipboard}}");
        var result = Expand("[{{clipboard}}]", context);
        Assert.True(result.Success);
        Assert.Equal("[{{date}} {{cursor}} {{clipboard}}]", result.Text);
        Assert.False(result.HasCursor);
        Assert.Empty(result.CursorPositions);
        Assert.Empty(result.UnknownTokens);
    }

    [Fact]
    public void OverlongClipboard_IsRejectedOnlyWhenUsed()
    {
        var huge = new string('x', SnippetTemplateEngine.MaxClipboardLength + 1);
        var withToken = Expand("{{clipboard}}", CreateContext(clipboard: huge));
        AssertFailed(withToken, SnippetExpansionStatus.ClipboardTooLong);

        var withoutToken = Expand("plain", CreateContext(clipboard: huge));
        Assert.True(withoutToken.Success);
        Assert.Equal("plain", withoutToken.Text);

        var atLimit = Expand("{{clipboard}}", CreateContext(clipboard: new string('x', SnippetTemplateEngine.MaxClipboardLength)));
        Assert.True(atLimit.Success);
        Assert.Equal(SnippetTemplateEngine.MaxClipboardLength, atLimit.Text.Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void EmptyTemplate_ReturnsEmptyTemplateStatus(string? template)
    {
        var result = Expand(template);
        Assert.Equal(SnippetExpansionStatus.EmptyTemplate, result.Status);
        Assert.False(result.Success);
        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(string.Empty, result.ErrorMessage);
        Assert.Empty(result.CursorPositions);
        Assert.Null(result.CursorPosition);
        Assert.Empty(result.UnknownTokens);
    }

    [Fact]
    public void WhitespaceOnlyTemplate_IsNotTreatedAsEmpty()
    {
        var result = Expand("  \n\t ");
        Assert.True(result.Success);
        Assert.Equal("  \n\t ", result.Text);
    }

    [Fact]
    public void TemplateAtLimit_Succeeds_AndOneOverFails()
    {
        var atLimit = new string('a', SnippetTemplateEngine.MaxTemplateLength);
        var ok = Expand(atLimit);
        Assert.True(ok.Success, ok.ErrorMessage);
        Assert.Equal(SnippetTemplateEngine.MaxTemplateLength, ok.Text.Length);

        var tooLong = new string('a', SnippetTemplateEngine.MaxTemplateLength + 1);
        AssertFailed(Expand(tooLong), SnippetExpansionStatus.TemplateTooLong);
    }

    [Fact]
    public void OutputAtLimit_Succeeds_AndOneOverFails()
    {
        var half = new string('u', SnippetTemplateEngine.MaxOutputLength / 2);
        var atLimit = Expand("{{user}}{{user}}", CreateContext(userName: half));
        Assert.True(atLimit.Success, atLimit.ErrorMessage);
        Assert.Equal(SnippetTemplateEngine.MaxOutputLength, atLimit.Text.Length);

        var tooLong = Expand("{{user}}{{user}}", CreateContext(userName: half + "u"));
        AssertFailed(tooLong, SnippetExpansionStatus.OutputTooLong);
    }

    [Fact]
    public void Uuid_DefaultFactory_ProducesVersion4Guid()
    {
        var context = new SnippetExpansionContext { LocalNow = FixedLocalNow, UserName = FixedUserName };
        var result = SnippetTemplateEngine.Expand("{{uuid}}", context);
        Assert.True(result.Success, result.ErrorMessage);
        Assert.Matches("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$", result.Text);
        Assert.True(Guid.TryParse(result.Text, out _));
    }

    [Fact]
    public void Uuid_InjectedFactory_IsCalledOncePerToken()
    {
        var calls = 0;
        var context = new SnippetExpansionContext
        {
            LocalNow = FixedLocalNow,
            UuidFactory = () =>
            {
                calls++;
                return Guid.Parse(FixedGuidText);
            }
        };
        var result = SnippetTemplateEngine.Expand("{{uuid}}/{{uuid}}", context);
        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(FixedGuidText + "/" + FixedGuidText, result.Text);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void MixedTemplate_CombinesLiteralsTokensAndCursor()
    {
        var context = CreateContext(clipboard: "  hello\nworld  ");
        var template = "TICKET-{{date_compact}}-{{user}}\n[{{clipboard_trim}}] {{cursor}}";
        var expected = "TICKET-20260305-t9-tester\n[hello\nworld] ";
        var result = Expand(template, context);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(expected, result.Text);
        Assert.Equal(new[] { expected.Length }, result.CursorPositions);
        Assert.Empty(result.UnknownTokens);
    }

    [Fact]
    public void Expansion_IsRepeatable_AndDoesNotMutateContext()
    {
        var context = CreateContext(clipboard: "clip");
        var template = "{{date}}|{{time_sec}}|{{user}}|{{clipboard}}|{{uuid}}";

        var first = SnippetTemplateEngine.Expand(template, context);
        var second = SnippetTemplateEngine.Expand(template, context);

        Assert.True(first.Success, first.ErrorMessage);
        Assert.True(second.Success, second.ErrorMessage);
        Assert.Equal(first.Text, second.Text);
        Assert.Equal(FixedLocalNow, context.LocalNow);
        Assert.Equal(FixedUserName, context.UserName);
        Assert.Equal("clip", context.ClipboardText);
    }

    [Fact]
    public void UserToken_ComesFromContext_NotFromEnvironment()
    {
        var context = CreateContext(userName: "context-only-user-7f3a");
        Assert.Equal("context-only-user-7f3a", Text("{{user}}", context));
    }

    [Fact]
    public void ClipboardToken_UsesEmptyString_WhenContextHasNoClipboard()
    {
        var context = CreateContext(clipboard: string.Empty);
        Assert.Equal("[][]", Text("[{{clipboard}}][{{clipboard_trim}}]", context));
    }

    [Fact]
    public void FromTimeProvider_UsesProviderLocalNow()
    {
        var provider = new FixedTimeProvider(FixedLocalNow);
        var context = SnippetExpansionContext.FromTimeProvider(provider, "alice", "clip");
        Assert.Equal(FixedLocalNow, context.LocalNow);
        Assert.Equal("2026-03-05", Text("{{date}}", context));
        Assert.Equal("alice", Text("{{user}}", context));
        Assert.Equal("clip", Text("{{clipboard}}", context));
    }

    [Fact]
    public void CreateDefault_UsesInjectedTimeProviderUserNameAndClipboard()
    {
        var provider = new FixedTimeProvider(FixedLocalNow);
        var context = SnippetExpansionContext.CreateDefault(provider, "alice", "clip");
        Assert.Equal(FixedLocalNow, context.LocalNow);
        Assert.Equal("alice", context.UserName);
        Assert.Equal("clip", context.ClipboardText);
        Assert.Null(context.UuidFactory);
    }

    [Fact]
    public void WithClipboard_PreservesOtherContextFields()
    {
        var context = CreateContext(clipboard: "old").WithClipboard("new");
        Assert.Equal("new", context.ClipboardText);
        Assert.Equal(FixedLocalNow, context.LocalNow);
        Assert.Equal(FixedUserName, context.UserName);
        Assert.NotNull(context.UuidFactory);
        Assert.Equal(FixedGuidText, context.UuidFactory!().ToString("D"));
    }

    [Fact]
    public void SupportedTokenNames_CoversAllRequiredTokens()
    {
        string[] required =
        {
            "date", "date_compact", "date_slash", "time", "time_sec", "datetime", "weekday",
            "year", "year2", "month", "month_num", "day", "day_num", "timestamp",
            "user", "uuid", "clipboard", "clipboard_trim", "cursor"
        };

        Assert.Equal(19, required.Length);
        Assert.Equal(required.Length, SnippetTemplateEngine.SupportedTokenNames.Count);
        Assert.Equal(required.Length, SnippetTemplateEngine.SupportedTokenNames.Distinct(StringComparer.Ordinal).Count());
        foreach (var token in required)
        {
            Assert.Contains(token, SnippetTemplateEngine.SupportedTokenNames);
        }
    }

    [Fact]
    public void Engine_HasNoPublicMutableStaticStateOrEvents()
    {
        var type = typeof(SnippetTemplateEngine);
        Assert.Empty(type.GetEvents(BindingFlags.Public | BindingFlags.Static));
        var publicStaticFields = type.GetFields(BindingFlags.Public | BindingFlags.Static);
        Assert.All(publicStaticFields, field => Assert.True(field.IsLiteral, $"{field.Name} 应为 const，不能是共享可变状态。"));
        Assert.Empty(type.GetConstructors());
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private static readonly TimeZoneInfo FixedZone =
            TimeZoneInfo.CreateCustomTimeZone("T9FixedZone", TimeSpan.FromHours(8), "T9FixedZone", "T9FixedZone");

        private readonly DateTimeOffset _localNow;

        public FixedTimeProvider(DateTimeOffset localNow) => _localNow = localNow;

        public override DateTimeOffset GetUtcNow() => _localNow.ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone => FixedZone;
    }
}
