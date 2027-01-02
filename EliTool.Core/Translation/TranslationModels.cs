#nullable enable

namespace EliTool.Core.Translation;

/// <summary>翻译接口类型。</summary>
public enum TranslationEngineKind
{
    /// <summary>OpenAI-compatible Chat Completions 接口（完整地址以 /chat/completions 结尾）。</summary>
    OpenAiCompatible = 0,

    /// <summary>Ollama 本地 Chat 接口（完整地址以 /api/chat 结尾）。</summary>
    Ollama = 1
}

/// <summary>一种可选的翻译语言。</summary>
/// <param name="Code">稳定的语言代码（例如 zh-CN、en、auto）。</param>
/// <param name="DisplayName">界面显示名（例如 英语）。</param>
/// <param name="PromptName">写进系统提示词的语言名（例如 英语（en））。</param>
public sealed record TranslationLanguage(string Code, string DisplayName, string PromptName);

/// <summary>一个内置提示词预设。</summary>
/// <param name="Key">稳定键（precise / academic / colloquial / code / polish）。</param>
/// <param name="DisplayName">界面显示名。</param>
/// <param name="Description">一句话说明，供界面提示使用。</param>
/// <param name="SystemPrompt">该预设的系统提示词正文。</param>
public sealed record TranslationPreset(string Key, string DisplayName, string Description, string SystemPrompt);

/// <summary>一条术语映射：源词 =&gt; 目标译法。</summary>
public sealed record GlossaryEntry(string Source, string Target);

/// <summary>多行术语表文本的解析结果。</summary>
/// <param name="Entries">成功识别的术语（最多 120 条，重复源词以后出现的译法为准）。</param>
/// <param name="IgnoredLineNumbers">格式不正确而被忽略的行号（从 1 开始，按文本行计数）。</param>
/// <param name="ExcessEntryCount">超过 120 条上限而被忽略的条目数。</param>
public sealed record GlossaryParseResult(
    IReadOnlyList<GlossaryEntry> Entries,
    IReadOnlyList<int> IgnoredLineNumbers,
    int ExcessEntryCount)
{
    /// <summary>是否因为超过 120 条上限而丢弃了条目。</summary>
    public bool WasTruncated => ExcessEntryCount > 0;

    /// <summary>格式不正确而被忽略的行数。</summary>
    public int IgnoredLineCount => IgnoredLineNumbers.Count;
}

/// <summary>发给 chat 接口的一条消息（role 为 system / user / assistant）。</summary>
public sealed record TranslationChatMessage(string Role, string Content);

/// <summary>一个翻译引擎的连接配置。ApiKey 只在内存中使用，不写入磁盘、不写日志。</summary>
/// <param name="Kind">接口类型。</param>
/// <param name="Endpoint">base URL 或完整接口地址；OpenAI-compatible 必填，Ollama 留空时使用 http://localhost:11434。</param>
/// <param name="Model">模型名称。</param>
/// <param name="ApiKey">可选密钥；为空时不发送 Authorization 头。</param>
/// <param name="TimeoutSeconds">单次请求超时（秒）；小于等于 0 时使用默认 30 秒，范围 1–120。</param>
public sealed record TranslationEngineConfig(
    TranslationEngineKind Kind,
    string? Endpoint,
    string? Model,
    string? ApiKey,
    int TimeoutSeconds = TranslationEngineClient.DefaultTimeoutSeconds);

/// <summary>一次翻译请求：原文、语言方向、提示词预设与术语表。</summary>
/// <param name="Text">待翻译的原文。</param>
/// <param name="SourceLanguageCode">源语言代码；auto 表示自动检测。</param>
/// <param name="TargetLanguageCode">目标语言代码；不能是 auto。</param>
/// <param name="PresetKey">内置预设键，或 custom（使用 CustomPrompt）。</param>
/// <param name="CustomPrompt">自定义系统提示词；仅 PresetKey 为 custom 时使用，最多 2000 个字符。</param>
/// <param name="Glossary">术语条目；最多使用前 120 条。</param>
public sealed record TranslationRequest(
    string Text,
    string SourceLanguageCode,
    string TargetLanguageCode,
    string PresetKey = TranslationPromptBuilder.PrecisePresetKey,
    string? CustomPrompt = null,
    IReadOnlyList<GlossaryEntry>? Glossary = null);

/// <summary>翻译结果的错误类别。</summary>
public enum TranslationErrorKind
{
    /// <summary>成功，没有错误。</summary>
    None = 0,

    /// <summary>待翻译文本为空。</summary>
    EmptyInput,

    /// <summary>请求本身不合法（语言、预设、自定义提示词、长度等）。</summary>
    InvalidRequest,

    /// <summary>引擎配置不合法（Endpoint、Model 等）。</summary>
    InvalidConfiguration,

    /// <summary>服务返回了非 2xx 的 HTTP 状态码。</summary>
    HttpError,

    /// <summary>响应不是有效 JSON，或缺少可用的 assistant 内容。</summary>
    InvalidResponse,

    /// <summary>网络错误或其他传输失败。</summary>
    Network,

    /// <summary>请求超过配置的超时时间。</summary>
    Timeout,

    /// <summary>用户取消了请求。</summary>
    Canceled
}

/// <summary>一次引擎翻译的结果。失败时 <see cref="Text"/> 为空，<see cref="ErrorMessage"/> 为可展示的中文说明。</summary>
public sealed record TranslationOutcome(bool Success, string Text, TranslationErrorKind ErrorKind, string ErrorMessage)
{
    /// <summary>成功结果。</summary>
    public static TranslationOutcome Ok(string text) => new(true, text ?? string.Empty, TranslationErrorKind.None, string.Empty);

    /// <summary>失败结果；<paramref name="message"/> 不得包含 API Key、Authorization 或完整请求体。</summary>
    public static TranslationOutcome Fail(TranslationErrorKind kind, string message) =>
        new(false, string.Empty, kind, message ?? string.Empty);

    /// <summary>是否因用户取消而失败。</summary>
    public bool IsCanceled => ErrorKind == TranslationErrorKind.Canceled;
}
