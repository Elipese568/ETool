#nullable enable

using System.Text;

namespace EliTool.Core.Text;

/// <summary>
/// OCR 引擎返回的一行文字及其在图片中的位置（像素）。
/// 位置未知时 Height / Width 为 0，此时格式化不会推断段落间距。
/// </summary>
public sealed class OcrLineSource
{
    public OcrLineSource(string? text, double left = 0, double top = 0, double width = 0, double height = 0)
    {
        Text = text ?? string.Empty;
        Left = left;
        Top = top;
        Width = width;
        Height = height;
    }

    /// <summary>引擎给出的一行原始文字（可能包含多余空白）。</summary>
    public string Text { get; }

    public double Left { get; }

    public double Top { get; }

    public double Width { get; }

    public double Height { get; }

    /// <summary>行下沿的纵坐标（像素）。</summary>
    public double Bottom => Top + Height;

    /// <summary>是否带有可用于判断段落间距的位置信息。</summary>
    public bool HasBounds => Height > 0 && Width > 0;
}

/// <summary>格式化后的一个段落：若干行输出文本（段落内已不再含空行）。</summary>
public sealed class OcrTextParagraph
{
    internal OcrTextParagraph(IReadOnlyList<string> lines)
    {
        Lines = lines;
        Text = string.Join("\n", lines);
    }

    /// <summary>段落内的输出行（已规范化，非空）。</summary>
    public IReadOnlyList<string> Lines { get; }

    /// <summary>用单个换行连接的段落文本。</summary>
    public string Text { get; }
}

/// <summary>一次 OCR 文本格式化的结果状态。</summary>
public enum OcrFormatStatus
{
    /// <summary>至少得到一行非空文本。</summary>
    Success,

    /// <summary>输入为空、全部为空白，或输出被字符上限截断到空。</summary>
    Empty
}

/// <summary>OCR 文本格式化的可调参数。</summary>
public sealed class OcrFormatOptions
{
    /// <summary>默认的段落间距阈值：相邻两行间隙超过行高的 0.85 倍时视为新段落。</summary>
    public const double DefaultParagraphGapRatio = 0.85;

    /// <summary>默认的输出字符上限，避免异常输入占满内存。</summary>
    public const int DefaultMaxOutputCharacters = 1_000_000;

    /// <summary>默认检查的源行数上限。</summary>
    public const int DefaultMaxSourceLines = 20_000;

    /// <summary>
    /// 为 true 时把同一段落内的多行合并成一行：两侧均为 CJK 字符（含全角标点）时直接相连，
    /// 其余情况补一个空格。默认 false，即保留引擎给出的每一行，段落之间留一个空行。
    /// </summary>
    public bool MergeWrappedLines { get; set; }

    /// <summary>段落间距阈值（相对行高）。小于 0、NaN 或无穷大时回退到默认值。</summary>
    public double ParagraphGapRatio { get; set; } = DefaultParagraphGapRatio;

    /// <summary>输出文本的字符数上限；超出部分按行截断并置 <see cref="OcrFormatResult.WasTruncated"/>。</summary>
    public int MaxOutputCharacters { get; set; } = DefaultMaxOutputCharacters;

    /// <summary>参与格式化的源行数上限；超出部分忽略并置 <see cref="OcrFormatResult.WasTruncated"/>。</summary>
    public int MaxSourceLines { get; set; } = DefaultMaxSourceLines;
}

/// <summary>一次 OCR 文本格式化的结果（只读）。</summary>
public sealed class OcrFormatResult
{
    internal OcrFormatResult(
        OcrFormatStatus status,
        string text,
        IReadOnlyList<OcrTextParagraph> paragraphs,
        IReadOnlyList<string> lines,
        int sourceLineCount,
        int droppedEmptyLineCount,
        bool wasTruncated)
    {
        Status = status;
        Text = text;
        Paragraphs = paragraphs;
        Lines = lines;
        SourceLineCount = sourceLineCount;
        DroppedEmptyLineCount = droppedEmptyLineCount;
        WasTruncated = wasTruncated;
    }

    public OcrFormatStatus Status { get; }

    public bool IsEmpty => Status == OcrFormatStatus.Empty;

    /// <summary>最终输出文本：段落内用单个换行连接，段落之间用一个空行分隔；空结果为空串。</summary>
    public string Text { get; }

    /// <summary>用于“复制全部”的文本，与 <see cref="Text"/> 完全一致。</summary>
    public string CopyText => Text;

    public IReadOnlyList<OcrTextParagraph> Paragraphs { get; }

    /// <summary>按顺序展开的全部输出行（不含空行），供列表显示。</summary>
    public IReadOnlyList<string> Lines { get; }

    public int ParagraphCount => Paragraphs.Count;

    public int LineCount => Lines.Count;

    public int CharacterCount => Text.Length;

    /// <summary>实际检查的源行数（包括被丢弃的空行）。</summary>
    public int SourceLineCount { get; }

    /// <summary>规范化后为空而被丢弃的源行数（含 null 项）。</summary>
    public int DroppedEmptyLineCount { get; }

    /// <summary>是否因为行数或字符数上限而丢弃/截断了一部分内容。</summary>
    public bool WasTruncated { get; }
}

/// <summary>
/// 把 Windows OCR 的逐行结果整理为可复制的纯文本（Core 纯逻辑，不依赖 WinRT）。
/// 规则：每行首尾去空白并把行内连续空白压成一个空格；空行丢弃；
/// 相邻两行都带位置信息且纵向间隙超过阈值时另起一段；段内保留换行（可选合并）。
/// 对 null、空输入、超长输入都不抛异常，而是返回空结果或带截断标记的结果。
/// </summary>
public static class OcrTextFormatter
{
    /// <summary>规范化一行：折叠所有空白为单个空格并去掉首尾空白；零宽字符按空白处理。</summary>
    public static string NormalizeLine(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch) || ch == '\uFEFF' || ch == '\u200B')
            {
                if (builder.Length > 0)
                {
                    pendingSpace = true;
                }

                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    /// <summary>格式化带位置的 OCR 行。null、空集合或全空白输入返回 Empty 结果。</summary>
    public static OcrFormatResult Format(IEnumerable<OcrLineSource?>? sourceLines, OcrFormatOptions? options = null)
    {
        var settings = options ?? new OcrFormatOptions();
        var maxChars = Math.Max(0, settings.MaxOutputCharacters);
        var maxSourceLines = Math.Max(0, settings.MaxSourceLines);
        var gapRatio = settings.ParagraphGapRatio;
        if (double.IsNaN(gapRatio) || double.IsInfinity(gapRatio) || gapRatio < 0)
        {
            gapRatio = OcrFormatOptions.DefaultParagraphGapRatio;
        }

        var lines = new List<OcrLineSource>();
        var sourceLineCount = 0;
        var droppedEmptyLineCount = 0;
        var wasTruncated = false;

        if (sourceLines is not null)
        {
            foreach (var raw in sourceLines)
            {
                if (sourceLineCount >= maxSourceLines)
                {
                    wasTruncated = true;
                    break;
                }

                sourceLineCount++;
                if (raw is null)
                {
                    droppedEmptyLineCount++;
                    continue;
                }

                var normalized = NormalizeLine(raw.Text);
                if (normalized.Length == 0)
                {
                    droppedEmptyLineCount++;
                    continue;
                }

                lines.Add(new OcrLineSource(normalized, raw.Left, raw.Top, raw.Width, raw.Height));
            }
        }

        var paragraphs = new List<OcrTextParagraph>();
        var flatLines = new List<string>();
        var output = new StringBuilder();

        if (lines.Count > 0 && maxChars > 0)
        {
            var groupStart = 0;
            for (var i = 1; i <= lines.Count; i++)
            {
                if (i < lines.Count && !StartsNewParagraph(lines[i - 1], lines[i], gapRatio))
                {
                    continue;
                }

                var candidateLines = new List<string>();
                if (settings.MergeWrappedLines)
                {
                    candidateLines.Add(JoinWrappedLines(lines, groupStart, i));
                }
                else
                {
                    for (var k = groupStart; k < i; k++)
                    {
                        candidateLines.Add(lines[k].Text);
                    }
                }

                var accepted = new List<string>();
                var acceptedLength = 0;
                var truncatedByChars = false;
                foreach (var line in candidateLines)
                {
                    var separatorLength = accepted.Count > 0 ? 1 : (paragraphs.Count > 0 ? 2 : 0);
                    var remaining = maxChars - output.Length - acceptedLength - separatorLength;
                    if (remaining <= 0)
                    {
                        truncatedByChars = true;
                        break;
                    }

                    if (line.Length > remaining)
                    {
                        var piece = line.Substring(0, remaining).TrimEnd();
                        if (piece.Length > 0)
                        {
                            accepted.Add(piece);
                        }

                        truncatedByChars = true;
                        break;
                    }

                    accepted.Add(line);
                    acceptedLength += line.Length;
                }

                if (accepted.Count > 0)
                {
                    if (paragraphs.Count > 0)
                    {
                        output.Append("\n\n");
                    }

                    for (var k = 0; k < accepted.Count; k++)
                    {
                        if (k > 0)
                        {
                            output.Append('\n');
                        }

                        output.Append(accepted[k]);
                    }

                    paragraphs.Add(new OcrTextParagraph(accepted));
                    flatLines.AddRange(accepted);
                }

                if (truncatedByChars)
                {
                    wasTruncated = true;
                    break;
                }

                groupStart = i;
            }
        }
        else if (lines.Count > 0)
        {
            // 有文字但字符上限为 0：全部被截断。
            wasTruncated = true;
        }

        var text = output.ToString();
        var status = text.Length > 0 ? OcrFormatStatus.Success : OcrFormatStatus.Empty;
        return new OcrFormatResult(status, text, paragraphs, flatLines, sourceLineCount, droppedEmptyLineCount, wasTruncated);
    }

    /// <summary>不带位置信息的便捷重载：每行都视为同一段落（不会自动分段）。</summary>
    public static OcrFormatResult FormatLines(IEnumerable<string?>? lines, OcrFormatOptions? options = null)
    {
        var sources = new List<OcrLineSource?>();
        if (lines is not null)
        {
            foreach (var line in lines)
            {
                sources.Add(line is null ? null : new OcrLineSource(line));
            }
        }

        return Format(sources, options);
    }

    /// <summary>取“复制全部”使用的文本；结果为空或为 null 时返回空串。</summary>
    public static string GetCopyText(OcrFormatResult? result) => result?.Text ?? string.Empty;

    private static bool StartsNewParagraph(OcrLineSource previous, OcrLineSource current, double gapRatio)
    {
        if (!previous.HasBounds || !current.HasBounds)
        {
            return false;
        }

        var gap = current.Top - previous.Bottom;
        if (gap <= 0)
        {
            return false;
        }

        var reference = Math.Min(previous.Height, current.Height);
        return reference > 0 && gap > gapRatio * reference;
    }

    private static string JoinWrappedLines(IReadOnlyList<OcrLineSource> lines, int start, int end)
    {
        var builder = new StringBuilder();
        for (var i = start; i < end; i++)
        {
            var text = lines[i].Text;
            if (text.Length == 0)
            {
                continue;
            }

            if (builder.Length > 0 && NeedsSpaceBetween(builder[builder.Length - 1], text[0]))
            {
                builder.Append(' ');
            }

            builder.Append(text);
        }

        return builder.ToString();
    }

    /// <summary>两侧只要有一侧是 CJK 字符（含假名、谚文、全角标点）就不补空格，其余补一个空格。</summary>
    private static bool NeedsSpaceBetween(char previous, char next) => !IsCjk(previous) && !IsCjk(next);

    private static bool IsCjk(char value)
    {
        return (value >= '\u2E80' && value <= '\u9FFF')
            || (value >= '\uAC00' && value <= '\uD7AF')
            || (value >= '\uF900' && value <= '\uFAFF')
            || (value >= '\uFF00' && value <= '\uFFEF');
    }
}

/// <summary>图片缩放计划：把源尺寸映射到 OCR 引擎可接受的尺寸。</summary>
public sealed class OcrImageScalePlan
{
    internal OcrImageScalePlan(int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        SourceWidth = sourceWidth;
        SourceHeight = sourceHeight;
        TargetWidth = targetWidth;
        TargetHeight = targetHeight;
    }

    public int SourceWidth { get; }

    public int SourceHeight { get; }

    public int TargetWidth { get; }

    public int TargetHeight { get; }

    public bool IsValid => SourceWidth > 0 && SourceHeight > 0 && TargetWidth > 0 && TargetHeight > 0;

    /// <summary>是否需要真正缩放（尺寸发生变化）。</summary>
    public bool NeedsScaling => IsValid && (TargetWidth != SourceWidth || TargetHeight != SourceHeight);

    /// <summary>按宽度计算的缩放倍率；无效计划返回 1。</summary>
    public double Scale => IsValid ? (double)TargetWidth / SourceWidth : 1.0;
}

/// <summary>
/// OCR 图片尺寸规划（纯逻辑，无 WinRT 依赖）：
/// 最长边超过上限时等比缩小到上限；最长边小于 400 像素的小图放大 2–4 倍以帮助识别；
/// 其余保持原尺寸。目标尺寸始终为 1..maxEdge 的正整数。
/// </summary>
public static class OcrImageScaler
{
    /// <summary>默认最长边上限（像素）。</summary>
    public const int DefaultMaxEdge = 4096;

    /// <summary>最长边小于该值的小图会被放大。</summary>
    public const int SmallImageThreshold = 400;

    /// <summary>Windows OCR 对过小图片的实用下限（像素）。</summary>
    public const int MinimumEngineEdge = 40;

    /// <summary>小图放大的最小倍率。</summary>
    public const double MinimumUpscaleFactor = 2.0;

    /// <summary>小图放大的最大倍率。</summary>
    public const double MaximumUpscaleFactor = 4.0;

    /// <summary>为一张 width × height 的图片规划 OCR 输入尺寸；宽高非正时返回无效计划。</summary>
    public static OcrImageScalePlan Plan(int width, int height, int maxEdge = DefaultMaxEdge)
    {
        if (width <= 0 || height <= 0)
        {
            return new OcrImageScalePlan(width, height, 0, 0);
        }

        var cap = maxEdge <= 0 ? DefaultMaxEdge : maxEdge;
        var longest = Math.Max(width, height);
        var shortest = Math.Min(width, height);

        double scale;
        if (longest > cap)
        {
            scale = (double)cap / longest;
        }
        else if (longest < SmallImageThreshold)
        {
            scale = Math.Max(MinimumUpscaleFactor, (double)MinimumEngineEdge / shortest);
            if (scale > MaximumUpscaleFactor)
            {
                scale = MaximumUpscaleFactor;
            }

            if (scale * longest > cap)
            {
                scale = (double)cap / longest;
            }
        }
        else
        {
            scale = 1.0;
        }

        var targetWidth = Clamp((int)Math.Round(width * scale, MidpointRounding.AwayFromZero), 1, cap);
        var targetHeight = Clamp((int)Math.Round(height * scale, MidpointRounding.AwayFromZero), 1, cap);
        return new OcrImageScalePlan(width, height, targetWidth, targetHeight);
    }

    private static int Clamp(int value, int min, int max) => value < min ? min : (value > max ? max : value);
}
