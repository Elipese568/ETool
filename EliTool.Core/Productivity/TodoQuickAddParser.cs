#nullable enable

using System.Globalization;
using System.Text.RegularExpressions;

namespace EliTool.Core.Productivity;

/// <summary>Result of parsing one quick-add line. Parsing never persists anything.</summary>
public sealed class TodoQuickAddResult
{
    public string OriginalText { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public DateTimeOffset? DueDate { get; init; }
    public bool HasDueTime { get; init; }
    public bool IsImportant { get; init; }
    public List<string> Tags { get; init; } = new();
    public List<string> Chips { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
    public bool IsEmpty => Title.Length == 0;
}

/// <summary>
/// Small deterministic parser for quick adding tasks. It supports a documented subset:
/// today/tomorrow/the day after, next/this weekday, ISO and Chinese month-day dates,
/// 24h HH:mm, Chinese 上午/下午/晚上 N点, #tags and ! / !重要 / !important.
/// It never guesses an ambiguous date and never writes to storage.
/// </summary>
public static class TodoQuickAddParser
{
    private static readonly Regex TagRegex = new(@"(?<!\S)#([\p{L}\p{N}_-]{1,30})", RegexOptions.Compiled);
    private static readonly Regex ImportantRegex = new(@"(?<!\S)(?:!important|!重要|!!|!)(?=\s|$)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex IsoDateRegex = new(@"(?<!\d)(?<y>\d{4})[-/](?<m>\d{1,2})[-/](?<d>\d{1,2})(?!\d)", RegexOptions.Compiled);
    private static readonly Regex CnFullDateRegex = new(@"(?<!\d)(?<y>\d{4})年(?<m>\d{1,2})月(?<d>\d{1,2})日?", RegexOptions.Compiled);
    private static readonly Regex CnMonthDayRegex = new(@"(?<!\d)(?<m>\d{1,2})月(?<d>\d{1,2})日?", RegexOptions.Compiled);
    private static readonly Regex RelativeRegex = new(@"(?<![\p{L}\p{N}])(?<w>今天|明天|后天|今晚|\btoday\b|\btomorrow\b|\btonight\b)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex CnWeekdayRegex = new(@"(?<prefix>下|本)?(?:周|星期)(?<day>[一二三四五六日天])", RegexOptions.Compiled);
    private static readonly Regex EnWeekdayRegex = new(@"\b(?<prefix>next|this)?\s*(?<day>monday|tuesday|wednesday|thursday|friday|saturday|sunday)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ColonTimeRegex = new(@"(?<!\d)(?<h>[01]?\d|2[0-3]):(?<m>[0-5]\d)(?!\d)", RegexOptions.Compiled);
    private static readonly Regex CnTimeWithPeriodRegex = new(@"(?<period>凌晨|早上|上午|中午|下午|傍晚|晚上|夜里)?\s*(?<h>[0-9]{1,2}|[一二两三四五六七八九十]{1,3})\s*点(?:\s*(?<half>半)|(?<min>[0-9]{1,2})\s*分?)?", RegexOptions.Compiled);
    private static readonly Regex CnTimeBareRegex = new(@"(?<![\p{L}\p{N}])(?<h>[0-9]{1,2}|[一二两三四五六七八九十]{1,3})\s*点(?:\s*(?<half>半)|(?<min>[0-9]{1,2})\s*分?)?", RegexOptions.Compiled);

    public static TodoQuickAddResult Parse(string? input, DateTimeOffset now)
    {
        var original = (input ?? string.Empty).Trim();
        if (original.Length == 0) return new TodoQuickAddResult();

        var working = original;
        var tags = new List<string>();
        working = TagRegex.Replace(working, match => { tags.Add(match.Groups[1].Value); return " "; });

        var important = ImportantRegex.IsMatch(working);
        if (important) working = ImportantRegex.Replace(working, " ");

        var warnings = new List<string>();
        var chips = new List<string>();
        var date = TryTakeDate(ref working, now, warnings, chips);
        var eveningHint = chips.Contains("今晚") || chips.Contains("tonight");

        var hasTime = TryTakeTime(ref working, out var hour, out var minute, out var timeChip, eveningHint);
        if (hasTime && timeChip.Length > 0) chips.Add(timeChip);

        if (!date.HasValue && hasTime) date = DateOnly.FromDateTime(now.DateTime);
        if (date.HasValue && !hasTime && eveningHint) { hour = 20; minute = 0; hasTime = true; chips.Add("20:00"); }

        DateTimeOffset? due = null;
        if (date.HasValue)
        {
            var day = date.Value;
            due = new DateTimeOffset(day.Year, day.Month, day.Day, hasTime ? hour : 0, hasTime ? minute : 0, 0, now.Offset);
            var dateLabel = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!chips.Any(c => c == dateLabel || c.Contains("今天") || c.Contains("明天") || c.Contains("后天") || c.Contains("今晚") || c.Contains("today") || c.Contains("tomorrow") || c.Contains("tonight") || c.Contains("周") || c.Contains("星期") || Regex.IsMatch(c, @"\b(monday|tuesday|wednesday|thursday|friday|saturday|sunday)\b", RegexOptions.IgnoreCase)))
                chips.Insert(0, dateLabel);
        }

        var title = Regex.Replace(working, @"\s+", " ").Trim();
        title = title.Trim(' ', '，', ',', '。', ';', '；', ':', '：', '-', '—', '|', '/');
        if (tags.Count > 0) tags = TodoStore.NormalizeTags(tags);
        if (important) chips.Insert(0, "重要");
        foreach (var tag in tags) chips.Add("#" + tag);

        return new TodoQuickAddResult
        {
            OriginalText = original,
            Title = title,
            DueDate = due,
            HasDueTime = hasTime,
            IsImportant = important,
            Tags = tags,
            Chips = chips,
            Warnings = warnings
        };
    }

    /// <summary>Parse a due-only field for task editing. Returns false when the text is not a due expression.</summary>
    public static bool TryParseDueInput(string? text, DateTimeOffset now, out DateTimeOffset? due, out bool hasDueTime, out string error)
    {
        due = null; hasDueTime = false; error = string.Empty;
        var trimmed = (text ?? string.Empty).Trim();
        if (trimmed.Length == 0) return true;
        var result = Parse(trimmed, now);
        if (!result.DueDate.HasValue)
        {
            error = "无法识别到期时间。可写 2027-01-03 18:00、明天 09:00 或 下周一。";
            return false;
        }
        if (!string.IsNullOrWhiteSpace(result.Title))
        {
            error = "到期输入只接受日期/时间，无法识别：" + result.Title;
            return false;
        }
        due = result.DueDate; hasDueTime = result.HasDueTime; return true;
    }

    private static DateOnly? TryTakeDate(ref string working, DateTimeOffset now, List<string> warnings, List<string> chips)
    {
        var match = IsoDateRegex.Match(working);
        if (match.Success)
        {
            if (TryMakeDate(match.Groups["y"].Value, match.Groups["m"].Value, match.Groups["d"].Value, out var date))
            {
                working = Remove(working, match);
                chips.Add(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                return date;
            }
            warnings.Add("日期无效：" + match.Value);
        }

        match = CnFullDateRegex.Match(working);
        if (match.Success)
        {
            if (TryMakeDate(match.Groups["y"].Value, match.Groups["m"].Value, match.Groups["d"].Value, out var date))
            {
                working = Remove(working, match);
                chips.Add(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                return date;
            }
            warnings.Add("日期无效：" + match.Value);
        }

        match = CnMonthDayRegex.Match(working);
        if (match.Success)
        {
            var month = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
            var day = int.Parse(match.Groups["d"].Value, CultureInfo.InvariantCulture);
            if (month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(now.Year, month))
            {
                var candidate = new DateOnly(now.Year, month, day);
                if (candidate < DateOnly.FromDateTime(now.DateTime)) candidate = candidate.AddYears(1);
                working = Remove(working, match);
                chips.Add(candidate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                return candidate;
            }
            warnings.Add("日期无效：" + match.Value);
        }

        match = RelativeRegex.Match(working);
        if (match.Success)
        {
            var token = match.Groups["w"].Value.ToLowerInvariant();
            var today = DateOnly.FromDateTime(now.DateTime);
            var date = token is "今天" or "today" or "今晚" or "tonight" ? today
                : token is "明天" or "tomorrow" ? today.AddDays(1)
                : today.AddDays(2);
            working = Remove(working, match);
            chips.Add(token is "今晚" or "tonight" ? "今晚" : token);
            return date;
        }

        match = CnWeekdayRegex.Match(working);
        if (match.Success)
        {
            var target = CnWeekday(match.Groups["day"].Value);
            var prefix = match.Groups["prefix"].Value;
            var date = WeekdayDate(now, target, prefix == "下");
            working = Remove(working, match);
            chips.Add(match.Value);
            return date;
        }

        match = EnWeekdayRegex.Match(working);
        if (match.Success)
        {
            var target = EnWeekday(match.Groups["day"].Value);
            var prefix = match.Groups["prefix"].Value;
            var date = WeekdayDate(now, target, string.Equals(prefix, "next", StringComparison.OrdinalIgnoreCase));
            working = Remove(working, match);
            chips.Add(match.Value.Trim());
            return date;
        }

        return null;
    }

    private static bool TryTakeTime(ref string working, out int hour, out int minute, out string chip, bool eveningHint)
    {
        hour = 0; minute = 0; chip = string.Empty;
        var match = ColonTimeRegex.Match(working);
        if (match.Success)
        {
            hour = int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture);
            minute = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
            working = Remove(working, match);
            chip = $"{hour:00}:{minute:00}";
            return true;
        }

        match = CnTimeWithPeriodRegex.Match(working);
        var hasPeriod = match.Success && match.Groups["period"].Success;
        var gluedToWord = match.Success && !hasPeriod && match.Index > 0 && char.IsLetterOrDigit(working[match.Index - 1]);
        if (match.Success && !gluedToWord && TryHour(match.Groups["h"].Value, out var rawHour))
        {
            if (ApplyPeriod(match.Groups["period"].Value, ref rawHour, eveningHint) && rawHour is >= 0 and <= 23)
            {
                hour = rawHour;
                minute = match.Groups["half"].Success ? 30 : match.Groups["min"].Success ? int.Parse(match.Groups["min"].Value, CultureInfo.InvariantCulture) : 0;
                if (minute is >= 0 and <= 59)
                {
                    working = Remove(working, match);
                    chip = $"{hour:00}:{minute:00}";
                    return true;
                }
            }
        }

        match = CnTimeBareRegex.Match(working);
        if (match.Success && TryHour(match.Groups["h"].Value, out var bareHour) && bareHour is >= 0 and <= 23)
        {
            hour = bareHour;
            minute = match.Groups["half"].Success ? 30 : match.Groups["min"].Success ? int.Parse(match.Groups["min"].Value, CultureInfo.InvariantCulture) : 0;
            if (minute is >= 0 and <= 59)
            {
                working = Remove(working, match);
                chip = $"{hour:00}:{minute:00}";
                return true;
            }
        }

        return false;
    }

    private static bool TryMakeDate(string y, string m, string d, out DateOnly date)
    {
        date = default;
        if (!int.TryParse(y, out var year) || !int.TryParse(m, out var month) || !int.TryParse(d, out var day)) return false;
        if (year < 1900 || year > 2999 || month < 1 || month > 12) return false;
        if (day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
        date = new DateOnly(year, month, day); return true;
    }

    private static DateOnly WeekdayDate(DateTimeOffset now, int target, bool nextWeek)
    {
        var today = DateOnly.FromDateTime(now.DateTime);
        var current = (int)now.DayOfWeek; // Sunday=0, Monday=1 ...
        if (nextWeek)
        {
            var toNextMonday = ((int)DayOfWeek.Monday - current + 7) % 7;
            if (toNextMonday == 0) toNextMonday = 7;
            var offset = (target - (int)DayOfWeek.Monday + 7) % 7;
            return today.AddDays(toNextMonday + offset);
        }
        var days = (target - current + 7) % 7;
        return today.AddDays(days);
    }

    private static int CnWeekday(string value) => value switch { "一" => 1, "二" => 2, "三" => 3, "四" => 4, "五" => 5, "六" => 6, _ => 0 };
    private static int EnWeekday(string value) => value.ToLowerInvariant() switch { "monday" => 1, "tuesday" => 2, "wednesday" => 3, "thursday" => 4, "friday" => 5, "saturday" => 6, _ => 0 };

    private static bool ApplyPeriod(string period, ref int hour, bool eveningHint)
    {
        switch (period)
        {
            case "下午": case "傍晚": case "晚上": case "夜里":
                if (hour < 12) hour += 12;
                return true;
            case "中午":
                if (hour is >= 1 and < 11) hour += 12;
                return true;
            case "凌晨":
                if (hour == 12) hour = 0;
                return true;
            case "早上": case "上午":
                return true;
            default:
                if (eveningHint && hour < 12) hour += 12;
                return true;
        }
    }

    private static bool TryHour(string value, out int hour)
    {
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out hour)) return hour is >= 0 and <= 23;
        var map = new Dictionary<char, int> { ['一'] = 1, ['二'] = 2, ['两'] = 2, ['三'] = 3, ['四'] = 4, ['五'] = 5, ['六'] = 6, ['七'] = 7, ['八'] = 8, ['九'] = 9 };
        hour = 0;
        if (value.Length == 0) return false;
        if (value == "十") { hour = 10; return true; }
        if (value == "二十") { hour = 20; return true; }
        if (value[0] == '十') { if (!map.TryGetValue(value[1], out var one)) return false; hour = 10 + one; return true; }
        if (!map.TryGetValue(value[0], out var first)) return false;
        if (value.Length == 1) { hour = first; return true; }
        if (value[1] == '十' && value.Length == 2) { hour = first * 10; return true; }
        if (value[1] == '十' && value.Length == 3 && map.TryGetValue(value[2], out var last)) { hour = first * 10 + last; return true; }
        return false;
    }

    private static string Remove(string text, Match match)
    {
        if (!match.Success) return text;
        return text.Remove(match.Index, match.Length);
    }
}
