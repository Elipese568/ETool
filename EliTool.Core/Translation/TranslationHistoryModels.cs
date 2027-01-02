#nullable enable

namespace EliTool.Core.Translation;

/// <summary>
/// 一条翻译历史记录：源文、译文、源/目标语言、引擎与时间。
/// 默认不会自动写入；由调用方（T11 的“保存到历史”开关或 T12 的测试）显式 Append。
/// </summary>
public sealed class TranslationHistoryRecord
{
    public string Id { get; set; } = string.Empty;

    public string SourceText { get; set; } = string.Empty;

    public string TranslatedText { get; set; } = string.Empty;

    public string SourceLanguage { get; set; } = string.Empty;

    public string TargetLanguage { get; set; } = string.Empty;

    public string EngineName { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>生词本条目：单词、音标、释义与备注。</summary>
public sealed class VocabularyEntry
{
    public string Id { get; set; } = string.Empty;

    public string Word { get; set; } = string.Empty;

    public string Phonetic { get; set; } = string.Empty;

    public string Meaning { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>词典中的一条释义（可带例句）。</summary>
public sealed class DictionaryDefinitionItem
{
    public string Definition { get; init; } = string.Empty;

    public string Example { get; init; } = string.Empty;

    public bool HasExample => Example.Length > 0;
}

/// <summary>按词性分组的一组释义。</summary>
public sealed class DictionaryMeaningGroup
{
    public string PartOfSpeech { get; init; } = string.Empty;

    public IReadOnlyList<DictionaryDefinitionItem> Definitions { get; init; } = Array.Empty<DictionaryDefinitionItem>();
}

/// <summary>一次英文词典查询的结果：成功时带音标与词义，失败时 ErrorMessage 为友好的中文提示。</summary>
public sealed class DictionaryLookupResult
{
    public bool Success { get; init; }

    public string Word { get; init; } = string.Empty;

    /// <summary>API 提供的通用音标（未区分美/英时使用）。</summary>
    public string Phonetic { get; init; } = string.Empty;

    public string UsPhonetic { get; init; } = string.Empty;

    public string UkPhonetic { get; init; } = string.Empty;

    public IReadOnlyList<DictionaryMeaningGroup> Meanings { get; init; } = Array.Empty<DictionaryMeaningGroup>();

    public string ErrorMessage { get; init; } = string.Empty;

    /// <summary>界面展示用音标：尽量同时显示美/英，只有其一时显示对应标签，否则显示通用音标。</summary>
    public string PhoneticDisplay
    {
        get
        {
            if (UsPhonetic.Length > 0 && UkPhonetic.Length > 0)
            {
                return $"美 {UsPhonetic} · 英 {UkPhonetic}";
            }

            if (UsPhonetic.Length > 0)
            {
                return $"美 {UsPhonetic}";
            }

            if (UkPhonetic.Length > 0)
            {
                return $"英 {UkPhonetic}";
            }

            return Phonetic;
        }
    }

    /// <summary>把词义压成一段可放进生词本“释义”字段的文本（每个词性最多取前两条释义）。</summary>
    public string MeaningSummary
    {
        get
        {
            if (Meanings.Count == 0)
            {
                return string.Empty;
            }

            var parts = new List<string>(Meanings.Count);
            foreach (var group in Meanings)
            {
                var definitions = new List<string>();
                foreach (var definition in group.Definitions)
                {
                    definitions.Add(definition.Definition);
                    if (definitions.Count >= 2)
                    {
                        break;
                    }
                }

                if (definitions.Count == 0)
                {
                    continue;
                }

                var prefix = group.PartOfSpeech.Length > 0 ? group.PartOfSpeech + ": " : string.Empty;
                parts.Add(prefix + string.Join("; ", definitions));
            }

            return string.Join("\n", parts);
        }
    }

    public static DictionaryLookupResult Fail(string errorMessage) => new()
    {
        Success = false,
        ErrorMessage = errorMessage ?? string.Empty
    };
}
