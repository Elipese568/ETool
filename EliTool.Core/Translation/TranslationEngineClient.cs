#nullable enable

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EliTool.Core.Translation;

/// <summary>
/// 单引擎 HTTP 客户端：把 chat messages 发到 OpenAI-compatible 或 Ollama 的 chat 接口并解析 assistant 文本。
/// 每次请求使用独立的超时令牌（默认 30 秒）；取消与超时返回失败结果而不是抛出异常。
/// 错误信息只包含 HTTP 状态、经截断与脱敏的服务端错误摘要，不包含 Authorization、API Key 或完整请求体。
/// </summary>
public sealed class TranslationEngineClient
{
    /// <summary>Ollama 未填写 Endpoint 时使用的本机默认地址。</summary>
    public const string DefaultOllamaEndpoint = "http://localhost:11434";

    /// <summary>默认超时秒数。</summary>
    public const int DefaultTimeoutSeconds = 30;

    /// <summary>允许的最小超时秒数。</summary>
    public const int MinTimeoutSeconds = 1;

    /// <summary>允许的最大超时秒数。</summary>
    public const int MaxTimeoutSeconds = 120;

    /// <summary>Endpoint 的最大字符数。</summary>
    public const int MaxEndpointLength = 2048;

    /// <summary>模型名称的最大字符数。</summary>
    public const int MaxModelLength = 200;

    /// <summary>API Key 的最大字符数。</summary>
    public const int MaxApiKeyLength = 8192;

    /// <summary>响应正文的最大字符数（约 4 MB）；超过时按无效响应处理。</summary>
    public const int MaxResponseBodyLength = 4 * 1024 * 1024;

    private const int MaxErrorDetailLength = 240;

    private static readonly JsonSerializerOptions RequestJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly Regex BearerPattern = new(
        @"Bearer\s+[A-Za-z0-9._\-]{4,}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex AuthorizationHeaderPattern = new(
        @"(?i)(authorization\s*[:=]\s*)[^\s,;]+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly HttpClient _httpClient;

    /// <summary>用给定的 <see cref="HttpClient"/> 创建客户端；超时由每次请求自己的令牌控制，不依赖 HttpClient.Timeout。</summary>
    public TranslationEngineClient(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    /// <summary>创建本页共用的 HttpClient：无限整体超时（单次请求自行计时），连接池定期回收。</summary>
    public static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.All
        };
        return new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    /// <summary>
    /// 把用户填写的 Endpoint 解析为最终请求地址。OpenAI-compatible：完整 /chat/completions 原样使用；
    /// base URL 追加 /chat/completions（只有域名时补 /v1/chat/completions）；Ollama：完整 /api/chat 原样使用，
    /// 否则追加 /api/chat（以 /api 结尾时只补 /chat）。只接受 http/https 且不得包含用户名密码。
    /// </summary>
    public static Uri ResolveEndpoint(TranslationEngineKind kind, string? endpoint)
    {
        string raw;
        if (kind == TranslationEngineKind.Ollama)
        {
            raw = string.IsNullOrWhiteSpace(endpoint) ? DefaultOllamaEndpoint : endpoint.Trim();
        }
        else if (kind == TranslationEngineKind.OpenAiCompatible)
        {
            raw = (endpoint ?? string.Empty).Trim();
        }
        else
        {
            throw new ArgumentException("不支持的引擎类型。", nameof(kind));
        }

        if (raw.Length == 0)
        {
            throw new ArgumentException("请填写 OpenAI-compatible 接口的 Endpoint。", nameof(endpoint));
        }

        if (raw.Length > MaxEndpointLength)
        {
            throw new ArgumentException($"Endpoint 过长（最多 {MaxEndpointLength} 个字符）。", nameof(endpoint));
        }

        if (!Uri.TryCreate(raw, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Endpoint 必须是 http:// 或 https:// 开头的绝对地址。", nameof(endpoint));
        }

        if (uri.UserInfo.Length > 0)
        {
            throw new ArgumentException("Endpoint 不应包含用户名或密码，请把凭据填到 API Key。", nameof(endpoint));
        }

        string path = uri.AbsolutePath.TrimEnd('/');
        string newPath;
        if (kind == TranslationEngineKind.Ollama)
        {
            if (path.EndsWith("/api/chat", StringComparison.OrdinalIgnoreCase))
            {
                newPath = path;
            }
            else if (path.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
            {
                newPath = path + "/chat";
            }
            else
            {
                newPath = path + "/api/chat";
            }
        }
        else if (path.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            newPath = path;
        }
        else if (path.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            newPath = path + "/chat/completions";
        }
        else if (path.Length == 0)
        {
            newPath = "/v1/chat/completions";
        }
        else
        {
            newPath = path + "/chat/completions";
        }

        return new Uri(uri.GetLeftPart(UriPartial.Authority) + newPath + uri.Query, UriKind.Absolute);
    }

    /// <summary>校验引擎配置；合法返回 null，否则返回可直接展示的中文说明。不会发起网络请求。</summary>
    public static string? ValidateConfig(TranslationEngineConfig? config)
    {
        if (config is null)
        {
            return "缺少引擎配置。";
        }

        if (config.Kind != TranslationEngineKind.OpenAiCompatible && config.Kind != TranslationEngineKind.Ollama)
        {
            return "不支持的引擎类型。";
        }

        if (string.IsNullOrWhiteSpace(config.Model))
        {
            return "请填写模型名称（Model）。";
        }

        if (config.Model.Trim().Length > MaxModelLength)
        {
            return $"模型名称过长（最多 {MaxModelLength} 个字符）。";
        }

        if (!string.IsNullOrEmpty(config.ApiKey) && config.ApiKey.Length > MaxApiKeyLength)
        {
            return "API Key 过长。";
        }

        try
        {
            _ = ResolveEndpoint(config.Kind, config.Endpoint);
        }
        catch (ArgumentException exception)
        {
            return exception.Message;
        }

        return null;
    }

    /// <summary>把超时秒数归一到 1–120；小于等于 0 时使用默认 30 秒。</summary>
    public static int NormalizeTimeoutSeconds(int seconds)
    {
        return seconds <= 0 ? DefaultTimeoutSeconds : Math.Clamp(seconds, MinTimeoutSeconds, MaxTimeoutSeconds);
    }

    /// <summary>
    /// 构造 POST 请求：JSON 体只含 model、messages（role/content）与 stream=false；
    /// 仅在 API Key 非空时添加 Authorization: Bearer 头。配置不合法或消息为空时抛出 ArgumentException。
    /// </summary>
    public static HttpRequestMessage CreateRequest(TranslationEngineConfig config, IReadOnlyList<TranslationChatMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Count == 0)
        {
            throw new ArgumentException("没有可发送的消息。", nameof(messages));
        }

        string? configError = ValidateConfig(config);
        if (configError is not null)
        {
            throw new ArgumentException(configError, nameof(config));
        }

        Uri endpoint = ResolveEndpoint(config.Kind, config.Endpoint);
        var payload = new Dictionary<string, object?>
        {
            ["model"] = config.Model!.Trim(),
            ["messages"] = messages.Select(message => new Dictionary<string, string>
            {
                ["role"] = message.Role ?? string.Empty,
                ["content"] = message.Content ?? string.Empty
            }).ToArray(),
            ["stream"] = false
        };

        string json = JsonSerializer.Serialize(payload, RequestJsonOptions);
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.ParseAdd("application/json");
        string apiKey = (config.ApiKey ?? string.Empty).Trim();
        if (apiKey.Length > 0)
        {
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
        }

        return request;
    }

    /// <summary>
    /// 解析服务端 2xx 响应正文：OpenAI-compatible 取 choices[0].message.content（字符串或文本片段数组），
    /// Ollama 取 message.content；无效 JSON、缺少字段或空内容都返回 InvalidResponse。
    /// </summary>
    public static TranslationOutcome ParseResponse(TranslationEngineKind kind, string? responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return TranslationOutcome.Fail(TranslationErrorKind.InvalidResponse, "服务返回了空响应。");
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(responseBody);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return TranslationOutcome.Fail(TranslationErrorKind.InvalidResponse, "服务返回的 JSON 结构无法识别。");
            }

            if (root.TryGetProperty("error", out JsonElement errorElement))
            {
                string errorDetail = ExtractErrorElement(errorElement);
                if (errorDetail.Length > 0)
                {
                    return TranslationOutcome.Fail(
                        TranslationErrorKind.InvalidResponse,
                        "服务返回错误：" + Truncate(Flatten(errorDetail), MaxErrorDetailLength));
                }
            }

            string? content;
            if (kind == TranslationEngineKind.Ollama)
            {
                content = ExtractOllamaContent(root);
                if (content is null)
                {
                    return TranslationOutcome.Fail(TranslationErrorKind.InvalidResponse, "服务返回的 JSON 中缺少 message.content。");
                }
            }
            else if (kind == TranslationEngineKind.OpenAiCompatible)
            {
                content = ExtractOpenAiContent(root);
                if (content is null)
                {
                    return TranslationOutcome.Fail(TranslationErrorKind.InvalidResponse, "服务返回的 JSON 中缺少 choices[0].message.content。");
                }
            }
            else
            {
                return TranslationOutcome.Fail(TranslationErrorKind.InvalidConfiguration, "不支持的引擎类型。");
            }

            if (string.IsNullOrWhiteSpace(content))
            {
                return TranslationOutcome.Fail(TranslationErrorKind.InvalidResponse, "服务返回的 assistant 内容为空。");
            }

            return TranslationOutcome.Ok(content);
        }
        catch (JsonException)
        {
            return TranslationOutcome.Fail(TranslationErrorKind.InvalidResponse, "服务返回的内容不是有效的 JSON。");
        }
    }

    /// <summary>
    /// 发送一次翻译请求。所有失败（配置、HTTP 状态、非法 JSON、超时、取消、网络）都以
    /// <see cref="TranslationOutcome"/> 返回，不向调用方抛出异常；本方法不读写磁盘、不写日志。
    /// </summary>
    public async Task<TranslationOutcome> SendAsync(
        TranslationEngineConfig? config,
        IReadOnlyList<TranslationChatMessage>? messages,
        CancellationToken cancellationToken = default)
    {
        if (config is null)
        {
            return TranslationOutcome.Fail(TranslationErrorKind.InvalidConfiguration, "缺少引擎配置。");
        }

        if (messages is null || messages.Count == 0)
        {
            return TranslationOutcome.Fail(TranslationErrorKind.InvalidRequest, "没有可发送的消息。");
        }

        string? configError = ValidateConfig(config);
        if (configError is not null)
        {
            return TranslationOutcome.Fail(TranslationErrorKind.InvalidConfiguration, configError);
        }

        int timeoutSeconds = NormalizeTimeoutSeconds(config.TimeoutSeconds);
        string apiKey = (config.ApiKey ?? string.Empty).Trim();

        HttpRequestMessage request;
        try
        {
            request = CreateRequest(config, messages);
        }
        catch (ArgumentException exception)
        {
            return TranslationOutcome.Fail(TranslationErrorKind.InvalidConfiguration, exception.Message);
        }

        using (request)
        using (var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeoutSource.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            CancellationToken token = timeoutSource.Token;
            try
            {
                using HttpResponseMessage response = await _httpClient
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                    .ConfigureAwait(false);
                string body = await ReadBodyAsync(response.Content, token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    string detail = ExtractErrorDetail(body);
                    detail = SanitizeDetail(detail, apiKey, messages, MaxErrorDetailLength);
                    string status = string.IsNullOrWhiteSpace(response.ReasonPhrase)
                        ? ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture)
                        : $"{(int)response.StatusCode} {response.ReasonPhrase}";
                    string message = detail.Length > 0
                        ? $"服务返回 HTTP {status}：{detail}"
                        : $"服务返回 HTTP {status}。";
                    return TranslationOutcome.Fail(TranslationErrorKind.HttpError, message);
                }

                TranslationOutcome outcome = ParseResponse(config.Kind, body);
                if (!outcome.Success)
                {
                    outcome = outcome with
                    {
                        ErrorMessage = SanitizeDetail(outcome.ErrorMessage, apiKey, messages, MaxErrorDetailLength + 40)
                    };
                }

                return outcome;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return TranslationOutcome.Fail(TranslationErrorKind.Canceled, "已取消翻译。");
            }
            catch (OperationCanceledException)
            {
                return TranslationOutcome.Fail(
                    TranslationErrorKind.Timeout,
                    $"请求超时（{timeoutSeconds} 秒），请检查网络、Endpoint 或增大超时时间。");
            }
            catch (InvalidDataException exception)
            {
                return TranslationOutcome.Fail(TranslationErrorKind.InvalidResponse, exception.Message);
            }
            catch (HttpRequestException exception)
            {
                string detail = SanitizeDetail(exception.Message, apiKey, messages, MaxErrorDetailLength);
                return TranslationOutcome.Fail(TranslationErrorKind.Network, "网络请求失败：" + detail);
            }
            catch (Exception exception)
            {
                string detail = SanitizeDetail(exception.Message, apiKey, messages, MaxErrorDetailLength);
                return TranslationOutcome.Fail(TranslationErrorKind.Network, "请求失败：" + detail);
            }
        }
    }

    private static async Task<string> ReadBodyAsync(HttpContent content, CancellationToken token)
    {
        if (content.Headers.ContentLength is long contentLength && contentLength > MaxResponseBodyLength)
        {
            throw new InvalidDataException($"服务返回的响应过大（超过 {MaxResponseBodyLength} 字节上限）。");
        }

        using Stream stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var builder = new StringBuilder();
        char[] buffer = new char[8192];
        while (true)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), token).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            builder.Append(buffer, 0, read);
            if (builder.Length > MaxResponseBodyLength)
            {
                throw new InvalidDataException($"服务返回的响应过大（超过 {MaxResponseBodyLength} 字符上限）。");
            }
        }

        return builder.ToString();
    }

    private static string? ExtractOpenAiContent(JsonElement root)
    {
        if (!root.TryGetProperty("choices", out JsonElement choices)
            || choices.ValueKind != JsonValueKind.Array
            || choices.GetArrayLength() == 0)
        {
            return null;
        }

        JsonElement first = choices[0];
        if (first.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (first.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.Object)
        {
            if (message.TryGetProperty("content", out JsonElement contentElement))
            {
                return ExtractContentText(contentElement);
            }
        }

        if (first.TryGetProperty("text", out JsonElement legacyText) && legacyText.ValueKind == JsonValueKind.String)
        {
            return legacyText.GetString() ?? string.Empty;
        }

        return null;
    }

    private static string? ExtractOllamaContent(JsonElement root)
    {
        if (root.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.Object)
        {
            if (message.TryGetProperty("content", out JsonElement contentElement))
            {
                return ExtractContentText(contentElement);
            }
        }

        return null;
    }

    private static string? ExtractContentText(JsonElement contentElement)
    {
        if (contentElement.ValueKind == JsonValueKind.String)
        {
            return contentElement.GetString() ?? string.Empty;
        }

        if (contentElement.ValueKind == JsonValueKind.Array)
        {
            var builder = new StringBuilder();
            foreach (JsonElement part in contentElement.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.String)
                {
                    builder.Append(part.GetString());
                }
                else if (part.ValueKind == JsonValueKind.Object
                    && part.TryGetProperty("text", out JsonElement text)
                    && text.ValueKind == JsonValueKind.String)
                {
                    builder.Append(text.GetString());
                }
            }

            return builder.ToString();
        }

        return null;
    }

    private static string ExtractErrorDetail(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return string.Empty;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return string.Empty;
            }

            if (root.TryGetProperty("error", out JsonElement errorElement))
            {
                return ExtractErrorElement(errorElement);
            }

            if (root.TryGetProperty("message", out JsonElement messageElement) && messageElement.ValueKind == JsonValueKind.String)
            {
                return messageElement.GetString() ?? string.Empty;
            }

            return string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    private static string ExtractErrorElement(JsonElement errorElement)
    {
        if (errorElement.ValueKind == JsonValueKind.String)
        {
            return errorElement.GetString() ?? string.Empty;
        }

        if (errorElement.ValueKind == JsonValueKind.Object
            && errorElement.TryGetProperty("message", out JsonElement messageElement))
        {
            if (messageElement.ValueKind == JsonValueKind.String)
            {
                return messageElement.GetString() ?? string.Empty;
            }

            return messageElement.GetRawText();
        }

        return errorElement.ValueKind == JsonValueKind.Undefined || errorElement.ValueKind == JsonValueKind.Null
            ? string.Empty
            : errorElement.GetRawText();
    }

    private static string SanitizeDetail(
        string? text,
        string? apiKey,
        IReadOnlyList<TranslationChatMessage>? messages,
        int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string result = Flatten(text);
        if (!string.IsNullOrEmpty(apiKey))
        {
            result = result.Replace(apiKey, "***", StringComparison.Ordinal);
        }

        result = BearerPattern.Replace(result, "Bearer ***");
        result = AuthorizationHeaderPattern.Replace(result, "$1***");

        if (messages is not null)
        {
            foreach (TranslationChatMessage message in messages)
            {
                string content = message.Content ?? string.Empty;
                if (content.Length >= 4)
                {
                    result = result.Replace(content, "***", StringComparison.Ordinal);
                }
            }
        }

        return Truncate(result, maxLength);
    }

    private static string Flatten(string text)
    {
        return text.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    private static string Truncate(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        return text[..maxLength] + "…";
    }
}
