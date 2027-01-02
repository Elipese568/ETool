#nullable enable

using System.Globalization;
using System.Text;

namespace EliTool.Core.Text;

/// <summary>标识符命名与大小写转换支持的目标风格。</summary>
public enum IdentifierCaseStyle
{
    /// <summary>camelCase：首个单词全小写，其后每个单词首字母大写、其余小写。</summary>
    Camel,

    /// <summary>PascalCase：每个单词首字母大写、其余小写。</summary>
    Pascal,

    /// <summary>snake_case：单词全小写，以下划线连接。</summary>
    Snake,

    /// <summary>kebab-case：单词全小写，以连字符连接。</summary>
    Kebab,

    /// <summary>CONSTANT_CASE：单词全大写，以下划线连接。</summary>
    Constant,

    /// <summary>ASCII 大写：只把 a–z 改成 A–Z，其它字符（含所有非 ASCII 字符）原样保留。</summary>
    AsciiUpper,

    /// <summary>ASCII 小写：只把 A–Z 改成 a–z，其它字符（含所有非 ASCII 字符）原样保留。</summary>
    AsciiLower,
}

/// <summary>一次按行命名转换的结果，包含输出文本与行数计数。</summary>
public sealed class IdentifierCaseResult
{
    /// <summary>本次使用的目标风格。</summary>
    public IdentifierCaseStyle Style { get; init; }

    /// <summary>转换后的文本，换行符统一为 LF。</summary>
    public string Output { get; init; } = string.Empty;

    /// <summary>行数（与输入行数相同；空文本为 0 行）。</summary>
    public int LineCount { get; init; }

    /// <summary>转换后与输入对应行不同的行数（空白行、纯符号行等未变化的行不计入）。</summary>
    public int ChangedLineCount { get; init; }

    /// <summary>输出是否以 LF 结尾（与输入是否以换行符结尾一致）。</summary>
    public bool HasTrailingNewline { get; init; }

    /// <summary>是否至少有一行发生了变化。</summary>
    public bool IsChanged => ChangedLineCount > 0;
}

/// <summary>
/// 标识符命名风格与 ASCII 大小写转换（纯函数、无 I/O、不依赖当前区域设置）。
/// </summary>
/// <remarks>
/// <para><b>逐行处理：</b>换行统一为 LF；每行去掉行首缩进（Unicode 空白）与行尾空白后，只转换中间那段“标识符”，
/// 行首缩进与行尾空白原样保留。整行只有空白，或中间没有任何字母/数字/组合标记时，该行原样返回。
/// 空文本是 0 行；末尾的一个换行符是行终止符，不会额外产生空行，输出末尾会原样补回 LF（与
/// <see cref="LineTransformService.SplitLines"/> 的语义一致）。</para>
/// <para><b>拆词：</b>词字符是 Unicode 字母、十进制数字与组合标记（Mn/Mc/Me）；其余字符（下划线、连字符、空格、
/// 标点、符号等，无论 ASCII 还是非 ASCII）都是分隔符，连续分隔符折叠为一个词边界，分隔符不会出现在结果中。
/// 词内边界：</para>
/// <list type="bullet">
/// <item>小写（或 Unicode 中无大小写之分的字母，如汉字）之后出现大写字母：<c>fooBar</c> → foo、Bar；<c>用户ID</c> → 用户、ID。</item>
/// <item>连续大写缩写之后紧跟一个小写字母：最后一个大写字母开始新词，<c>HTTPServer</c> → HTTP、Server；<c>XMLHttpRequest</c> → XML、Http、Request。</item>
/// <item>字母与数字的交界：<c>version2Beta</c> → version、2、Beta；<c>my-HTTP_v2</c> → my、HTTP、v、2。</item>
/// </list>
/// <para><b>大小写：</b>所有风格都只改变 ASCII 字母 A–Z / a–z 的大小写；非 ASCII 字母（如 é、Ü、中文）
/// 与其它非 ASCII 字符只按词字符/分隔符规则参与拆词，本身的大小写原样保留，不会被转成 ASCII，也不会被删除。
/// 例如 <c>Café_au_lait</c> → snake_case <c>café_au_lait</c>、CONSTANT_CASE <c>CAFé_AU_LAIT</c>。
/// 因此非 ASCII 字母开头的词在 PascalCase / camelCase 中不会自动把首字母变成大写，这是有意为之的 ASCII 规则。
/// 单独的 <see cref="IdentifierCaseStyle.AsciiUpper"/> / <see cref="IdentifierCaseStyle.AsciiLower"/>
/// 不做拆词、不裁剪空白，只映射 ASCII 字母，其余字符（包括非 ASCII 字母与符号）逐字符原样保留。</para>
/// </remarks>
public static class IdentifierCaseService
{
    private const char AsciiLowerA = 'a';
    private const char AsciiUpperA = 'A';
    private const int AsciiCaseDelta = AsciiLowerA - AsciiUpperA;

    /// <summary>
    /// 按指定风格逐行转换文本。换行统一为 LF，保留每行的行首缩进与行尾空白。
    /// </summary>
    /// <param name="text">输入文本；null 视为空串。</param>
    /// <param name="style">目标命名风格或 ASCII 大小写。</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="style"/> 不是已定义的风格。</exception>
    public static IdentifierCaseResult TransformLines(string? text, IdentifierCaseStyle style)
    {
        EnsureDefined(style);
        var split = LineTransformService.SplitLines(text);
        var converted = new string[split.LineCount];
        var changed = 0;

        for (var i = 0; i < split.LineCount; i++)
        {
            var line = split.Lines[i];
            var next = ConvertLine(line, style);
            converted[i] = next;
            if (!string.Equals(next, line, StringComparison.Ordinal))
            {
                changed++;
            }
        }

        return new IdentifierCaseResult
        {
            Style = style,
            Output = LineTransformService.JoinLines(converted, split.HasTrailingNewline),
            LineCount = split.LineCount,
            ChangedLineCount = changed,
            HasTrailingNewline = split.HasTrailingNewline,
        };
    }

    /// <summary>
    /// 转换单行文本：命名风格只转换去掉行首、行尾空白后的中间标识符，行首缩进与行尾空白原样保留；
    /// ASCII 大写 / 小写则只映射整行的 ASCII 字母。
    /// </summary>
    /// <param name="line">单行文本（不含换行符）。null 或空串返回空串。</param>
    /// <param name="style">目标命名风格或 ASCII 大小写。</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="style"/> 不是已定义的风格。</exception>
    public static string ConvertLine(string? line, IdentifierCaseStyle style)
    {
        EnsureDefined(style);
        if (string.IsNullOrEmpty(line))
        {
            return string.Empty;
        }

        if (style == IdentifierCaseStyle.AsciiUpper)
        {
            return MapAsciiUpper(line);
        }

        if (style == IdentifierCaseStyle.AsciiLower)
        {
            return MapAsciiLower(line);
        }

        var start = 0;
        while (start < line.Length && char.IsWhiteSpace(line[start]))
        {
            start++;
        }

        if (start == line.Length)
        {
            return line;
        }

        var end = line.Length;
        while (end > start && char.IsWhiteSpace(line[end - 1]))
        {
            end--;
        }

        var core = line.Substring(start, end - start);
        var words = SplitWords(core);
        if (words.Count == 0)
        {
            return line;
        }

        return line.Substring(0, start) + FormatWords(words, style) + line.Substring(end);
    }

    /// <summary>
    /// 把一段文本按“标识符”规则拆成词：Unicode 字母、十进制数字与组合标记是词字符，其余字符是分隔符；
    /// 词内按下划线等分隔符、小写→大写、连续大写缩写边界、字母↔数字边界切开。
    /// 空串、null 或没有词字符时返回空列表。
    /// </summary>
    public static IReadOnlyList<string> SplitWords(string? text)
    {
        var words = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            return words;
        }

        var runes = new List<Rune>();
        foreach (var rune in text.EnumerateRunes())
        {
            runes.Add(rune);
        }

        var current = new StringBuilder();
        for (var i = 0; i < runes.Count; i++)
        {
            var rune = runes[i];
            var isLetter = Rune.IsLetter(rune);
            var isDigit = Rune.IsDigit(rune);
            var isMark = IsCombiningMark(rune);

            if (!isLetter && !isDigit && !isMark)
            {
                AddWord(words, current);
                continue;
            }

            if (current.Length > 0)
            {
                var previous = runes[i - 1];
                var isUpper = Rune.IsUpper(rune);
                var previousIsUpper = Rune.IsUpper(previous);
                var nextIsLower = i + 1 < runes.Count && Rune.IsLower(runes[i + 1]);

                var startsNewWord =
                    (isUpper && !previousIsUpper)
                    || (isUpper && previousIsUpper && nextIsLower)
                    || (isDigit && Rune.IsLetter(previous))
                    || (isLetter && Rune.IsDigit(previous));

                if (startsNewWord)
                {
                    AddWord(words, current);
                }
            }

            current.Append(rune.ToString());
        }

        AddWord(words, current);
        return words;
    }

    /// <summary>camelCase 的多行版本，等价于 <c>TransformLines(text, IdentifierCaseStyle.Camel)</c>。</summary>
    public static IdentifierCaseResult ToCamelCase(string? text) => TransformLines(text, IdentifierCaseStyle.Camel);

    /// <summary>PascalCase 的多行版本，等价于 <c>TransformLines(text, IdentifierCaseStyle.Pascal)</c>。</summary>
    public static IdentifierCaseResult ToPascalCase(string? text) => TransformLines(text, IdentifierCaseStyle.Pascal);

    /// <summary>snake_case 的多行版本，等价于 <c>TransformLines(text, IdentifierCaseStyle.Snake)</c>。</summary>
    public static IdentifierCaseResult ToSnakeCase(string? text) => TransformLines(text, IdentifierCaseStyle.Snake);

    /// <summary>kebab-case 的多行版本，等价于 <c>TransformLines(text, IdentifierCaseStyle.Kebab)</c>。</summary>
    public static IdentifierCaseResult ToKebabCase(string? text) => TransformLines(text, IdentifierCaseStyle.Kebab);

    /// <summary>CONSTANT_CASE 的多行版本，等价于 <c>TransformLines(text, IdentifierCaseStyle.Constant)</c>。</summary>
    public static IdentifierCaseResult ToConstantCase(string? text) => TransformLines(text, IdentifierCaseStyle.Constant);

    /// <summary>ASCII 大写的多行版本，等价于 <c>TransformLines(text, IdentifierCaseStyle.AsciiUpper)</c>。</summary>
    public static IdentifierCaseResult ToAsciiUpperCase(string? text) => TransformLines(text, IdentifierCaseStyle.AsciiUpper);

    /// <summary>ASCII 小写的多行版本，等价于 <c>TransformLines(text, IdentifierCaseStyle.AsciiLower)</c>。</summary>
    public static IdentifierCaseResult ToAsciiLowerCase(string? text) => TransformLines(text, IdentifierCaseStyle.AsciiLower);

    private static void EnsureDefined(IdentifierCaseStyle style)
    {
        if (!Enum.IsDefined(style))
        {
            throw new ArgumentOutOfRangeException(nameof(style), style, "不支持的命名风格。");
        }
    }

    private static bool IsCombiningMark(Rune rune)
    {
        var category = Rune.GetUnicodeCategory(rune);
        return category is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark;
    }

    private static void AddWord(List<string> words, StringBuilder buffer)
    {
        if (buffer.Length == 0)
        {
            return;
        }

        words.Add(buffer.ToString());
        buffer.Clear();
    }

    private static string FormatWords(IReadOnlyList<string> words, IdentifierCaseStyle style)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i];
            switch (style)
            {
                case IdentifierCaseStyle.Camel:
                    builder.Append(i == 0 ? MapAsciiLower(word) : CapitalizeAscii(word));
                    break;

                case IdentifierCaseStyle.Pascal:
                    builder.Append(CapitalizeAscii(word));
                    break;

                case IdentifierCaseStyle.Snake:
                    if (i > 0)
                    {
                        builder.Append('_');
                    }

                    builder.Append(MapAsciiLower(word));
                    break;

                case IdentifierCaseStyle.Kebab:
                    if (i > 0)
                    {
                        builder.Append('-');
                    }

                    builder.Append(MapAsciiLower(word));
                    break;

                case IdentifierCaseStyle.Constant:
                    if (i > 0)
                    {
                        builder.Append('_');
                    }

                    builder.Append(MapAsciiUpper(word));
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(style), style, "不支持的命名风格。");
            }
        }

        return builder.ToString();
    }

    private static string CapitalizeAscii(string word)
    {
        var lowered = MapAsciiLower(word);
        if (lowered.Length == 0)
        {
            return lowered;
        }

        var first = lowered[0];
        if (first is >= AsciiLowerA and <= 'z')
        {
            var chars = lowered.ToCharArray();
            chars[0] = (char)(first - AsciiCaseDelta);
            return new string(chars);
        }

        return lowered;
    }

    private static string MapAsciiUpper(string text)
    {
        char[]? buffer = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is >= AsciiLowerA and <= 'z')
            {
                buffer ??= text.ToCharArray();
                buffer[i] = (char)(c - AsciiCaseDelta);
            }
        }

        return buffer is null ? text : new string(buffer);
    }

    private static string MapAsciiLower(string text)
    {
        char[]? buffer = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is >= AsciiUpperA and <= 'Z')
            {
                buffer ??= text.ToCharArray();
                buffer[i] = (char)(c + AsciiCaseDelta);
            }
        }

        return buffer is null ? text : new string(buffer);
    }
}
