#nullable enable

using System.Globalization;
using System.Text;

namespace EliTool.Core.Translation;

/// <summary>
/// 翻译历史与生词本的导出：RFC 4180 CSV、Anki TSV、UTF-8 BOM 与公式注入防护。
/// 纯函数、无文件 I/O：页面拿到字节后自行写入用户选择的文件，测试也可直接断言文本/字节。
/// </summary>
public static class TranslationExportService
{
    public const string HistoryCsvHeader = "Id,SourceText,TranslatedText,SourceLanguage,TargetLanguage,EngineName,CreatedAt";

    public const string VocabularyCsvHeader = "Word,Phonetic,Meaning,Note";

    private const string CsvLineBreak = "\r\n";

    /// <summary>
    /// 按 RFC 4180 转义一个 CSV 字段：含逗号、双引号或换行的字段用双引号包裹，内部双引号写两遍；
    /// 以 = + - @ 开头的字段先前置单引号，避免被表格软件当成公式执行。
    /// </summary>
    public static string EscapeCsvField(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var text = GuardFormula(value);
        if (text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0)
        {
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        return text;
    }

    /// <summary>
    /// 转义 Anki TSV 的一个字段：同样前置公式注入防护；制表符与换行会破坏 TSV 的列/行结构，
    /// 因此折叠成单个空格（Anki 的 TSV 没有 CSV 那样的引号转义）。
    /// </summary>
    public static string EscapeTsvField(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var text = GuardFormula(value);
        return text.Replace("\r\n", " ")
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace('\t', ' ');
    }

    private static string GuardFormula(string value) =>
        value.Length > 0 && value[0] is '=' or '+' or '-' or '@' ? "'" + value : value;

    /// <summary>翻译历史 CSV 文本（不含 BOM，CRLF 行尾，含表头，末行带换行）。</summary>
    public static string ExportHistoryCsv(IEnumerable<TranslationHistoryRecord>? records)
    {
        var builder = new StringBuilder();
        builder.Append(HistoryCsvHeader).Append(CsvLineBreak);

        if (records is not null)
        {
            foreach (var record in records)
            {
                if (record is null)
                {
                    continue;
                }

                builder.Append(EscapeCsvField(record.Id)).Append(',')
                    .Append(EscapeCsvField(record.SourceText)).Append(',')
                    .Append(EscapeCsvField(record.TranslatedText)).Append(',')
                    .Append(EscapeCsvField(record.SourceLanguage)).Append(',')
                    .Append(EscapeCsvField(record.TargetLanguage)).Append(',')
                    .Append(EscapeCsvField(record.EngineName)).Append(',')
                    .Append(EscapeCsvField(record.CreatedAt == default
                        ? string.Empty
                        : record.CreatedAt.ToString("O", CultureInfo.InvariantCulture)))
                    .Append(CsvLineBreak);
            }
        }

        return builder.ToString();
    }

    /// <summary>翻译历史 CSV 字节（UTF-8 带 BOM，便于 Excel 正确识别中文）。</summary>
    public static byte[] ExportHistoryCsvBytes(IEnumerable<TranslationHistoryRecord>? records) =>
        EncodeUtf8WithBom(ExportHistoryCsv(records));

    /// <summary>生词本 CSV 文本（列：Word,Phonetic,Meaning,Note；不含 BOM，CRLF 行尾，含表头）。</summary>
    public static string ExportVocabularyCsv(IEnumerable<VocabularyEntry>? entries)
    {
        var builder = new StringBuilder();
        builder.Append(VocabularyCsvHeader).Append(CsvLineBreak);

        if (entries is not null)
        {
            foreach (var entry in entries)
            {
                if (entry is null)
                {
                    continue;
                }

                builder.Append(EscapeCsvField(entry.Word)).Append(',')
                    .Append(EscapeCsvField(entry.Phonetic)).Append(',')
                    .Append(EscapeCsvField(entry.Meaning)).Append(',')
                    .Append(EscapeCsvField(entry.Note))
                    .Append(CsvLineBreak);
            }
        }

        return builder.ToString();
    }

    /// <summary>生词本 CSV 字节（UTF-8 带 BOM）。</summary>
    public static byte[] ExportVocabularyCsvBytes(IEnumerable<VocabularyEntry>? entries) =>
        EncodeUtf8WithBom(ExportVocabularyCsv(entries));

    /// <summary>
    /// 生词本 Anki TSV 文本：每行四列 word / phonetic / 释义 / 备注，制表符分隔，无表头，CRLF 行尾。
    /// 字段内的制表符/换行会折叠为空格；以 = + - @ 开头的字段同样前置单引号。
    /// </summary>
    public static string ExportVocabularyAnkiTsv(IEnumerable<VocabularyEntry>? entries)
    {
        if (entries is null)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var entry in entries)
        {
            if (entry is null)
            {
                continue;
            }

            builder.Append(EscapeTsvField(entry.Word)).Append('\t')
                .Append(EscapeTsvField(entry.Phonetic)).Append('\t')
                .Append(EscapeTsvField(entry.Meaning)).Append('\t')
                .Append(EscapeTsvField(entry.Note))
                .Append(CsvLineBreak);
        }

        return builder.ToString();
    }

    /// <summary>生词本 Anki TSV 字节（UTF-8 带 BOM）。</summary>
    public static byte[] ExportVocabularyAnkiTsvBytes(IEnumerable<VocabularyEntry>? entries) =>
        EncodeUtf8WithBom(ExportVocabularyAnkiTsv(entries));

    /// <summary>把文本编码为 UTF-8 并在开头加上 EF BB BF 三字节 BOM。</summary>
    public static byte[] EncodeUtf8WithBom(string? text)
    {
        var body = Encoding.UTF8.GetBytes(text ?? string.Empty);
        var preamble = Encoding.UTF8.GetPreamble();
        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }
}
