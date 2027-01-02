using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Text;
using Microsoft.UI.Xaml;

namespace EliTool.ViewModels;

/// <summary>状态条提示类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum RegexTemplateStatusKind
{
    /// <summary>不显示提示。</summary>
    None,

    /// <summary>温和提示（空输入、没有可复制结果等），不是错误。</summary>
    Hint,

    /// <summary>操作成功（复制成功、已写回输入等）。</summary>
    Success,

    /// <summary>正则 / 模板无效、超长或处理失败。</summary>
    Error
}

/// <summary>
/// “正则替换与模板”页面的交互状态。正则替换、模板包裹、转义与全部上限都委托给
/// <see cref="RegexTemplateService"/>；本类只负责“输入 + 模式选项 → 结果 / 状态条”的映射，
/// 不直接操作控件，也不联网或保存输入。
/// </summary>
public partial class RegexTemplateViewModel : ObservableRecipient
{
    /// <summary>模式数量：0 正则替换、1 模板包裹。</summary>
    public const int ModeCount = 2;

    /// <summary>正则替换模式在模式下拉框中的下标。</summary>
    public const int RegexModeIndex = 0;

    /// <summary>模板包裹模式在模式下拉框中的下标。</summary>
    public const int TemplateModeIndex = 1;

    /// <summary>输入不超过该字符数时随输入即时预览；超过后需点击“替换 / 应用模板”生成结果。</summary>
    public const int AutoPreviewLimit = 64 * 1024;

    private const string DefaultSummary = "输入后即时预览；内容较长时点击按钮生成结果。";

    private static readonly string DefaultTemplate =
        RegexTemplateService.GetPreset(TemplatePreset.MarkdownCodeFence)?.Template ?? "{{text}}";

    private int _modeIndex = RegexModeIndex;
    private string _inputText = string.Empty;
    private string _patternText = string.Empty;
    private string _replacementText = string.Empty;
    private string _templateText = DefaultTemplate;
    private int _presetIndex = (int)TemplatePreset.MarkdownCodeFence;
    private bool _ignoreCase;
    private bool _multiline;
    private bool _singleline;
    private string _outputText = string.Empty;
    private bool _hasResult;
    private string _summaryText = DefaultSummary;
    private string _statusMessage = string.Empty;
    private RegexTemplateStatusKind _statusKind = RegexTemplateStatusKind.None;

    public RegexTemplateViewModel()
    {
        Refresh();
    }

    public string PageTitle => "正则替换与模板";

    public string PageSubtitle => "非回溯 .NET 正则替换与 {{text}} 模板包裹 · 常用预设 · 全部在本机完成";

    /// <summary>模板预设数量：0 自定义 + <see cref="RegexTemplateService.Presets"/> 中的预设。</summary>
    public static int PresetCount => RegexTemplateService.Presets.Count + 1;

    /// <summary>当前模式：0 正则替换、1 模板包裹。</summary>
    public int ModeIndex => _modeIndex;

    /// <summary>是否处于正则替换模式。</summary>
    public bool IsRegexMode => _modeIndex == RegexModeIndex;

    /// <summary>是否处于模板包裹模式。</summary>
    public bool IsTemplateMode => _modeIndex == TemplateModeIndex;

    /// <summary>正则替换设置区的可见性。</summary>
    public Visibility RegexPanelVisibility => IsRegexMode ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>模板设置区与模板帮助的可见性。</summary>
    public Visibility TemplatePanelVisibility => IsTemplateMode ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>原文输入；每次变更立即重新计算（超长时暂停即时预览）。</summary>
    public string InputText
    {
        get => _inputText;
        set
        {
            if (SetProperty(ref _inputText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(InputLengthText));
                Refresh();
            }
        }
    }

    /// <summary>输入框占位提示，随模式变化。</summary>
    public string InputPlaceholder => IsRegexMode
        ? "在这里粘贴要替换的文本，例如：foo-12, foo-34"
        : "在这里粘贴要包裹的文本，例如：Console.WriteLine(\"hi\");";

    /// <summary>输入长度 / 上限提示。</summary>
    public string InputLengthText => string.Format(
        CultureInfo.CurrentCulture,
        "{0:N0} / {1:N0} 字符",
        _inputText.Length,
        RegexTemplateService.MaxInputLength);

    /// <summary>正则表达式（.NET 语法，非回溯引擎）。</summary>
    public string PatternText
    {
        get => _patternText;
        set
        {
            if (SetProperty(ref _patternText, value ?? string.Empty))
            {
                Refresh();
            }
        }
    }

    /// <summary>替换文本（.NET 替换语法，如 $1、${name}；留空表示删除匹配）。</summary>
    public string ReplacementText
    {
        get => _replacementText;
        set
        {
            if (SetProperty(ref _replacementText, value ?? string.Empty))
            {
                Refresh();
            }
        }
    }

    /// <summary>模板文字；默认是 Markdown 代码围栏。</summary>
    public string TemplateText
    {
        get => _templateText;
        set
        {
            if (SetProperty(ref _templateText, value ?? string.Empty))
            {
                Refresh();
            }
        }
    }

    /// <summary>正则选项：忽略大小写。</summary>
    public bool IgnoreCase
    {
        get => _ignoreCase;
        set
        {
            if (SetProperty(ref _ignoreCase, value))
            {
                Refresh();
            }
        }
    }

    /// <summary>正则选项：多行模式（^ 与 $ 匹配每一行）。</summary>
    public bool Multiline
    {
        get => _multiline;
        set
        {
            if (SetProperty(ref _multiline, value))
            {
                Refresh();
            }
        }
    }

    /// <summary>正则选项：单行模式（. 匹配换行符）。</summary>
    public bool Singleline
    {
        get => _singleline;
        set
        {
            if (SetProperty(ref _singleline, value))
            {
                Refresh();
            }
        }
    }

    /// <summary>当前预设下标：0 自定义模板，1..N 与 <see cref="RegexTemplateService.Presets"/> 顺序一致。</summary>
    public int PresetIndex => _presetIndex;

    /// <summary>当前预设的说明（中文）；自定义时为固定说明。</summary>
    public string PresetDescription
    {
        get
        {
            if (_presetIndex <= 0)
            {
                return "自定义模板：按原样使用模板，不对输入转义；只有 {{text}} 会被替换为输入。";
            }

            return RegexTemplateService.GetPreset((TemplatePreset)_presetIndex)?.Description ?? string.Empty;
        }
    }

    /// <summary>主操作按钮的文案，随模式变化。</summary>
    public string ExecuteButtonText => IsRegexMode ? "替换" : "应用模板";

    /// <summary>当前结果文本；失败、空输入或需要点击按钮时为 empty。</summary>
    public string OutputText
    {
        get => _outputText;
        private set => SetProperty(ref _outputText, value);
    }

    /// <summary>是否已有成功结果（结果可以是空串，例如正则删除了全部内容）。</summary>
    public bool HasResult => _hasResult;

    /// <summary>一行摘要：成功时的命中数与字符数，或空输入 / 超长时的操作提示。</summary>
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

    public RegexTemplateStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    /// <summary>切换模式（0 正则替换、1 模板包裹）；取值越界或与当前相同时忽略。</summary>
    public void SetMode(int index)
    {
        if (index < 0 || index >= ModeCount || index == _modeIndex)
        {
            return;
        }

        _modeIndex = index;
        OnPropertyChanged(nameof(ModeIndex));
        OnPropertyChanged(nameof(IsRegexMode));
        OnPropertyChanged(nameof(IsTemplateMode));
        OnPropertyChanged(nameof(RegexPanelVisibility));
        OnPropertyChanged(nameof(TemplatePanelVisibility));
        OnPropertyChanged(nameof(InputPlaceholder));
        OnPropertyChanged(nameof(ExecuteButtonText));
        Refresh();
    }

    /// <summary>
    /// 选择预设（0 自定义模板、1..N 对应 <see cref="RegexTemplateService.Presets"/>）。
    /// 选择非自定义预设会把模板输入框替换为该预设的模板，并启用预设的输入转义方式。
    /// </summary>
    public void SetPreset(int index)
    {
        if (index < 0 || index >= PresetCount || index == _presetIndex)
        {
            return;
        }

        _presetIndex = index;
        OnPropertyChanged(nameof(PresetIndex));
        OnPropertyChanged(nameof(PresetDescription));

        var preset = (TemplatePreset)index;
        if (preset != TemplatePreset.Custom)
        {
            var definition = RegexTemplateService.GetPreset(preset);
            if (definition is not null)
            {
                _templateText = definition.Template;
                OnPropertyChanged(nameof(TemplateText));
            }
        }

        Refresh();
    }

    /// <summary>对当前输入显式执行一次当前模式的操作（超长输入也适用）；空输入时给出提示。</summary>
    public void Execute()
    {
        if (_inputText.Length == 0)
        {
            Refresh();
            return;
        }

        ExecuteCore(reportSuccess: true);
    }

    /// <summary>清空输入与结果；正则 / 替换文本 / 模板 / 选项保持不变，便于继续处理下一段文本。</summary>
    public void Clear()
    {
        if (_inputText.Length == 0)
        {
            Refresh();
            return;
        }

        _inputText = string.Empty;
        OnPropertyChanged(nameof(InputText));
        OnPropertyChanged(nameof(InputLengthText));
        Refresh();
    }

    /// <summary>把当前结果写回输入框（便于继续处理），随后清空结果并给出成功提示。</summary>
    public void ReplaceInputWithOutput()
    {
        if (!_hasResult)
        {
            ReportHint("当前没有可写回输入的结果。");
            return;
        }

        var text = _outputText;
        _inputText = text;
        OnPropertyChanged(nameof(InputText));
        OnPropertyChanged(nameof(InputLengthText));
        ClearResult();
        SummaryText = DefaultSummary;
        DismissStatus();
        ReportSuccess(text.Length == 0
            ? "结果为空，已清空输入。"
            : "已将结果写回输入；可继续编辑后再次执行。");
    }

    /// <summary>取当前输出文本（用于复制）；没有结果时返回空串。</summary>
    public string GetOutputText() => _hasResult ? _outputText : string.Empty;

    public void ReportHint(string message)
    {
        StatusKind = RegexTemplateStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = RegexTemplateStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = RegexTemplateStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = RegexTemplateStatusKind.None;
        StatusMessage = string.Empty;
    }

    /// <summary>输入或选项变化后重新计算：空输入给提示；超过即时预览上限时等待用户点击按钮。</summary>
    private void Refresh()
    {
        if (_inputText.Length == 0)
        {
            ClearResult();
            SummaryText = DefaultSummary;
            ReportHint(GetEmptyHint());
            return;
        }

        if (_inputText.Length > AutoPreviewLimit)
        {
            ClearResult();
            SummaryText = string.Format(
                CultureInfo.InvariantCulture,
                "输入 {0:N0} 个字符，超过即时预览上限（{1:N0}）。点击“{2}”生成结果。",
                _inputText.Length,
                AutoPreviewLimit,
                ExecuteButtonText);
            DismissStatus();
            return;
        }

        ExecuteCore(reportSuccess: false);
    }

    private void ExecuteCore(bool reportSuccess)
    {
        try
        {
            RegexTemplateResult result;
            if (_modeIndex == RegexModeIndex)
            {
                var options = new RegexTemplateOptions(_ignoreCase, _multiline, _singleline);
                result = RegexTemplateService.Replace(_inputText, _patternText, _replacementText, options);
            }
            else
            {
                result = RegexTemplateService.Wrap(_inputText, _templateText, GetEscapeMode());
            }

            if (result.Status == RegexTemplateStatus.EmptyInput)
            {
                ClearResult();
                SummaryText = DefaultSummary;
                ReportHint(GetEmptyHint());
                return;
            }

            if (!result.Success)
            {
                ClearResult();
                SummaryText = "请修正上面的提示后重试。";
                ReportError(result.Error ?? "处理失败，请检查输入。");
                return;
            }

            _hasResult = true;
            OutputText = result.Output;
            OnPropertyChanged(nameof(HasResult));
            SummaryText = BuildSuccessSummary(result);

            if (reportSuccess)
            {
                ReportSuccess(SummaryText);
            }
            else
            {
                DismissStatus();
            }
        }
        catch (Exception exception)
        {
            // 核心逻辑不应抛出可预期异常；这里是最后一道保护，保证 UI 线程不会崩溃。
            ClearResult();
            SummaryText = "请修正输入后重试。";
            ReportError($"处理时发生意外错误：{exception.Message}");
        }
    }

    private TemplateEscapeMode GetEscapeMode()
    {
        if (_presetIndex <= 0)
        {
            return TemplateEscapeMode.None;
        }

        return RegexTemplateService.GetPreset((TemplatePreset)_presetIndex)?.EscapeMode ?? TemplateEscapeMode.None;
    }

    private string GetEmptyHint() => IsRegexMode
        ? "请输入要处理的文本，并填写正则表达式与替换文本（替换文本可以为空，表示删除匹配）。"
        : "请输入要处理的文本；模板默认是 Markdown 代码围栏，可修改模板或选择预设。";

    private string BuildSuccessSummary(RegexTemplateResult result)
    {
        if (IsRegexMode)
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                "替换完成：命中 {0:N0} 处，输入 {1:N0} 个字符 → 输出 {2:N0} 个字符。",
                result.MatchCount,
                _inputText.Length,
                result.Output.Length);
        }

        return string.Format(
            CultureInfo.CurrentCulture,
            "模板应用完成：输入 {0:N0} 个字符 → 输出 {1:N0} 个字符。",
            _inputText.Length,
            result.Output.Length);
    }

    private void ClearResult()
    {
        _hasResult = false;
        OutputText = string.Empty;
        OnPropertyChanged(nameof(HasResult));
    }
}
