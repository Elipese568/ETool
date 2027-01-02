#nullable enable

using System;
using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace EliTool.Core.Text;

/// <summary>
/// JSON 美化（2 空格缩进、LF 换行）与压缩的纯逻辑实现。
/// 使用 <see cref="JsonDocument"/> 解析、<see cref="Utf8JsonWriter"/> 写出：
/// 对象键保持原始顺序（重复键也原样保留），数字字面量按原始文本写出，不经过 double 转换；
/// 非 ASCII 字符（如中文）直接输出，不强制转义成 \uXXXX。
/// 语法错误通过 <see cref="TextCodecStatus.InvalidJson"/> 返回中文说明，不向调用方抛出异常。
/// </summary>
public static class JsonFormatService
{
    /// <summary>单次调用允许的最大输入长度（UTF-16 码元数）；超过时返回 <see cref="TextCodecStatus.InputTooLong"/>。</summary>
    public const int MaxInputCharacters = 2 * 1024 * 1024;

    /// <summary>美化时的缩进空格数。</summary>
    public const int IndentSize = 2;

    /// <summary>允许的最大嵌套深度（与 System.Text.Json 的默认值一致）。</summary>
    public const int MaxDepth = 64;

    private static readonly JsonDocumentOptions ParseOptions = new JsonDocumentOptions
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = MaxDepth
    };

    /// <summary>
    /// 格式化 JSON 文本。<paramref name="indented"/> 为 true 时输出 2 空格缩进的美化结果，
    /// 为 false 时输出去除所有非必要空白的压缩结果。空串或纯空白输入返回
    /// <see cref="TextCodecStatus.EmptyInput"/>；非法 JSON 返回 <see cref="TextCodecStatus.InvalidJson"/>。
    /// </summary>
    public static TextCodecResult Format(string? json, bool indented)
    {
        if (string.IsNullOrEmpty(json))
        {
            return TextCodecResult.Empty();
        }

        if (json.Length > MaxInputCharacters)
        {
            return TextCodecResult.Fail(
                TextCodecStatus.InputTooLong,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "输入过长：最多支持 {0:N0} 个字符，当前为 {1:N0} 个字符，请缩短后重试。",
                    MaxInputCharacters,
                    json.Length));
        }

        // 允许从文件或剪贴板带入的单个前导 BOM；JSON 本身不接受它。
        var text = json;
        if (text[0] == '\uFEFF')
        {
            text = text.Substring(1);
        }

        if (IsJsonWhitespaceOnly(text))
        {
            return TextCodecResult.Empty();
        }

        try
        {
            using var document = JsonDocument.Parse(text, ParseOptions);

            var buffer = new ArrayBufferWriter<byte>(Math.Max(64, text.Length));
            var writerOptions = new JsonWriterOptions
            {
                Indented = indented,
                NewLine = "\n",
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };

            if (indented)
            {
                writerOptions.IndentSize = IndentSize;
            }

            using (var writer = new Utf8JsonWriter(buffer, writerOptions))
            {
                document.RootElement.WriteTo(writer);
                writer.Flush();
            }

            return TextCodecResult.Ok(Encoding.UTF8.GetString(buffer.WrittenSpan));
        }
        catch (JsonException exception)
        {
            return TextCodecResult.Fail(TextCodecStatus.InvalidJson, BuildSyntaxErrorMessage(exception));
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or FormatException or DecoderFallbackException)
        {
            // 例如字符串里出现未配对的代理项转义（"\uD800"）：JSON 能解析，但无法写出为 UTF-8。
            return TextCodecResult.Fail(
                TextCodecStatus.InvalidJson,
                "JSON 无法格式化：字符串中包含无法编码的字符（例如未配对的代理项转义）。" + exception.Message);
        }
    }

    /// <summary>美化 JSON：2 空格缩进、LF 换行。</summary>
    public static TextCodecResult Beautify(string? json) => Format(json, indented: true);

    /// <summary>压缩 JSON：去除所有非必要空白。</summary>
    public static TextCodecResult Minify(string? json) => Format(json, indented: false);

    /// <summary>格式化的 Try 风格封装：成功返回 true 并给出结果文本；失败时给出中文错误。</summary>
    public static bool TryFormat(string? json, bool indented, out string? value, out string? error)
    {
        var result = Format(json, indented);
        if (result.Success)
        {
            value = result.Value;
            error = null;
            return true;
        }

        value = null;
        error = result.Error;
        return false;
    }

    private static bool IsJsonWhitespaceOnly(string text)
    {
        foreach (var character in text)
        {
            if (character is not (' ' or '\t' or '\r' or '\n'))
            {
                return false;
            }
        }

        return true;
    }

    private static string BuildSyntaxErrorMessage(JsonException exception)
    {
        var line = (exception.LineNumber ?? 0) + 1;
        var column = (exception.BytePositionInLine ?? 0) + 1;

        // .NET 会在 Message 末尾追加 " LineNumber: x | BytePositionInLine: y."，这里去掉以免重复。
        var detail = exception.Message;
        var suffixStart = detail.LastIndexOf(" LineNumber:", StringComparison.Ordinal);
        if (suffixStart > 0)
        {
            detail = detail.Substring(0, suffixStart);
        }

        return string.Format(
            CultureInfo.InvariantCulture,
            "JSON 格式无效：第 {0} 行第 {1} 列附近。{2}",
            line,
            column,
            detail);
    }
}
