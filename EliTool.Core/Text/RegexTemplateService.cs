#nullable enable

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace EliTool.Core.Text;

/// <summary>正则替换或模板包裹的结果状态。</summary>
public enum RegexTemplateStatus
{
    /// <summary>处理成功，<see cref="RegexTemplateResult.Output"/> 是结果。</summary>
    Success = 0,

    /// <summary>输入为空（null 或空串），没有可处理的内容，也不是错误。</summary>
    EmptyInput,

    /// <summary>输入超过 <see cref="RegexTemplateService.MaxInputLength"/> 个字符。</summary>
    InputTooLong,

    /// <summary>正则表达式超过 <see cref="RegexTemplateService.MaxPatternLength"/> 个字符。</summary>
    PatternTooLong,

    /// <summary>替换文本超过 <see cref="RegexTemplateService.MaxReplacementLength"/> 个字符。</summary>
    ReplacementTooLong,

    /// <summary>模板超过 <see cref="RegexTemplateService.MaxTemplateLength"/> 个字符。</summary>
    TemplateTooLong,

    /// <summary>模板为空串。</summary>
    EmptyTemplate,

    /// <summary>正则表达式为空、语法无效，或无法被正则引擎解析。</summary>
    InvalidPattern,

    /// <summary>正则使用了非回溯引擎（<see cref="RegexOptions.NonBacktracking"/>）不支持的特性。</summary>
    UnsupportedPattern,

    /// <summary>正则匹配超过了 <see cref="RegexTemplateService.RegexTimeout"/>。</summary>
    RegexTimeout,

    /// <summary>替换文本无法按 .NET 替换语法展开。</summary>
    InvalidReplacement,

    /// <summary>模板中的占位符未闭合，或出现了不支持的占位符。</summary>
    InvalidTemplate,

    /// <summary>结果将超过 <see cref="RegexTemplateService.MaxOutputLength"/> 个字符。</summary>
    OutputTooLong
}

/// <summary>
/// 一次正则替换或模板包裹的结果。<see cref="Output"/> 只在 <see cref="Success"/> 为 true 时可用；
/// <see cref="Error"/> 是可直接展示给用户的中文错误说明。
/// </summary>
/// <param name="Success">是否得到了结果（空输入时也为 true，此时 <see cref="Status"/> 为 <see cref="RegexTemplateStatus.EmptyInput"/>）。</param>
/// <param name="Output">成功时的输出文本；失败或空输入时为空串。</param>
/// <param name="Status">结果状态。</param>
/// <param name="Error">失败时的中文说明；成功或空输入时为 null。</param>
/// <param name="MatchCount">正则替换命中的匹配数（包括零宽匹配）；模板包裹恒为 0。</param>
public readonly record struct RegexTemplateResult(
    bool Success,
    string Output,
    RegexTemplateStatus Status,
    string? Error,
    int MatchCount)
{
    /// <summary>生成成功结果。</summary>
    public static RegexTemplateResult Ok(string output, int matchCount = 0) =>
        new(true, output, RegexTemplateStatus.Success, null, matchCount);

    /// <summary>空输入：没有结果，但也不是错误。</summary>
    public static RegexTemplateResult Empty() =>
        new(true, string.Empty, RegexTemplateStatus.EmptyInput, null, 0);

    /// <summary>生成失败结果；<paramref name="error"/> 为可直接展示的中文说明。</summary>
    public static RegexTemplateResult Fail(RegexTemplateStatus status, string error) =>
        new(false, string.Empty, status, error, 0);

    /// <summary>是否为空输入。</summary>
    public bool IsEmpty => Status == RegexTemplateStatus.EmptyInput;
}

/// <summary>正则替换的可选匹配选项；与 <see cref="RegexOptions.NonBacktracking"/>、<see cref="RegexOptions.CultureInvariant"/> 一起使用。</summary>
/// <param name="IgnoreCase">忽略大小写（不区分区域）。</param>
/// <param name="Multiline">多行模式：^ 与 $ 匹配每一行的开头与结尾。</param>
/// <param name="Singleline">单行模式：. 匹配换行符。</param>
/// <param name="IgnorePatternWhitespace">忽略正则中的未转义空白，并允许 # 注释。</param>
public readonly record struct RegexTemplateOptions(
    bool IgnoreCase = false,
    bool Multiline = false,
    bool Singleline = false,
    bool IgnorePatternWhitespace = false);

/// <summary>模板包裹前对输入文本做的可选转义。</summary>
public enum TemplateEscapeMode
{
    /// <summary>不转义，原样代入。</summary>
    None = 0,

    /// <summary>HTML 转义：&amp; &lt; &gt; &quot; ' 转为 HTML 实体。</summary>
    Html = 1,

    /// <summary>JSON 字符串内容转义（不含两侧的双引号）。</summary>
    JsonString = 2
}

/// <summary>模板包裹的常用预设；取值顺序与页面“预设”下拉框一致，0 表示不使用预设。</summary>
public enum TemplatePreset
{
    /// <summary>不使用预设：按页面上的自定义模板与“不转义”处理。</summary>
    Custom = 0,

    /// <summary>Markdown 代码围栏。</summary>
    MarkdownCodeFence = 1,

    /// <summary>两侧加半角双引号，不转义输入。</summary>
    DoubleQuotes = 2,

    /// <summary>两侧加半角单引号，不转义输入。</summary>
    SingleQuotes = 3,

    /// <summary>先做 HTML 转义，再原样输出。</summary>
    HtmlEscape = 4,

    /// <summary>先做 JSON 字符串内容转义，再在两侧加双引号。</summary>
    JsonString = 5
}

/// <summary>一个模板预设的定义：模板文字、输入转义方式与说明。</summary>
public sealed class TemplatePresetDefinition
{
    internal TemplatePresetDefinition(
        TemplatePreset preset,
        string title,
        string description,
        string template,
        TemplateEscapeMode escapeMode)
    {
        Preset = preset;
        Title = title;
        Description = description;
        Template = template;
        EscapeMode = escapeMode;
    }

    /// <summary>预设标识。</summary>
    public TemplatePreset Preset { get; }

    /// <summary>中文名称（可直接显示）。</summary>
    public string Title { get; }

    /// <summary>中文说明。</summary>
    public string Description { get; }

    /// <summary>选择该预设后填入模板输入框的模板文字。</summary>
    public string Template { get; }

    /// <summary>代入模板之前对输入文本所做的转义。</summary>
    public TemplateEscapeMode EscapeMode { get; }
}

/// <summary>
/// “正则替换与模板”页面的纯逻辑实现：.NET 非回溯正则替换，以及只支持 <c>{{text}}</c> 的模板包裹。
/// 不读写文件、不联网、不依赖当前区域设置。
/// </summary>
/// <remarks>
/// <para><b>正则安全：</b>始终使用 <see cref="RegexOptions.NonBacktracking"/>（线性时间）与
/// <see cref="RegexOptions.CultureInvariant"/>，并设置 <see cref="RegexTimeout"/>；同时对输入、模式、
/// 替换文本与输出长度设上限。非回溯引擎不支持环视、反向引用、原子组、条件表达式等结构，
/// 遇到时返回 <see cref="RegexTemplateStatus.UnsupportedPattern"/>，不会抛给调用方。</para>
/// <para><b>替换语法：</b>沿用 .NET 的替换语法（<c>$1</c>、<c>${name}</c>、<c>$$</c>、<c>$&amp;</c>、
/// <c>$`</c>、<c>$'</c>、<c>$+</c>、<c>$_</c>），未定义的 <c>$</c> 引用按字面输出。
/// 替换文本会被拆成“字面片段 + 单个引用”逐段展开，以便在展开前检查输出上限，结果与
/// <see cref="Regex.Replace(string, string)"/> 一致。</para>
/// <para><b>模板语法：</b>只有 <c>{{text}}</c> 是占位符，不支持表达式求值。模板完全不含 <c>{{</c> 时，
/// 结果 = 模板 + 输入（模板作为前缀）。模板含 <c>{{</c> 时按占位符语法解析：<c>{{{{</c> 输出字面量
/// <c>{{</c>，<c>}}}}</c> 输出字面量 <c>}}</c>，单个大括号原样保留；其它 <c>{{name}}</c> 与未闭合的
/// <c>{{</c> 返回 <see cref="RegexTemplateStatus.InvalidTemplate"/>。</para>
/// </remarks>
public static class RegexTemplateService
{
    /// <summary>输入文本的最大字符数（UTF-16 码元）。</summary>
    public const int MaxInputLength = 1_000_000;

    /// <summary>正则表达式的最大字符数。</summary>
    public const int MaxPatternLength = 2_000;

    /// <summary>替换文本的最大字符数。</summary>
    public const int MaxReplacementLength = 10_000;

    /// <summary>模板的最大字符数。</summary>
    public const int MaxTemplateLength = 20_000;

    /// <summary>输出结果的最大字符数。</summary>
    public const int MaxOutputLength = 2_000_000;

    /// <summary>单次正则匹配的超时时间；非回溯引擎为线性时间，这里是额外的兜底。</summary>
    public static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    private const string OutputTooLongMessage = "结果过长：最多支持 2,000,000 个字符。请缩短输入，或减少替换文本 / 模板的展开内容后重试。";

    private static readonly TemplatePresetDefinition[] PresetList =
    {
        new(
            TemplatePreset.MarkdownCodeFence,
            "Markdown 代码围栏",
            "用三反引号围栏包住输入，围栏各占一行。",
            "```\n{{text}}\n```",
            TemplateEscapeMode.None),
        new(
            TemplatePreset.DoubleQuotes,
            "双引号",
            "在输入两侧各加一个半角双引号；不转义输入中的引号。",
            "\"{{text}}\"",
            TemplateEscapeMode.None),
        new(
            TemplatePreset.SingleQuotes,
            "单引号",
            "在输入两侧各加一个半角单引号；不转义输入中的引号。",
            "'{{text}}'",
            TemplateEscapeMode.None),
        new(
            TemplatePreset.HtmlEscape,
            "HTML 转义",
            "把 & < > \" ' 转义为 HTML 实体（&amp; &lt; &gt; &quot; &#39;），适合放进 HTML 文本或属性。",
            "{{text}}",
            TemplateEscapeMode.Html),
        new(
            TemplatePreset.JsonString,
            "JSON 字符串",
            "转义双引号、反斜杠、控制字符与孤立代理项，再在两侧加双引号，得到合法的 JSON 字符串字面量。",
            "\"{{text}}\"",
            TemplateEscapeMode.JsonString)
    };

    /// <summary>按固定顺序排列的模板预设（不含“自定义模板”）。</summary>
    public static IReadOnlyList<TemplatePresetDefinition> Presets => PresetList;

    /// <summary>取得预设定义；<see cref="TemplatePreset.Custom"/> 或未定义的取值返回 null。</summary>
    public static TemplatePresetDefinition? GetPreset(TemplatePreset preset)
    {
        foreach (var definition in PresetList)
        {
            if (definition.Preset == preset)
            {
                return definition;
            }
        }

        return null;
    }

    /// <summary>按预设包裹输入；<see cref="TemplatePreset.Custom"/> 不是预设，会抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="preset"/> 不是有效预设。</exception>
    public static RegexTemplateResult ApplyPreset(string? input, TemplatePreset preset)
    {
        var definition = GetPreset(preset)
            ?? throw new ArgumentOutOfRangeException(nameof(preset), preset, "未定义的模板预设。");
        return Wrap(input, definition.Template, definition.EscapeMode);
    }

    /// <summary>
    /// 用非回溯 .NET 正则替换全部匹配。空输入返回 <see cref="RegexTemplateStatus.EmptyInput"/>；
    /// 空正则、非法正则、非回溯引擎不支持的正则、超长、超时与输出过长都通过 <see cref="RegexTemplateResult.Error"/> 返回中文说明。
    /// </summary>
    /// <param name="input">原文；null 或空串视为空输入。</param>
    /// <param name="pattern">正则表达式；不能为空，最长 <see cref="MaxPatternLength"/> 个字符。</param>
    /// <param name="replacement">替换文本（.NET 替换语法）；null 视为空串（删除匹配），最长 <see cref="MaxReplacementLength"/> 个字符。</param>
    /// <param name="options">可选的匹配选项。</param>
    public static RegexTemplateResult Replace(
        string? input,
        string? pattern,
        string? replacement,
        RegexTemplateOptions options = default)
    {
        if (string.IsNullOrEmpty(input))
        {
            return RegexTemplateResult.Empty();
        }

        if (input.Length > MaxInputLength)
        {
            return RegexTemplateResult.Fail(
                RegexTemplateStatus.InputTooLong,
                BuildTooLongMessage("输入", input.Length, MaxInputLength));
        }

        if (string.IsNullOrEmpty(pattern))
        {
            return RegexTemplateResult.Fail(
                RegexTemplateStatus.InvalidPattern,
                "正则表达式不能为空：请填写要匹配的模式。");
        }

        if (pattern.Length > MaxPatternLength)
        {
            return RegexTemplateResult.Fail(
                RegexTemplateStatus.PatternTooLong,
                BuildTooLongMessage("正则表达式", pattern.Length, MaxPatternLength));
        }

        replacement ??= string.Empty;
        if (replacement.Length > MaxReplacementLength)
        {
            return RegexTemplateResult.Fail(
                RegexTemplateStatus.ReplacementTooLong,
                BuildTooLongMessage("替换文本", replacement.Length, MaxReplacementLength));
        }

        var regexOptions = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;
        if (options.IgnoreCase)
        {
            regexOptions |= RegexOptions.IgnoreCase;
        }

        if (options.Multiline)
        {
            regexOptions |= RegexOptions.Multiline;
        }

        if (options.Singleline)
        {
            regexOptions |= RegexOptions.Singleline;
        }

        if (options.IgnorePatternWhitespace)
        {
            regexOptions |= RegexOptions.IgnorePatternWhitespace;
        }

        Regex regex;
        try
        {
            regex = new Regex(pattern, regexOptions, RegexTimeout);
        }
        catch (RegexParseException exception)
        {
            return RegexTemplateResult.Fail(
                RegexTemplateStatus.InvalidPattern,
                "正则表达式无效：" + exception.Message);
        }
        catch (NotSupportedException)
        {
            return RegexTemplateResult.Fail(
                RegexTemplateStatus.UnsupportedPattern,
                "该正则使用了非回溯模式不支持的特性（例如环视、反向引用、原子组或条件表达式）。" +
                "为保证线性时间，本工具只支持 .NET 非回溯引擎支持的正则子集；请移除这些结构后重试。");
        }
        catch (ArgumentException exception)
        {
            return RegexTemplateResult.Fail(
                RegexTemplateStatus.InvalidPattern,
                "正则表达式无效：" + exception.Message);
        }

        try
        {
            var builder = new StringBuilder(Math.Min(MaxOutputLength, Math.Max(64, input.Length)));
            var last = 0;
            var matchCount = 0;

            for (var match = regex.Match(input); match.Success; match = match.NextMatch())
            {
                if (!TryAppend(builder, input, last, match.Index - last))
                {
                    return RegexTemplateResult.Fail(RegexTemplateStatus.OutputTooLong, OutputTooLongMessage);
                }

                try
                {
                    if (!AppendReplacement(builder, match, replacement))
                    {
                        return RegexTemplateResult.Fail(RegexTemplateStatus.OutputTooLong, OutputTooLongMessage);
                    }
                }
                catch (ArgumentException exception)
                {
                    return RegexTemplateResult.Fail(
                        RegexTemplateStatus.InvalidReplacement,
                        "替换文本无效：" + exception.Message);
                }

                matchCount++;
                last = match.Index + match.Length;
            }

            if (!TryAppend(builder, input, last, input.Length - last))
            {
                return RegexTemplateResult.Fail(RegexTemplateStatus.OutputTooLong, OutputTooLongMessage);
            }

            return RegexTemplateResult.Ok(builder.ToString(), matchCount);
        }
        catch (RegexMatchTimeoutException)
        {
            return RegexTemplateResult.Fail(
                RegexTemplateStatus.RegexTimeout,
                "正则匹配超时（超过 " + RegexTimeout.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) +
                " 秒），已中止。请简化正则表达式或缩短输入后重试。");
        }
    }

    /// <summary>
    /// 把输入代入模板。只有 <c>{{text}}</c> 是占位符；详见 <see cref="RegexTemplateService"/> 的说明。
    /// 模板完全不含 <c>{{</c> 时，结果 = 模板 + 输入。
    /// </summary>
    /// <param name="input">输入文本；null 或空串视为空输入。</param>
    /// <param name="template">模板文字；不能为空，最长 <see cref="MaxTemplateLength"/> 个字符。</param>
    /// <param name="escapeMode">代入前对输入文本做的转义；默认不转义。</param>
    public static RegexTemplateResult Wrap(
        string? input,
        string? template,
        TemplateEscapeMode escapeMode = TemplateEscapeMode.None)
    {
        if (string.IsNullOrEmpty(input))
        {
            return RegexTemplateResult.Empty();
        }

        if (input.Length > MaxInputLength)
        {
            return RegexTemplateResult.Fail(
                RegexTemplateStatus.InputTooLong,
                BuildTooLongMessage("输入", input.Length, MaxInputLength));
        }

        if (string.IsNullOrEmpty(template))
        {
            return RegexTemplateResult.Fail(
                RegexTemplateStatus.EmptyTemplate,
                "模板不能为空：请填写模板，或选择一个预设。");
        }

        if (template.Length > MaxTemplateLength)
        {
            return RegexTemplateResult.Fail(
                RegexTemplateStatus.TemplateTooLong,
                BuildTooLongMessage("模板", template.Length, MaxTemplateLength));
        }

        var prepared = escapeMode switch
        {
            TemplateEscapeMode.Html => EscapeHtml(input),
            TemplateEscapeMode.JsonString => EscapeJsonString(input),
            _ => input
        };

        if (prepared.Length > MaxOutputLength)
        {
            return RegexTemplateResult.Fail(RegexTemplateStatus.OutputTooLong, OutputTooLongMessage);
        }

        if (template.IndexOf("{{", StringComparison.Ordinal) < 0)
        {
            if (template.Length > MaxOutputLength - prepared.Length)
            {
                return RegexTemplateResult.Fail(RegexTemplateStatus.OutputTooLong, OutputTooLongMessage);
            }

            return RegexTemplateResult.Ok(string.Concat(template, prepared));
        }

        var builder = new StringBuilder(Math.Min(MaxOutputLength, template.Length + prepared.Length));
        var index = 0;
        while (index < template.Length)
        {
            var current = template[index];
            if (current == '{' && index + 1 < template.Length && template[index + 1] == '{')
            {
                if (index + 3 < template.Length && template[index + 2] == '{' && template[index + 3] == '{')
                {
                    if (!TryAppend(builder, "{{", 0, 2))
                    {
                        return RegexTemplateResult.Fail(RegexTemplateStatus.OutputTooLong, OutputTooLongMessage);
                    }

                    index += 4;
                    continue;
                }

                var close = template.IndexOf("}}", index + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    return RegexTemplateResult.Fail(
                        RegexTemplateStatus.InvalidTemplate,
                        "模板中的占位符没有闭合：{{ 之后缺少 }}。仅支持 {{text}} 占位符。");
                }

                var name = template.Substring(index + 2, close - index - 2);
                if (!string.Equals(name, "text", StringComparison.Ordinal))
                {
                    return RegexTemplateResult.Fail(
                        RegexTemplateStatus.InvalidTemplate,
                        BuildUnknownPlaceholderMessage(name));
                }

                if (!TryAppend(builder, prepared, 0, prepared.Length))
                {
                    return RegexTemplateResult.Fail(RegexTemplateStatus.OutputTooLong, OutputTooLongMessage);
                }

                index = close + 2;
                continue;
            }

            if (current == '}' && index + 3 < template.Length && template[index + 1] == '}' &&
                template[index + 2] == '}' && template[index + 3] == '}')
            {
                if (!TryAppend(builder, "}}", 0, 2))
                {
                    return RegexTemplateResult.Fail(RegexTemplateStatus.OutputTooLong, OutputTooLongMessage);
                }

                index += 4;
                continue;
            }

            if (builder.Length >= MaxOutputLength)
            {
                return RegexTemplateResult.Fail(RegexTemplateStatus.OutputTooLong, OutputTooLongMessage);
            }

            builder.Append(current);
            index++;
        }

        return RegexTemplateResult.Ok(builder.ToString());
    }

    /// <summary>
    /// HTML 转义：<c>&amp;</c> → <c>&amp;amp;</c>、<c>&lt;</c> → <c>&amp;lt;</c>、<c>&gt;</c> → <c>&amp;gt;</c>、
    /// <c>"</c> → <c>&amp;quot;</c>、<c>'</c> → <c>&amp;#39;</c>；其它字符原样保留。null 视为空串。
    /// </summary>
    public static string EscapeHtml(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(input.Length + 16);
        foreach (var character in input)
        {
            switch (character)
            {
                case '&':
                    builder.Append("&amp;");
                    break;
                case '<':
                    builder.Append("&lt;");
                    break;
                case '>':
                    builder.Append("&gt;");
                    break;
                case '"':
                    builder.Append("&quot;");
                    break;
                case '\'':
                    builder.Append("&#39;");
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// JSON 字符串内容转义（不包含两侧的双引号）：双引号、反斜杠、控制字符（\b \f \n \r \t 及 \u00XX）
    /// 与未配对的 UTF-16 代理项会被转义；成对的代理项（如 emoji）与其它非 ASCII 字符原样保留。null 视为空串。
    /// </summary>
    public static string EscapeJsonString(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(input.Length + 16);
        for (var index = 0; index < input.Length; index++)
        {
            var character = input[index];
            switch (character)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (character < ' ')
                    {
                        AppendUnicodeEscape(builder, character);
                    }
                    else if (char.IsHighSurrogate(character) && index + 1 < input.Length && char.IsLowSurrogate(input[index + 1]))
                    {
                        builder.Append(character);
                        builder.Append(input[index + 1]);
                        index++;
                    }
                    else if (char.IsSurrogate(character))
                    {
                        AppendUnicodeEscape(builder, character);
                    }
                    else
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }

        return builder.ToString();
    }

    private static void AppendUnicodeEscape(StringBuilder builder, char character)
    {
        builder.Append("\\u");
        builder.Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
    }

    /// <summary>把替换文本拆成字面片段与单个 $ 引用逐段展开，并在追加前检查输出上限。</summary>
    private static bool AppendReplacement(StringBuilder builder, Match match, string replacement)
    {
        var index = 0;
        while (index < replacement.Length)
        {
            var dollar = replacement.IndexOf('$', index);
            if (dollar < 0)
            {
                return TryAppend(builder, replacement, index, replacement.Length - index);
            }

            if (dollar > index && !TryAppend(builder, replacement, index, dollar - index))
            {
                return false;
            }

            var end = FindReplacementTokenEnd(replacement, dollar);
            var token = replacement.Substring(dollar, end - dollar);
            var expanded = match.Result(token);
            if (!TryAppend(builder, expanded, 0, expanded.Length))
            {
                return false;
            }

            index = end;
        }

        return true;
    }

    /// <summary>
    /// 找出从 <paramref name="dollarIndex"/> 开始的单个 .NET 替换引用的结束位置。
    /// 数字引用按贪婪方式取完整数字串（例如 $10 作为一个引用交给 Match.Result 解释），
    /// ${name} 取到右花括号；无法识别时只取 $ 与其后一个字符，让 Match.Result 按字面输出。
    /// </summary>
    private static int FindReplacementTokenEnd(string replacement, int dollarIndex)
    {
        var next = dollarIndex + 1;
        if (next >= replacement.Length)
        {
            return replacement.Length;
        }

        var character = replacement[next];
        switch (character)
        {
            case '$':
            case '&':
            case '`':
            case '\'':
            case '+':
            case '_':
                return next + 1;
            case '{':
                var close = replacement.IndexOf('}', next + 1);
                return close < 0 ? replacement.Length : close + 1;
            default:
                if (character >= '0' && character <= '9')
                {
                    var end = next + 1;
                    while (end < replacement.Length && replacement[end] >= '0' && replacement[end] <= '9')
                    {
                        end++;
                    }

                    return end;
                }

                return next + 1;
        }
    }

    private static bool TryAppend(StringBuilder builder, string text, int start, int length)
    {
        if (length <= 0)
        {
            return true;
        }

        if (length > MaxOutputLength - builder.Length)
        {
            return false;
        }

        builder.Append(text, start, length);
        return true;
    }

    private static string BuildTooLongMessage(string what, int actualLength, int maxLength) =>
        string.Format(
            CultureInfo.InvariantCulture,
            "{0}过长：最多支持 {1:N0} 个字符，当前为 {2:N0} 个字符，请缩短后重试。",
            what,
            maxLength,
            actualLength);

    private static string BuildUnknownPlaceholderMessage(string name)
    {
        var display = name.Length > 40 ? name.Substring(0, 40) + "…" : name;
        var builder = new StringBuilder(display.Length);
        foreach (var character in display)
        {
            builder.Append(char.IsControl(character) ? ' ' : character);
        }

        return "模板中的占位符 {{" + builder + "}} 不受支持：只支持 {{text}}。" +
            "要输出字面量 {{，请写成 {{{{；要输出字面量 }}，请写成 }}}}。";
    }
}
