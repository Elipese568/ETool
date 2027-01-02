#nullable enable

namespace EliTool.Core.Text;

/// <summary>一次模板展开的结果状态。</summary>
public enum SnippetExpansionStatus
{
    /// <summary>展开成功。空模板不会走到这里，而是 <see cref="EmptyTemplate"/>。</summary>
    Success,

    /// <summary>模板为 null 或长度为零；结果文本为空，不算错误。</summary>
    EmptyTemplate,

    /// <summary>模板超过 <see cref="SnippetTemplateEngine.MaxTemplateLength"/> 个 UTF-16 码元，未展开。</summary>
    TemplateTooLong,

    /// <summary>日期偏移超出 ±<see cref="SnippetTemplateEngine.MaxDateOffsetDays"/> 天或超出可表示的日期范围。</summary>
    InvalidDateOffset,

    /// <summary>自定义日期格式为空/过长，或 .NET 不接受的格式字符串。</summary>
    InvalidDateFormat,

    /// <summary>剪贴板文本超过 <see cref="SnippetTemplateEngine.MaxClipboardLength"/> 个 UTF-16 码元，未展开。</summary>
    ClipboardTooLong,

    /// <summary>展开结果超过 <see cref="SnippetTemplateEngine.MaxOutputLength"/> 个 UTF-16 码元。</summary>
    OutputTooLong
}

/// <summary>
/// 模板展开所需的全部外部数据。本地时间、用户名、剪贴板文本和 UUID 生成器都由调用方注入：
/// <see cref="SnippetTemplateEngine"/> 不读取系统剪贴板、不读取环境用户名，也不直接取系统时钟。
/// </summary>
public sealed class SnippetExpansionContext
{
    /// <summary>用于日期、时间与 Unix 时间戳的本地时间（含 UTC 偏移）。</summary>
    public DateTimeOffset LocalNow { get; init; } = DateTimeOffset.Now;

    /// <summary><c>{{user}}</c> 的输出；不会回退到 <see cref="Environment.UserName"/>。</summary>
    public string UserName { get; init; } = string.Empty;

    /// <summary><c>{{clipboard}}</c> 与 <c>{{clipboard_trim}}</c> 的输入；不会读取系统剪贴板。</summary>
    public string ClipboardText { get; init; } = string.Empty;

    /// <summary><c>{{uuid}}</c> 的生成器；为 null 时每个占位符调用一次 <see cref="Guid.NewGuid"/>。</summary>
    public Func<Guid>? UuidFactory { get; init; }

    /// <summary>用 <see cref="TimeProvider.GetLocalNow"/> 取本地时间，用户名默认取 <see cref="Environment.UserName"/>；剪贴板默认为空。</summary>
    public static SnippetExpansionContext CreateDefault(TimeProvider? timeProvider = null, string? userName = null, string? clipboardText = null)
    {
        var clock = timeProvider ?? TimeProvider.System;
        return new SnippetExpansionContext
        {
            LocalNow = clock.GetLocalNow(),
            UserName = userName ?? Environment.UserName,
            ClipboardText = clipboardText ?? string.Empty
        };
    }

    /// <summary>用指定的 <see cref="TimeProvider"/> 构造上下文；适合用固定时钟的测试。</summary>
    public static SnippetExpansionContext FromTimeProvider(TimeProvider timeProvider, string? userName = null, string? clipboardText = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return new SnippetExpansionContext
        {
            LocalNow = timeProvider.GetLocalNow(),
            UserName = userName ?? string.Empty,
            ClipboardText = clipboardText ?? string.Empty
        };
    }

    /// <summary>复制上下文并替换剪贴板文本；其余字段（含 UUID 工厂）保持不变。</summary>
    public SnippetExpansionContext WithClipboard(string? clipboardText) => new()
    {
        LocalNow = LocalNow,
        UserName = UserName,
        ClipboardText = clipboardText ?? string.Empty,
        UuidFactory = UuidFactory
    };
}

/// <summary>
/// 一次模板展开的结果。<see cref="Text"/> 中不含 <c>{{cursor}}</c> 标记；光标位置以 UTF-16 码元偏移记录在
/// <see cref="CursorPositions"/> 中。未知占位符原样保留在 <see cref="Text"/> 里，并列入 <see cref="UnknownTokens"/>。
/// </summary>
public sealed class SnippetExpansionResult
{
    private static readonly IReadOnlyList<int> NoCursors = Array.Empty<int>();
    private static readonly IReadOnlyList<string> NoTokens = Array.Empty<string>();

    private SnippetExpansionResult(
        SnippetExpansionStatus status,
        string text,
        IReadOnlyList<int> cursorPositions,
        IReadOnlyList<string> unknownTokens,
        string errorMessage)
    {
        Status = status;
        Text = text;
        CursorPositions = cursorPositions;
        UnknownTokens = unknownTokens;
        ErrorMessage = errorMessage;
    }

    /// <summary>结果状态；只有 <see cref="SnippetExpansionStatus.Success"/> 才算展开成功。</summary>
    public SnippetExpansionStatus Status { get; }

    /// <summary>是否展开成功。</summary>
    public bool Success => Status == SnippetExpansionStatus.Success;

    /// <summary>展开后的文本（已移除所有 <c>{{cursor}}</c>）；失败或空模板时为空串。</summary>
    public string Text { get; }

    /// <summary>每个 <c>{{cursor}}</c> 在 <see cref="Text"/> 中的 UTF-16 码元偏移，按出现顺序排列；没有时为空。</summary>
    public IReadOnlyList<int> CursorPositions { get; }

    /// <summary>主光标位置：第一个 <c>{{cursor}}</c> 的偏移；没有占位时为 null。</summary>
    public int? CursorPosition => CursorPositions.Count > 0 ? CursorPositions[0] : null;

    /// <summary>模板中是否至少有一个 <c>{{cursor}}</c>。</summary>
    public bool HasCursor => CursorPositions.Count > 0;

    /// <summary>模板中出现但无法识别的完整占位符（如 <c>{{name}}</c>），按首次出现顺序去重；已原样保留在 <see cref="Text"/>。</summary>
    public IReadOnlyList<string> UnknownTokens { get; }

    /// <summary>是否存在未知占位符。</summary>
    public bool HasUnknownTokens => UnknownTokens.Count > 0;

    /// <summary>失败原因的中文说明；成功或空模板时为空串。</summary>
    public string ErrorMessage { get; }

    internal static SnippetExpansionResult Ok(string text, List<int> cursors, List<string> unknownTokens) =>
        new(SnippetExpansionStatus.Success, text, Array.AsReadOnly(cursors.ToArray()), Array.AsReadOnly(unknownTokens.ToArray()), string.Empty);

    internal static SnippetExpansionResult EmptyTemplate() =>
        new(SnippetExpansionStatus.EmptyTemplate, string.Empty, NoCursors, NoTokens, string.Empty);

    internal static SnippetExpansionResult Error(SnippetExpansionStatus status, string message) =>
        new(status, string.Empty, NoCursors, NoTokens, message);
}
