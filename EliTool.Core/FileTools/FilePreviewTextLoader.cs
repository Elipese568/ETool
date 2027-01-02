#nullable enable

using System.Text;

namespace EliTool.Core.FileTools;

/// <summary>
/// 文本 / 代码 / Markdown 的只读加载与解码：
/// 按 Unicode BOM 识别 UTF-8、UTF-16 LE/BE、UTF-32 LE/BE；无 BOM 时按 UTF-8 解码，
/// 非法字节用替换字符 � 回退；最多读取前 1 MB、显示前 5000 行，并如实报告截断。
/// 不写回文件，也不做任何 Markdown 富文本渲染。
/// </summary>
public static class FilePreviewTextLoader
{
    /// <summary>一次最多读取的字节数：1 MB。</summary>
    public const int MaxBytes = 1024 * 1024;

    /// <summary>最多显示的文本行数。</summary>
    public const int MaxLines = 5000;

    /// <summary>非法字节回退时使用的替换字符。</summary>
    public const string ReplacementCharacter = "�";

    private enum TextEncodingKind
    {
        Utf8,
        Utf16Le,
        Utf16Be,
        Utf32Le,
        Utf32Be
    }

    /// <summary>
    /// 只读打开并加载文本文件。最多读取 MaxBytes + 1 个字节以判断是否截断，
    /// 实际交给解码器的是前 MaxBytes 个字节。文件 IO 异常与取消会原样抛出，由调用方转为中文提示。
    /// </summary>
    public static async Task<FilePreviewTextResult> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("未指定文件路径。", nameof(path));
        }

        await using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        long fileSize = -1;
        try
        {
            fileSize = stream.Length;
        }
        catch (NotSupportedException)
        {
            // 流不支持 Length 时按已读入字节数报告大小。
        }

        byte[] buffer = new byte[MaxBytes + 1];
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            total += read;
        }

        cancellationToken.ThrowIfCancellationRequested();
        bool truncatedAtRead = total > MaxBytes;
        int used = Math.Min(total, MaxBytes);
        return Decode(buffer.AsSpan(0, used), fileSize, truncatedAtRead);
    }

    /// <summary>
    /// 纯解码：BOM 识别、严格解码失败后以替换字符回退、行数截断。
    /// <paramref name="truncatedAtRead"/> 为 true 时先裁掉末尾被切断的不完整字符，避免把截断误报为非法字节。
    /// </summary>
    public static FilePreviewTextResult Decode(ReadOnlySpan<byte> data, long fileSizeBytes = -1, bool truncatedAtRead = false)
    {
        TextEncodingKind kind = TextEncodingKind.Utf8;
        int bomLength = 0;
        string encodingLabel = "UTF-8";

        if (data.Length >= 4 && data[0] == 0x00 && data[1] == 0x00 && data[2] == 0xFE && data[3] == 0xFF)
        {
            kind = TextEncodingKind.Utf32Be;
            bomLength = 4;
            encodingLabel = "UTF-32 BE（BOM）";
        }
        else if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xFE && data[2] == 0x00 && data[3] == 0x00)
        {
            kind = TextEncodingKind.Utf32Le;
            bomLength = 4;
            encodingLabel = "UTF-32 LE（BOM）";
        }
        else if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
        {
            kind = TextEncodingKind.Utf8;
            bomLength = 3;
            encodingLabel = "UTF-8（BOM）";
        }
        else if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
        {
            kind = TextEncodingKind.Utf16Le;
            bomLength = 2;
            encodingLabel = "UTF-16 LE（BOM）";
        }
        else if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
        {
            kind = TextEncodingKind.Utf16Be;
            bomLength = 2;
            encodingLabel = "UTF-16 BE（BOM）";
        }

        ReadOnlySpan<byte> payload = data.Slice(bomLength);
        if (truncatedAtRead)
        {
            payload = TrimIncompleteTrailingBytes(payload, kind);
        }

        string text;
        bool hadInvalidBytes = false;
        try
        {
            text = CreateStrictEncoding(kind).GetString(payload);
        }
        catch (DecoderFallbackException)
        {
            hadInvalidBytes = true;
            text = CreateReplacementEncoding(kind).GetString(payload);
        }

        bool truncatedByLines = false;
        if (CountLines(text) > MaxLines)
        {
            text = TakeFirstLines(text, MaxLines);
            truncatedByLines = true;
        }

        long effectiveFileSize = fileSizeBytes < 0 ? data.Length : Math.Max(fileSizeBytes, data.Length);
        string encodingName = hadInvalidBytes
            ? encodingLabel + "；含无法解码的字节，已替换为 " + ReplacementCharacter
            : encodingLabel;

        return new FilePreviewTextResult
        {
            Text = text,
            EncodingName = encodingName,
            FileSizeBytes = effectiveFileSize,
            BytesRead = data.Length,
            LineCount = CountLines(text),
            IsTruncatedByBytes = truncatedAtRead,
            IsTruncatedByLines = truncatedByLines,
            HadInvalidBytes = hadInvalidBytes
        };
    }

    /// <summary>按 \n 统计逻辑行数：末尾换行不额外算一行，空串为 0 行。</summary>
    public static int CountLines(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        int newlines = 0;
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '\n')
            {
                newlines++;
            }
        }

        return newlines + (text[text.Length - 1] == '\n' ? 0 : 1);
    }

    private static string TakeFirstLines(string text, int maxLines)
    {
        if (maxLines <= 0)
        {
            return string.Empty;
        }

        int seen = 0;
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '\n')
            {
                seen++;
                if (seen == maxLines)
                {
                    return text.Substring(0, index + 1);
                }
            }
        }

        return text;
    }

    private static Encoding CreateStrictEncoding(TextEncodingKind kind)
    {
        return kind switch
        {
            TextEncodingKind.Utf16Le => new UnicodeEncoding(false, false, true),
            TextEncodingKind.Utf16Be => new UnicodeEncoding(true, false, true),
            TextEncodingKind.Utf32Le => new UTF32Encoding(false, false, true),
            TextEncodingKind.Utf32Be => new UTF32Encoding(true, false, true),
            _ => new UTF8Encoding(false, true)
        };
    }

    private static Encoding CreateReplacementEncoding(TextEncodingKind kind)
    {
        return kind switch
        {
            TextEncodingKind.Utf16Le => new UnicodeEncoding(false, false, false),
            TextEncodingKind.Utf16Be => new UnicodeEncoding(true, false, false),
            TextEncodingKind.Utf32Le => new UTF32Encoding(false, false, false),
            TextEncodingKind.Utf32Be => new UTF32Encoding(true, false, false),
            _ => new UTF8Encoding(false, false)
        };
    }

    private static ReadOnlySpan<byte> TrimIncompleteTrailingBytes(ReadOnlySpan<byte> payload, TextEncodingKind kind)
    {
        switch (kind)
        {
            case TextEncodingKind.Utf8:
            {
                int continuationCount = 0;
                int index = payload.Length - 1;
                while (index >= 0 && (payload[index] & 0xC0) == 0x80 && continuationCount < 3)
                {
                    index--;
                    continuationCount++;
                }

                if (index < 0)
                {
                    return payload.Slice(0, payload.Length - continuationCount);
                }

                byte lead = payload[index];
                int expected;
                if (lead < 0x80)
                {
                    expected = 1;
                }
                else if ((lead & 0xE0) == 0xC0)
                {
                    expected = 2;
                }
                else if ((lead & 0xF0) == 0xE0)
                {
                    expected = 3;
                }
                else if ((lead & 0xF8) == 0xF0)
                {
                    expected = 4;
                }
                else
                {
                    expected = 0;
                }

                if (expected == 0)
                {
                    return payload;
                }

                int trim = continuationCount;
                if (trim + 1 < expected)
                {
                    trim++;
                }

                return payload.Slice(0, payload.Length - trim);
            }

            case TextEncodingKind.Utf16Le:
            case TextEncodingKind.Utf16Be:
            {
                if ((payload.Length & 1) != 0)
                {
                    payload = payload.Slice(0, payload.Length - 1);
                }

                if (payload.Length >= 2)
                {
                    ushort last = kind == TextEncodingKind.Utf16Le
                        ? (ushort)(payload[payload.Length - 2] | (payload[payload.Length - 1] << 8))
                        : (ushort)(payload[payload.Length - 1] | (payload[payload.Length - 2] << 8));
                    if (last >= 0xD800 && last <= 0xDBFF)
                    {
                        payload = payload.Slice(0, payload.Length - 2);
                    }
                }

                return payload;
            }

            case TextEncodingKind.Utf32Le:
            case TextEncodingKind.Utf32Be:
                return payload.Slice(0, payload.Length - (payload.Length % 4));

            default:
                return payload;
        }
    }
}
