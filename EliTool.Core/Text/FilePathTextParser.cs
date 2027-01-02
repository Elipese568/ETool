#nullable enable

using System.Globalization;
using System.Security;

namespace EliTool.Core.Text;

/// <summary>路径文本提取的输出形式。</summary>
public enum FilePathOutputKind
{
    /// <summary>保留每行的路径文本（只做首尾空白与成对双引号处理）。</summary>
    FullPath,

    /// <summary>只取每行路径的最后一个名称段。</summary>
    FileName
}

/// <summary>一次路径文本提取的结果状态。</summary>
public enum FilePathParseStatus
{
    Success,
    Empty,
    NoPaths,
    InputTooLong
}

/// <summary>一次路径文本提取的结果：输出项、消息与统计。</summary>
public sealed class FilePathParseResult
{
    internal FilePathParseResult(
        FilePathParseStatus status,
        FilePathOutputKind outputKind,
        IReadOnlyList<string> items,
        int ignoredBlankLineCount,
        string message,
        string outputText)
    {
        Status = status;
        OutputKind = outputKind;
        Items = items;
        IgnoredBlankLineCount = ignoredBlankLineCount;
        Message = message;
        OutputText = outputText;
    }

    public FilePathParseStatus Status { get; }

    public FilePathOutputKind OutputKind { get; }

    /// <summary>按原始顺序排列的输出项；失败时为空。</summary>
    public IReadOnlyList<string> Items { get; }

    /// <summary>被忽略的空行数量（包括去除成对双引号后为空的引号行）。</summary>
    public int IgnoredBlankLineCount { get; }

    public string Message { get; }

    /// <summary>用换行连接后的输出文本；失败时为空串。</summary>
    public string OutputText { get; }

    public bool Succeeded => Status == FilePathParseStatus.Success;
}

/// <summary>
/// 纯文本的路径提取：不访问文件系统、不校验路径是否存在、不改写分隔符或相对路径。
/// 每行先 Trim，再在首尾同为双引号时去掉一对引号，并再次 Trim；空行被忽略。
/// 文件名模式对去掉尾随分隔符后的路径取最后一段，额外兼容 UNC 根与盘符根（Path.GetFileName 对它们返回空）。
/// </summary>
public static class FilePathTextParser
{
    /// <summary>输入文本允许的最大字符数（UTF-16 码元）；超过时返回 InputTooLong。</summary>
    public const int MaxInputLength = 2 * 1024 * 1024;

    private static readonly char[] DirectorySeparators = { '\\', '/' };

    /// <summary>按行提取路径或仅文件名。输入为空返回 Empty；只有空行返回 NoPaths；超长返回 InputTooLong。</summary>
    public static FilePathParseResult Parse(string? input, FilePathOutputKind outputKind = FilePathOutputKind.FullPath)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return CreateFailure(FilePathParseStatus.Empty, outputKind, "请先输入路径，每行一个。");
        }

        if (input.Length > MaxInputLength)
        {
            return CreateFailure(FilePathParseStatus.InputTooLong, outputKind, BuildTooLongMessage(input.Length));
        }

        var items = new List<string>();
        var ignoredBlankLines = 0;

        using (var reader = new StringReader(input))
        {
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                var normalized = NormalizeLine(line);
                if (normalized is null)
                {
                    ignoredBlankLines++;
                    continue;
                }

                items.Add(outputKind == FilePathOutputKind.FileName
                    ? GetFileNameCore(normalized)
                    : normalized);
            }
        }

        if (items.Count == 0)
        {
            // 全是空行：保留忽略计数，方便界面说明“没有找到非空路径（已忽略 N 个空行）”。
            return new FilePathParseResult(
                FilePathParseStatus.NoPaths,
                outputKind,
                Array.Empty<string>(),
                ignoredBlankLines,
                "没有找到非空路径。",
                string.Empty);
        }

        var message = outputKind == FilePathOutputKind.FileName
            ? $"已提取 {items.Count} 个文件名。"
            : $"已提取 {items.Count} 条路径。";

        return new FilePathParseResult(
            FilePathParseStatus.Success,
            outputKind,
            items,
            ignoredBlankLines,
            message,
            string.Join("\n", items));
    }

    /// <summary>提取规范化后的路径列表；失败或超长时返回空列表。</summary>
    public static IReadOnlyList<string> ExtractPaths(string? input) =>
        Parse(input, FilePathOutputKind.FullPath).Items;

    /// <summary>提取仅文件名列表；失败或超长时返回空列表。</summary>
    public static IReadOnlyList<string> ExtractFileNames(string? input) =>
        Parse(input, FilePathOutputKind.FileName).Items;

    /// <summary>
    /// 规范化单行：Trim → 首尾成对双引号去掉一对 → 再次 Trim。
    /// 空串或仅空白的行返回 null；null 输入也返回 null。
    /// </summary>
    public static string? NormalizeLine(string? line)
    {
        if (line is null)
        {
            return null;
        }

        var normalized = line.Trim();
        if (normalized.Length >= 2 && normalized[0] == '"' && normalized[^1] == '"')
        {
            normalized = normalized.Substring(1, normalized.Length - 2).Trim();
        }

        return normalized.Length == 0 ? null : normalized;
    }

    /// <summary>
    /// 取路径的最后名称段。先按 NormalizeLine 处理，再裁掉尾随的 \ 或 / 后调用 Path.GetFileName。
    /// 对 "C:\"、"\\server\share\" 这类根路径，Path.GetFileName 返回空，此处回退到最后一个名称段（"C:"、"share"）。
    /// 只有分隔符的输入原样返回；null 或空白返回空串。不校验路径是否存在。
    /// </summary>
    public static string GetFileName(string? path)
    {
        var normalized = NormalizeLine(path);
        return normalized is null ? string.Empty : GetFileNameCore(normalized);
    }

    internal static string BuildTooLongMessage(int actualLength) => string.Format(
        CultureInfo.InvariantCulture,
        "输入过长：最多支持 {0:N0} 个字符，当前 {1:N0} 个字符，请缩短后重试。",
        MaxInputLength,
        actualLength);

    private static FilePathParseResult CreateFailure(FilePathParseStatus status, FilePathOutputKind outputKind, string message) =>
        new(status, outputKind, Array.Empty<string>(), 0, message, string.Empty);

    private static string GetFileNameCore(string normalized)
    {
        var trimmed = normalized.TrimEnd(DirectorySeparators);
        if (trimmed.Length == 0)
        {
            // 只有分隔符的路径（例如 "\\" 或 "///"）：没有名称段，保留原文本。
            return normalized;
        }

        string name;
        try
        {
            name = Path.GetFileName(trimmed);
        }
        catch (Exception exception) when (IsPathApiException(exception))
        {
            name = string.Empty;
        }

        if (name.Length != 0)
        {
            return name;
        }

        // Path.GetFileName 对盘符根、UNC 根等返回空；回退到最后一个非空名称段。
        var lastSeparator = trimmed.LastIndexOfAny(DirectorySeparators);
        var fallback = lastSeparator >= 0 ? trimmed.Substring(lastSeparator + 1) : trimmed;
        return fallback.Length > 0 ? fallback : normalized;
    }

    private static bool IsPathApiException(Exception exception) =>
        exception is ArgumentException or NotSupportedException or PathTooLongException or IOException or SecurityException;
}
