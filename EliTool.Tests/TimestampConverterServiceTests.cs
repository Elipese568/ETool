using System.Globalization;
using EliTool.Core.Text;

namespace EliTool.Tests;

public class TimestampConverterServiceTests
{
    private const string Utc8Id = "Test/UTC+08";

    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone(
        Utc8Id,
        TimeSpan.FromHours(8),
        "测试 UTC+08",
        "测试 UTC+08");

    /// <summary>
    /// 独立的夏令时测试时区：UTC-8 标准时，3 月第二个周日 02:00 跳到 03:00，
    /// 11 月第一个周日 02:00 回拨到 01:00（不依赖系统时区数据库）。
    /// </summary>
    private static readonly TimeZoneInfo DstZone = CreateDstZone();

    private static TimeZoneInfo CreateDstZone()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(
            new DateTime(1, 1, 1, 2, 0, 0),
            3,
            2,
            DayOfWeek.Sunday);
        var end = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(
            new DateTime(1, 1, 1, 2, 0, 0),
            11,
            1,
            DayOfWeek.Sunday);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date,
            DateTime.MaxValue.Date,
            TimeSpan.FromHours(1),
            start,
            end);

        return TimeZoneInfo.CreateCustomTimeZone(
            "Test/DST",
            TimeSpan.FromHours(-8),
            "测试夏令时",
            "测试标准时",
            "测试夏令时",
            new[] { rule });
    }

    // ---------- Unix 数字 → 本地日期时间 ----------

    [Theory]
    [InlineData("0", false, "1970-01-01 00:00:00")]
    [InlineData("0", true, "1970-01-01 08:00:00")]
    [InlineData("1704067200", true, "2024-01-01 08:00:00")]
    [InlineData("1704067200", false, "2024-01-01 00:00:00")]
    [InlineData("32503680000", false, "3000-01-01 00:00:00")]
    [InlineData("32503680000", true, "3000-01-01 08:00:00")]
    [InlineData("9999999999", false, "2286-11-20 17:46:39")]
    public void UnixSeconds_ConvertsToLocalDateTime(string input, bool useUtc8, string expected)
    {
        var result = TimestampConverterService.Convert(input, useUtc8 ? Utc8 : Utc);

        Assert.Equal(TimestampConversionStatus.Success, result.Status);
        Assert.True(result.IsSuccess);
        Assert.Equal(expected, result.ResultText);
        Assert.Equal(TimestampConversionDirection.UnixToLocal, result.Direction);
        Assert.Equal(TimestampUnit.Seconds, result.Unit);
        Assert.Contains("Unix 秒", result.Summary);
        Assert.NotNull(result.UtcText);
        Assert.EndsWith(" UTC", result.UtcText);
        Assert.Empty(result.AmbiguousCandidates);
    }

    [Theory]
    [InlineData("1704067200123", true, "2024-01-01 08:00:00.123", "2024-01-01 00:00:00.123 UTC")]
    [InlineData("1704067200123", false, "2024-01-01 00:00:00.123", "2024-01-01 00:00:00.123 UTC")]
    [InlineData("1704067200000", true, "2024-01-01 08:00:00.000", "2024-01-01 00:00:00.000 UTC")]
    [InlineData("32503680000000", true, "3000-01-01 08:00:00.000", "3000-01-01 00:00:00.000 UTC")]
    [InlineData("32503680000000", false, "3000-01-01 00:00:00.000", "3000-01-01 00:00:00.000 UTC")]
    public void UnixMilliseconds_KeepFractionInLocalAndUtcText(string input, bool useUtc8, string expected, string expectedUtc)
    {
        var result = TimestampConverterService.Convert(input, useUtc8 ? Utc8 : Utc);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(expected, result.ResultText);
        Assert.Equal(expectedUtc, result.UtcText);
        Assert.Equal(TimestampConversionDirection.UnixToLocal, result.Direction);
        Assert.Equal(TimestampUnit.Milliseconds, result.Unit);
        Assert.Contains("Unix 毫秒", result.Summary);
    }

    [Fact]
    public void UnixUnit_IsInferredFromDigitsAndMagnitude()
    {
        // 12 位数字：按毫秒解释，100000000000 ms 是 1973 年而不是 5138 年。
        var twelveDigits = TimestampConverterService.Convert("100000000000", Utc8);
        Assert.True(twelveDigits.IsSuccess, twelveDigits.ErrorMessage);
        Assert.Equal(TimestampUnit.Milliseconds, twelveDigits.Unit);
        Assert.Equal("1973-03-03 17:46:40.000", twelveDigits.ResultText);
        Assert.Equal("1973-03-03 09:46:40.000 UTC", twelveDigits.UtcText);

        // 11 位 99999999999 仍按秒解释，超出秒的上限；若误当毫秒会得到合法的 1973 年结果。
        var elevenDigits = TimestampConverterService.Convert("99999999999", Utc8);
        Assert.Equal(TimestampConversionStatus.OutOfRange, elevenDigits.Status);
        Assert.False(elevenDigits.IsSuccess);
        Assert.Contains("秒", elevenDigits.ErrorMessage);

        // 11 位但 < 1e11：按秒解释，结果不带小数部分。
        var tenBillion = TimestampConverterService.Convert("10000000000", Utc);
        Assert.True(tenBillion.IsSuccess, tenBillion.ErrorMessage);
        Assert.Equal(TimestampUnit.Seconds, tenBillion.Unit);
        Assert.Equal("2286-11-20 17:46:40", tenBillion.ResultText);
        Assert.Equal("2286-11-20 17:46:40 UTC", tenBillion.UtcText);
    }

    [Fact]
    public void UnixUnit_DigitCountIncludesLeadingZeros()
    {
        var paddedMilliseconds = TimestampConverterService.Convert("000000000001", Utc);
        Assert.True(paddedMilliseconds.IsSuccess, paddedMilliseconds.ErrorMessage);
        Assert.Equal(TimestampUnit.Milliseconds, paddedMilliseconds.Unit);
        Assert.Equal("1970-01-01 00:00:00.001", paddedMilliseconds.ResultText);
        Assert.Equal("1970-01-01 00:00:00.001 UTC", paddedMilliseconds.UtcText);

        var paddedSeconds = TimestampConverterService.Convert("00000000001", Utc);
        Assert.True(paddedSeconds.IsSuccess, paddedSeconds.ErrorMessage);
        Assert.Equal(TimestampUnit.Seconds, paddedSeconds.Unit);
        Assert.Equal("1970-01-01 00:00:01", paddedSeconds.ResultText);
    }

    [Fact]
    public void UnixTimestamp_AcceptsLeadingPlusSign()
    {
        var result = TimestampConverterService.Convert("+1704067200", Utc8);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal("2024-01-01 08:00:00", result.ResultText);
        Assert.Equal(TimestampUnit.Seconds, result.Unit);
    }

    [Theory]
    [InlineData("32503680001")]
    [InlineData("99999999999")]
    [InlineData("32503680000001")]
    [InlineData("99999999999999")]
    public void UnixTimestamp_AboveSupportedRange_IsRejected(string input)
    {
        var result = TimestampConverterService.Convert(input, Utc);

        Assert.Equal(TimestampConversionStatus.OutOfRange, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(string.Empty, result.ResultText);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Equal(string.Empty, result.Summary);
        Assert.Null(result.UtcText);
    }

    [Fact]
    public void UnixTimestamp_Negative_IsRejectedAndMentionsTheUnit()
    {
        var seconds = TimestampConverterService.Convert("-1704067200", Utc8);
        Assert.Equal(TimestampConversionStatus.OutOfRange, seconds.Status);
        Assert.Contains("不能为负", seconds.ErrorMessage);
        Assert.Contains("（秒）", seconds.ErrorMessage);

        var milliseconds = TimestampConverterService.Convert("-1704067200000", Utc8);
        Assert.Equal(TimestampConversionStatus.OutOfRange, milliseconds.Status);
        Assert.Contains("不能为负", milliseconds.ErrorMessage);
        Assert.Contains("（毫秒）", milliseconds.ErrorMessage);
    }

    [Fact]
    public void UnixTimestamp_MoreThan14Digits_IsRejected()
    {
        var result = TimestampConverterService.Convert("100000000000000", Utc);

        Assert.Equal(TimestampConversionStatus.OutOfRange, result.Status);
        Assert.Contains("14", result.ErrorMessage);
    }

    [Fact]
    public void InputLongerThan64Characters_IsRejectedBeforeParsing()
    {
        var result = TimestampConverterService.Convert(new string('1', 65), Utc);

        Assert.Equal(TimestampConversionStatus.InputTooLong, result.Status);
        Assert.Contains("64", result.ErrorMessage);
        Assert.Equal(TimestampUnit.None, result.Unit);
    }

    // ---------- 本地日期时间 → Unix 数字 ----------

    [Theory]
    [InlineData("2024-01-01 08:00:00", "1704067200")]
    [InlineData("2024/01/01 08:00:00", "1704067200")]
    [InlineData("2024-01-01T08:00:00", "1704067200")]
    [InlineData("2024-01-01t08:00:00", "1704067200")]
    [InlineData("2024-01-01 08:00", "1704067200")]
    [InlineData("2024-01-01", "1704038400")]
    [InlineData("2024/01/01", "1704038400")]
    [InlineData(" 2024-01-01   08:00:00 ", "1704067200")]
    [InlineData("2024-02-29", "1709136000")]
    [InlineData("2024-02-29 12:34:56", "1709181296")]
    [InlineData("2024-02-29 12:34", "1709181240")]
    [InlineData("2024-02-29T12:34", "1709181240")]
    [InlineData("2024/02/29 12:34:56", "1709181296")]
    [InlineData("2024-2-9 1:02:03", "1707411723")]
    public void LocalDateTime_ConvertsToUnixSeconds(string input, string expected)
    {
        var result = TimestampConverterService.Convert(input, Utc8);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(expected, result.ResultText);
        Assert.Equal(TimestampConversionDirection.LocalToUnix, result.Direction);
        Assert.Equal(TimestampUnit.Seconds, result.Unit);
        Assert.Contains("UTC+08:00", result.Summary);
        Assert.Contains("Unix 秒输出", result.Summary);
        Assert.NotNull(result.UtcText);
        Assert.EndsWith(" UTC", result.UtcText);
    }

    [Theory]
    [InlineData("2024-02-29 12:34:56.789", "1709181296789")]
    [InlineData("2024-02-29 12:34:56.5", "1709181296500")]
    [InlineData("2024-02-29 12:34:56.05", "1709181296050")]
    [InlineData("2024-02-29 12:34:56.000", "1709181296000")]
    [InlineData("2024-02-29T12:34:56.789", "1709181296789")]
    [InlineData("2024/02/29 12:34:56.05", "1709181296050")]
    public void LocalDateTime_WithFraction_OutputsUnixMilliseconds(string input, string expected)
    {
        var result = TimestampConverterService.Convert(input, Utc8);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(expected, result.ResultText);
        Assert.Equal(TimestampConversionDirection.LocalToUnix, result.Direction);
        Assert.Equal(TimestampUnit.Milliseconds, result.Unit);
        Assert.Contains("UTC+08:00", result.Summary);
        Assert.Contains("Unix 毫秒输出", result.Summary);
        Assert.EndsWith(" UTC", result.UtcText);
    }

    [Fact]
    public void LocalDateTime_InUtc_InterpretsInputAsUtc()
    {
        var result = TimestampConverterService.Convert("2024-02-29 12:34:56", Utc);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal("1709210096", result.ResultText);
        Assert.Equal("2024-02-29 12:34:56 UTC", result.UtcText);
        Assert.Contains("按 UTC 解释本地时间", result.Summary);
    }

    [Fact]
    public void LocalDateTime_Year2000LeapDay_IsAccepted()
    {
        var result = TimestampConverterService.Convert("2000-02-29", Utc);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal("951782400", result.ResultText);
    }

    [Theory]
    [InlineData("2024-13-01 00:00:00", TimestampConversionStatus.InvalidDate, "月份")]
    [InlineData("2024-00-01 00:00:00", TimestampConversionStatus.InvalidDate, "月份")]
    [InlineData("2024-01-00 00:00:00", TimestampConversionStatus.InvalidDate, "不存在")]
    [InlineData("2023-02-29 00:00:00", TimestampConversionStatus.InvalidDate, "闰年")]
    [InlineData("2100-02-29 00:00:00", TimestampConversionStatus.InvalidDate, "闰年")]
    [InlineData("1900-02-29 00:00:00", TimestampConversionStatus.InvalidDate, "闰年")]
    [InlineData("2024-04-31 00:00:00", TimestampConversionStatus.InvalidDate, "不存在")]
    [InlineData("2024-01-01 24:00:00", TimestampConversionStatus.InvalidTime, "小时")]
    [InlineData("2024-01-01 12:60:00", TimestampConversionStatus.InvalidTime, "分钟")]
    [InlineData("2024-01-01 12:00:60", TimestampConversionStatus.InvalidTime, "秒")]
    public void LocalDateTime_InvalidCalendarValues_ReturnTypedErrors(
        string input,
        TimestampConversionStatus expectedStatus,
        string messageFragment)
    {
        var result = TimestampConverterService.Convert(input, Utc);

        Assert.Equal(expectedStatus, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(string.Empty, result.ResultText);
        Assert.Null(result.UtcText);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Contains(messageFragment, result.ErrorMessage);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("12:00:00")]
    [InlineData("2024-01-01 12")]
    [InlineData("2024-01-01 12:00:00 extra")]
    [InlineData("2024-01-01 12:00:00.1234")]
    [InlineData("2024-01-01 12:00:00.")]
    [InlineData("2024-01-01 12:00:00.12a")]
    [InlineData("2024-01/01")]
    [InlineData("2024-01-01T12:00:00Z")]
    [InlineData("2024-01-01T12:00:00+08:00")]
    [InlineData("2024-01-01 12:00:00-05:00")]
    [InlineData("2024-01-01 hello")]
    [InlineData("+")]
    [InlineData("-")]
    public void MalformedInput_IsRejectedAsInvalidFormat(string input)
    {
        var result = TimestampConverterService.Convert(input, Utc);

        Assert.Equal(TimestampConversionStatus.InvalidFormat, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(string.Empty, result.ResultText);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData("2024-01-01T12:00:00Z", "时区后缀")]
    [InlineData("2024-01-01T12:00:00+08:00", "时区后缀")]
    [InlineData("2024-01-01 12:00:00-05:00", "时区后缀")]
    public void DateTimeWithTimeZoneSuffix_GetsAnExplicitMessage(string input, string messageFragment)
    {
        var result = TimestampConverterService.Convert(input, Utc);

        Assert.Equal(TimestampConversionStatus.InvalidFormat, result.Status);
        Assert.Contains(messageFragment, result.ErrorMessage);
    }

    [Fact]
    public void DateTimeWithTooManyFractionDigits_GetsAnExplicitMessage()
    {
        var result = TimestampConverterService.Convert("2024-01-01 12:00:00.1234", Utc);

        Assert.Equal(TimestampConversionStatus.InvalidFormat, result.Status);
        Assert.Contains("3 位", result.ErrorMessage);
    }

    // ---------- 空输入 ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t\r\n ")]
    public void EmptyInput_ReturnsEmptyStateWithoutError(string? input)
    {
        var result = TimestampConverterService.Convert(input, Utc);

        Assert.Equal(TimestampConversionStatus.Empty, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(string.Empty, result.ResultText);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(TimestampUnit.None, result.Unit);
        Assert.Equal(TimestampConversionDirection.None, result.Direction);
        Assert.Null(result.UtcText);
        Assert.Equal(string.Empty, result.Summary);
        Assert.Empty(result.AmbiguousCandidates);
    }

    // ---------- 边界：1970 / 3000 ----------

    [Theory]
    [InlineData(false, "1970-01-01 00:00:00", "0")]
    [InlineData(false, "1970-01-01 00:00:00.000", "0")]
    [InlineData(false, "2999-12-31 16:00:00", "32503651200")]
    [InlineData(false, "3000-01-01 00:00:00", "32503680000")]
    [InlineData(true, "1970-01-01 08:00:00", "0")]
    [InlineData(true, "1970-01-01 08:00:00.000", "0")]
    [InlineData(true, "3000-01-01 00:00:00", "32503651200")]
    [InlineData(true, "3000-01-01 00:00:00.000", "32503651200000")]
    [InlineData(true, "3000-01-01 08:00:00", "32503680000")]
    [InlineData(true, "3000-01-01 08:00:00.000", "32503680000000")]
    public void LocalDateTime_SupportedRangeBoundaries_AreInclusive(bool useUtc8, string input, string expected)
    {
        var result = TimestampConverterService.Convert(input, useUtc8 ? Utc8 : Utc);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(expected, result.ResultText);
    }

    [Theory]
    [InlineData(false, "1969-12-31 23:59:59")]
    [InlineData(false, "1969-12-31 23:59:59.999")]
    [InlineData(false, "3000-01-01 00:00:01")]
    [InlineData(false, "3000-01-01 00:00:00.001")]
    [InlineData(true, "1970-01-01 00:00:00")]
    [InlineData(true, "1969-12-31 23:59:59.999")]
    [InlineData(true, "1970-01-01 07:59:59.999")]
    [InlineData(true, "3000-01-01 08:00:00.001")]
    public void LocalDateTime_OutsideSupportedRange_IsRejected(bool useUtc8, string input)
    {
        var result = TimestampConverterService.Convert(input, useUtc8 ? Utc8 : Utc);

        Assert.Equal(TimestampConversionStatus.OutOfRange, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(string.Empty, result.ResultText);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    // ---------- 夏令时 ----------

    [Fact]
    public void DstGap_IsReportedAsNonexistentLocalTime()
    {
        // 2024-03-10 02:30 在 UTC-8 的夏令时切换中不存在（02:00 直接跳到 03:00）。
        var result = TimestampConverterService.Convert("2024-03-10 02:30:00", DstZone);

        Assert.Equal(TimestampConversionStatus.NonexistentLocalTime, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(string.Empty, result.ResultText);
        Assert.Contains("夏令时", result.ErrorMessage);
        Assert.Contains("不存在", result.ErrorMessage);
        Assert.Empty(result.AmbiguousCandidates);
    }

    [Fact]
    public void DstOverlap_IsReportedAsAmbiguousWithBothCandidates()
    {
        // 2024-11-03 01:30 在 UTC-8 的夏令时回拨中出现两次。
        var result = TimestampConverterService.Convert("2024-11-03 01:30:00", DstZone);

        Assert.Equal(TimestampConversionStatus.AmbiguousLocalTime, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(string.Empty, result.ResultText);
        Assert.Equal(TimestampConversionDirection.LocalToUnix, result.Direction);
        Assert.Equal(TimestampUnit.Seconds, result.Unit);
        Assert.Equal(2, result.AmbiguousCandidates.Count);

        // 候选按 Unix 值升序：UTC-07:00（08:30 UTC）在前，UTC-08:00（09:30 UTC）在后。
        var first = result.AmbiguousCandidates[0];
        Assert.Equal(TimeSpan.FromHours(-7), first.UtcOffset);
        Assert.Equal(1730622600L, first.UnixValue);
        Assert.Equal("1730622600", first.TimestampText);

        var second = result.AmbiguousCandidates[1];
        Assert.Equal(TimeSpan.FromHours(-8), second.UtcOffset);
        Assert.Equal(1730626200L, second.UnixValue);
        Assert.Equal("1730626200", second.TimestampText);

        Assert.Contains("1730622600", result.ErrorMessage);
        Assert.Contains("1730626200", result.ErrorMessage);
        Assert.Contains("UTC-07:00", result.ErrorMessage);
        Assert.Contains("UTC-08:00", result.ErrorMessage);
        Assert.Contains("两次", result.ErrorMessage);
    }

    [Fact]
    public void DstOverlap_WithMilliseconds_ListsMillisecondCandidates()
    {
        var result = TimestampConverterService.Convert("2024-11-03 01:30:00.250", DstZone);

        Assert.Equal(TimestampConversionStatus.AmbiguousLocalTime, result.Status);
        Assert.Equal(TimestampUnit.Milliseconds, result.Unit);
        Assert.Equal(2, result.AmbiguousCandidates.Count);
        Assert.Equal(1730622600250L, result.AmbiguousCandidates[0].UnixValue);
        Assert.Equal(1730626200250L, result.AmbiguousCandidates[1].UnixValue);
    }

    [Fact]
    public void Dst_OffsetFollowsTheInstantForValidLocalTimes()
    {
        var summer = TimestampConverterService.Convert("2024-07-01 12:00:00", DstZone);
        Assert.True(summer.IsSuccess, summer.ErrorMessage);
        Assert.Equal("1719860400", summer.ResultText);
        Assert.Contains("UTC-07:00", summer.Summary);
        Assert.Equal("2024-07-01 19:00:00 UTC", summer.UtcText);

        var winter = TimestampConverterService.Convert("2024-01-15 12:00:00", DstZone);
        Assert.True(winter.IsSuccess, winter.ErrorMessage);
        Assert.Equal("1705348800", winter.ResultText);
        Assert.Contains("UTC-08:00", winter.Summary);
        Assert.Equal("2024-01-15 20:00:00 UTC", winter.UtcText);
    }

    [Fact]
    public void Dst_UnixToLocal_UsesTheOffsetAtThatInstant()
    {
        var summer = TimestampConverterService.Convert("1719860400", DstZone);
        Assert.True(summer.IsSuccess, summer.ErrorMessage);
        Assert.Equal("2024-07-01 12:00:00", summer.ResultText);
        Assert.Contains("UTC-07:00", summer.Summary);

        var winter = TimestampConverterService.Convert("1705348800", DstZone);
        Assert.True(winter.IsSuccess, winter.ErrorMessage);
        Assert.Equal("2024-01-15 12:00:00", winter.ResultText);
        Assert.Contains("UTC-08:00", winter.Summary);
    }

    // ---------- 时区辅助与本地时区默认值 ----------

    [Fact]
    public void DescribeTimeZone_FormatsOffsetAtTheGivenInstant()
    {
        Assert.Equal("UTC", TimestampConverterService.DescribeTimeZone(Utc, DateTimeOffset.FromUnixTimeSeconds(0)));
        Assert.Equal("Test/UTC+08（UTC+08:00）", TimestampConverterService.DescribeTimeZone(Utc8, DateTimeOffset.FromUnixTimeSeconds(0)));
        Assert.Equal("Test/DST（UTC-07:00）", TimestampConverterService.DescribeTimeZone(DstZone, DateTimeOffset.FromUnixTimeSeconds(1719860400)));
        Assert.Equal("Test/DST（UTC-08:00）", TimestampConverterService.DescribeTimeZone(DstZone, DateTimeOffset.FromUnixTimeSeconds(1705348800)));
    }

    [Theory]
    [InlineData(0, "UTC+00:00")]
    [InlineData(480, "UTC+08:00")]
    [InlineData(330, "UTC+05:30")]
    [InlineData(-300, "UTC-05:00")]
    [InlineData(-210, "UTC-03:30")]
    public void FormatUtcOffset_UsesColonMinutesAndSign(int minutes, string expected)
    {
        Assert.Equal(expected, TimestampConverterService.FormatUtcOffset(TimeSpan.FromMinutes(minutes)));
    }

    [Fact]
    public void Convert_UsesLocalZone_WhenTimeZoneIsOmitted()
    {
        const long unixSeconds = 1704067200;
        var instant = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        var expected = TimeZoneInfo.ConvertTimeFromUtc(instant.UtcDateTime, TimeZoneInfo.Local)
            .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var expectedOffset = TimestampConverterService.FormatUtcOffset(TimeZoneInfo.Local.GetUtcOffset(instant));

        var result = TimestampConverterService.Convert(unixSeconds.ToString(CultureInfo.InvariantCulture), null);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(expected, result.ResultText);
        Assert.Contains(expectedOffset, result.Summary);
    }

    [Fact]
    public void HongKongSystemZone_WhenAvailable_ConvertsAsUtc8()
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById("Asia/Hong_Kong", out var hongKong))
        {
            return;
        }

        // 香港自 1979 年起不再实行夏令时；2024 年任意时刻偏移都应为 +08:00。
        Assert.Equal(TimeSpan.FromHours(8), hongKong.GetUtcOffset(new DateTime(2024, 7, 1, 0, 0, 0, DateTimeKind.Utc)));

        var fromUnix = TimestampConverterService.Convert("1704067200", hongKong);
        Assert.True(fromUnix.IsSuccess, fromUnix.ErrorMessage);
        Assert.Equal("2024-01-01 08:00:00", fromUnix.ResultText);
        Assert.Contains("Asia/Hong_Kong", fromUnix.Summary);
        Assert.Contains("UTC+08:00", fromUnix.Summary);

        var toUnix = TimestampConverterService.Convert("2024-01-01 08:00:00", hongKong);
        Assert.True(toUnix.IsSuccess, toUnix.ErrorMessage);
        Assert.Equal("1704067200", toUnix.ResultText);
        Assert.Equal(TimestampUnit.Seconds, toUnix.Unit);
    }
}
