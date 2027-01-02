using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Text;

namespace EliTool.ViewModels;

/// <summary>状态条提示类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum TextCleanupStatusKind
{
    /// <summary>不显示提示。</summary>
    None,

    /// <summary>温和提示（空输入、没有可复制结果等），不是错误。</summary>
    Hint,

    /// <summary>操作成功（清理完成、已复制等）。</summary>
    Success,

    /// <summary>输入过长或清理失败。</summary>
    Error
}

/// <summary>
/// 文本清理与统计页面的交互状态。所有规则与统计都委托给 <see cref="TextCleanupService"/>，
/// 本类只负责选项 → 结果、状态条与可绑定属性的映射，以及本地复制提示。
/// 清理是同步的，但输入长度受 <see cref="TextCleanupService.MaxInputLength"/> 保护。
/// </summary>
public partial class TextCleanupViewModel : ObservableRecipient
{
    private const string EmptyHint = "请先输入要清理的文本。";
    private const string DefaultStatisticsHint = "清理后显示字符、非空白字符、词、行与 UTF-8 字节统计。";

    private string _inputText = string.Empty;
    private string _outputText = string.Empty;
    private TextStatistics? _statistics;
    private string _statusMessage = string.Empty;
    private TextCleanupStatusKind _statusKind = TextCleanupStatusKind.None;
    private bool _trimWhitespace = true;
    private bool _mergeHardLineBreaks;
    private bool _collapseWhitespace;
    private bool _normalizePunctuation;
    private bool _stripMarkdown;

    public TextCleanupViewModel()
    {
    }

    public string PageTitle => "文本清理与统计";

    public string PageSubtitle => "去首尾空白 · 合并 PDF 硬折行 · 压缩连续空白 · 中英标点归一化 · 移除 Markdown · 本地统计";

    public string InputPlaceholder => "在这里粘贴或输入要清理的文本，再点击“清理”。";

    public string OutputPlaceholder => "清理结果会显示在这里（只读）。";

    /// <summary>说明统计口径与“统计的是清理后的文本”。</summary>
    public string StatisticsNote => "统计对象是清理后的文本。字符按 Unicode 标量计；词数按汉字逐字、拉丁/数字连续串按词计。";

    /// <summary>用户输入的文本；改变时旧的清理结果与统计会失效并清空。</summary>
    public string InputText
    {
        get => _inputText;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _inputText, text))
            {
                OnPropertyChanged(nameof(InputLengthText));
                OnPropertyChanged(nameof(IsInputTooLong));
                InvalidateResult();
            }
        }
    }

    /// <summary>清理后的只读结果；未清理或输入/选项变化后为空串。</summary>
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

    /// <summary>是否已有非空结果，用于启用“复制结果”和“用结果替换输入”。</summary>
    public bool HasOutput => _outputText.Length > 0;

    /// <summary>输入长度提示；超限时明确提示需要缩短。</summary>
    public string InputLengthText
    {
        get
        {
            var current = _inputText.Length.ToString("N0", CultureInfo.CurrentCulture);
            var max = TextCleanupService.MaxInputLength.ToString("N0", CultureInfo.CurrentCulture);
            return IsInputTooLong
                ? string.Format(CultureInfo.CurrentCulture, "{0} / {1} 字符 · 已超过上限，请缩短后再清理", current, max)
                : string.Format(CultureInfo.CurrentCulture, "{0} / {1} 字符", current, max);
        }
    }

    /// <summary>当前输入是否超过同步清理的长度上限。</summary>
    public bool IsInputTooLong => _inputText.Length > TextCleanupService.MaxInputLength;

    public bool TrimWhitespace
    {
        get => _trimWhitespace;
        set
        {
            if (SetProperty(ref _trimWhitespace, value))
            {
                InvalidateResult();
            }
        }
    }

    public bool MergeHardLineBreaks
    {
        get => _mergeHardLineBreaks;
        set
        {
            if (SetProperty(ref _mergeHardLineBreaks, value))
            {
                InvalidateResult();
            }
        }
    }

    public bool CollapseWhitespace
    {
        get => _collapseWhitespace;
        set
        {
            if (SetProperty(ref _collapseWhitespace, value))
            {
                InvalidateResult();
            }
        }
    }

    public bool NormalizePunctuation
    {
        get => _normalizePunctuation;
        set
        {
            if (SetProperty(ref _normalizePunctuation, value))
            {
                InvalidateResult();
            }
        }
    }

    public bool StripMarkdown
    {
        get => _stripMarkdown;
        set
        {
            if (SetProperty(ref _stripMarkdown, value))
            {
                InvalidateResult();
            }
        }
    }

    public string CharacterCountText => FormatCount(_statistics?.Characters);

    public string NonWhitespaceCountText => FormatCount(_statistics?.NonWhitespaceCharacters);

    public string WordCountText => FormatCount(_statistics?.Words);

    public string LineCountText => FormatCount(_statistics?.Lines);

    public string ByteCountText => FormatCount(_statistics?.Utf8Bytes);

    /// <summary>一行式统计摘要；未清理时为口径说明。</summary>
    public string StatisticsSummary
    {
        get
        {
            if (_statistics is null)
            {
                return DefaultStatisticsHint;
            }

            return string.Format(
                CultureInfo.CurrentCulture,
                "字符 {0} · 非空白 {1} · 词 {2} · 行 {3} · UTF-8 {4} 字节",
                CharacterCountText,
                NonWhitespaceCountText,
                WordCountText,
                LineCountText,
                ByteCountText);
        }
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

    public TextCleanupStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    /// <summary>按当前输入与勾选的选项执行清理并更新结果、统计与状态条。</summary>
    public void Clean()
    {
        if (_inputText.Length == 0)
        {
            ClearResult();
            ReportHint(EmptyHint);
            return;
        }

        if (_inputText.Length > TextCleanupService.MaxInputLength)
        {
            ClearResult();
            ReportError(string.Format(
                CultureInfo.CurrentCulture,
                "输入过长：最多支持 {0:N0} 个字符，当前 {1:N0} 个字符。请缩短文本后再清理。",
                TextCleanupService.MaxInputLength,
                _inputText.Length));
            return;
        }

        var options = new TextCleanupOptions
        {
            TrimWhitespace = _trimWhitespace,
            MergeHardLineBreaks = _mergeHardLineBreaks,
            CollapseWhitespace = _collapseWhitespace,
            NormalizePunctuation = _normalizePunctuation,
            StripMarkdown = _stripMarkdown
        };

        var result = TextCleanupService.Clean(_inputText, options);

        if (result.Status == TextCleanupStatus.InputTooLong)
        {
            ClearResult();
            ReportError(result.ErrorMessage ?? "输入过长，无法清理。");
            return;
        }

        if (result.Status == TextCleanupStatus.Empty)
        {
            ClearResult();
            ReportHint(EmptyHint);
            return;
        }

        var inputLength = _inputText.Length;
        OutputText = result.Text;
        _statistics = result.Statistics;
        NotifyStatisticsChanged();

        if (result.Text.Length == 0)
        {
            ReportSuccess("清理完成，结果为空。");
        }
        else
        {
            ReportSuccess(string.Format(
                CultureInfo.CurrentCulture,
                "清理完成：{0:N0} → {1:N0} 个字符。",
                inputLength,
                result.Text.Length));
        }
    }

    /// <summary>清空输入、结果、统计和状态条。</summary>
    public void Clear()
    {
        _inputText = string.Empty;
        OnPropertyChanged(nameof(InputText));
        OnPropertyChanged(nameof(InputLengthText));
        OnPropertyChanged(nameof(IsInputTooLong));
        ClearResult();
        DismissStatus();
    }

    /// <summary>把当前结果写回输入框，便于继续调整选项后再次清理。</summary>
    public void ReplaceInputWithOutput()
    {
        if (_outputText.Length == 0)
        {
            ReportHint("当前没有可替换输入的结果。");
            return;
        }

        _inputText = _outputText;
        OnPropertyChanged(nameof(InputText));
        OnPropertyChanged(nameof(InputLengthText));
        OnPropertyChanged(nameof(IsInputTooLong));

        ClearResult();
        DismissStatus();
        ReportSuccess("已将结果写回输入，可继续调整选项后再次清理。");
    }

    /// <summary>取当前输出文本（用于复制）；没有结果时返回空串。</summary>
    public string GetOutputText() => _outputText;

    public void ReportHint(string message)
    {
        StatusKind = TextCleanupStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = TextCleanupStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = TextCleanupStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = TextCleanupStatusKind.None;
        StatusMessage = string.Empty;
    }

    private void ClearResult()
    {
        OutputText = string.Empty;
        _statistics = null;
        NotifyStatisticsChanged();
    }

    private void InvalidateResult()
    {
        ClearResult();
        DismissStatus();
    }

    private void NotifyStatisticsChanged()
    {
        OnPropertyChanged(nameof(CharacterCountText));
        OnPropertyChanged(nameof(NonWhitespaceCountText));
        OnPropertyChanged(nameof(WordCountText));
        OnPropertyChanged(nameof(LineCountText));
        OnPropertyChanged(nameof(ByteCountText));
        OnPropertyChanged(nameof(StatisticsSummary));
    }

    private static string FormatCount(int? value) =>
        value.HasValue ? value.Value.ToString("N0", CultureInfo.CurrentCulture) : "—";
}
