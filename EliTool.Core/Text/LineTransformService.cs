#nullable enable

namespace EliTool.Core.Text;

/// <summary>行处理支持的操作。</summary>
public enum LineTransformOperation
{
    /// <summary>按行保序去重：只保留每一行第一次出现的位置。</summary>
    Deduplicate,

    /// <summary>按 Ordinal（UTF-16 代码单元）字典序升序排序全部行。</summary>
    Sort,
}

/// <summary>按换行符拆分文本后的结果，同时记录原文是否以换行符结尾。</summary>
public sealed class LineSplitResult
{
    internal LineSplitResult(IReadOnlyList<string> lines, bool hasTrailingNewline)
    {
        Lines = lines;
        HasTrailingNewline = hasTrailingNewline;
    }

    /// <summary>拆分出的行，不含行尾换行符。空文本为 0 行；文本 "\n" 为 1 个空行。</summary>
    public IReadOnlyList<string> Lines { get; }

    /// <summary>原文是否以 CR、LF 或 CRLF 结尾。</summary>
    public bool HasTrailingNewline { get; }

    /// <summary>行数；空文本为 0，文本 "\n" 为 1。</summary>
    public int LineCount => Lines.Count;

    /// <summary>按 LF 重新拼接各行，并在需要时补回末尾换行符。</summary>
    public string ToText() => LineTransformService.JoinLines(Lines, HasTrailingNewline);
}

/// <summary>一次行处理的结果，包含输出文本与行数计数。</summary>
public sealed class LineTransformResult
{
    /// <summary>本次执行的操作。</summary>
    public LineTransformOperation Operation { get; init; }

    /// <summary>处理后的文本，换行符统一为 LF。</summary>
    public string Output { get; init; } = string.Empty;

    /// <summary>输入行数（与“只把换行统一为 LF 后的输入”的行数一致）。</summary>
    public int InputLineCount { get; init; }

    /// <summary>输出行数。</summary>
    public int OutputLineCount { get; init; }

    /// <summary>去重时移除的重复行数；排序时恒为 0。</summary>
    public int RemovedLineCount { get; init; }

    /// <summary>输出是否以 LF 结尾（与输入是否以换行符结尾一致）。</summary>
    public bool HasTrailingNewline { get; init; }

    /// <summary>输出是否与“只把换行统一为 LF 后的输入”不同。</summary>
    public bool IsChanged { get; init; }
}

/// <summary>
/// 多行文本的行级处理：按行保序去重、按 Ordinal 字典序排序，并把 CRLF / CR 统一为 LF。
/// 全部是纯函数，不读写文件、不联网、不依赖当前区域设置。
/// </summary>
/// <remarks>
/// <para><b>换行：</b>CRLF（\r\n）、单独的 CR（\r）与单独的 LF（\n）都视为一个换行符，输出一律为 LF；
/// 其它字符（包括 U+2028 等 Unicode 行分隔符）不会被当作换行。</para>
/// <para><b>拆分：</b>空文本是 0 行；文本末尾的一个换行符是“行终止符”，不会再额外产生一个空行，
/// 而是记录在 <see cref="LineSplitResult.HasTrailingNewline"/> 中并在输出末尾原样补回。
/// 因此 "a\n" 是 1 行（a），"a\n\n" 是 2 行（a 和一个空行），"\n" 是 1 个空行，"" 是 0 行。
/// 夹在中间的空行始终保留为一行；除换行符外，行内容（包括行首、行尾空白）不会被裁剪。</para>
/// <para><b>去重：</b>保留每一行第一次出现的位置，删除其后完全相同的行。
/// 默认使用 <see cref="StringComparison.Ordinal"/>（区分大小写，逐 UTF-16 代码单元比较）；
/// <c>ignoreCase</c> 为 true 时使用 <see cref="StringComparison.OrdinalIgnoreCase"/>（与区域设置无关），
/// 被保留的仍是第一次出现时的原始写法。</para>
/// <para><b>排序：</b>使用 <see cref="StringComparer.Ordinal"/> 对整行做升序排序（UTF-16 代码单元序，
/// 不是当前区域的字典序，也不是数字大小序），空行参与排序并因此排在最前；行内容不裁剪。</para>
/// </remarks>
public static class LineTransformService
{
    /// <summary>输出统一使用的换行符。</summary>
    public const char Newline = '\n';

    /// <summary>把 CRLF 与单独的 CR 统一为 LF；不改变其它任何字符。null 视为空串。</summary>
    public static string NormalizeNewlines(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        if (text.IndexOf('\r') < 0)
        {
            return text;
        }

        return text.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    /// <summary>
    /// 把文本拆成行，并记录原文是否以换行符结尾。
    /// 末尾的一个换行符只是行终止符，不会额外产生空行；详见 <see cref="LineTransformService"/> 的说明。
    /// </summary>
    public static LineSplitResult SplitLines(string? text)
    {
        var normalized = NormalizeNewlines(text);
        if (normalized.Length == 0)
        {
            return new LineSplitResult(Array.Empty<string>(), false);
        }

        var hasTrailingNewline = normalized[normalized.Length - 1] == Newline;
        var body = hasTrailingNewline ? normalized.Substring(0, normalized.Length - 1) : normalized;
        return new LineSplitResult(body.Split(Newline), hasTrailingNewline);
    }

    /// <summary>用 LF 拼接各行；<paramref name="trailingNewline"/> 为 true 时在末尾补一个 LF。空列表返回空串。</summary>
    /// <exception cref="ArgumentNullException"><paramref name="lines"/> 为 null。</exception>
    public static string JoinLines(IReadOnlyList<string> lines, bool trailingNewline = false)
    {
        if (lines is null)
        {
            throw new ArgumentNullException(nameof(lines));
        }

        if (lines.Count == 0)
        {
            return string.Empty;
        }

        var joined = string.Join("\n", lines);
        return trailingNewline ? joined + "\n" : joined;
    }

    /// <summary>
    /// 按行保序去重：保留每一行第一次出现的位置，删除其后重复的行。
    /// 换行统一为 LF，末尾换行符与空行语义见 <see cref="LineTransformService"/>。
    /// </summary>
    /// <param name="text">输入文本；null 视为空串。</param>
    /// <param name="ignoreCase">是否使用与区域设置无关的 OrdinalIgnoreCase 比较；默认 false（Ordinal，区分大小写）。</param>
    public static LineTransformResult DeduplicateLines(string? text, bool ignoreCase = false)
    {
        var normalized = NormalizeNewlines(text);
        var split = SplitLines(normalized);
        var comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);
        var kept = new List<string>(split.LineCount);

        foreach (var line in split.Lines)
        {
            if (seen.Add(line))
            {
                kept.Add(line);
            }
        }

        var output = JoinLines(kept, split.HasTrailingNewline);
        return new LineTransformResult
        {
            Operation = LineTransformOperation.Deduplicate,
            Output = output,
            InputLineCount = split.LineCount,
            OutputLineCount = kept.Count,
            RemovedLineCount = split.LineCount - kept.Count,
            HasTrailingNewline = split.HasTrailingNewline,
            IsChanged = !string.Equals(output, normalized, StringComparison.Ordinal),
        };
    }

    /// <summary>
    /// 按 Ordinal 字典序（<see cref="StringComparer.Ordinal"/>，UTF-16 代码单元升序）排序全部行。
    /// 空行参与排序并排在最前；换行统一为 LF，末尾换行符与空行语义见 <see cref="LineTransformService"/>。
    /// </summary>
    /// <param name="text">输入文本；null 视为空串。</param>
    public static LineTransformResult SortLines(string? text)
    {
        var normalized = NormalizeNewlines(text);
        var split = SplitLines(normalized);
        var sorted = new string[split.LineCount];
        for (var i = 0; i < sorted.Length; i++)
        {
            sorted[i] = split.Lines[i];
        }

        Array.Sort(sorted, StringComparer.Ordinal);
        var output = JoinLines(sorted, split.HasTrailingNewline);
        return new LineTransformResult
        {
            Operation = LineTransformOperation.Sort,
            Output = output,
            InputLineCount = split.LineCount,
            OutputLineCount = sorted.Length,
            RemovedLineCount = 0,
            HasTrailingNewline = split.HasTrailingNewline,
            IsChanged = !string.Equals(output, normalized, StringComparison.Ordinal),
        };
    }

    /// <summary>按操作分派到 <see cref="DeduplicateLines"/> 或 <see cref="SortLines"/>；<paramref name="ignoreCase"/> 仅对去重有效。</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="operation"/> 不是已定义的操作。</exception>
    public static LineTransformResult Transform(string? text, LineTransformOperation operation, bool ignoreCase = false)
    {
        return operation switch
        {
            LineTransformOperation.Deduplicate => DeduplicateLines(text, ignoreCase),
            LineTransformOperation.Sort => SortLines(text),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "不支持的行处理操作。"),
        };
    }
}
