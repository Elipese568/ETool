using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Text;

namespace EliTool.ViewModels;

/// <summary>行处理与命名转换页面支持的操作，顺序与操作下拉框一致。</summary>
public enum LineTransformAction
{
    /// <summary>按行保序去重（保留首次出现）。</summary>
    Deduplicate,

    /// <summary>按 Ordinal 字典序升序排序。</summary>
    Sort,

    /// <summary>camelCase。</summary>
    CamelCase,

    /// <summary>PascalCase。</summary>
    PascalCase,

    /// <summary>snake_case。</summary>
    SnakeCase,

    /// <summary>kebab-case。</summary>
    KebabCase,

    /// <summary>CONSTANT_CASE。</summary>
    ConstantCase,

    /// <summary>ASCII 大写（只改 a–z）。</summary>
    AsciiUpperCase,

    /// <summary>ASCII 小写（只改 A–Z）。</summary>
    AsciiLowerCase,
}

/// <summary>状态条提示类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum LineTransformStatusKind
{
    /// <summary>不显示提示。</summary>
    None,

    /// <summary>温和提示（空输入、等待应用、输入已变化等），不是错误。</summary>
    Hint,

    /// <summary>操作成功（已应用、已复制等）。</summary>
    Success,

    /// <summary>输入过长等需要用户处理的错误。</summary>
    Error
}

/// <summary>
/// 行处理与命名转换页面的交互状态。所有文本规则都委托给 <see cref="LineTransformService"/> 与
/// <see cref="IdentifierCaseService"/>，本类只负责“输入 + 操作 → 输出、计数摘要与状态提示”的映射，
/// 不直接操作控件、不读写文件、不联网。
/// </summary>
/// <remarks>
/// 交互约定：输入或选项变化不会自动重算；点击“应用”才产生新结果。已有结果后若修改输入或切换选项，
/// 旧输出会保留并在摘要与 InfoBar 中标记为“上一次结果”，直到再次点击“应用”。
/// </remarks>
public partial class LineTransformViewModel : ObservableRecipient
{
    /// <summary>输入文本允许的最大字符数；超过时不执行转换并给出友好提示。</summary>
    public const int MaxInputLength = 1_000_000;

    private const string DefaultSummary = "粘贴多行文本，选择操作后点击“应用”。所有处理都在本机完成。";
    private const string EmptyInputHint = "请输入或粘贴多行文本，然后点击“应用”。";
    private const string ReadyHint = "输入已就绪，点击“应用”开始转换。";
    private const string StaleHint = "输入已更改，当前输出仍是上一次的结果；点击“应用”更新。";
    private const string ActionChangedHint = "操作或风格已切换，当前输出仍是上一次的结果；点击“应用”更新。";
    private const string TooLongSummary = "输入超过长度上限，未执行转换。";

    private static readonly LineTransformAction[] ActionOrder =
    {
        LineTransformAction.Deduplicate,
        LineTransformAction.Sort,
        LineTransformAction.CamelCase,
        LineTransformAction.PascalCase,
        LineTransformAction.SnakeCase,
        LineTransformAction.KebabCase,
        LineTransformAction.ConstantCase,
        LineTransformAction.AsciiUpperCase,
        LineTransformAction.AsciiLowerCase,
    };

    private string _inputText = string.Empty;
    private int _actionIndex;
    private LineTransformAction _action = LineTransformAction.Deduplicate;
    private bool _ignoreCase;
    private string _resultText = string.Empty;
    private bool _hasResult;
    private bool _isStale;
    private string _resultSummary = string.Empty;
    private string _summaryText = DefaultSummary;
    private string _statusMessage = string.Empty;
    private LineTransformStatusKind _statusKind = LineTransformStatusKind.None;

    public LineTransformViewModel()
    {
        ResetToIdle();
    }

    public string PageTitle => "行处理与命名转换";

    public string PageSubtitle => "按行去重、Ordinal 排序，或转换标识符命名风格与 ASCII 大小写 · 保留缩进与尾部空白 · 完全离线";

    /// <summary>输入框占位示例（多行）。</summary>
    public string InputPlaceholder => "每行一条，例如：\nHTTPServer\nmy-HTTP_v2\n  fooBar";

    /// <summary>用户输入的原始多行文本；变化时只更新长度计数与提示，不会自动重算结果。</summary>
    public string InputText
    {
        get => _inputText;
        set
        {
            var next = value ?? string.Empty;
            if (!SetProperty(ref _inputText, next))
            {
                return;
            }

            OnPropertyChanged(nameof(InputLengthText));
            OnPropertyChanged(nameof(IsInputTooLong));
            OnPropertyChanged(nameof(IsApplyEnabled));
            HandleInputChanged();
        }
    }

    /// <summary>最近一次“应用”产生的只读结果文本；没有结果时为空串。</summary>
    public string OutputText => _resultText;

    /// <summary>是否存在可复制、可替换输入的结果。</summary>
    public bool HasResult => _hasResult;

    /// <summary>当前选中的操作（按操作下拉框顺序的下标）。</summary>
    public int ActionIndex => _actionIndex;

    /// <summary>当前选中的操作。</summary>
    public LineTransformAction Action => _action;

    /// <summary>只有“去重”支持忽略大小写，用于启用/禁用对应复选框。</summary>
    public bool IsDeduplicateAction => _action == LineTransformAction.Deduplicate;

    /// <summary>去重时是否使用 OrdinalIgnoreCase（忽略大小写）；默认 false（Ordinal，区分大小写）。</summary>
    public bool IgnoreCase => _ignoreCase;

    /// <summary>当前输入是否超过 <see cref="MaxInputLength"/>。</summary>
    public bool IsInputTooLong => _inputText.Length > MaxInputLength;

    /// <summary>输入超限时禁用“应用”按钮；空输入仍可点击以获得温和提示。</summary>
    public bool IsApplyEnabled => !IsInputTooLong;

    /// <summary>输入长度计数，例如“1,234 / 1,000,000 字符”。</summary>
    public string InputLengthText => string.Format(
        CultureInfo.CurrentCulture,
        "{0:N0} / {1:N0} 字符",
        _inputText.Length,
        MaxInputLength);

    /// <summary>结果下方的计数摘要；输入或选项变化后若结果已过期，会标明“上一次结果”。</summary>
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

    /// <summary>状态条提示类型。</summary>
    public LineTransformStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    /// <summary>是否显示状态条。</summary>
    public bool HasStatus => _statusMessage.Length != 0;

    /// <summary>按操作下拉框下标切换操作（0=去重，1=排序，2…8 为命名风格与 ASCII 大小写）；越界下标忽略。</summary>
    public void SetActionByIndex(int index)
    {
        if (index < 0 || index >= ActionOrder.Length)
        {
            return;
        }

        var next = ActionOrder[index];
        if (_actionIndex == index && _action == next)
        {
            return;
        }

        _actionIndex = index;
        _action = next;
        OnPropertyChanged(nameof(ActionIndex));
        OnPropertyChanged(nameof(Action));
        OnPropertyChanged(nameof(IsDeduplicateAction));
        HandleActionChanged();
    }

    /// <summary>设置去重是否忽略大小写；仅影响“去重”，改变后需再次点击“应用”。</summary>
    public void SetIgnoreCase(bool value)
    {
        if (_ignoreCase == value)
        {
            return;
        }

        _ignoreCase = value;
        OnPropertyChanged(nameof(IgnoreCase));
        if (_action == LineTransformAction.Deduplicate && _hasResult)
        {
            MarkStale();
            ReportHint("大小写选项已更改，当前输出仍是上一次的结果；点击“应用”更新。");
        }
    }

    /// <summary>
    /// 按当前输入与操作计算并显示结果。空输入给出温和提示；输入超过 <see cref="MaxInputLength"/> 时
    /// 不执行转换并给出错误提示；其余情况更新只读输出、计数摘要与成功提示。
    /// </summary>
    public void Apply()
    {
        if (_inputText.Length == 0)
        {
            ResetResult();
            SummaryText = DefaultSummary;
            ReportHint(EmptyInputHint);
            return;
        }

        if (IsInputTooLong)
        {
            ResetResult();
            SummaryText = TooLongSummary;
            ReportError(BuildTooLongMessage());
            return;
        }

        string output;
        string summary;

        switch (_action)
        {
            case LineTransformAction.Deduplicate:
            {
                var result = LineTransformService.DeduplicateLines(_inputText, _ignoreCase);
                output = result.Output;
                summary = BuildDeduplicateSummary(result, _ignoreCase);
                break;
            }

            case LineTransformAction.Sort:
            {
                var result = LineTransformService.SortLines(_inputText);
                output = result.Output;
                summary = BuildSortSummary(result);
                break;
            }

            default:
            {
                var result = IdentifierCaseService.TransformLines(_inputText, ToStyle(_action));
                output = result.Output;
                summary = BuildIdentifierSummary(result);
                break;
            }
        }

        _resultText = output;
        _hasResult = true;
        _isStale = false;
        _resultSummary = summary;
        SummaryText = summary;
        OnPropertyChanged(nameof(OutputText));
        OnPropertyChanged(nameof(HasResult));
        ReportSuccess("已应用“" + GetActionLabel(_action) + "”。");
    }

    /// <summary>清空输入与结果，回到初始的温和提示。</summary>
    public void Clear()
    {
        if (_inputText.Length == 0)
        {
            ResetToIdle();
            return;
        }

        InputText = string.Empty;
    }

    /// <summary>
    /// 用当前只读结果替换输入（并立即重新应用当前操作，使摘要与新的输入一致）。
    /// 没有结果或结果与输入相同时只给出提示。
    /// </summary>
    public void ReplaceInputWithResult()
    {
        if (!_hasResult)
        {
            ReportHint("当前没有可替换输入的结果。");
            return;
        }

        if (string.Equals(_inputText, _resultText, StringComparison.Ordinal))
        {
            ReportHint("结果与当前输入相同，无需替换。");
            return;
        }

        _inputText = _resultText;
        OnPropertyChanged(nameof(InputText));
        OnPropertyChanged(nameof(InputLengthText));
        OnPropertyChanged(nameof(IsInputTooLong));
        OnPropertyChanged(nameof(IsApplyEnabled));

        Apply();

        if (_hasResult)
        {
            ReportSuccess("已用结果替换输入。");
        }
    }

    /// <summary>取当前结果文本（用于复制）；没有结果时返回空串。</summary>
    public string GetResultText() => _hasResult ? _resultText : string.Empty;

    public void ReportHint(string message)
    {
        StatusKind = LineTransformStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = LineTransformStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = LineTransformStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = LineTransformStatusKind.None;
        StatusMessage = string.Empty;
    }

    /// <summary>把操作枚举映射为对应的命名风格；去重与排序不属于命名转换。</summary>
    public static IdentifierCaseStyle ToStyle(LineTransformAction action) => action switch
    {
        LineTransformAction.CamelCase => IdentifierCaseStyle.Camel,
        LineTransformAction.PascalCase => IdentifierCaseStyle.Pascal,
        LineTransformAction.SnakeCase => IdentifierCaseStyle.Snake,
        LineTransformAction.KebabCase => IdentifierCaseStyle.Kebab,
        LineTransformAction.ConstantCase => IdentifierCaseStyle.Constant,
        LineTransformAction.AsciiUpperCase => IdentifierCaseStyle.AsciiUpper,
        LineTransformAction.AsciiLowerCase => IdentifierCaseStyle.AsciiLower,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "该操作不是命名转换。"),
    };

    /// <summary>操作的中文/风格标签，用于状态提示与摘要。</summary>
    public static string GetActionLabel(LineTransformAction action) => action switch
    {
        LineTransformAction.Deduplicate => "去重",
        LineTransformAction.Sort => "排序",
        LineTransformAction.CamelCase => "camelCase",
        LineTransformAction.PascalCase => "PascalCase",
        LineTransformAction.SnakeCase => "snake_case",
        LineTransformAction.KebabCase => "kebab-case",
        LineTransformAction.ConstantCase => "CONSTANT_CASE",
        LineTransformAction.AsciiUpperCase => "ASCII 大写",
        LineTransformAction.AsciiLowerCase => "ASCII 小写",
        _ => action.ToString(),
    };

    private void HandleInputChanged()
    {
        if (_inputText.Length == 0)
        {
            ResetResult();
            SummaryText = DefaultSummary;
            ReportHint(EmptyInputHint);
            return;
        }

        if (_inputText.Length > MaxInputLength)
        {
            ResetResult();
            SummaryText = TooLongSummary;
            ReportError(BuildTooLongMessage());
            return;
        }

        if (_hasResult)
        {
            MarkStale();
            ReportHint(StaleHint);
        }
        else
        {
            SummaryText = DefaultSummary;
            ReportHint(ReadyHint);
        }
    }

    private void HandleActionChanged()
    {
        if (_inputText.Length == 0 || IsInputTooLong)
        {
            return;
        }

        if (_hasResult)
        {
            MarkStale();
            ReportHint(ActionChangedHint);
        }
        else
        {
            ReportHint(ReadyHint);
        }
    }

    private void MarkStale()
    {
        if (!_hasResult || _isStale)
        {
            return;
        }

        _isStale = true;
        SummaryText = "上一次结果：" + _resultSummary + " · 点击“应用”更新。";
    }

    private void ResetToIdle()
    {
        ResetResult();
        SummaryText = DefaultSummary;
        ReportHint(EmptyInputHint);
    }

    private void ResetResult()
    {
        _resultText = string.Empty;
        _hasResult = false;
        _isStale = false;
        _resultSummary = string.Empty;
        OnPropertyChanged(nameof(OutputText));
        OnPropertyChanged(nameof(HasResult));
    }

    private string BuildTooLongMessage()
    {
        return string.Format(
            CultureInfo.CurrentCulture,
            "输入过长：当前 {0:N0} 个字符，上限为 {1:N0} 个字符。请拆分文本后重试，本次未执行转换。",
            _inputText.Length,
            MaxInputLength);
    }

    private static string BuildDeduplicateSummary(LineTransformResult result, bool ignoreCase)
    {
        var removed = result.RemovedLineCount == 0
            ? "没有重复行"
            : "移除 " + result.RemovedLineCount.ToString(CultureInfo.CurrentCulture) + " 行重复";
        var comparison = ignoreCase ? "OrdinalIgnoreCase（忽略大小写）" : "Ordinal（区分大小写）";

        return string.Format(
            CultureInfo.CurrentCulture,
            "输入 {0} 行 → 输出 {1} 行 · {2} · 保留首次出现 · 比较：{3} · 换行：LF",
            result.InputLineCount,
            result.OutputLineCount,
            removed,
            comparison);
    }

    private static string BuildSortSummary(LineTransformResult result)
    {
        var order = result.IsChanged ? "已按 Ordinal 字典序升序重新排列" : "原本已是 Ordinal 字典序";

        return string.Format(
            CultureInfo.CurrentCulture,
            "输入 {0} 行 → 输出 {1} 行 · {2} · 空行参与排序并排在最前 · 换行：LF",
            result.InputLineCount,
            result.OutputLineCount,
            order);
    }

    private static string BuildIdentifierSummary(IdentifierCaseResult result)
    {
        var changed = result.ChangedLineCount == 0
            ? "没有行发生变化"
            : result.ChangedLineCount.ToString(CultureInfo.CurrentCulture) + " 行发生变化";
        var detail = result.Style switch
        {
            IdentifierCaseStyle.AsciiUpper => "仅把 a–z 改为 A–Z，非 ASCII 字符保持不变",
            IdentifierCaseStyle.AsciiLower => "仅把 A–Z 改为 a–z，非 ASCII 字符保持不变",
            _ => "只转换中间标识符，保留行首缩进与行尾空白；大小写仅作用于 ASCII 字母",
        };

        return string.Format(
            CultureInfo.CurrentCulture,
            "输入 {0} 行 → 输出 {0} 行 · {1} · {2} · 换行：LF",
            result.LineCount,
            changed,
            detail);
    }
}
