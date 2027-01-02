#nullable enable

using System.Globalization;

namespace EliTool.Core.Text;

/// <summary>时间戳转换的输入方向。</summary>
public enum TimestampConversionDirection
{
    /// <summary>尚未识别输入或转换失败。</summary>
    None,

    /// <summary>Unix 时间戳 → 本地日期时间。</summary>
    UnixToLocal,

    /// <summary>本地日期时间 → Unix 时间戳。</summary>
    LocalToUnix,
}

/// <summary>Unix 时间戳的单位。</summary>
public enum TimestampUnit
{
    /// <summary>没有可用的单位（空输入或失败）。</summary>
    None,

    /// <summary>秒。</summary>
    Seconds,

    /// <summary>毫秒。</summary>
    Milliseconds,
}

/// <summary>时间戳转换的状态；失败时由 <see cref="TimestampConversionResult.ErrorMessage"/> 给出中文原因。</summary>
public enum TimestampConversionStatus
{
    /// <summary>转换成功。</summary>
    Success,

    /// <summary>输入为空或只有空白。</summary>
    Empty,

    /// <summary>输入超过允许的最大长度。</summary>
    InputTooLong,

    /// <summary>整体格式无法识别。</summary>
    InvalidFormat,

    /// <summary>日期部分不存在（如非闰年的 2 月 29 日）。</summary>
    InvalidDate,

    /// <summary>时间部分超出范围。</summary>
    InvalidTime,

    /// <summary>Unix 时间戳超出支持范围。</summary>
    OutOfRange,

    /// <summary>本地时间因夏令时向前跳转而不存在。</summary>
    NonexistentLocalTime,

    /// <summary>本地时间因夏令时回拨而出现两次。</summary>
    AmbiguousLocalTime,
}

/// <summary>夏令时回拨导致同一本地时间出现两次时，其中一种可能的解释。</summary>
public sealed class TimestampAmbiguousCandidate
{
    public TimestampAmbiguousCandidate(TimeSpan utcOffset, long unixValue, string timestampText)
    {
        UtcOffset = utcOffset;
        UnixValue = unixValue;
        TimestampText = timestampText;
    }

    /// <summary>该解释下本地时间相对 UTC 的偏移。</summary>
    public TimeSpan UtcOffset { get; }

    /// <summary>该解释下的 Unix 时间戳数值（单位与结果一致：秒或毫秒）。</summary>
    public long UnixValue { get; }

    /// <summary>该解释下可直接展示、复制的 Unix 时间戳文本。</summary>
    public string TimestampText { get; }
}

/// <summary>一次时间戳转换的完整结果，成功与失败都以本类型返回，不向调用方抛出异常。</summary>
public sealed class TimestampConversionResult
{
    /// <summary>转换状态。<see cref="TimestampConversionStatus.Success"/> 表示成功。</summary>
    public TimestampConversionStatus Status { get; init; } = TimestampConversionStatus.Empty;

    /// <summary>是否成功产生结果。</summary>
    public bool IsSuccess => Status == TimestampConversionStatus.Success;

    /// <summary>主结果文本：本地日期时间或 Unix 时间戳数字；失败时为空串。</summary>
    public string ResultText { get; init; } = string.Empty;

    /// <summary>失败时的中文原因；空输入（<see cref="TimestampConversionStatus.Empty"/>）时为 null。</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>本次输入被识别成的方向。</summary>
    public TimestampConversionDirection Direction { get; init; }

    /// <summary>
    /// 推测出的时间戳单位：输入为 Unix 数字时是输入的单位；输入为日期时间时是输出时间戳的单位。
    /// 空输入或失败时为 <see cref="TimestampUnit.None"/>。
    /// </summary>
    public TimestampUnit Unit { get; init; } = TimestampUnit.None;

    /// <summary>成功时的中文说明，包含单位与时区信息；失败时为空串。</summary>
    public string Summary { get; init; } = string.Empty;

    /// <summary>成功时的 UTC 对照文本（yyyy-MM-dd HH:mm:ss[.fff] UTC）；失败时为 null。</summary>
    public string? UtcText { get; init; }

    /// <summary>
    /// 仅当 <see cref="Status"/> 为 <see cref="TimestampConversionStatus.AmbiguousLocalTime"/> 时非空：
    /// 按 Unix 时间戳从小到大排列的各候选解释。
    /// </summary>
    public IReadOnlyList<TimestampAmbiguousCandidate> AmbiguousCandidates { get; init; } = Array.Empty<TimestampAmbiguousCandidate>();
}

/// <summary>
/// Unix 时间戳与本地日期时间文本的双向转换（纯逻辑、无 I/O、不读取系统当前时间）。
/// <para>
/// 数字输入：去掉首尾空白后，1–14 位纯数字（可带一个 + 或 - 号）视为 Unix 时间戳。
/// 去掉符号后的位数 ≥ 12，或数值绝对值 ≥ 1e11 时按毫秒解释，其余按秒解释。
/// 有效范围为 UTC 1970-01-01 00:00:00 至 3000-01-01 00:00:00（Unix 秒 0 至 32503680000，含边界）；
/// 负值、越界、超过 14 位数字都返回明确的失败状态与中文原因。
/// </para>
/// <para>
/// 日期时间输入：yyyy-MM-dd[ HH:mm[:ss[.fff]]]，日期可用 / 分隔，日期与时间之间可用 T（t）或空白分隔。
/// 未给出的时间部分按 00:00:00 处理；出现小数秒（1–3 位，含 .000）时结果以 Unix 毫秒输出，否则以秒输出。
/// 日期时间按调用方传入的 <see cref="TimeZoneInfo"/> 解释（未传时使用 <see cref="TimeZoneInfo.Local"/>），不直接读取 DateTime.Now。
/// 夏令时向前跳转导致不存在的本地时间返回 <see cref="TimestampConversionStatus.NonexistentLocalTime"/>；
/// 回拨导致出现两次的本地时间返回 <see cref="TimestampConversionStatus.AmbiguousLocalTime"/>，并在
/// <see cref="TimestampConversionResult.AmbiguousCandidates"/> 中列出两个候选时间戳。
/// </para>
/// </summary>
public static class TimestampConverterService
{
    /// <summary>支持的最小 Unix 秒时间戳（1970-01-01 00:00:00 UTC）。</summary>
    public const long MinUnixSeconds = 0;

    /// <summary>支持的最大 Unix 秒时间戳（3000-01-01 00:00:00 UTC，含边界）。</summary>
    public const long MaxUnixSeconds = 32_503_680_000L;

    /// <summary>支持的最大 Unix 毫秒时间戳（3000-01-01 00:00:00.000 UTC，含边界）。</summary>
    public const long MaxUnixMilliseconds = MaxUnixSeconds * 1000L;

    /// <summary>绝对值达到该数值的纯数字输入按毫秒解释（1e11）。</summary>
    public const long MillisecondMagnitudeThreshold = 100_000_000_000L;

    /// <summary>去掉符号后的位数达到该值时按毫秒解释。</summary>
    public const int MillisecondDigitThreshold = 12;

    /// <summary>数字时间戳允许的最多位数。</summary>
    public const int MaxTimestampDigits = 14;

    /// <summary>输入文本允许的最大字符数（防止超长输入拖慢 UI）。</summary>
    public const int MaxInputLength = 64;

    /// <summary>支持范围的中文说明，可直接展示在 UI 上。</summary>
    public const string SupportedRangeText = "1970-01-01 00:00:00 UTC 至 3000-01-01 00:00:00 UTC";

    private const string SecondsFormat = "yyyy-MM-dd HH:mm:ss";
    private const string MillisecondsFormat = "yyyy-MM-dd HH:mm:ss.fff";

    private const string FormatHelp =
        "请输入 1–14 位纯数字的 Unix 时间戳（可带 + 或 - 号），或 yyyy-MM-dd[ HH:mm[:ss[.fff]]] 格式的本地日期时间" +
        "（日期可用 / 分隔，日期与时间可用 T 或空格分隔）。";

    /// <summary>
    /// 自动识别输入类型并完成转换。
    /// </summary>
    /// <param name="input">用户输入，可为 null/空白。</param>
    /// <param name="timeZone">解释本地日期时间、并作为时间戳显示时区使用的时区；null 表示 <see cref="TimeZoneInfo.Local"/>。</param>
    /// <returns>包含状态、结果文本、推测单位与中文说明的结构，不会抛出解析异常。</returns>
    public static TimestampConversionResult Convert(string? input, TimeZoneInfo? timeZone = null)
    {
        var zone = timeZone ?? TimeZoneInfo.Local;
        var text = (input ?? string.Empty).Trim();

        if (text.Length == 0)
        {
            return new TimestampConversionResult { Status = TimestampConversionStatus.Empty };
        }

        if (text.Length > MaxInputLength)
        {
            return Failure(
                TimestampConversionStatus.InputTooLong,
                $"输入过长：最多支持 {MaxInputLength} 个字符（当前 {text.Length} 个）；请缩短后重试。");
        }

        if (text is "+" or "-")
        {
            return Failure(TimestampConversionStatus.InvalidFormat, "时间戳只有正负号，缺少数字。");
        }

        return IsSignedDigits(text) ? ConvertFromUnix(text, zone) : ConvertFromLocal(text, zone);
    }

    /// <summary>
    /// 生成便于展示的时区标签，例如 "Asia/Hong_Kong（UTC+08:00）"；UTC 返回 "UTC"。
    /// 偏移量按 <paramref name="at"/> 所处的时刻计算，因此夏令时期间显示对应偏移。
    /// </summary>
    public static string DescribeTimeZone(TimeZoneInfo? timeZone, DateTimeOffset at)
    {
        var zone = timeZone ?? TimeZoneInfo.Local;
        if (zone.Equals(TimeZoneInfo.Utc))
        {
            return "UTC";
        }

        var offsetText = FormatUtcOffset(zone.GetUtcOffset(at));
        var id = zone.Id;
        return string.IsNullOrWhiteSpace(id) ? offsetText : $"{id}（{offsetText}）";
    }

    /// <summary>把偏移量格式化为 "UTC+08:00" / "UTC-05:00" / "UTC+00:00"。</summary>
    public static string FormatUtcOffset(TimeSpan offset)
    {
        var totalMinutes = (long)Math.Round(offset.TotalMinutes, MidpointRounding.AwayFromZero);
        var sign = totalMinutes < 0 ? "-" : "+";
        var absoluteMinutes = Math.Abs(totalMinutes);
        return string.Format(CultureInfo.InvariantCulture, "UTC{0}{1:00}:{2:00}", sign, absoluteMinutes / 60, absoluteMinutes % 60);
    }

    private static TimestampConversionResult Failure(TimestampConversionStatus status, string message) => new()
    {
        Status = status,
        ErrorMessage = message,
    };

    private static bool IsAsciiDigit(char value) => value >= '0' && value <= '9';

    /// <summary>去掉可选的正负号后是否只由 ASCII 数字组成（至少一位）。</summary>
    private static bool IsSignedDigits(string text)
    {
        var start = text[0] is '+' or '-' ? 1 : 0;
        if (start >= text.Length)
        {
            return false;
        }

        for (var index = start; index < text.Length; index++)
        {
            if (!IsAsciiDigit(text[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static TimestampConversionResult ConvertFromUnix(string text, TimeZoneInfo zone)
    {
        var negative = text[0] == '-';
        var digits = text[0] is '+' or '-' ? text.Substring(1) : text;

        if (digits.Length > MaxTimestampDigits)
        {
            return Failure(
                TimestampConversionStatus.OutOfRange,
                $"Unix 时间戳最多 {MaxTimestampDigits} 位数字（当前 {digits.Length} 位）；支持范围为 {SupportedRangeText}。");
        }

        var magnitude = long.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
        var value = negative ? -magnitude : magnitude;
        var isMilliseconds = digits.Length >= MillisecondDigitThreshold || magnitude >= MillisecondMagnitudeThreshold;
        var unit = isMilliseconds ? TimestampUnit.Milliseconds : TimestampUnit.Seconds;
        var unitName = isMilliseconds ? "毫秒" : "秒";

        if (value < 0)
        {
            return Failure(
                TimestampConversionStatus.OutOfRange,
                $"Unix 时间戳（{unitName}）不能为负（当前 {value}）；支持范围为 {SupportedRangeText}。");
        }

        var maximum = isMilliseconds ? MaxUnixMilliseconds : MaxUnixSeconds;
        if (value > maximum)
        {
            return Failure(
                TimestampConversionStatus.OutOfRange,
                $"Unix {unitName}时间戳 {value} 超出支持范围：最大为 {maximum}（{SupportedRangeText}）。");
        }

        DateTime utcDateTime;
        DateTime localDateTime;
        string resultText;
        string utcText;

        if (isMilliseconds)
        {
            utcDateTime = DateTimeOffset.FromUnixTimeMilliseconds(value).UtcDateTime;
            localDateTime = TimeZoneInfo.ConvertTimeFromUtc(utcDateTime, zone);
            resultText = localDateTime.ToString(MillisecondsFormat, CultureInfo.InvariantCulture);
            utcText = utcDateTime.ToString(MillisecondsFormat, CultureInfo.InvariantCulture) + " UTC";
        }
        else
        {
            utcDateTime = DateTimeOffset.FromUnixTimeSeconds(value).UtcDateTime;
            localDateTime = TimeZoneInfo.ConvertTimeFromUtc(utcDateTime, zone);
            resultText = localDateTime.ToString(SecondsFormat, CultureInfo.InvariantCulture);
            utcText = utcDateTime.ToString(SecondsFormat, CultureInfo.InvariantCulture) + " UTC";
        }

        var label = DescribeTimeZone(zone, new DateTimeOffset(utcDateTime));
        return new TimestampConversionResult
        {
            Status = TimestampConversionStatus.Success,
            Direction = TimestampConversionDirection.UnixToLocal,
            Unit = unit,
            ResultText = resultText,
            Summary = $"识别为 Unix {unitName}；已换算为 {label} 的本地时间。",
            UtcText = utcText,
        };
    }

    private static TimestampConversionResult ConvertFromLocal(string text, TimeZoneInfo zone)
    {
        if (!TryParseLocalDateTime(text, out var local, out var includesMilliseconds, out var errorStatus, out var errorMessage))
        {
            return Failure(errorStatus, errorMessage ?? ("无法识别输入：" + FormatHelp));
        }

        var unit = includesMilliseconds ? TimestampUnit.Milliseconds : TimestampUnit.Seconds;
        var displayLocal = FormatDateTime(local, includesMilliseconds);

        if (zone.IsInvalidTime(local))
        {
            return Failure(
                TimestampConversionStatus.NonexistentLocalTime,
                $"本地时间 {displayLocal} 在时区 {zone.Id} 中不存在：夏令时开始时时钟会向前跳过这一小时，请改用跳转后的时间。");
        }

        if (zone.IsAmbiguousTime(local))
        {
            var candidates = new List<TimestampAmbiguousCandidate>();
            foreach (var offset in zone.GetAmbiguousTimeOffsets(local))
            {
                var candidateInstant = new DateTimeOffset(local, offset);
                var candidateValue = ToUnixValue(candidateInstant, includesMilliseconds);
                candidates.Add(new TimestampAmbiguousCandidate(
                    offset,
                    candidateValue,
                    candidateValue.ToString(CultureInfo.InvariantCulture)));
            }

            candidates.Sort((left, right) => left.UnixValue.CompareTo(right.UnixValue));
            var detail = string.Join("；", candidates.Select(candidate =>
                $"{FormatUtcOffset(candidate.UtcOffset)} 对应 {candidate.TimestampText}"));

            return new TimestampConversionResult
            {
                Status = TimestampConversionStatus.AmbiguousLocalTime,
                Direction = TimestampConversionDirection.LocalToUnix,
                Unit = unit,
                AmbiguousCandidates = candidates,
                ErrorMessage =
                    $"本地时间 {displayLocal} 在时区 {zone.Id} 中因夏令时回拨出现两次：{detail}。请按其中一个偏移取值，或输入 UTC 时间。",
            };
        }

        var utcOffset = zone.GetUtcOffset(local);
        var instant = new DateTimeOffset(local, utcOffset);
        var value = ToUnixValue(instant, includesMilliseconds);
        var maximum = includesMilliseconds ? MaxUnixMilliseconds : MaxUnixSeconds;

        if (value < MinUnixSeconds || value > maximum)
        {
            var unitName = includesMilliseconds ? "毫秒" : "秒";
            return Failure(
                TimestampConversionStatus.OutOfRange,
                $"该本地时间对应 Unix {unitName} {value}，超出支持范围 0 至 {maximum}（{SupportedRangeText}）。");
        }

        var utcDateTime = instant.UtcDateTime;
        var summaryUnit = includesMilliseconds
            ? "输入含毫秒，结果以 Unix 毫秒输出"
            : "输入未含毫秒，结果以 Unix 秒输出";

        return new TimestampConversionResult
        {
            Status = TimestampConversionStatus.Success,
            Direction = TimestampConversionDirection.LocalToUnix,
            Unit = unit,
            ResultText = value.ToString(CultureInfo.InvariantCulture),
            Summary = $"按 {DescribeTimeZone(zone, instant)} 解释本地时间；{summaryUnit}。",
            UtcText = FormatDateTime(utcDateTime, includesMilliseconds) + " UTC",
        };
    }

    private static long ToUnixValue(DateTimeOffset instant, bool milliseconds)
    {
        var ticks = instant.UtcDateTime.Ticks - DateTime.UnixEpoch.Ticks;
        return milliseconds
            ? FloorDivide(ticks, TimeSpan.TicksPerMillisecond)
            : FloorDivide(ticks, TimeSpan.TicksPerSecond);
    }

    /// <summary>向下取整的整数除法，避免 1970 之前的亚秒值被截断成 0。</summary>
    private static long FloorDivide(long dividend, long divisor)
    {
        var quotient = dividend / divisor;
        if (dividend < 0 && dividend % divisor != 0)
        {
            quotient--;
        }

        return quotient;
    }

    private static string FormatDateTime(DateTime value, bool includeMilliseconds) =>
        value.ToString(includeMilliseconds ? MillisecondsFormat : SecondsFormat, CultureInfo.InvariantCulture);

    /// <summary>解析 yyyy-MM-dd[ HH:mm[:ss[.fff]]] 形式的本地日期时间；失败时给出状态与中文原因。</summary>
    private static bool TryParseLocalDateTime(
        string text,
        out DateTime value,
        out bool includesMilliseconds,
        out TimestampConversionStatus status,
        out string? errorMessage)
    {
        value = default;
        includesMilliseconds = false;
        status = TimestampConversionStatus.InvalidFormat;
        errorMessage = "无法识别输入：" + FormatHelp;

        // 明确拒绝时区后缀，避免把 "2024-01-01T00:00:00Z" 静默当成本地时间。
        if (text.EndsWith("Z", StringComparison.Ordinal) || text.EndsWith("z", StringComparison.Ordinal) || text.Contains('+'))
        {
            errorMessage = "日期时间按本地时区解释，不支持 Z 或 ±HH:MM 时区后缀；请去掉后缀后重试。";
            return false;
        }

        var datePart = text;
        var timePart = string.Empty;
        var hasTime = false;
        var separatorIndex = -1;

        for (var index = 0; index < text.Length; index++)
        {
            var current = text[index];
            if (current is 'T' or 't' || char.IsWhiteSpace(current))
            {
                separatorIndex = index;
                break;
            }
        }

        if (separatorIndex >= 0)
        {
            datePart = text.Substring(0, separatorIndex);
            timePart = text.Substring(separatorIndex + 1).Trim();
            hasTime = true;

            if (timePart.Length == 0)
            {
                errorMessage = "日期后面缺少时间；请使用 yyyy-MM-dd[ HH:mm[:ss[.fff]]] 格式。";
                return false;
            }

            if (timePart.Contains('-'))
            {
                errorMessage = "日期时间按本地时区解释，不支持 Z 或 ±HH:MM 时区后缀；请去掉后缀后重试。";
                return false;
            }
        }

        var hasDash = datePart.Contains('-');
        var hasSlash = datePart.Contains('/');
        if (hasDash == hasSlash)
        {
            // 既没有日期分隔符、又混用 - 与 /，都不是可识别的日期格式。
            return false;
        }

        var dateSegments = datePart.Split(hasDash ? '-' : '/');
        if (dateSegments.Length != 3 ||
            !TryParseComponent(dateSegments[0], 4, 4, out var year) ||
            !TryParseComponent(dateSegments[1], 1, 2, out var month) ||
            !TryParseComponent(dateSegments[2], 1, 2, out var day))
        {
            return false;
        }

        var hour = 0;
        var minute = 0;
        var second = 0;
        var millisecond = 0;

        if (hasTime)
        {
            var timeSegments = timePart.Split(':');
            if (timeSegments.Length is < 2 or > 3 ||
                !TryParseComponent(timeSegments[0], 1, 2, out hour) ||
                !TryParseComponent(timeSegments[1], 1, 2, out minute))
            {
                return false;
            }

            if (timeSegments.Length == 3)
            {
                var secondSegment = timeSegments[2];
                var dotIndex = secondSegment.IndexOf('.');

                if (dotIndex < 0)
                {
                    if (!TryParseComponent(secondSegment, 1, 2, out second))
                    {
                        return false;
                    }
                }
                else
                {
                    var secondDigits = secondSegment.Substring(0, dotIndex);
                    var fractionDigits = secondSegment.Substring(dotIndex + 1);

                    if (!TryParseComponent(secondDigits, 1, 2, out second))
                    {
                        return false;
                    }

                    if (fractionDigits.Length == 0)
                    {
                        status = TimestampConversionStatus.InvalidFormat;
                        errorMessage = "小数秒的小数点后面缺少数字，请使用 1–3 位毫秒（.fff）。";
                        return false;
                    }

                    if (fractionDigits.Length > 3)
                    {
                        status = TimestampConversionStatus.InvalidFormat;
                        errorMessage = $"小数秒最多 3 位毫秒（当前 {fractionDigits.Length} 位）。";
                        return false;
                    }

                    for (var index = 0; index < fractionDigits.Length; index++)
                    {
                        if (!IsAsciiDigit(fractionDigits[index]))
                        {
                            return false;
                        }
                    }

                    includesMilliseconds = true;
                    millisecond = int.Parse(fractionDigits.PadRight(3, '0'), NumberStyles.None, CultureInfo.InvariantCulture);
                }
            }
        }

        if (year < 1 || year > 9999)
        {
            status = TimestampConversionStatus.InvalidDate;
            errorMessage = "年份必须在 0001 至 9999 之间。";
            return false;
        }

        if (month < 1 || month > 12)
        {
            status = TimestampConversionStatus.InvalidDate;
            errorMessage = $"月份 {month} 无效，应为 01 至 12。";
            return false;
        }

        if (day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            status = TimestampConversionStatus.InvalidDate;
            var leapHint = month == 2 && day == 29 ? $"（{year} 年不是闰年）" : string.Empty;
            errorMessage = $"日期 {year:0000}-{month:00}-{day:00} 不存在{leapHint}。";
            return false;
        }

        if (hour > 23)
        {
            status = TimestampConversionStatus.InvalidTime;
            errorMessage = $"小时 {hour} 无效，应为 00 至 23。";
            return false;
        }

        if (minute > 59)
        {
            status = TimestampConversionStatus.InvalidTime;
            errorMessage = $"分钟 {minute} 无效，应为 00 至 59。";
            return false;
        }

        if (second > 59)
        {
            status = TimestampConversionStatus.InvalidTime;
            errorMessage = $"秒 {second} 无效，应为 00 至 59（不支持闰秒）。";
            return false;
        }

        value = new DateTime(year, month, day, hour, minute, second, millisecond, DateTimeKind.Unspecified);
        status = TimestampConversionStatus.Success;
        errorMessage = null;
        return true;
    }

    /// <summary>只接受指定长度范围内的 ASCII 数字组件。</summary>
    private static bool TryParseComponent(string text, int minDigits, int maxDigits, out int value)
    {
        value = 0;
        if (text.Length < minDigits || text.Length > maxDigits)
        {
            return false;
        }

        for (var index = 0; index < text.Length; index++)
        {
            if (!IsAsciiDigit(text[index]))
            {
                return false;
            }
        }

        value = int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        return true;
    }
}
