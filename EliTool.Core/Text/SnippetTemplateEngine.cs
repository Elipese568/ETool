#nullable enable

using System.Globalization;
using System.Text;

namespace EliTool.Core.Text;

/// <summary>
/// 纯内存的短语模板展开器：把 <c>{{token}}</c> 替换为日期、时间、上下文或随机值，
/// 并把 <c>{{cursor}}</c> 从结果中移除、只记录其位置。
/// 不读取系统剪贴板或系统时钟（全部来自 <see cref="SnippetExpansionContext"/>），
/// 不注册热键/键盘监听，不写文件，不启动进程，不访问网络。
/// </summary>
public static class SnippetTemplateEngine
{
    /// <summary>模板的最大长度（UTF-16 码元）。</summary>
    public const int MaxTemplateLength = 100_000;

    /// <summary>展开结果的最大长度（UTF-16 码元）。</summary>
    public const int MaxOutputLength = 1_000_000;

    /// <summary>可被 <c>{{clipboard}}</c> / <c>{{clipboard_trim}}</c> 使用的剪贴板文本最大长度（UTF-16 码元）。</summary>
    public const int MaxClipboardLength = 200_000;

    /// <summary>日期偏移允许的最大天数（±）。</summary>
    public const int MaxDateOffsetDays = 36_500;

    /// <summary>自定义日期格式字符串的最大长度。</summary>
    public const int MaxDateFormatLength = 64;

    private const string DateToken = "date";
    private const string DateTimeToken = "datetime";

    private static readonly string[] DateTokenNames =
    {
        "date", "date_compact", "date_slash", "datetime", "weekday",
        "year", "year2", "month", "month_num", "day", "day_num"
    };

    /// <summary>本引擎识别的全部 token 名称（不含 date 偏移与自定义格式写法）。</summary>
    public static IReadOnlyList<string> SupportedTokenNames { get; } = Array.AsReadOnly(new[]
    {
        "date", "date_compact", "date_slash", "time", "time_sec", "datetime", "weekday",
        "year", "year2", "month", "month_num", "day", "day_num", "timestamp",
        "user", "uuid", "clipboard", "clipboard_trim", "cursor"
    });

    /// <summary>
    /// 展开模板。<paramref name="context"/> 为 null 时用 <see cref="SnippetExpansionContext.CreateDefault"/> 取一次当前系统时钟、用户名与空剪贴板。
    /// 未知的 <c>{{...}}</c> 原样保留并列入 <see cref="SnippetExpansionResult.UnknownTokens"/>；
    /// 未闭合的 <c>{{</c> 也原样保留。空模板返回 <see cref="SnippetExpansionStatus.EmptyTemplate"/>。
    /// 任何输入都不会抛出异常：超长、非法偏移/格式、剪贴板过长或结果过长都以状态与中文错误信息返回。
    /// </summary>
    public static SnippetExpansionResult Expand(string? template, SnippetExpansionContext? context = null)
    {
        var text = template ?? string.Empty;
        if (text.Length == 0)
        {
            return SnippetExpansionResult.EmptyTemplate();
        }

        if (text.Length > MaxTemplateLength)
        {
            return SnippetExpansionResult.Error(
                SnippetExpansionStatus.TemplateTooLong,
                $"模板过长：当前 {text.Length:N0} 个字符，最多支持 {MaxTemplateLength:N0} 个字符。本次未展开。");
        }

        var ctx = context ?? SnippetExpansionContext.CreateDefault();
        var clipboard = ctx.ClipboardText ?? string.Empty;
        var userName = ctx.UserName ?? string.Empty;

        var builder = new StringBuilder(Math.Min(text.Length + 16, MaxOutputLength));
        var cursors = new List<int>();
        var unknownTokens = new List<string>();
        var unknownSet = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;

        while (index < text.Length)
        {
            var open = text.IndexOf("{{", index, StringComparison.Ordinal);
            if (open < 0)
            {
                if (!TryAppendLiteral(builder, text, index, text.Length - index))
                {
                    return OutputTooLong();
                }

                break;
            }

            if (open > index && !TryAppendLiteral(builder, text, index, open - index))
            {
                return OutputTooLong();
            }

            var close = text.IndexOf("}}", open + 2, StringComparison.Ordinal);
            if (close < 0)
            {
                if (!TryAppendLiteral(builder, text, open, text.Length - open))
                {
                    return OutputTooLong();
                }

                break;
            }

            var inner = text.Substring(open + 2, close - open - 2);
            var raw = text.Substring(open, close + 2 - open);
            index = close + 2;

            if (inner == "cursor")
            {
                cursors.Add(builder.Length);
                continue;
            }

            if (inner is "clipboard" or "clipboard_trim")
            {
                if (clipboard.Length > MaxClipboardLength)
                {
                    return SnippetExpansionResult.Error(
                        SnippetExpansionStatus.ClipboardTooLong,
                        $"剪贴板文本过长：当前 {clipboard.Length:N0} 个字符，最多支持 {MaxClipboardLength:N0} 个字符。");
                }

                var value = inner == "clipboard_trim" ? clipboard.Trim() : clipboard;
                if (!TryAppend(builder, value))
                {
                    return OutputTooLong();
                }

                continue;
            }

            if (inner == "user")
            {
                if (!TryAppend(builder, userName))
                {
                    return OutputTooLong();
                }

                continue;
            }

            if (inner == "uuid")
            {
                var factory = ctx.UuidFactory ?? Guid.NewGuid;
                if (!TryAppend(builder, factory().ToString("D")))
                {
                    return OutputTooLong();
                }

                continue;
            }

            if (inner == "timestamp")
            {
                if (!TryAppend(builder, ctx.LocalNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)))
                {
                    return OutputTooLong();
                }

                continue;
            }

            if (inner == "time")
            {
                if (!TryAppend(builder, ctx.LocalNow.ToString("HH:mm", CultureInfo.InvariantCulture)))
                {
                    return OutputTooLong();
                }

                continue;
            }

            if (inner == "time_sec")
            {
                if (!TryAppend(builder, ctx.LocalNow.ToString("HH:mm:ss", CultureInfo.InvariantCulture)))
                {
                    return OutputTooLong();
                }

                continue;
            }

            var dateValue = ExpandDateToken(inner, ctx, out var dateStatus, out var dateError);
            if (dateStatus != SnippetExpansionStatus.Success)
            {
                return SnippetExpansionResult.Error(dateStatus, dateError);
            }

            if (dateValue is null)
            {
                if (unknownSet.Add(raw))
                {
                    unknownTokens.Add(raw);
                }

                if (!TryAppend(builder, raw))
                {
                    return OutputTooLong();
                }

                continue;
            }

            if (!TryAppend(builder, dateValue))
            {
                return OutputTooLong();
            }
        }

        return SnippetExpansionResult.Ok(builder.ToString(), cursors, unknownTokens);
    }

    private static string? ExpandDateToken(
        string inner,
        SnippetExpansionContext context,
        out SnippetExpansionStatus errorStatus,
        out string errorMessage)
    {
        errorStatus = SnippetExpansionStatus.Success;
        errorMessage = string.Empty;

        var separator = inner.IndexOfAny(new[] { '+', '-', ':' });
        var name = separator < 0 ? inner : inner[..separator];
        if (Array.IndexOf(DateTokenNames, name) < 0)
        {
            return null;
        }

        var rest = separator < 0 ? string.Empty : inner[separator..];
        var offset = 0;
        string? format = null;

        if (rest.Length > 0 && (rest[0] == '+' || rest[0] == '-'))
        {
            var colon = rest.IndexOf(':');
            var offsetPart = colon < 0 ? rest : rest[..colon];
            if (colon >= 0)
            {
                format = rest[(colon + 1)..];
            }

            if (!TryParseDateOffset(offsetPart, out offset, out var outOfRange))
            {
                if (outOfRange)
                {
                    errorStatus = SnippetExpansionStatus.InvalidDateOffset;
                    errorMessage = $"日期偏移超出范围：最多可加减 {MaxDateOffsetDays:N0} 天（示例：{{{{date+7}}}}、{{{{date-1d}}}}）。";
                }

                // 语法不是日期偏移（例如 {{date+abc}}）时按未知占位符原样保留。
                return null;
            }
        }
        else if (rest.Length > 0 && rest[0] == ':')
        {
            format = rest[1..];
        }

        if (format is not null)
        {
            // 只有 date 与 datetime 支持 :格式；其它 token 带格式时按未知占位符原样保留。
            if (name is not (DateToken or DateTimeToken))
            {
                return null;
            }

            if (format.Length == 0)
            {
                return null;
            }

            if (format.Length > MaxDateFormatLength)
            {
                errorStatus = SnippetExpansionStatus.InvalidDateFormat;
                errorMessage = $"日期格式过长：最多 {MaxDateFormatLength} 个字符。";
                return null;
            }
        }

        DateTimeOffset value;
        try
        {
            value = context.LocalNow.AddDays(offset);
        }
        catch (ArgumentOutOfRangeException)
        {
            errorStatus = SnippetExpansionStatus.InvalidDateOffset;
            errorMessage = "日期偏移超出可表示的日期范围。";
            return null;
        }

        if (format is not null)
        {
            try
            {
                return value.ToString(format, CultureInfo.InvariantCulture);
            }
            catch (FormatException)
            {
                errorStatus = SnippetExpansionStatus.InvalidDateFormat;
                errorMessage = $"无效的日期格式：{format}。请使用 .NET 日期格式字符串，例如 yyyy-MM-dd。";
                return null;
            }
        }

        return name switch
        {
            "date" => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "date_compact" => value.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            "date_slash" => value.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture),
            "datetime" => value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            "weekday" => GetChineseWeekday(value.DayOfWeek),
            "year" => value.ToString("yyyy", CultureInfo.InvariantCulture),
            "year2" => value.ToString("yy", CultureInfo.InvariantCulture),
            "month" => value.ToString("MM", CultureInfo.InvariantCulture),
            "month_num" => value.Month.ToString(CultureInfo.InvariantCulture),
            "day" => value.ToString("dd", CultureInfo.InvariantCulture),
            "day_num" => value.Day.ToString(CultureInfo.InvariantCulture),
            _ => null
        };
    }

    private static bool TryParseDateOffset(string text, out int offset, out bool outOfRange)
    {
        offset = 0;
        outOfRange = false;

        if (text.Length < 2 || (text[0] != '+' && text[0] != '-'))
        {
            return false;
        }

        var sign = text[0] == '+' ? 1 : -1;
        var digitsEnd = text.Length;
        if (text[^1] == 'd')
        {
            digitsEnd--;
        }

        var digits = text.AsSpan(1, digitsEnd - 1);
        if (digits.Length == 0)
        {
            return false;
        }

        foreach (var ch in digits)
        {
            if (ch < '0' || ch > '9')
            {
                return false;
            }
        }

        // 合法语法但数值过大：按超出范围报错，而不是当作未知占位符静默保留。
        if (digits.Length > 5 || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            outOfRange = true;
            return false;
        }

        if (value > MaxDateOffsetDays)
        {
            outOfRange = true;
            return false;
        }

        offset = sign * value;
        return true;
    }

    private static string GetChineseWeekday(DayOfWeek dayOfWeek) => dayOfWeek switch
    {
        DayOfWeek.Sunday => "星期日",
        DayOfWeek.Monday => "星期一",
        DayOfWeek.Tuesday => "星期二",
        DayOfWeek.Wednesday => "星期三",
        DayOfWeek.Thursday => "星期四",
        DayOfWeek.Friday => "星期五",
        DayOfWeek.Saturday => "星期六",
        _ => string.Empty
    };

    private static bool TryAppendLiteral(StringBuilder builder, string source, int start, int count)
    {
        if (count <= 0)
        {
            return true;
        }

        if (builder.Length > MaxOutputLength - count)
        {
            return false;
        }

        builder.Append(source, start, count);
        return true;
    }

    private static bool TryAppend(StringBuilder builder, string value)
    {
        if (value.Length == 0)
        {
            return true;
        }

        if (builder.Length > MaxOutputLength - value.Length)
        {
            return false;
        }

        builder.Append(value);
        return true;
    }

    private static SnippetExpansionResult OutputTooLong() =>
        SnippetExpansionResult.Error(
            SnippetExpansionStatus.OutputTooLong,
            $"展开结果过长：最多支持 {MaxOutputLength:N0} 个字符。请减少占位符或剪贴板内容后重试。");
}
