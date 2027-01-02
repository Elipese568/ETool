#nullable enable

using System.Text;

namespace EliTool.Core.Productivity;

/// <summary>合并文本的结果。失败（超限）时 Text 为空串。</summary>
public sealed class ClipboardMergeResult
{
    /// <summary>是否成功生成合并文本（没有可合并项也算成功，Text 为空）。</summary>
    public bool Succeeded { get; init; }

    /// <summary>合并后的文本；失败时为空串。</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>实际参与合并的文本项数。</summary>
    public int IncludedCount { get; init; }

    /// <summary>被跳过的空项 / 非文本项数。</summary>
    public int SkippedCount { get; init; }

    /// <summary>失败原因（中文）；成功时为 null。</summary>
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// 纯文本合并：保持传入顺序，跳过 null / 空串 / 纯空白项（不会留下重复分隔符），
/// 用指定分隔符连接；合并结果按 UTF-8 计超过 2 MiB 时整体失败、不截断。
/// 本类不读写剪贴板、不读写文件。
/// </summary>
public static class ClipboardMergeService
{
    /// <summary>默认分隔符：换行。</summary>
    public const string DefaultSeparator = "\n";

    /// <summary>合并结果的最大字节数（UTF-8）。</summary>
    public const int MaxMergedBytes = ClipboardLimits.MaxMergedBytes;

    /// <summary>
    /// 按传入顺序合并文本。separator 为 null 时使用 <see cref="DefaultSeparator"/>；
    /// 空分隔符合法（直接拼接）。
    /// </summary>
    public static ClipboardMergeResult Merge(IEnumerable<string?>? parts, string? separator = DefaultSeparator)
    {
        var effectiveSeparator = separator ?? DefaultSeparator;
        var separatorBytes = ClipboardLimits.Utf8ByteCount(effectiveSeparator);
        var builder = new StringBuilder();
        var included = 0;
        var skipped = 0;
        long totalBytes = 0;

        if (parts is not null)
        {
            foreach (var part in parts)
            {
                if (string.IsNullOrWhiteSpace(part))
                {
                    skipped++;
                    continue;
                }

                var partBytes = ClipboardLimits.Utf8ByteCount(part);
                var nextBytes = totalBytes + (included > 0 ? separatorBytes : 0) + partBytes;
                if (nextBytes > MaxMergedBytes)
                {
                    return new ClipboardMergeResult
                    {
                        Succeeded = false,
                        IncludedCount = included,
                        SkippedCount = skipped,
                        ErrorMessage = "合并结果超过 2 MiB 上限，未生成合并文本；请减少选中的条目或缩短文本。"
                    };
                }

                if (included > 0)
                {
                    builder.Append(effectiveSeparator);
                }

                builder.Append(part);
                totalBytes = nextBytes;
                included++;
            }
        }

        return new ClipboardMergeResult
        {
            Succeeded = true,
            Text = builder.ToString(),
            IncludedCount = included,
            SkippedCount = skipped
        };
    }

    /// <summary>
    /// 合并条目：文本条目取 Text；HTML 条目取纯文本后备（Text，空白则跳过）；
    /// 图片、文件与空文本条目按空项跳过。顺序即传入顺序。
    /// </summary>
    public static ClipboardMergeResult MergeEntries(IEnumerable<ClipboardEntry?>? entries, string? separator = DefaultSeparator)
    {
        var parts = new List<string?>();
        if (entries is not null)
        {
            foreach (var entry in entries)
            {
                if (entry is null)
                {
                    parts.Add(null);
                    continue;
                }

                parts.Add(entry.Kind switch
                {
                    ClipboardEntryKind.Text => entry.Text,
                    ClipboardEntryKind.Html => entry.Text,
                    _ => null
                });
            }
        }

        return Merge(parts, separator);
    }
}
