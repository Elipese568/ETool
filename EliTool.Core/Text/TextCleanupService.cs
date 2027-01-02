#nullable enable

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace EliTool.Core.Text;

/// <summary>
/// 文本清理的开关集合。默认只开启最安全的首尾空白清理，其余操作需要调用方显式开启。
/// </summary>
public sealed class TextCleanupOptions
{
    /// <summary>去掉整段文本开头与结尾的空白字符。默认开启。</summary>
    public bool TrimWhitespace { get; set; } = true;

    /// <summary>合并 PDF 硬折行：段落内的单个换行合为一行，空行保留段落边界，英文行尾连字符拼合。</summary>
    public bool MergeHardLineBreaks { get; set; }

    /// <summary>把连续的空格、制表符等横向空白压成一个半角空格；不改变换行。</summary>
    public bool CollapseWhitespace { get; set; }

    /// <summary>按 CJK 与拉丁字母的占比，自动把标点切换为全角（中文较多）或半角（拉丁字母较多）。</summary>
    public bool NormalizePunctuation { get; set; }

    /// <summary>去掉常用 Markdown / HTML 标记（标题、强调、行内代码、围栏、链接、列表等），保留正文。</summary>
    public bool StripMarkdown { get; set; }

    /// <summary>创建一份默认选项：只开启 <see cref="TrimWhitespace"/>。</summary>
    public static TextCleanupOptions CreateDefault() => new();

    /// <summary>复制当前选项。</summary>
    public TextCleanupOptions Clone() => new()
    {
        TrimWhitespace = TrimWhitespace,
        MergeHardLineBreaks = MergeHardLineBreaks,
        CollapseWhitespace = CollapseWhitespace,
        NormalizePunctuation = NormalizePunctuation,
        StripMarkdown = StripMarkdown
    };
}

/// <summary>一次清理操作的结果状态。</summary>
public enum TextCleanupStatus
{
    /// <summary>清理成功。输入非空，输出可以为空（例如输入只有空白并去掉了首尾空白）。</summary>
    Success,

    /// <summary>输入为 null 或长度为零。</summary>
    Empty,

    /// <summary>输入超过最大允许长度，未执行清理。</summary>
    InputTooLong
}

/// <summary>
/// 文本统计结果。字符数按 Unicode 标量值（Rune）计数，代理对算一个字符；
/// 词数按“汉字逐字、其余字母/数字连续串按词”的规则计算；字节数为 UTF-8 字节数。
/// </summary>
public sealed class TextStatistics : IEquatable<TextStatistics>
{
    /// <summary>所有计数为零的统计结果。</summary>
    public static TextStatistics Empty { get; } = new(0, 0, 0, 0, 0);

    public TextStatistics(int characters, int nonWhitespaceCharacters, int words, int lines, int utf8Bytes)
    {
        Characters = characters;
        NonWhitespaceCharacters = nonWhitespaceCharacters;
        Words = words;
        Lines = lines;
        Utf8Bytes = utf8Bytes;
    }

    /// <summary>Unicode 标量值数量（代理对算一个字符）。</summary>
    public int Characters { get; }

    /// <summary>非空白字符数量（Unicode 空白字符不计）。</summary>
    public int NonWhitespaceCharacters { get; }

    /// <summary>词数：汉字逐字计数，其余按连续的字母/数字串计数。</summary>
    public int Words { get; }

    /// <summary>行数：空文本为 0；末尾换行不额外产生空行。</summary>
    public int Lines { get; }

    /// <summary>UTF-8 编码后的字节数。</summary>
    public int Utf8Bytes { get; }

    /// <summary>Characters 的简短别名，对应验收口径中的 Chars。</summary>
    public int Chars => Characters;

    /// <summary>NonWhitespaceCharacters 的简短别名，对应验收口径中的 NoSpace。</summary>
    public int NoSpace => NonWhitespaceCharacters;

    /// <summary>Utf8Bytes 的简短别名，对应验收口径中的 Bytes。</summary>
    public int Bytes => Utf8Bytes;

    public bool Equals(TextStatistics? other) =>
        other is not null
        && Characters == other.Characters
        && NonWhitespaceCharacters == other.NonWhitespaceCharacters
        && Words == other.Words
        && Lines == other.Lines
        && Utf8Bytes == other.Utf8Bytes;

    public override bool Equals(object? obj) => Equals(obj as TextStatistics);

    public override int GetHashCode() =>
        HashCode.Combine(Characters, NonWhitespaceCharacters, Words, Lines, Utf8Bytes);
}

/// <summary>一次文本清理的结果：状态、清理后的文本与统计。</summary>
public sealed class TextCleanupResult
{
    private TextCleanupResult(TextCleanupStatus status, string text, TextStatistics statistics, string? errorMessage)
    {
        Status = status;
        Text = text;
        Statistics = statistics;
        ErrorMessage = errorMessage;
    }

    public TextCleanupStatus Status { get; }

    /// <summary>清理后的文本；输入为空或超长时为空串。</summary>
    public string Text { get; }

    /// <summary>清理后文本的统计；输入为空或超长时全部为零。</summary>
    public TextStatistics Statistics { get; }

    /// <summary>失败时的中文提示；成功或空输入时为 null。</summary>
    public string? ErrorMessage { get; }

    public bool IsSuccess => Status == TextCleanupStatus.Success;

    public bool IsEmpty => Status == TextCleanupStatus.Empty;

    internal static TextCleanupResult Success(string text, TextStatistics statistics) =>
        new(TextCleanupStatus.Success, text, statistics, null);

    internal static TextCleanupResult EmptyInput() =>
        new(TextCleanupStatus.Empty, string.Empty, TextStatistics.Empty, null);

    internal static TextCleanupResult TooLong(string message) =>
        new(TextCleanupStatus.InputTooLong, string.Empty, TextStatistics.Empty, message);
}

/// <summary>
/// 纯函数式的文本清理与统计服务：不读写文件、不联网、不依赖 UI。
/// 清理步骤固定按以下顺序执行：统一换行 → 去 Markdown → 合并硬折行 → 压缩空白 → 标点归一化 → 去首尾空白。
/// 统一换行为 LF 是始终执行的基础步骤。
/// </summary>
public static class TextCleanupService
{
    /// <summary>输入文本的最大长度（UTF-16 码元数），约 2 MiB，用于避免同步清理阻塞 UI。</summary>
    public const int MaxInputLength = 2 * 1024 * 1024;

    /// <summary>清理文本。null 或空串返回 Empty 状态；超过 <see cref="MaxInputLength"/> 返回 InputTooLong，绝不抛出异常。</summary>
    public static TextCleanupResult Clean(string? input, TextCleanupOptions? options = null)
    {
        if (string.IsNullOrEmpty(input))
        {
            return TextCleanupResult.EmptyInput();
        }

        if (input.Length > MaxInputLength)
        {
            return TextCleanupResult.TooLong(string.Format(
                CultureInfo.CurrentCulture,
                "输入超过上限：最多支持 {0:N0} 个字符，当前 {1:N0} 个字符。请缩短文本后再清理。",
                MaxInputLength,
                input.Length));
        }

        var current = options ?? TextCleanupOptions.CreateDefault();
        var text = NormalizeLineEndings(input);

        if (current.StripMarkdown)
        {
            text = StripMarkdown(text);
        }

        if (current.MergeHardLineBreaks)
        {
            text = MergeHardLineBreaks(text);
        }

        if (current.CollapseWhitespace)
        {
            text = CollapseWhitespace(text);
        }

        if (current.NormalizePunctuation)
        {
            text = NormalizePunctuation(text);
        }

        if (current.TrimWhitespace)
        {
            text = text.Trim();
        }

        return TextCleanupResult.Success(text, CountStatistics(text));
    }

    /// <summary>统计一段文本（不做任何清理）。null 视为空文本。</summary>
    public static TextStatistics CountStatistics(string? input)
    {
        var text = input ?? string.Empty;
        if (text.Length == 0)
        {
            return TextStatistics.Empty;
        }

        var characters = 0;
        var nonWhitespace = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            characters++;
            if (!Rune.IsWhiteSpace(rune))
            {
                nonWhitespace++;
            }
        }

        return new TextStatistics(
            characters,
            nonWhitespace,
            CountWords(text),
            CountLines(text),
            Encoding.UTF8.GetByteCount(text));
    }

    /// <summary>把 CRLF、CR 统一成 LF（\\n）。null 返回空串。</summary>
    public static string NormalizeLineEndings(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        if (input.IndexOf('\r') < 0)
        {
            return input;
        }

        return input.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    /// <summary>
    /// 合并 PDF 硬折行。段落内单独的换行合为一行：两侧都是 ASCII 边界时补一个空格，
    /// 中文/中文标点/引号等边界直接相连；英文行尾连字符（前一个字符是 ASCII 字母、下一行以 ASCII 字母或数字开头）去掉并直接拼接。
    /// 一个或多个空行作为段落分隔，统一保留为一个空行；段首、段尾的空行不保留。
    /// </summary>
    public static string MergeHardLineBreaks(string? input)
    {
        var text = NormalizeLineEndings(input);
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var lines = text.Split('\n');
        var paragraphs = new List<List<string>>();
        var current = new List<string>();

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                if (current.Count > 0)
                {
                    paragraphs.Add(current);
                    current = new List<string>();
                }

                continue;
            }

            current.Add(line);
        }

        if (current.Count > 0)
        {
            paragraphs.Add(current);
        }

        if (paragraphs.Count == 0)
        {
            return string.Empty;
        }

        var output = new StringBuilder(text.Length);
        for (var p = 0; p < paragraphs.Count; p++)
        {
            if (p > 0)
            {
                output.Append("\n\n");
            }

            var paragraph = paragraphs[p];
            output.Append(paragraph[0]);
            for (var i = 1; i < paragraph.Count; i++)
            {
                var previous = paragraph[i - 1];
                var next = paragraph[i];

                if (CanJoinByHyphen(previous, next))
                {
                    if (output.Length > 0 && output[output.Length - 1] == '-')
                    {
                        output.Length--;
                    }

                    output.Append(next);
                    continue;
                }

                var left = GetLastRune(previous);
                var right = Rune.GetRuneAt(next, 0);
                if (NeedsSpaceBetween(left, right))
                {
                    output.Append(' ');
                }

                output.Append(next);
            }
        }

        return output.ToString();
    }

    /// <summary>压缩连续横向空白：空格、制表符及 Unicode 空格类字符合并成一个半角空格；换行保持原样。</summary>
    public static string CollapseWhitespace(string? input)
    {
        var text = NormalizeLineEndings(input);
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var output = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var c in text)
        {
            if (c == '\n')
            {
                output.Append('\n');
                pendingSpace = false;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (!pendingSpace)
                {
                    pendingSpace = true;
                }
            }
            else
            {
                if (pendingSpace)
                {
                    output.Append(' ');
                    pendingSpace = false;
                }

                output.Append(c);
            }
        }

        // 结尾的横向空白保留为一个空格，交由“去首尾空白”决定是否删除。
        if (pendingSpace)
        {
            output.Append(' ');
        }

        return output.ToString();
    }

    /// <summary>
    /// 按全文 CJK 字母与拉丁字母的占比自动切换全/半角标点。CJK 多则把常用半角标点转成全角；
    /// 拉丁字母多则把常用全角标点转成半角；两边数量相等或都没有字母时原样返回。
    /// 行内代码、网址、邮箱、带盘符的路径里的标点不改；数字之间的千分位逗号、小数点、时间冒号不改。
    /// 只转换标点字符本身，不增删空格。
    /// </summary>
    public static string NormalizePunctuation(string? input)
    {
        var text = NormalizeLineEndings(input);
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var protectedMask = BuildProtectedMask(text);
        var dominance = GetPunctuationDominance(text, protectedMask);
        if (dominance == PunctuationDominance.None)
        {
            return text;
        }

        var output = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (protectedMask[i])
            {
                output.Append(c);
                continue;
            }

            output.Append(dominance == PunctuationDominance.Cjk
                ? ToCjkPunctuation(text, i, c)
                : ToLatinPunctuation(c));
        }

        return output.ToString();
    }

    /// <summary>
    /// 去掉常用 Markdown / HTML 标记并保留正文。支持：ATX 标题、Setext 下划线、强调（粗体/斜体/删除线）、
    /// 行内代码、围栏代码块（去掉围栏、保留代码内容）、链接与图片（保留文字）、引用块、有序/无序/任务列表、
    /// 分隔线、链接引用定义、自动链接、HTML 注释与常用 HTML 标签。
    /// 未闭合或不成对的标记按普通文本保留。
    /// </summary>
    public static string StripMarkdown(string? input)
    {
        var text = NormalizeLineEndings(input);
        if (text.Length == 0)
        {
            return string.Empty;
        }

        // HTML 注释是块级内容，先在整个文档上移除（包括跨行注释）。
        text = HtmlCommentRegex.Replace(text, string.Empty);
        text = DoctypeRegex.Replace(text, string.Empty);

        var store = new PlaceholderStore(text);
        var lines = text.Split('\n');
        var processed = new List<MarkdownLine>(lines.Length);
        var inFence = false;
        var fenceChar = Backtick;
        var fenceLength = 0;

        foreach (var rawLine in lines)
        {
            if (inFence)
            {
                if (IsClosingFence(rawLine, fenceChar, fenceLength))
                {
                    inFence = false;
                }
                else
                {
                    processed.Add(new MarkdownLine(rawLine, true));
                }

                continue;
            }

            if (TryOpenFence(rawLine, out var openChar, out var openLength))
            {
                inFence = true;
                fenceChar = openChar;
                fenceLength = openLength;
                continue;
            }

            processed.Add(new MarkdownLine(StripBlockSyntax(rawLine), false));
        }

        var inlineLines = new List<string>(processed.Count);
        var index = 0;
        while (index < processed.Count)
        {
            var line = processed[index];
            if (line.IsCode)
            {
                inlineLines.Add(line.Text);
                index++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(line.Text))
            {
                inlineLines.Add(line.Text);
                index++;
                continue;
            }

            var paragraph = new List<string>();
            while (index < processed.Count && !processed[index].IsCode && !string.IsNullOrWhiteSpace(processed[index].Text))
            {
                paragraph.Add(processed[index].Text);
                index++;
            }

            inlineLines.Add(StripInlineMarkdown(string.Join("\n", paragraph), store));
        }

        return store.Restore(string.Join("\n", inlineLines));
    }

    // ---------------------------------------------------------------------
    // 统计
    // ---------------------------------------------------------------------

    private static int CountLines(string text)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        var breaks = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\r')
            {
                breaks++;
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
            }
            else if (c == '\n')
            {
                breaks++;
            }
        }

        var last = text[text.Length - 1];
        var endsWithBreak = last == '\n' || last == '\r';
        return breaks + (endsWithBreak ? 0 : 1);
    }

    private static int CountWords(string text)
    {
        var words = 0;
        var i = 0;
        while (i < text.Length)
        {
            var rune = Rune.GetRuneAt(text, i);
            var step = rune.Utf16SequenceLength;

            if (IsHan(rune))
            {
                words++;
                i += step;
                continue;
            }

            if (!IsWordRune(rune))
            {
                i += step;
                continue;
            }

            words++;
            i += step;
            var lastWasDigit = Rune.IsDigit(rune);

            while (i < text.Length)
            {
                var next = Rune.GetRuneAt(text, i);
                var nextStep = next.Utf16SequenceLength;

                if (IsHan(next))
                {
                    break;
                }

                if (IsWordRune(next))
                {
                    i += nextStep;
                    lastWasDigit = Rune.IsDigit(next);
                    continue;
                }

                if (IsConnector(next))
                {
                    var after = i + nextStep;
                    if (after < text.Length)
                    {
                        var following = Rune.GetRuneAt(text, after);
                        if (!IsHan(following) && IsWordRune(following))
                        {
                            i = after;
                            lastWasDigit = false;
                            continue;
                        }
                    }

                    break;
                }

                if (lastWasDigit && (next.Value == '.' || next.Value == ',' || next.Value == ':'))
                {
                    var after = i + nextStep;
                    if (after < text.Length && Rune.IsDigit(Rune.GetRuneAt(text, after)))
                    {
                        i = after;
                        continue;
                    }
                }

                break;
            }
        }

        return words;
    }

    private static bool IsWordRune(Rune rune) =>
        Rune.IsLetter(rune) || Rune.IsDigit(rune) || IsMark(rune);

    private static bool IsMark(Rune rune)
    {
        var category = Rune.GetUnicodeCategory(rune);
        return category is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark;
    }

    private static bool IsConnector(Rune rune) =>
        rune.Value is '\'' or '\u2019' or '-' or '\u2011';

    private static bool IsHan(Rune rune)
    {
        var v = rune.Value;
        return (v >= 0x4E00 && v <= 0x9FFF)
            || (v >= 0x3400 && v <= 0x4DBF)
            || (v >= 0xF900 && v <= 0xFAFF)
            || (v >= 0x20000 && v <= 0x2A6DF)
            || (v >= 0x2A700 && v <= 0x2B73F)
            || (v >= 0x2B740 && v <= 0x2B81F)
            || (v >= 0x2B820 && v <= 0x2CEAF)
            || (v >= 0x2CEB0 && v <= 0x2EBEF)
            || (v >= 0x2F800 && v <= 0x2FA1F)
            || (v >= 0x30000 && v <= 0x3134F);
    }

    private static bool IsCjkLetter(Rune rune)
    {
        if (IsHan(rune))
        {
            return true;
        }

        var v = rune.Value;
        return (v >= 0x3040 && v <= 0x30FF)      // 平假名 / 片假名
            || (v >= 0x31F0 && v <= 0x31FF)
            || (v >= 0xAC00 && v <= 0xD7AF)      // 韩文音节
            || (v >= 0x1100 && v <= 0x11FF)
            || (v >= 0x3100 && v <= 0x312F)      // 注音
            || (v >= 0x31A0 && v <= 0x31BF);
    }

    private static bool IsLatinLetter(Rune rune)
    {
        var v = rune.Value;
        if ((v >= 'A' && v <= 'Z') || (v >= 'a' && v <= 'z'))
        {
            return true;
        }

        if (!Rune.IsLetter(rune))
        {
            return false;
        }

        return (v >= 0x00C0 && v <= 0x00D6)
            || (v >= 0x00D8 && v <= 0x00F6)
            || (v >= 0x00F8 && v <= 0x02AF)
            || (v >= 0x1E00 && v <= 0x1EFF)
            || (v >= 0x2C60 && v <= 0x2C7F)
            || (v >= 0xA720 && v <= 0xA7FF)
            || (v >= 0xFF21 && v <= 0xFF3A)
            || (v >= 0xFF41 && v <= 0xFF5A);
    }

    // ---------------------------------------------------------------------
    // 硬折行辅助
    // ---------------------------------------------------------------------

    private static bool CanJoinByHyphen(string previous, string next)
    {
        if (previous.Length < 2 || next.Length == 0 || previous[previous.Length - 1] != '-')
        {
            return false;
        }

        var before = previous[previous.Length - 2];
        var after = next[0];
        return IsAsciiLetter(before) && (IsAsciiLetter(after) || IsAsciiDigit(after));
    }

    private static Rune GetLastRune(string text)
    {
        var last = default(Rune);
        foreach (var rune in text.EnumerateRunes())
        {
            last = rune;
        }

        return last;
    }

    private static bool NeedsSpaceBetween(Rune left, Rune right)
    {
        if (IsCjkBoundary(left) || IsCjkBoundary(right))
        {
            return false;
        }

        if (IsOpeningPunctuation(left) || IsClosingPunctuation(right))
        {
            return false;
        }

        return true;
    }

    private static bool IsCjkBoundary(Rune rune)
    {
        if (IsHan(rune))
        {
            return true;
        }

        var v = rune.Value;
        return (v >= 0x2E80 && v <= 0x2FFF)
            || (v >= 0x3000 && v <= 0x303F)
            || (v >= 0x3040 && v <= 0x30FF)
            || (v >= 0x3100 && v <= 0x312F)
            || (v >= 0x31A0 && v <= 0x31FF)
            || (v >= 0x3200 && v <= 0x33FF)
            || (v >= 0xF900 && v <= 0xFAFF)
            || (v >= 0xFE30 && v <= 0xFE4F)
            || (v >= 0xFF00 && v <= 0xFFEF);
    }

    private static bool IsOpeningPunctuation(Rune rune)
    {
        if (rune.Value > 0xFFFF)
        {
            return false;
        }

        var c = (char)rune.Value;
        return c is '(' or '[' or '{' or '（' or '【' or '《' or '〈' or '「' or '『' or '“' or '‘' or '［';
    }

    private static bool IsClosingPunctuation(Rune rune)
    {
        if (rune.Value > 0xFFFF)
        {
            return false;
        }

        var c = (char)rune.Value;
        return c is ')' or ']' or '}' or ',' or '.' or ';' or ':' or '!' or '?'
            or '，' or '。' or '、' or '；' or '：' or '！' or '？'
            or '）' or '】' or '》' or '〉' or '」' or '』' or '”' or '’' or '…';
    }

    // ---------------------------------------------------------------------
    // 标点归一化辅助
    // ---------------------------------------------------------------------

    private enum PunctuationDominance
    {
        None,
        Cjk,
        Latin
    }

    private static PunctuationDominance GetPunctuationDominance(string text, bool[] protectedMask)
    {
        var cjk = 0;
        var latin = 0;
        for (var i = 0; i < text.Length;)
        {
            var rune = Rune.GetRuneAt(text, i);
            var step = rune.Utf16SequenceLength;
            if (!protectedMask[i])
            {
                if (IsCjkLetter(rune))
                {
                    cjk++;
                }
                else if (IsLatinLetter(rune))
                {
                    latin++;
                }
            }

            i += step;
        }

        if (cjk > latin)
        {
            return PunctuationDominance.Cjk;
        }

        if (latin > cjk)
        {
            return PunctuationDominance.Latin;
        }

        return PunctuationDominance.None;
    }

    private static bool[] BuildProtectedMask(string text)
    {
        var mask = new bool[text.Length];

        // 行内代码（反引号围起来的内容）不参与标点转换。
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] != Backtick)
            {
                i++;
                continue;
            }

            var run = 1;
            while (i + run < text.Length && text[i + run] == Backtick)
            {
                run++;
            }

            var search = i + run;
            var close = -1;
            while (search < text.Length)
            {
                if (text[search] != Backtick)
                {
                    search++;
                    continue;
                }

                var matching = 1;
                while (search + matching < text.Length && text[search + matching] == Backtick)
                {
                    matching++;
                }

                if (matching == run)
                {
                    close = search;
                    break;
                }

                search += matching;
            }

            if (close < 0)
            {
                i += run;
                continue;
            }

            var end = close + run;
            for (var k = i; k < end; k++)
            {
                mask[k] = true;
            }

            i = end;
        }

        // 空白分隔的网址 / 邮箱 / 路径 token 整体保护。
        i = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
                continue;
            }

            var start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            if (IsProtectedToken(text.AsSpan(start, i - start)))
            {
                // 只保护 token 里的 URL / 邮箱本体：去掉粘在末尾的标点与非 ASCII 文本，
                // 例如 someone@example.com，谢谢。 里的逗号、句号仍要参与标点归一化。
                var protectedEnd = i;
                while (protectedEnd > start)
                {
                    var tail = text[protectedEnd - 1];
                    if (tail > 0x7F || IsTrimmableTokenPunctuation(tail))
                    {
                        protectedEnd--;
                    }
                    else
                    {
                        break;
                    }
                }

                for (var k = start; k < protectedEnd; k++)
                {
                    mask[k] = true;
                }
            }
        }

        return mask;
    }

    private static bool IsProtectedToken(ReadOnlySpan<char> token)
    {
        if (token.Length == 0)
        {
            return false;
        }

        if (token.IndexOf("://", StringComparison.Ordinal) >= 0)
        {
            return true;
        }

        if (token.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (token.IndexOf('@') >= 0 && token.IndexOf('.') >= 0)
        {
            return true;
        }

        if (token.Length >= 3 && IsAsciiLetter(token[0]) && token[1] == ':' && (token[2] == '\\' || token[2] == '/'))
        {
            return true;
        }

        if (token.Length >= 2 && token[0] == '\\' && token[1] == '\\')
        {
            return true;
        }

        if (token.Length > 1 && (token[0] == '/' || (token[0] == '.' && (token[1] == '/' || (token.Length > 2 && token[1] == '.' && token[2] == '/')))))
        {
            return true;
        }

        return false;
    }

    private static bool IsTrimmableTokenPunctuation(char c) =>
        c is '.' or ',' or ';' or ':' or '!' or '?' or ')' or ']' or '}' or '"' or '\'' or '>';

    private static char ToCjkPunctuation(string text, int index, char c)
    {
        switch (c)
        {
            case ',':
                return IsBetweenAsciiDigits(text, index) ? c : '，';
            case '.':
                return CanConvertPeriod(text, index) ? '。' : c;
            case ':':
                if (IsBetweenAsciiDigits(text, index))
                {
                    return c;
                }

                if ((index > 0 && text[index - 1] == ':') || (index + 1 < text.Length && text[index + 1] == ':'))
                {
                    return c;
                }

                return '：';
            case ';':
                return '；';
            case '!':
                return index + 1 < text.Length && text[index + 1] == '=' ? c : '！';
            case '?':
                if (index + 1 < text.Length)
                {
                    var next = text[index + 1];
                    if (next == '.' || next == '=' || next == '[' || next == '?')
                    {
                        return c;
                    }
                }

                return '？';
            case '(':
                return '（';
            case ')':
                return '）';
            default:
                return c;
        }
    }

    private static bool CanConvertPeriod(string text, int index)
    {
        var next = index + 1 < text.Length ? text[index + 1] : '\0';
        var previous = index > 0 ? text[index - 1] : '\0';

        if (IsAsciiDigit(next))
        {
            return false; // 小数点或版本号内部
        }

        if (previous == '.' || next == '.')
        {
            return false; // 省略号
        }

        if (IsAsciiLetterOrDigit(previous) && IsAsciiLetterOrDigit(next))
        {
            return false; // 缩写、域名、文件名
        }

        // U.S.、e.g.、readme.md. 这类“X.Y.”式缩写/文件名：词尾句点也保留。
        if (index >= 3 && IsAsciiLetter(previous) && text[index - 2] == '.' && IsAsciiLetter(text[index - 3]))
        {
            return false;
        }

        if (IsAsciiLetter(next) && !IsAsciiLetterOrDigit(previous))
        {
            return false; // .NET 等以点开头的名称
        }

        return true;
    }

    private static char ToLatinPunctuation(char c) => c switch
    {
        '，' => ',',
        '。' => '.',
        '！' => '!',
        '？' => '?',
        '；' => ';',
        '：' => ':',
        '（' => '(',
        '）' => ')',
        '【' => '[',
        '】' => ']',
        '、' => ',',
        '“' or '”' => '"',
        '‘' or '’' => '\'',
        _ => c
    };

    private static bool IsBetweenAsciiDigits(string text, int index) =>
        index > 0
        && index + 1 < text.Length
        && IsAsciiDigit(text[index - 1])
        && IsAsciiDigit(text[index + 1]);

    // ---------------------------------------------------------------------
    // Markdown：块级
    // ---------------------------------------------------------------------

    private const char Backtick = (char)96;

    private readonly struct MarkdownLine
    {
        public MarkdownLine(string text, bool isCode)
        {
            Text = text;
            IsCode = isCode;
        }

        public string Text { get; }

        public bool IsCode { get; }
    }

    private static string StripBlockSyntax(string line)
    {
        if (line.Length == 0)
        {
            return line;
        }

        var s = StripBlockQuotePrefixes(line);
        if (s.Length == 0)
        {
            return s;
        }

        if (IsSetextUnderline(s) || IsHorizontalRule(s))
        {
            return string.Empty;
        }

        var heading = TryStripAtxHeading(s);
        if (heading is not null)
        {
            return heading;
        }

        var listItem = TryStripListMarker(s);
        if (listItem is not null)
        {
            return listItem;
        }

        if (IsLinkReferenceDefinition(s))
        {
            return string.Empty;
        }

        return s;
    }

    private static string StripBlockQuotePrefixes(string line)
    {
        var s = line;
        while (true)
        {
            var i = 0;
            while (i < s.Length && i < 3 && s[i] == ' ')
            {
                i++;
            }

            if (i >= s.Length || s[i] != '>')
            {
                return s;
            }

            i++;
            if (i < s.Length && (s[i] == ' ' || s[i] == '\t'))
            {
                i++;
            }

            s = s.Substring(i);
        }
    }

    private static bool IsSetextUnderline(string s)
    {
        var i = 0;
        while (i < s.Length && i < 3 && s[i] == ' ')
        {
            i++;
        }

        if (i >= s.Length || (s[i] != '=' && s[i] != '-'))
        {
            return false;
        }

        var marker = s[i];
        var start = i;
        while (i < s.Length && s[i] == marker)
        {
            i++;
        }

        if (i == start)
        {
            return false;
        }

        while (i < s.Length)
        {
            if (s[i] != ' ' && s[i] != '\t')
            {
                return false;
            }

            i++;
        }

        return true;
    }

    private static bool IsHorizontalRule(string s)
    {
        var i = 0;
        while (i < s.Length && i < 3 && s[i] == ' ')
        {
            i++;
        }

        char marker = '\0';
        var count = 0;
        for (; i < s.Length; i++)
        {
            var c = s[i];
            if (c == ' ' || c == '\t')
            {
                continue;
            }

            if (marker == '\0')
            {
                if (c != '-' && c != '*' && c != '_')
                {
                    return false;
                }

                marker = c;
            }
            else if (c != marker)
            {
                return false;
            }

            count++;
        }

        return count >= 3;
    }

    private static string? TryStripAtxHeading(string s)
    {
        var i = 0;
        while (i < s.Length && i < 3 && s[i] == ' ')
        {
            i++;
        }

        var start = i;
        while (i < s.Length && s[i] == '#')
        {
            i++;
        }

        var hashes = i - start;
        if (hashes < 1 || hashes > 6)
        {
            return null;
        }

        if (i < s.Length && s[i] != ' ' && s[i] != '\t')
        {
            return null;
        }

        var content = s.Substring(i).Trim();
        if (content.Length == 0)
        {
            return string.Empty;
        }

        var end = content.Length;
        while (end > 0 && content[end - 1] == '#')
        {
            end--;
        }

        if (end < content.Length && (end == 0 || content[end - 1] == ' ' || content[end - 1] == '\t'))
        {
            content = content.Substring(0, end).TrimEnd();
        }

        return content;
    }

    private static string? TryStripListMarker(string s)
    {
        var i = 0;
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t'))
        {
            i++;
        }

        if (i >= s.Length)
        {
            return null;
        }

        var contentStart = -1;
        var c = s[i];
        if (c == '-' || c == '+' || c == '*')
        {
            if (i + 1 == s.Length)
            {
                return string.Empty;
            }

            if (s[i + 1] == ' ' || s[i + 1] == '\t')
            {
                contentStart = i + 2;
            }
        }
        else if (IsAsciiDigit(c))
        {
            var j = i;
            while (j < s.Length && IsAsciiDigit(s[j]) && j - i < 9)
            {
                j++;
            }

            if (j < s.Length && (s[j] == '.' || s[j] == ')') && j + 1 < s.Length && (s[j + 1] == ' ' || s[j + 1] == '\t'))
            {
                contentStart = j + 2;
            }
        }

        if (contentStart < 0)
        {
            return null;
        }

        while (contentStart < s.Length && (s[contentStart] == ' ' || s[contentStart] == '\t'))
        {
            contentStart++;
        }

        var content = s.Substring(contentStart);
        if (content.Length >= 3
            && content[0] == '['
            && content[2] == ']'
            && (content[1] == ' ' || content[1] == 'x' || content[1] == 'X'))
        {
            var rest = content.Substring(3);
            if (rest.Length > 0 && (rest[0] == ' ' || rest[0] == '\t'))
            {
                rest = rest.TrimStart();
            }

            content = rest;
        }

        return content;
    }

    private static bool IsLinkReferenceDefinition(string s)
    {
        var i = 0;
        while (i < s.Length && i < 3 && s[i] == ' ')
        {
            i++;
        }

        if (i >= s.Length || s[i] != '[')
        {
            return false;
        }

        var close = s.IndexOf(']', i + 1);
        if (close < 0 || close == i + 1 || close + 1 >= s.Length || s[close + 1] != ':')
        {
            return false;
        }

        var j = close + 2;
        while (j < s.Length && (s[j] == ' ' || s[j] == '\t'))
        {
            j++;
        }

        return j < s.Length && s[j] != ' ' && s[j] != '\t';
    }

    private static bool TryOpenFence(string line, out char fenceChar, out int length)
    {
        fenceChar = '\0';
        length = 0;
        var i = 0;
        while (i < line.Length && i < 3 && line[i] == ' ')
        {
            i++;
        }

        if (i >= line.Length)
        {
            return false;
        }

        var c = line[i];
        if (c != Backtick && c != '~')
        {
            return false;
        }

        var run = 0;
        while (i + run < line.Length && line[i + run] == c)
        {
            run++;
        }

        if (run < 3)
        {
            return false;
        }

        if (c == Backtick && line.IndexOf(Backtick, i + run) >= 0)
        {
            return false; // 反引号围栏的 info string 不允许再出现反引号
        }

        fenceChar = c;
        length = run;
        return true;
    }

    private static bool IsClosingFence(string line, char fenceChar, int minLength)
    {
        var i = 0;
        while (i < line.Length && i < 3 && line[i] == ' ')
        {
            i++;
        }

        var start = i;
        while (i < line.Length && line[i] == fenceChar)
        {
            i++;
        }

        if (i - start < minLength)
        {
            return false;
        }

        while (i < line.Length)
        {
            if (line[i] != ' ' && line[i] != '\t')
            {
                return false;
            }

            i++;
        }

        return true;
    }

    // ---------------------------------------------------------------------
    // Markdown：行内
    // ---------------------------------------------------------------------

    private static string StripInlineMarkdown(string text, PlaceholderStore store)
    {
        var s = ExtractInlineCodeSpans(text, store);
        s = ProtectBackslashEscapes(s, store);
        s = StripLinksAndImages(s, store);
        s = AutolinkRegex.Replace(s, AutolinkEvaluator);
        s = BreakTagRegex.Replace(s, "\n");
        s = HtmlTagRegex.Replace(s, string.Empty);
        s = StripEmphasis(s);
        return WebUtility.HtmlDecode(s);
    }

    private static string ExtractInlineCodeSpans(string text, PlaceholderStore store)
    {
        var output = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] != Backtick)
            {
                output.Append(text[i]);
                i++;
                continue;
            }

            var run = 1;
            while (i + run < text.Length && text[i + run] == Backtick)
            {
                run++;
            }

            var search = i + run;
            var close = -1;
            while (search < text.Length)
            {
                if (text[search] != Backtick)
                {
                    search++;
                    continue;
                }

                var matching = 1;
                while (search + matching < text.Length && text[search + matching] == Backtick)
                {
                    matching++;
                }

                if (matching == run)
                {
                    close = search;
                    break;
                }

                search += matching;
            }

            if (close < 0)
            {
                output.Append(text, i, run);
                i += run;
                continue;
            }

            var content = text.Substring(i + run, close - i - run).Replace("\n", " ", StringComparison.Ordinal);
            if (content.Length >= 2 && content[0] == ' ' && content[content.Length - 1] == ' ' && !IsAllSpaces(content))
            {
                content = content.Substring(1, content.Length - 2);
            }

            output.Append(store.Add(content));
            i = close + run;
        }

        return output.ToString();
    }

    private static bool IsAllSpaces(string text)
    {
        foreach (var c in text)
        {
            if (c != ' ')
            {
                return false;
            }
        }

        return true;
    }

    private static string ProtectBackslashEscapes(string text, PlaceholderStore store)
    {
        var output = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                var next = text[i + 1];
                if (next == '\n')
                {
                    i += 2;
                    continue;
                }

                if (IsAsciiPunctuation(next))
                {
                    output.Append(store.Add(next.ToString()));
                    i += 2;
                    continue;
                }
            }

            output.Append(text[i]);
            i++;
        }

        return output.ToString();
    }

    private static string StripLinksAndImages(string text, PlaceholderStore store)
    {
        if (text.IndexOf('[') < 0)
        {
            return text;
        }

        var output = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            var isImage = text[i] == '!' && i + 1 < text.Length && text[i + 1] == '[';
            if (text[i] == '[' || isImage)
            {
                var open = isImage ? i + 1 : i;
                var close = FindMatchingBracket(text, open);
                if (close > open)
                {
                    var after = close + 1;
                    var replaced = false;

                    if (after < text.Length && text[after] == '(')
                    {
                        var parenClose = FindLinkDestinationEnd(text, after);
                        if (parenClose > after)
                        {
                            var label = text.Substring(open + 1, close - open - 1);
                            output.Append(StripLinksAndImages(label, store));
                            i = parenClose + 1;
                            replaced = true;
                        }
                    }
                    else if (after < text.Length && text[after] == '[')
                    {
                        var referenceClose = FindMatchingBracket(text, after);
                        if (referenceClose > after)
                        {
                            var label = text.Substring(open + 1, close - open - 1);
                            output.Append(StripLinksAndImages(label, store));
                            i = referenceClose + 1;
                            replaced = true;
                        }
                    }

                    if (replaced)
                    {
                        continue;
                    }
                }
            }

            output.Append(text[i]);
            i++;
        }

        return output.ToString();
    }

    private static int FindMatchingBracket(string text, int openIndex)
    {
        var depth = 0;
        for (var i = openIndex; i < text.Length; i++)
        {
            if (text[i] == '[')
            {
                depth++;
            }
            else if (text[i] == ']')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static int FindLinkDestinationEnd(string text, int openParenIndex)
    {
        var depth = 0;
        var inAngle = false;
        var inQuote = false;
        for (var i = openParenIndex; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuote)
            {
                if (c == '"')
                {
                    inQuote = false;
                }

                continue;
            }

            if (inAngle)
            {
                if (c == '>')
                {
                    inAngle = false;
                }

                continue;
            }

            if (c == '"')
            {
                inQuote = true;
            }
            else if (c == '<')
            {
                inAngle = true;
            }
            else if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static string AutolinkEvaluator(Match match)
    {
        if (match.Groups[1].Success)
        {
            var value = match.Groups[1].Value;
            if (value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            {
                return value.Substring(7);
            }

            return value;
        }

        return match.Groups[2].Value;
    }

    private static string StripEmphasis(string text)
    {
        var s = ReplaceDelimited(text, TripleStarEmphasisRegex, false);
        s = ReplaceDelimited(s, TripleUnderscoreEmphasisRegex, true);
        s = ReplaceDelimited(s, StrongStarEmphasisRegex, false);
        s = ReplaceDelimited(s, StrongUnderscoreEmphasisRegex, true);
        s = ReplaceDelimited(s, ItalicStarEmphasisRegex, false);
        s = ReplaceDelimited(s, ItalicUnderscoreEmphasisRegex, true);
        s = ReplaceDelimited(s, StrikethroughRegex, false);
        return s;
    }

    private static string ReplaceDelimited(string text, Regex regex, bool requiresWordBoundary)
    {
        var match = regex.Match(text);
        if (!match.Success)
        {
            return text;
        }

        StringBuilder? builder = null;
        var last = 0;
        var searchStart = 0;

        while (match.Success)
        {
            var valid = true;
            if (requiresWordBoundary)
            {
                valid = (match.Index == 0 || !IsAsciiWordChar(text[match.Index - 1]))
                    && (match.Index + match.Length >= text.Length || !IsAsciiWordChar(text[match.Index + match.Length]));
            }

            if (valid)
            {
                builder ??= new StringBuilder(text.Length);
                builder.Append(text, last, match.Index - last);
                builder.Append(match.Groups["c"].Value);
                last = match.Index + match.Length;
                searchStart = last;
            }
            else
            {
                searchStart = match.Index + 1;
            }

            match = regex.Match(text, searchStart);
        }

        if (builder is null)
        {
            return text;
        }

        builder.Append(text, last, text.Length - last);
        return builder.ToString();
    }

    // ---------------------------------------------------------------------
    // 字符分类
    // ---------------------------------------------------------------------

    private static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';

    private static bool IsAsciiLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private static bool IsAsciiLetterOrDigit(char c) => IsAsciiLetter(c) || IsAsciiDigit(c);

    private static bool IsAsciiWordChar(char c) => IsAsciiLetterOrDigit(c) || c == '_';

    private static bool IsAsciiPunctuation(char c) =>
        (c >= '!' && c <= '/') || (c >= ':' && c <= '@') || (c >= '[' && c <= (char)96) || (c >= '{' && c <= '~');

    // ---------------------------------------------------------------------
    // 正则与占位符
    // ---------------------------------------------------------------------

    private const RegexOptions InlineRegexOptions =
        RegexOptions.NonBacktracking | RegexOptions.Singleline | RegexOptions.CultureInvariant;

    private static readonly TimeSpan InlineRegexTimeout = TimeSpan.FromSeconds(5);

    private static readonly Regex HtmlCommentRegex = new(
        @"<!--.*?-->",
        RegexOptions.NonBacktracking | RegexOptions.Singleline | RegexOptions.CultureInvariant,
        InlineRegexTimeout);

    private static readonly Regex DoctypeRegex = new(
        @"<!DOCTYPE[^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking | RegexOptions.CultureInvariant,
        InlineRegexTimeout);

    private const string HtmlTagNames =
        "a|abbr|address|article|aside|audio|b|bdi|bdo|blockquote|body|br|button|caption|cite|code|col|colgroup|data|dd|del|details|dfn|div|dl|dt|em|fieldset|figcaption|figure|footer|form|h1|h2|h3|h4|h5|h6|head|header|hr|html|i|iframe|img|input|ins|kbd|label|legend|li|link|main|mark|meta|nav|noscript|ol|optgroup|option|output|p|picture|pre|progress|q|rp|rt|ruby|s|samp|script|section|select|small|source|span|strong|style|sub|summary|sup|table|tbody|td|template|textarea|tfoot|th|thead|time|title|tr|track|u|ul|var|video|wbr";

    private static readonly Regex HtmlTagRegex = new(
        @"</?(?:" + HtmlTagNames + @")\b(?:\s[^<>]*)?/?>",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking | RegexOptions.CultureInvariant,
        InlineRegexTimeout);

    private static readonly Regex BreakTagRegex = new(
        @"<br\s*/?>",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking | RegexOptions.CultureInvariant,
        InlineRegexTimeout);

    private static readonly Regex AutolinkRegex = new(
        @"<(https?://[^\s<>]+|mailto:[^\s<>]+)>|<([A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,})>",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking | RegexOptions.CultureInvariant,
        InlineRegexTimeout);

    private static readonly Regex TripleStarEmphasisRegex = new(
        @"\*\*\*(?<c>[^\s*](?:.*?[^\s*])?)\*\*\*",
        InlineRegexOptions,
        InlineRegexTimeout);

    private static readonly Regex TripleUnderscoreEmphasisRegex = new(
        @"___(?<c>[^\s_](?:.*?[^\s_])?)___",
        InlineRegexOptions,
        InlineRegexTimeout);

    private static readonly Regex StrongStarEmphasisRegex = new(
        @"\*\*(?<c>[^\s*](?:.*?[^\s*])?)\*\*",
        InlineRegexOptions,
        InlineRegexTimeout);

    private static readonly Regex StrongUnderscoreEmphasisRegex = new(
        @"__(?<c>[^\s_](?:.*?[^\s_])?)__",
        InlineRegexOptions,
        InlineRegexTimeout);

    private static readonly Regex ItalicStarEmphasisRegex = new(
        @"\*(?<c>[^\s*](?:.*?[^\s*])?)\*",
        InlineRegexOptions,
        InlineRegexTimeout);

    private static readonly Regex ItalicUnderscoreEmphasisRegex = new(
        @"_(?<c>[^\s_](?:.*?[^\s_])?)_",
        InlineRegexOptions,
        InlineRegexTimeout);

    private static readonly Regex StrikethroughRegex = new(
        @"~~(?<c>[^\s~](?:.*?[^\s~])?)~~",
        InlineRegexOptions,
        InlineRegexTimeout);

    private sealed class PlaceholderStore
    {
        private readonly string _marker;
        private readonly List<string> _items = new();

        public PlaceholderStore(string source)
        {
            var marker = string.Empty;
            for (var code = 0xE000; code <= 0xF8FF; code++)
            {
                if (source.IndexOf((char)code) < 0)
                {
                    marker = ((char)code).ToString();
                    break;
                }
            }

            if (marker.Length == 0)
            {
                marker = "\uE000\uE000";
                while (source.Contains(marker, StringComparison.Ordinal))
                {
                    marker += "\uE000";
                }
            }

            _marker = marker;
        }

        public string Add(string value)
        {
            _items.Add(value);
            return _marker + (_items.Count - 1).ToString(CultureInfo.InvariantCulture) + _marker;
        }

        public string Restore(string text)
        {
            for (var i = 0; i < _items.Count; i++)
            {
                text = text.Replace(
                    _marker + i.ToString(CultureInfo.InvariantCulture) + _marker,
                    _items[i],
                    StringComparison.Ordinal);
            }

            return text;
        }
    }
}
