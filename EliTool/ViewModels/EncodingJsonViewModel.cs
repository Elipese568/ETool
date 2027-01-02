using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Text;

namespace EliTool.ViewModels;

/// <summary>“编码与 JSON 格式化”页面提供的操作，顺序与页面 ComboBox 的下标一致。</summary>
public enum EncodingJsonOperation
{
    /// <summary>标准 Base64 编码（UTF-8 文本）。</summary>
    Base64Encode = 0,

    /// <summary>标准 Base64 解码为 UTF-8 文本。</summary>
    Base64Decode = 1,

    /// <summary>RFC 3986 URL 百分号编码。</summary>
    UrlEncode = 2,

    /// <summary>URL 百分号解码（+ 按表单语义视为空格）。</summary>
    UrlDecode = 3,

    /// <summary>从任意文本中提取 http/https URL。</summary>
    UrlExtract = 4,

    /// <summary>JSON 美化（2 空格缩进）。</summary>
    JsonFormat = 5,

    /// <summary>JSON 压缩。</summary>
    JsonMinify = 6
}

/// <summary>状态条提示类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum EncodingJsonStatusKind
{
    /// <summary>不显示提示。</summary>
    None,

    /// <summary>温和提示（空输入、未找到链接等），不是错误。</summary>
    Hint,

    /// <summary>操作成功（例如已复制）。</summary>
    Success,

    /// <summary>解析或操作失败。</summary>
    Error
}

/// <summary>
/// “编码与 JSON 格式化”页面交互状态。Base64、URL 与 JSON 的规则全部在
/// <see cref="Base64UrlCodec"/> 与 <see cref="JsonFormatService"/> 中实现，
/// 本类只负责“输入/操作 → 状态 → 可绑定属性”的映射，不直接操作控件。
/// </summary>
public partial class EncodingJsonViewModel : ObservableRecipient
{
    /// <summary>输入不超过该字符数时随输入即时预览；超过后需点击“转换”生成结果。</summary>
    public const int AutoPreviewLimit = 64 * 1024;

    /// <summary>操作数量（与 <see cref="EncodingJsonOperation"/> 的取值个数一致）。</summary>
    public const int OperationCount = 7;

    private const string DefaultSummary = "输入后即时预览；内容较长时可点击“转换”生成结果。";

    private string _inputText = string.Empty;
    private EncodingJsonOperation _operation = EncodingJsonOperation.Base64Encode;
    private string _outputText = string.Empty;
    private string _summaryText = DefaultSummary;
    private string _statusMessage = string.Empty;
    private EncodingJsonStatusKind _statusKind = EncodingJsonStatusKind.None;

    public EncodingJsonViewModel()
    {
        Refresh();
    }

    public string PageTitle => "编码与 JSON 格式化";

    public string PageSubtitle => "Base64、URL 百分号编解码与 URL 提取，JSON 美化与压缩 · 全部在本机完成";

    /// <summary>用户输入的原始文本；变更后立即按当前操作重新计算（超长时暂停即时预览）。</summary>
    public string InputText
    {
        get => _inputText;
        set
        {
            var normalized = value ?? string.Empty;
            if (SetProperty(ref _inputText, normalized))
            {
                Refresh();
            }
        }
    }

    /// <summary>当前操作。</summary>
    public EncodingJsonOperation Operation => _operation;

    /// <summary>输入框标题，随操作变化。</summary>
    public string InputHeader => _operation switch
    {
        EncodingJsonOperation.Base64Encode => "文本（UTF-8）",
        EncodingJsonOperation.Base64Decode => "Base64 文本",
        EncodingJsonOperation.UrlEncode => "文本（UTF-8）",
        EncodingJsonOperation.UrlDecode => "URL 编码文本",
        EncodingJsonOperation.UrlExtract => "包含链接的文本",
        EncodingJsonOperation.JsonFormat => "JSON 文本",
        EncodingJsonOperation.JsonMinify => "JSON 文本",
        _ => "输入"
    };

    /// <summary>输入框占位提示，随操作变化。</summary>
    public string InputPlaceholder => _operation switch
    {
        EncodingJsonOperation.Base64Encode => "例如：Hello, 世界！",
        EncodingJsonOperation.Base64Decode => "例如：SGVsbG8sIOS4lueVjO+8gQ==",
        EncodingJsonOperation.UrlEncode => "例如：a b + 中文",
        EncodingJsonOperation.UrlDecode => "例如：a%20b+%E4%B8%AD%E6%96%87",
        EncodingJsonOperation.UrlExtract => "粘贴包含 http/https 链接的文本",
        EncodingJsonOperation.JsonFormat => "例如：{\"name\":\"ETool\",\"items\":[1,2,3]}",
        EncodingJsonOperation.JsonMinify => "例如：{ \"name\": \"ETool\" }",
        _ => string.Empty
    };

    /// <summary>输出框标题，随操作变化。</summary>
    public string OutputHeader => _operation switch
    {
        EncodingJsonOperation.Base64Encode => "Base64 结果",
        EncodingJsonOperation.Base64Decode => "解码后的文本",
        EncodingJsonOperation.UrlEncode => "URL 编码结果",
        EncodingJsonOperation.UrlDecode => "解码后的文本",
        EncodingJsonOperation.UrlExtract => "提取的 URL（每行一条）",
        EncodingJsonOperation.JsonFormat => "美化后的 JSON",
        EncodingJsonOperation.JsonMinify => "压缩后的 JSON",
        _ => "结果"
    };

    public string OutputPlaceholder => "结果会显示在这里。";

    /// <summary>当前操作的规则说明，显示在输入卡片底部。</summary>
    public string DescriptionText => _operation switch
    {
        EncodingJsonOperation.Base64Encode =>
            "标准 Base64（带 = 填充、不换行），按 UTF-8 字节编码；不支持 URL-safe 变体。",
        EncodingJsonOperation.Base64Decode =>
            "解码前忽略所有空白字符；只接受标准 Base64（A-Z、a-z、0-9、+、/ 与 = 填充），不支持 URL-safe 变体。解码后的字节必须是有效的 UTF-8 文本，否则会报错，不会显示成乱码。",
        EncodingJsonOperation.UrlEncode =>
            "按 RFC 3986 编码：仅 A-Z、a-z、0-9、-、_、.、~ 保持原样；其余字符按 UTF-8 字节写成 %XX（大写十六进制），空格写成 %20。",
        EncodingJsonOperation.UrlDecode =>
            "解码 %XX（十六进制大小写均可）；+ 按表单语义解码为空格，字面加号应写作 %2B。后面不是两位十六进制的 % 原样保留；无法按 UTF-8 解码的字节显示为替换字符 U+FFFD（\uFFFD）。",
        EncodingJsonOperation.UrlExtract =>
            "从文本中查找 http:// 与 https:// 链接（协议名不区分大小写），每行输出一条。会去掉末尾常见的半角标点和不配对的右括号；单条最长 2048 个字符，最多 500 条，更长的候选会被跳过。",
        EncodingJsonOperation.JsonFormat =>
            "使用 System.Text.Json 解析，输出 2 空格缩进、LF 换行的 JSON。对象键的顺序与重复键、数字字面量都按原文保留（不经过 double）；中文等非 ASCII 字符直接输出，不转义成 \\uXXXX。",
        EncodingJsonOperation.JsonMinify =>
            "去除 JSON 中所有非必要的空白；对象键顺序与数字字面量按原文保留。语法错误会显示行、列位置。",
        _ => string.Empty
    };

    /// <summary>当前结果文本；没有结果时为空串。</summary>
    public string OutputText
    {
        get => _outputText;
        private set
        {
            if (SetProperty(ref _outputText, value))
            {
                OnPropertyChanged(nameof(HasOutput));
            }
        }
    }

    /// <summary>是否存在可复制的结果，用于控制复制按钮可用性。</summary>
    public bool HasOutput => _outputText.Length > 0;

    /// <summary>一行摘要：成功时的字符数，或空输入/超长时的操作提示。</summary>
    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    /// <summary>状态条文案；为空表示不显示状态条。</summary>
    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    public EncodingJsonStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    /// <summary>按 ComboBox 下标切换操作；取值越界或与当前相同时忽略。切换后按当前输入重新计算。</summary>
    public void SetOperation(int index)
    {
        if (index < 0 || index >= OperationCount)
        {
            return;
        }

        var operation = (EncodingJsonOperation)index;
        if (operation == _operation)
        {
            return;
        }

        _operation = operation;
        OnPropertyChanged(nameof(Operation));
        OnPropertyChanged(nameof(InputHeader));
        OnPropertyChanged(nameof(InputPlaceholder));
        OnPropertyChanged(nameof(OutputHeader));
        OnPropertyChanged(nameof(DescriptionText));
        Refresh();
    }

    /// <summary>对当前输入显式执行一次所选操作（超长输入也适用）；空输入时给出提示。</summary>
    public void Convert()
    {
        if (_inputText.Length == 0)
        {
            Refresh();
            return;
        }

        Execute();
    }

    /// <summary>清空输入与结果，并回到当前操作的空输入提示。</summary>
    public void Clear()
    {
        if (_inputText.Length == 0)
        {
            Refresh();
            return;
        }

        InputText = string.Empty;
    }

    public void ReportHint(string message)
    {
        StatusKind = EncodingJsonStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = EncodingJsonStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = EncodingJsonStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = EncodingJsonStatusKind.None;
        StatusMessage = string.Empty;
    }

    /// <summary>输入或操作变化后重新计算结果。空输入给温和提示；超过即时预览上限时等待用户点击“转换”。</summary>
    private void Refresh()
    {
        if (_inputText.Length == 0)
        {
            OutputText = string.Empty;
            SummaryText = DefaultSummary;
            ReportHint(GetEmptyHint());
            return;
        }

        if (_inputText.Length > AutoPreviewLimit)
        {
            OutputText = string.Empty;
            SummaryText = string.Format(
                CultureInfo.InvariantCulture,
                "输入 {0:N0} 个字符，超过即时预览上限（{1:N0}）。点击“转换”生成结果。",
                _inputText.Length,
                AutoPreviewLimit);
            DismissStatus();
            return;
        }

        Execute();
    }

    private void Execute()
    {
        try
        {
            if (_operation == EncodingJsonOperation.UrlExtract)
            {
                ApplyExtraction(Base64UrlCodec.ExtractUrls(_inputText));
                return;
            }

            var result = _operation switch
            {
                EncodingJsonOperation.Base64Encode => Base64UrlCodec.EncodeBase64(_inputText),
                EncodingJsonOperation.Base64Decode => Base64UrlCodec.DecodeBase64(_inputText),
                EncodingJsonOperation.UrlEncode => Base64UrlCodec.EncodeUrl(_inputText),
                EncodingJsonOperation.UrlDecode => Base64UrlCodec.DecodeUrl(_inputText),
                EncodingJsonOperation.JsonFormat => JsonFormatService.Beautify(_inputText),
                EncodingJsonOperation.JsonMinify => JsonFormatService.Minify(_inputText),
                _ => TextCodecResult.Fail(TextCodecStatus.InvalidBase64, "未知的操作，请重新选择操作模式。")
            };

            ApplyTextResult(result);
        }
        catch (Exception exception)
        {
            // 核心逻辑不应抛出可预期异常；这里是最后一道保护，保证 UI 线程不会崩溃。
            OutputText = string.Empty;
            SummaryText = string.Empty;
            ReportError($"处理时发生意外错误：{exception.Message}");
        }
    }

    private void ApplyTextResult(TextCodecResult result)
    {
        switch (result.Status)
        {
            case TextCodecStatus.EmptyInput:
                OutputText = string.Empty;
                SummaryText = DefaultSummary;
                ReportHint(GetEmptyHint());
                break;

            case TextCodecStatus.Success:
                OutputText = result.Value;
                SummaryText = BuildSuccessSummary(result.Value);
                DismissStatus();
                break;

            default:
                OutputText = string.Empty;
                SummaryText = string.Empty;
                ReportError(result.Error ?? "处理失败，请检查输入。");
                break;
        }
    }

    private void ApplyExtraction(UrlExtractionResult result)
    {
        if (result.Status == TextCodecStatus.EmptyInput)
        {
            OutputText = string.Empty;
            SummaryText = DefaultSummary;
            ReportHint(GetEmptyHint());
            return;
        }

        if (!result.Success)
        {
            OutputText = string.Empty;
            SummaryText = string.Empty;
            ReportError(result.Error ?? "提取 URL 失败，请检查输入。");
            return;
        }

        if (result.Urls.Count == 0)
        {
            OutputText = string.Empty;
            SummaryText = "未找到 http/https 链接。";
            ReportHint("未在输入中找到 http/https 链接。");
            return;
        }

        OutputText = result.Text;
        SummaryText = BuildExtractionSummary(result);
        DismissStatus();
    }

    private string BuildSuccessSummary(string output)
    {
        var inputCount = FormatCount(_inputText.Length);
        var outputCount = FormatCount(output.Length);

        return _operation switch
        {
            EncodingJsonOperation.Base64Encode => $"已生成标准 Base64：输入 {inputCount} 个字符 → 输出 {outputCount} 个字符。",
            EncodingJsonOperation.Base64Decode => $"已解码为文本：输入 {inputCount} 个字符 → 输出 {outputCount} 个字符。",
            EncodingJsonOperation.UrlEncode => $"已按 RFC 3986 编码：输入 {inputCount} 个字符 → 输出 {outputCount} 个字符。",
            EncodingJsonOperation.UrlDecode => $"已解码：输入 {inputCount} 个字符 → 输出 {outputCount} 个字符。",
            EncodingJsonOperation.JsonFormat => $"已美化 JSON：输入 {inputCount} 个字符 → 输出 {outputCount} 个字符。",
            EncodingJsonOperation.JsonMinify => $"已压缩 JSON：输入 {inputCount} 个字符 → 输出 {outputCount} 个字符。",
            _ => $"输出 {outputCount} 个字符。"
        };
    }

    private static string BuildExtractionSummary(UrlExtractionResult result)
    {
        var summary = $"共提取 {FormatCount(result.Urls.Count)} 条 URL。";

        if (result.SkippedCount > 0)
        {
            summary += string.Format(
                CultureInfo.InvariantCulture,
                " 已跳过 {0:N0} 条超过 {1:N0} 个字符的链接。",
                result.SkippedCount,
                Base64UrlCodec.MaxExtractedUrlLength);
        }

        if (result.LimitReached)
        {
            summary += string.Format(
                CultureInfo.InvariantCulture,
                " 已达到 {0:N0} 条上限，仅输出前 {0:N0} 条。",
                Base64UrlCodec.MaxExtractedUrlCount);
        }

        return summary;
    }

    private string GetEmptyHint() => _operation switch
    {
        EncodingJsonOperation.Base64Encode => "请输入要编码为 Base64 的文本。",
        EncodingJsonOperation.Base64Decode => "请输入要解码的 Base64 文本。",
        EncodingJsonOperation.UrlEncode => "请输入要进行 URL 编码的文本。",
        EncodingJsonOperation.UrlDecode => "请输入要解码的 URL 编码文本。",
        EncodingJsonOperation.UrlExtract => "请粘贴包含 http/https 链接的文本。",
        EncodingJsonOperation.JsonFormat => "请输入要美化的 JSON 文本。",
        EncodingJsonOperation.JsonMinify => "请输入要压缩的 JSON 文本。",
        _ => "请输入要处理的文本。"
    };

    private static string FormatCount(int count) => count.ToString("N0", CultureInfo.InvariantCulture);
}
