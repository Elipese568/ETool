#nullable enable

using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EliTool.Core.Translation;

/// <summary>
/// 英文词典查询：调用 Free Dictionary API（api.dictionaryapi.dev）的 /api/v2/entries/en/{word}。
/// 只有显式调用 <see cref="LookupAsync"/> 才会发起网络请求；本服务不自动查询，也不做朗读/TTS。
/// 可用 HttpClient 或 HttpMessageHandler 构造，测试时注入假 handler，不联网。
/// </summary>
public sealed class EnglishDictionaryService
{
    public const int MinWordLength = 2;
    public const int MaxWordLength = 36;
    public const string EndpointPrefix = "https://api.dictionaryapi.dev/api/v2/entries/en/";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    // 首尾必须是 ASCII 字母；词内可以有连字符或撇号，但它们不能相邻、也不能出现在词首词尾。
    private static readonly Regex EligiblePattern = new(
        @"\A[A-Za-z]+(?:['-][A-Za-z]+)*\z",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly HttpClient SharedHttpClient = CreateDefaultHttpClient();

    private readonly HttpClient _httpClient;

    /// <summary>使用共享的默认 HttpClient（超时 15 秒）。</summary>
    public EnglishDictionaryService()
        : this(SharedHttpClient)
    {
    }

    public EnglishDictionaryService(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    /// <summary>用自定义 HttpMessageHandler 构造（测试注入假响应）。</summary>
    public EnglishDictionaryService(HttpMessageHandler handler)
        : this(CreateClientFromHandler(handler))
    {
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = RequestTimeout };
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ETool");
        return client;
    }

    private static HttpClient CreateClientFromHandler(HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return new HttpClient(handler) { Timeout = RequestTimeout };
    }

    /// <summary>去掉首尾空白后的单词文本（不改变大小写）。</summary>
    public static string NormalizeWord(string? word) => (word ?? string.Empty).Trim();

    /// <summary>
    /// 是否为可查询的英文单词：2–36 个字符，全部是 ASCII 字母，或词内带单个连字符 / 撇号
    /// （例如 well-known、can't；不接受空格、数字、中文、词首词尾符号或连续符号）。
    /// </summary>
    public static bool IsEligibleWord(string? word)
    {
        var text = NormalizeWord(word);
        if (text.Length < MinWordLength || text.Length > MaxWordLength)
        {
            return false;
        }

        return EligiblePattern.IsMatch(text);
    }

    /// <summary>拼出查询 URL；单词不合格时抛 ArgumentException。单词部分经 URI 转义（如撇号 → %27）。</summary>
    public static string BuildRequestUrl(string? word)
    {
        var text = NormalizeWord(word);
        if (!IsEligibleWord(text))
        {
            throw new ArgumentException("仅支持 2–36 个 ASCII 英文字母组成的单词（可含词内连字符或撇号）。", nameof(word));
        }

        return EndpointPrefix + Uri.EscapeDataString(text);
    }

    /// <summary>
    /// 查询一个英文单词。输入不合格时不发请求、直接返回中文提示；404、其他 HTTP 错误、网络错误、
    /// 超时与无法解析的 JSON 都返回 Success=false 的中文 ErrorMessage。
    /// 调用方主动取消（cancellationToken 触发）时抛 OperationCanceledException。
    /// </summary>
    public async Task<DictionaryLookupResult> LookupAsync(string? word, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeWord(word);
        if (!IsEligibleWord(normalized))
        {
            return DictionaryLookupResult.Fail("请输入 2–36 个英文字母组成的英文单词（可含词内连字符 - 或撇号 '）。");
        }

        var url = BuildRequestUrl(normalized);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return DictionaryLookupResult.Fail($"未找到单词“{normalized}”，请检查拼写后重试。");
            }

            if (!response.IsSuccessStatusCode)
            {
                return DictionaryLookupResult.Fail($"词典服务暂时不可用（HTTP {(int)response.StatusCode}），请稍后重试。");
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ParseJson(json, normalized);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return DictionaryLookupResult.Fail("查询超时，请检查网络连接后重试。");
        }
        catch (HttpRequestException)
        {
            return DictionaryLookupResult.Fail("网络请求失败，请检查网络连接后重试。");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return DictionaryLookupResult.Fail("查询词典时出现意外错误，请稍后重试。");
        }
    }

    /// <summary>
    /// 解析 Free Dictionary API 的 JSON 数组响应：尽量提取美/英音标、词性、释义与例句。
    /// 不是数组、JSON 非法或没有可用释义时返回 Success=false 的中文提示，不抛异常。
    /// </summary>
    public static DictionaryLookupResult ParseJson(string? json, string? requestedWord = null)
    {
        var fallbackWord = NormalizeWord(requestedWord);
        if (string.IsNullOrWhiteSpace(json))
        {
            return DictionaryLookupResult.Fail("词典返回了空内容，请稍后重试。");
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return DictionaryLookupResult.Fail("词典返回的内容无法解析，请稍后重试。");
            }

            var apiWord = string.Empty;
            var phonetic = string.Empty;
            var usPhonetic = string.Empty;
            var ukPhonetic = string.Empty;
            var groups = new List<DictionaryMeaningGroup>();
            var groupIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var seenDefinitions = new HashSet<string>(StringComparer.Ordinal);

            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (apiWord.Length == 0)
                {
                    apiWord = GetString(entry, "word").Trim();
                }

                if (phonetic.Length == 0)
                {
                    phonetic = GetString(entry, "phonetic").Trim();
                }

                if (entry.TryGetProperty("phonetics", out var phoneticsElement) && phoneticsElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in phoneticsElement.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        var text = GetString(item, "text").Trim();
                        if (text.Length == 0)
                        {
                            continue;
                        }

                        var region = DetectRegion(GetString(item, "audio"));
                        if (region == "us")
                        {
                            if (usPhonetic.Length == 0)
                            {
                                usPhonetic = text;
                            }
                        }
                        else if (region == "uk")
                        {
                            if (ukPhonetic.Length == 0)
                            {
                                ukPhonetic = text;
                            }
                        }
                        else if (phonetic.Length == 0)
                        {
                            phonetic = text;
                        }
                    }
                }

                if (!entry.TryGetProperty("meanings", out var meaningsElement) || meaningsElement.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var meaning in meaningsElement.EnumerateArray())
                {
                    if (meaning.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var partOfSpeech = GetString(meaning, "partOfSpeech").Trim();
                    if (partOfSpeech.Length == 0)
                    {
                        partOfSpeech = "other";
                    }

                    var newDefinitions = new List<DictionaryDefinitionItem>();
                    if (meaning.TryGetProperty("definitions", out var definitionsElement) && definitionsElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var definition in definitionsElement.EnumerateArray())
                        {
                            if (definition.ValueKind != JsonValueKind.Object)
                            {
                                continue;
                            }

                            var definitionText = GetString(definition, "definition").Trim();
                            if (definitionText.Length == 0 || !seenDefinitions.Add(definitionText))
                            {
                                continue;
                            }

                            newDefinitions.Add(new DictionaryDefinitionItem
                            {
                                Definition = definitionText,
                                Example = GetString(definition, "example").Trim()
                            });
                        }
                    }

                    if (newDefinitions.Count == 0)
                    {
                        continue;
                    }

                    if (groupIndex.TryGetValue(partOfSpeech, out var existingIndex))
                    {
                        var combined = new List<DictionaryDefinitionItem>(groups[existingIndex].Definitions);
                        combined.AddRange(newDefinitions);
                        groups[existingIndex] = new DictionaryMeaningGroup
                        {
                            PartOfSpeech = groups[existingIndex].PartOfSpeech,
                            Definitions = combined
                        };
                    }
                    else
                    {
                        groupIndex[partOfSpeech] = groups.Count;
                        groups.Add(new DictionaryMeaningGroup
                        {
                            PartOfSpeech = partOfSpeech,
                            Definitions = newDefinitions
                        });
                    }
                }
            }

            if (groups.Count == 0)
            {
                return DictionaryLookupResult.Fail("未找到该单词的释义，请检查拼写后重试。");
            }

            return new DictionaryLookupResult
            {
                Success = true,
                Word = apiWord.Length > 0 ? apiWord : fallbackWord,
                Phonetic = phonetic,
                UsPhonetic = usPhonetic,
                UkPhonetic = ukPhonetic,
                Meanings = groups
            };
        }
        catch (JsonException)
        {
            return DictionaryLookupResult.Fail("词典返回的内容无法解析，请稍后重试。");
        }
    }

    private static string GetString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        return value.GetString() ?? string.Empty;
    }

    private static string DetectRegion(string? audio)
    {
        if (string.IsNullOrEmpty(audio))
        {
            return string.Empty;
        }

        var lower = audio.ToLowerInvariant();
        if (lower.Contains("-us.", StringComparison.Ordinal)
            || lower.Contains("-us_", StringComparison.Ordinal)
            || lower.Contains("_us_", StringComparison.Ordinal))
        {
            return "us";
        }

        if (lower.Contains("-uk.", StringComparison.Ordinal)
            || lower.Contains("-uk_", StringComparison.Ordinal)
            || lower.Contains("_uk_", StringComparison.Ordinal))
        {
            return "uk";
        }

        return string.Empty;
    }
}
