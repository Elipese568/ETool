#nullable enable

using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace EliTool.Core.Productivity;

/// <summary>剪贴板历史条目的主类型。一次手动读取只生成一个条目，按 文件 → 图片 → HTML → 文本 的优先级取内容。</summary>
public enum ClipboardEntryKind
{
    Text = 0,
    Html = 1,
    Image = 2,
    Files = 3
}

/// <summary>历史列表的类型筛选条件（All 表示不过滤）。</summary>
public enum ClipboardKindFilter
{
    All = 0,
    Text = 1,
    Html = 2,
    Image = 3,
    Files = 4
}

/// <summary>剪贴板工作台的数量与大小上限（文本类按 UTF-8 字节计）。</summary>
public static class ClipboardLimits
{
    /// <summary>历史最多保留的条目数（置顶条目不参与自动淘汰）。</summary>
    public const int MaxEntries = 200;

    /// <summary>单条文本 / HTML 纯文本后备的上限：2 MiB。</summary>
    public const int MaxTextBytes = 2 * 1024 * 1024;

    /// <summary>单条 HTML 的上限：2 MiB。</summary>
    public const int MaxHtmlBytes = 2 * 1024 * 1024;

    /// <summary>单条图片数据的上限：16 MiB。</summary>
    public const int MaxImageBytes = 16 * 1024 * 1024;

    /// <summary>单条文件列表最多保留的路径数。</summary>
    public const int MaxFilePaths = 200;

    /// <summary>合并结果的上限：2 MiB（超过时整体失败，不截断）。</summary>
    public const int MaxMergedBytes = 2 * 1024 * 1024;

    /// <summary>按 UTF-8 计算字符串的字节数；null / 空串为 0。</summary>
    public static int Utf8ByteCount(string? text) => string.IsNullOrEmpty(text) ? 0 : Encoding.UTF8.GetByteCount(text);
}

/// <summary>
/// 剪贴板历史中的一条内容。字段同时用于内存与本地 JSON（图片字节不参与序列化）。
/// 不包含任何系统剪贴板句柄或全局监听状态。
/// </summary>
public sealed class ClipboardEntry
{
    /// <summary>条目 Id（默认由 <see cref="ClipboardHistory"/> 生成 GUID）。</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>主类型。</summary>
    public ClipboardEntryKind Kind { get; set; }

    /// <summary>文本内容；HTML 条目中为纯文本后备（可能为空）。</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>HTML 片段（仅 <see cref="ClipboardEntryKind.Html"/> 使用）。</summary>
    public string Html { get; set; } = string.Empty;

    /// <summary>
    /// 图片原始编码字节（仅 <see cref="ClipboardEntryKind.Image"/> 使用）。
    /// 永远不写入本地 JSON（<see cref="JsonIgnoreAttribute"/>）：图片只保存在本次会话内存中。
    /// </summary>
    [JsonIgnore]
    public byte[]? ImageBytes { get; set; }

    /// <summary>文件路径列表（仅 <see cref="ClipboardEntryKind.Files"/> 使用）。</summary>
    public List<string> FilePaths { get; set; } = new();

    /// <summary>读取（或合并）时间，UTC。</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>是否置顶；置顶条目不会被数量上限自动淘汰。</summary>
    public bool IsPinned { get; set; }

    /// <summary>文本是否被用户编辑过（HTML 条目编辑的是纯文本后备）。</summary>
    public bool IsEdited { get; set; }

    /// <summary>图片像素宽（0 表示未知）。</summary>
    public int ImageWidth { get; set; }

    /// <summary>图片像素高（0 表示未知）。</summary>
    public int ImageHeight { get; set; }

    /// <summary>创建一个文本条目（Id / CreatedAt 由历史在加入时补齐）。</summary>
    public static ClipboardEntry CreateText(string? text) => new()
    {
        Kind = ClipboardEntryKind.Text,
        Text = text ?? string.Empty
    };

    /// <summary>创建一个 HTML 条目，可同时携带纯文本后备。</summary>
    public static ClipboardEntry CreateHtml(string? html, string? plainText = null) => new()
    {
        Kind = ClipboardEntryKind.Html,
        Html = html ?? string.Empty,
        Text = plainText ?? string.Empty
    };

    /// <summary>创建一个图片条目（保留剪贴板给出的编码字节）。</summary>
    public static ClipboardEntry CreateImage(byte[]? imageBytes, int width = 0, int height = 0) => new()
    {
        Kind = ClipboardEntryKind.Image,
        ImageBytes = imageBytes,
        ImageWidth = Math.Max(0, width),
        ImageHeight = Math.Max(0, height)
    };

    /// <summary>创建一个文件列表条目；空路径会被忽略，重复路径（不区分大小写）只保留第一个。</summary>
    public static ClipboardEntry CreateFiles(IEnumerable<string>? filePaths)
    {
        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (filePaths is not null)
        {
            foreach (var path in filePaths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                if (seen.Add(path))
                {
                    paths.Add(path);
                }
            }
        }

        return new ClipboardEntry
        {
            Kind = ClipboardEntryKind.Files,
            FilePaths = paths
        };
    }
}

/// <summary>条目在 UI 上展示用的纯文本格式化（不依赖 WinUI）。</summary>
public static class ClipboardEntryDisplay
{
    /// <summary>列表里单行预览的默认最大字符数。</summary>
    public const int DefaultPreviewLength = 200;

    /// <summary>类型的短标签。</summary>
    public static string GetKindLabel(ClipboardEntryKind kind) => kind switch
    {
        ClipboardEntryKind.Text => "文本",
        ClipboardEntryKind.Html => "HTML",
        ClipboardEntryKind.Image => "图片",
        ClipboardEntryKind.Files => "文件",
        _ => "未知"
    };

    /// <summary>条目内容对应的字节数（文本类按 UTF-8）。</summary>
    public static long GetContentBytes(ClipboardEntry? entry)
    {
        if (entry is null)
        {
            return 0;
        }

        switch (entry.Kind)
        {
            case ClipboardEntryKind.Image:
                return entry.ImageBytes?.LongLength ?? 0;
            case ClipboardEntryKind.Files:
                long total = 0;
                if (entry.FilePaths is not null)
                {
                    foreach (var path in entry.FilePaths)
                    {
                        total += ClipboardLimits.Utf8ByteCount(path);
                    }
                }

                return total;
            case ClipboardEntryKind.Html:
                return ClipboardLimits.Utf8ByteCount(entry.Html);
            default:
                return ClipboardLimits.Utf8ByteCount(entry.Text);
        }
    }

    /// <summary>人类可读的字节数（B / KiB / MiB）。</summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes < 0)
        {
            bytes = 0;
        }

        if (bytes < 1024)
        {
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        if (bytes < 1024L * 1024)
        {
            return (bytes / 1024d).ToString("0.#", CultureInfo.InvariantCulture) + " KiB";
        }

        return (bytes / (1024d * 1024d)).ToString("0.##", CultureInfo.InvariantCulture) + " MiB";
    }

    /// <summary>条目大小的展示文本。</summary>
    public static string GetSizeText(ClipboardEntry? entry) => FormatBytes(GetContentBytes(entry));

    /// <summary>按本地时区格式化的读取时间。</summary>
    public static string FormatCreatedAt(DateTimeOffset createdAt) =>
        createdAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>列表里显示的单行预览：折叠空白、截断到 maxLength（不拆开代理对）。</summary>
    public static string GetPreview(ClipboardEntry? entry, int maxLength = DefaultPreviewLength)
    {
        if (entry is null)
        {
            return string.Empty;
        }

        string raw;
        switch (entry.Kind)
        {
            case ClipboardEntryKind.Text:
                raw = entry.Text ?? string.Empty;
                break;
            case ClipboardEntryKind.Html:
                raw = !string.IsNullOrWhiteSpace(entry.Text) ? entry.Text : entry.Html ?? string.Empty;
                break;
            case ClipboardEntryKind.Files:
                var paths = entry.FilePaths ?? new List<string>();
                raw = paths.Count == 0
                    ? string.Empty
                    : paths.Count == 1 ? paths[0] : paths[0] + $" 等 {paths.Count} 个文件";
                break;
            case ClipboardEntryKind.Image:
                raw = entry.ImageWidth > 0 && entry.ImageHeight > 0
                    ? $"图片 {entry.ImageWidth} × {entry.ImageHeight}"
                    : "剪贴板图片";
                break;
            default:
                raw = string.Empty;
                break;
        }

        var collapsed = CollapseWhitespace(raw);
        if (collapsed.Length == 0)
        {
            collapsed = entry.Kind == ClipboardEntryKind.Image ? "（图片）" : "（空）";
        }

        if (maxLength < 1 || collapsed.Length <= maxLength)
        {
            return collapsed;
        }

        var cut = maxLength;
        if (cut > 0 && char.IsHighSurrogate(collapsed[cut - 1]))
        {
            cut--;
        }

        return collapsed[..cut] + "…";
    }

    private static string CollapseWhitespace(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = builder.Length > 0;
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
}

/// <summary>
/// Windows CF_HTML（“HTML Format”）头的解析：从带字节偏移头的载荷中取出 HTML 片段。
/// 不是 CF_HTML 头（没有 StartFragment/EndFragment 偏移）时原样返回去掉首尾空白的文本。
/// </summary>
public static class ClipboardHtmlParser
{
    /// <summary>只在载荷开头这么多字符里寻找头字段。</summary>
    public const int HeaderProbeLength = 16384;

    /// <summary>从 CF_HTML 载荷中提取 HTML 片段；无效偏移时回退到片段注释或原样文本。</summary>
    public static string ExtractFragment(string? rawHtml)
    {
        if (string.IsNullOrEmpty(rawHtml))
        {
            return string.Empty;
        }

        var raw = rawHtml.TrimEnd('\0');
        if (raw.Length == 0)
        {
            return string.Empty;
        }

        var probeLength = Math.Min(raw.Length, HeaderProbeLength);
        var probe = raw.Substring(0, probeLength);
        var startMarker = probe.IndexOf("StartFragment:", StringComparison.Ordinal);
        var endMarker = probe.IndexOf("EndFragment:", StringComparison.Ordinal);
        if (startMarker >= 0 && endMarker > startMarker
            && TryReadOffset(raw, startMarker + "StartFragment:".Length, out var start)
            && TryReadOffset(raw, endMarker + "EndFragment:".Length, out var end))
        {
            var bytes = Encoding.UTF8.GetBytes(raw);
            if (start >= 0 && end >= start && end <= bytes.Length)
            {
                return Encoding.UTF8.GetString(bytes, start, end - start).TrimEnd('\0');
            }
        }

        const string startComment = "<!--StartFragment-->";
        const string endComment = "<!--EndFragment-->";
        var commentStart = raw.IndexOf(startComment, StringComparison.OrdinalIgnoreCase);
        if (commentStart >= 0)
        {
            commentStart += startComment.Length;
            var commentEnd = raw.IndexOf(endComment, commentStart, StringComparison.OrdinalIgnoreCase);
            if (commentEnd > commentStart)
            {
                return raw.Substring(commentStart, commentEnd - commentStart).Trim();
            }
        }

        return raw.Trim();
    }

    private static bool TryReadOffset(string text, int startIndex, out int offset)
    {
        offset = 0;
        var index = startIndex;
        while (index < text.Length && (text[index] == ' ' || text[index] == '\t'))
        {
            index++;
        }

        var digitsStart = index;
        while (index < text.Length && text[index] >= '0' && text[index] <= '9')
        {
            index++;
        }

        if (index == digitsStart)
        {
            return false;
        }

        return int.TryParse(
            text.AsSpan(digitsStart, index - digitsStart),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out offset);
    }
}
