#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace EliTool.Core.Text;

/// <summary>
/// 文本编码工具的纯逻辑实现：标准 Base64（UTF-8）编解码、RFC 3986 URL 百分号编解码，
/// 以及从任意文本中提取 http/https URL。
/// 所有方法都不访问 UI、文件或网络；可预期的失败都通过返回值表达，不向调用方抛出异常。
/// </summary>
public static class Base64UrlCodec
{
    /// <summary>单次调用允许的最大输入长度（UTF-16 码元数）；超过时返回 <see cref="TextCodecStatus.InputTooLong"/>。</summary>
    public const int MaxInputCharacters = 2 * 1024 * 1024;

    /// <summary>URL 提取最多输出的链接条数。</summary>
    public const int MaxExtractedUrlCount = 500;

    /// <summary>URL 提取允许的单条链接最大长度（字符）；更长的候选会被跳过。</summary>
    public const int MaxExtractedUrlLength = 2048;

    /// <summary>URL 提取接受的最短链接长度（不含）：短于或等于该长度的候选会被忽略。</summary>
    public const int MinUrlLengthExclusive = 10;

    private const string UpperHexDigits = "0123456789ABCDEF";

    // 这些字符在链接内部出现时结束候选（空白与控制字符另行判断）。
    // 半角引号、尖括号、反引号、反斜杠、脱字符、竖线和花括号不是合法的 URL 字符；
    // 全角标点用于在中文行文里正确截断链接。
    private const string UrlTerminators = "\"'<>`\\^|{}，。；：！？、（）【】《》〈〉「」『』“”‘’…—～·";

    // 链接末尾常见、但通常不属于链接本身的半角标点。
    private const string TrailingUrlPunctuation = ".,;:!?";

    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private const string InvalidUnicodeMessage = "输入包含无法编码为 UTF-8 的字符（例如未配对的 UTF-16 代理项），请检查文本内容后重试。";

    private const string InvalidBase64Message = "Base64 解码失败：内容不是有效的标准 Base64。仅支持 A-Z、a-z、0-9、+、/ 和 = 填充，不支持 URL-safe 的 - 与 _ 变体。";

    private const string InvalidUtf8Message = "Base64 解码成功，但得到的字节不是有效的 UTF-8 文本，无法按文本显示。";

    #region Base64

    /// <summary>
    /// 把文本按 UTF-8 编码为标准 Base64（带 = 填充、不换行）。
    /// 空输入返回 <see cref="TextCodecStatus.EmptyInput"/> 且结果为空串。
    /// </summary>
    public static TextCodecResult EncodeBase64(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return TextCodecResult.Empty();
        }

        if (text.Length > MaxInputCharacters)
        {
            return TextCodecResult.Fail(TextCodecStatus.InputTooLong, BuildTooLongMessage(text.Length));
        }

        try
        {
            var bytes = StrictUtf8.GetBytes(text);
            return TextCodecResult.Ok(Convert.ToBase64String(bytes));
        }
        catch (EncoderFallbackException)
        {
            return TextCodecResult.Fail(TextCodecStatus.InvalidUnicode, InvalidUnicodeMessage);
        }
    }

    /// <summary>
    /// 解码标准 Base64 文本：先忽略所有空白字符，再把解码出的字节按严格 UTF-8 还原为文本。
    /// 非法 Base64 返回 <see cref="TextCodecStatus.InvalidBase64"/>；
    /// 字节不是合法 UTF-8 时返回 <see cref="TextCodecStatus.InvalidUtf8"/>，不会用替换字符掩盖错误。
    /// 空串或只含空白的输入返回 <see cref="TextCodecStatus.EmptyInput"/> 且结果为空串。
    /// </summary>
    public static TextCodecResult DecodeBase64(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return TextCodecResult.Empty();
        }

        if (text.Length > MaxInputCharacters)
        {
            return TextCodecResult.Fail(TextCodecStatus.InputTooLong, BuildTooLongMessage(text.Length));
        }

        var clean = RemoveWhitespace(text);
        if (clean.Length == 0)
        {
            return TextCodecResult.Empty();
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(clean);
        }
        catch (FormatException)
        {
            return TextCodecResult.Fail(TextCodecStatus.InvalidBase64, InvalidBase64Message);
        }

        try
        {
            return TextCodecResult.Ok(StrictUtf8.GetString(bytes));
        }
        catch (DecoderFallbackException)
        {
            return TextCodecResult.Fail(TextCodecStatus.InvalidUtf8, InvalidUtf8Message);
        }
    }

    private static string RemoveWhitespace(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (!char.IsWhiteSpace(character))
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    #endregion

    #region URL 百分号编码

    /// <summary>
    /// 按 RFC 3986 对文本做百分号编码：仅 A-Z、a-z、0-9、-、_、.、~ 保持原样，
    /// 其余字符按 UTF-8 字节写成 %XX（大写十六进制）；空格编码为 %20。
    /// </summary>
    public static TextCodecResult EncodeUrl(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return TextCodecResult.Empty();
        }

        if (text.Length > MaxInputCharacters)
        {
            return TextCodecResult.Fail(TextCodecStatus.InputTooLong, BuildTooLongMessage(text.Length));
        }

        byte[] bytes;
        try
        {
            bytes = StrictUtf8.GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            return TextCodecResult.Fail(TextCodecStatus.InvalidUnicode, InvalidUnicodeMessage);
        }

        var builder = new StringBuilder(bytes.Length * 3);
        foreach (var value in bytes)
        {
            if (IsUnreserved(value))
            {
                builder.Append((char)value);
            }
            else
            {
                builder.Append('%');
                builder.Append(UpperHexDigits[value >> 4]);
                builder.Append(UpperHexDigits[value & 0x0F]);
            }
        }

        return TextCodecResult.Ok(builder.ToString());
    }

    /// <summary>
    /// 解码百分号编码文本：%XX（十六进制大小写均可）还原为字节，+ 按表单语义还原为空格。
    /// 后面不是两位十六进制的 % 原样保留。合并后的字节序列按 UTF-8 解码；
    /// 无法解码的字节序列使用替换字符 U+FFFD，不抛出异常。
    /// </summary>
    public static TextCodecResult DecodeUrl(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return TextCodecResult.Empty();
        }

        if (text.Length > MaxInputCharacters)
        {
            return TextCodecResult.Fail(TextCodecStatus.InputTooLong, BuildTooLongMessage(text.Length));
        }

        var bytes = new List<byte>(text.Length);
        var index = 0;

        while (index < text.Length)
        {
            var character = text[index];

            if (character == '+')
            {
                bytes.Add(0x20);
                index++;
                continue;
            }

            if (character == '%'
                && index + 2 < text.Length
                && TryParseHexDigit(text[index + 1], out var high)
                && TryParseHexDigit(text[index + 2], out var low))
            {
                bytes.Add((byte)((high << 4) | low));
                index += 3;
                continue;
            }

            AppendRawCharacter(bytes, text, ref index);
        }

        // Encoding.UTF8 的默认解码使用替换回退：非法 UTF-8 字节变成 U+FFFD，而不是抛异常。
        return TextCodecResult.Ok(Encoding.UTF8.GetString(bytes.ToArray()));
    }

    private static bool IsUnreserved(byte value) =>
        (value >= (byte)'A' && value <= (byte)'Z')
        || (value >= (byte)'a' && value <= (byte)'z')
        || (value >= (byte)'0' && value <= (byte)'9')
        || value == (byte)'-'
        || value == (byte)'_'
        || value == (byte)'.'
        || value == (byte)'~';

    private static bool TryParseHexDigit(char character, out int value)
    {
        if (character >= '0' && character <= '9')
        {
            value = character - '0';
            return true;
        }

        if (character >= 'a' && character <= 'f')
        {
            value = character - 'a' + 10;
            return true;
        }

        if (character >= 'A' && character <= 'F')
        {
            value = character - 'A' + 10;
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>把原文中一个未转义的字符按 UTF-8 写入字节列表；未配对的代理项按 U+FFFD 处理。</summary>
    private static void AppendRawCharacter(List<byte> bytes, string text, ref int index)
    {
        var character = text[index];

        if (character < 0x80)
        {
            bytes.Add((byte)character);
            index++;
            return;
        }

        if (char.IsHighSurrogate(character) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
        {
            AppendCodePoint(bytes, char.ConvertToUtf32(character, text[index + 1]));
            index += 2;
            return;
        }

        AppendCodePoint(bytes, char.IsSurrogate(character) ? 0xFFFD : character);
        index++;
    }

    private static void AppendCodePoint(List<byte> bytes, int codePoint)
    {
        if (codePoint < 0x800)
        {
            bytes.Add((byte)(0xC0 | (codePoint >> 6)));
            bytes.Add((byte)(0x80 | (codePoint & 0x3F)));
        }
        else if (codePoint < 0x10000)
        {
            bytes.Add((byte)(0xE0 | (codePoint >> 12)));
            bytes.Add((byte)(0x80 | ((codePoint >> 6) & 0x3F)));
            bytes.Add((byte)(0x80 | (codePoint & 0x3F)));
        }
        else
        {
            bytes.Add((byte)(0xF0 | (codePoint >> 18)));
            bytes.Add((byte)(0x80 | ((codePoint >> 12) & 0x3F)));
            bytes.Add((byte)(0x80 | ((codePoint >> 6) & 0x3F)));
            bytes.Add((byte)(0x80 | (codePoint & 0x3F)));
        }
    }

    #endregion

    #region URL 提取

    /// <summary>
    /// 从任意文本中提取 http:// 与 https:// 链接（协议名不区分大小写），每行输出一条。
    /// 链接在空白、控制字符或引号、尖括号、花括号、中文标点等处结束；
    /// 末尾常见的半角标点与不配对的右括号会被去掉。
    /// 长度不超过 <see cref="MinUrlLengthExclusive"/> 的候选会被忽略，
    /// 超过 <see cref="MaxExtractedUrlLength"/> 的候选会被跳过并计入 <see cref="UrlExtractionResult.SkippedCount"/>，
    /// 最多输出 <see cref="MaxExtractedUrlCount"/> 条（此时 <see cref="UrlExtractionResult.LimitReached"/> 为 true）。
    /// </summary>
    public static UrlExtractionResult ExtractUrls(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return UrlExtractionResult.Empty();
        }

        if (text.Length > MaxInputCharacters)
        {
            return UrlExtractionResult.Failed(TextCodecStatus.InputTooLong, BuildTooLongMessage(text.Length));
        }

        var urls = new List<string>();
        var skippedCount = 0;
        var limitReached = false;
        var searchFrom = 0;

        while (searchFrom < text.Length && TryFindNextUrl(text, searchFrom, out var schemeStart, out var bodyStart))
        {
            var end = bodyStart;
            while (end < text.Length && !IsUrlTerminator(text[end]))
            {
                end++;
            }

            var candidateEnd = TrimTrailingUrlPunctuation(text, schemeStart, end);
            var candidateLength = candidateEnd - schemeStart;

            if (candidateLength > MinUrlLengthExclusive)
            {
                if (candidateLength > MaxExtractedUrlLength)
                {
                    skippedCount++;
                }
                else if (urls.Count >= MaxExtractedUrlCount)
                {
                    limitReached = true;
                    break;
                }
                else
                {
                    urls.Add(text.Substring(schemeStart, candidateLength));
                }
            }

            searchFrom = Math.Max(end, schemeStart + 1);
        }

        return new UrlExtractionResult(
            true,
            urls,
            string.Join("\n", urls),
            TextCodecStatus.Success,
            null,
            skippedCount,
            limitReached);
    }

    private static bool TryFindNextUrl(string text, int startIndex, out int schemeStart, out int bodyStart)
    {
        var index = startIndex;
        while (index < text.Length)
        {
            var found = text.IndexOf("http", index, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                break;
            }

            if (IsSchemeBoundary(text, found) && TryMatchScheme(text, found, out bodyStart))
            {
                schemeStart = found;
                return true;
            }

            index = found + 1;
        }

        schemeStart = -1;
        bodyStart = -1;
        return false;
    }

    /// <summary>协议名前面不能紧跟 ASCII 字母或数字，避免把 xhttps:// 这类字符串当成链接。</summary>
    private static bool IsSchemeBoundary(string text, int index)
    {
        if (index == 0)
        {
            return true;
        }

        var previous = text[index - 1];
        var isAsciiLetterOrDigit =
            (previous >= 'a' && previous <= 'z')
            || (previous >= 'A' && previous <= 'Z')
            || (previous >= '0' && previous <= '9');
        return !isAsciiLetterOrDigit;
    }

    /// <summary>从 <paramref name="index"/> 处的 http 开始匹配 http:// 或 https://，并给出链接主体起点。</summary>
    private static bool TryMatchScheme(string text, int index, out int bodyStart)
    {
        var cursor = index + 4;
        if (cursor < text.Length && (text[cursor] == 's' || text[cursor] == 'S'))
        {
            cursor++;
        }

        if (cursor + 2 < text.Length && text[cursor] == ':' && text[cursor + 1] == '/' && text[cursor + 2] == '/')
        {
            bodyStart = cursor + 3;
            return true;
        }

        bodyStart = -1;
        return false;
    }

    private static bool IsUrlTerminator(char character)
    {
        if (char.IsWhiteSpace(character) || char.IsControl(character))
        {
            return true;
        }

        return UrlTerminators.IndexOf(character) >= 0;
    }

    /// <summary>
    /// 去掉链接末尾的常见标点；右括号、右方括号只有在多出来（没有与之配对的左括号）时才去掉。
    /// 括号配对在一次线性扫描里统计，避免超长候选上的重复扫描。
    /// </summary>
    private static int TrimTrailingUrlPunctuation(string text, int start, int end)
    {
        var roundBalance = 0;
        var squareBalance = 0;

        for (var index = start; index < end; index++)
        {
            switch (text[index])
            {
                case '(':
                    roundBalance++;
                    break;
                case ')':
                    roundBalance--;
                    break;
                case '[':
                    squareBalance++;
                    break;
                case ']':
                    squareBalance--;
                    break;
            }
        }

        while (end > start)
        {
            var last = text[end - 1];

            if (TrailingUrlPunctuation.IndexOf(last) >= 0)
            {
                end--;
                continue;
            }

            if (last == ')' && roundBalance < 0)
            {
                end--;
                roundBalance++;
                continue;
            }

            if (last == ']' && squareBalance < 0)
            {
                end--;
                squareBalance++;
                continue;
            }

            break;
        }

        return end;
    }

    #endregion

    private static string BuildTooLongMessage(int actualLength) =>
        string.Format(
            CultureInfo.InvariantCulture,
            "输入过长：最多支持 {0:N0} 个字符，当前为 {1:N0} 个字符，请缩短后重试。",
            MaxInputCharacters,
            actualLength);
}

/// <summary>文本编码与 JSON 处理共用的状态码。</summary>
public enum TextCodecStatus
{
    /// <summary>处理成功，结果可用。</summary>
    Success = 0,

    /// <summary>没有可处理的输入（空串，或 Base64 解码时只有空白）。</summary>
    EmptyInput,

    /// <summary>输入超过允许的最大字符数。</summary>
    InputTooLong,

    /// <summary>不是有效的标准 Base64 文本。</summary>
    InvalidBase64,

    /// <summary>Base64 解码后的字节不是有效的 UTF-8 文本。</summary>
    InvalidUtf8,

    /// <summary>输入包含无法编码为 UTF-8 的字符（例如未配对的 UTF-16 代理项）。</summary>
    InvalidUnicode,

    /// <summary>不是有效的 JSON 文本。</summary>
    InvalidJson
}

/// <summary>文本编码或 JSON 处理的结果：<see cref="Value"/> 是成功时的结果，<see cref="Error"/> 是可直接展示的中文错误。</summary>
public readonly record struct TextCodecResult(bool Success, string Value, TextCodecStatus Status, string? Error)
{
    /// <summary>生成成功结果。</summary>
    public static TextCodecResult Ok(string value) => new(true, value, TextCodecStatus.Success, null);

    /// <summary>空输入：没有结果，但也不是错误。</summary>
    public static TextCodecResult Empty() => new(true, string.Empty, TextCodecStatus.EmptyInput, null);

    /// <summary>生成失败结果；<paramref name="error"/> 为可直接展示的中文说明。</summary>
    public static TextCodecResult Fail(TextCodecStatus status, string error) => new(false, string.Empty, status, error);
}

/// <summary>从任意文本中提取 http/https URL 的结果。</summary>
/// <param name="Success">是否完成了扫描（输入过长时为 false）。</param>
/// <param name="Urls">按出现顺序提取到的链接。</param>
/// <param name="Text">与 <paramref name="Urls"/> 对应的文本，每行一条。</param>
/// <param name="Status">扫描状态。</param>
/// <param name="Error">失败时的中文说明；成功时为 null。</param>
/// <param name="SkippedCount">因超过 <see cref="Base64UrlCodec.MaxExtractedUrlLength"/> 而被跳过的候选数量。</param>
/// <param name="LimitReached">是否因为达到 <see cref="Base64UrlCodec.MaxExtractedUrlCount"/> 条上限而提前结束。</param>
public readonly record struct UrlExtractionResult(
    bool Success,
    IReadOnlyList<string> Urls,
    string Text,
    TextCodecStatus Status,
    string? Error,
    int SkippedCount,
    bool LimitReached)
{
    /// <summary>空输入：没有链接，但也不是错误。</summary>
    public static UrlExtractionResult Empty() =>
        new(true, Array.Empty<string>(), string.Empty, TextCodecStatus.EmptyInput, null, 0, false);

    /// <summary>扫描失败（目前只有输入过长一种情况）。</summary>
    public static UrlExtractionResult Failed(TextCodecStatus status, string error) =>
        new(false, Array.Empty<string>(), string.Empty, status, error, 0, false);
}
