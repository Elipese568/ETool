using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Calc;
using Microsoft.UI.Xaml;

namespace EliTool.ViewModels;

/// <summary>页面状态条的类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum CalculatorStatusKind
{
    None,
    Hint,
    Success,
    Error
}

/// <summary>本页内存历史中的一条记录（不持久化）。</summary>
public sealed class CalculatorHistoryItem
{
    public string Expression { get; init; } = string.Empty;

    public string ResultText { get; init; } = string.Empty;

    public string CopyText { get; init; } = string.Empty;
}

/// <summary>
/// 计算器页面的交互状态。求值、错误分类、进制与单位换算全部委托给 Core；
/// 本类只负责输入 → 结果文本 / 历史 / 状态条的映射，不直接操作控件。
/// 历史只保存在当前页面实例的内存中，最多 <see cref="MaxHistoryItems"/> 条。
/// </summary>
public partial class CalculatorViewModel : ObservableRecipient
{
    public const int MaxHistoryItems = 20;

    private const string DefaultEquation = "输入算式或单位换算，按 Enter 或点击“计算”。";
    private const string EmptyHint = "请输入算式，例如 2^10；或输入单位换算，例如 10 km to mi。";

    private string _inputText = string.Empty;
    private int _modeIndex;
    private string _resultDisplayText = "—";
    private string _resultEquationText = DefaultEquation;
    private string _decimalAuxText = "—";
    private string _hexadecimalAuxText = "—";
    private string _binaryAuxText = "—";
    private string _octalAuxText = "—";
    private string _statusMessage = string.Empty;
    private CalculatorStatusKind _statusKind = CalculatorStatusKind.None;
    private CalculatorResult? _currentResult;

    public CalculatorViewModel()
    {
        History = new ObservableCollection<CalculatorHistoryItem>();
        Recalculate(recordHistory: false);
    }

    /// <summary>本页历史（最新在前）。改变集合后通过属性通知刷新空状态。</summary>
    public ObservableCollection<CalculatorHistoryItem> History { get; }

    public string PageTitle => "计算器与单位换算";

    public string PageSubtitle => "科学计算、进制转换与常用单位换算 · 全部在本地完成，不联网";

    /// <summary>用户输入的原始文本；每次变更立即重新求值（不写入历史）。</summary>
    public string InputText
    {
        get => _inputText;
        set
        {
            var normalized = value ?? string.Empty;
            if (SetProperty(ref _inputText, normalized))
            {
                Recalculate(recordHistory: false);
            }
        }
    }

    /// <summary>当前模式：0 科学、1 进制、2 单位。模式只改变占位与提示，求值始终自动识别输入。</summary>
    public int ModeIndex => _modeIndex;

    public string InputPlaceholder => _modeIndex switch
    {
        1 => "例如 255 to hex、2^64 to bin；也可写 0xFF + 1",
        2 => "例如 10 km to mi、32 F to C、1 GiB to MB",
        _ => "例如 2^10、2(3+4)、20% of 300、sqrt(16)+pi"
    };

    public string ModeHint => _modeIndex switch
    {
        1 => "进制：在表达式后写 to hex / bin / oct / dec（也支持 in、as）。只接受非负整数；0x / 0b / 0o 字面量可参与运算。",
        2 => "单位：写成“数值 单位 to 目标单位”，连接词也可用 in 或 as。仅同组单位可换算；存储按 1024 进制。",
        _ => "科学：支持 + - * / ^、括号、一元正负号、隐式乘法（2(3+4)、2π）、百分号、函数与常量。三角函数使用弧度。"
    };

    public string ResultDisplayText
    {
        get => _resultDisplayText;
        private set => SetProperty(ref _resultDisplayText, value);
    }

    public string ResultEquationText
    {
        get => _resultEquationText;
        private set => SetProperty(ref _resultEquationText, value);
    }

    /// <summary>是否存在成功的结果，用于控制复制按钮可用性。</summary>
    public bool HasResult => _currentResult?.Success == true;

    public string DecimalAuxText
    {
        get => _decimalAuxText;
        private set => SetProperty(ref _decimalAuxText, value);
    }

    public string HexadecimalAuxText
    {
        get => _hexadecimalAuxText;
        private set => SetProperty(ref _hexadecimalAuxText, value);
    }

    public string BinaryAuxText
    {
        get => _binaryAuxText;
        private set => SetProperty(ref _binaryAuxText, value);
    }

    public string OctalAuxText
    {
        get => _octalAuxText;
        private set => SetProperty(ref _octalAuxText, value);
    }

    /// <summary>仅非负整数结果附带的进制辅助区可见。</summary>
    public Visibility AuxiliaryVisibility =>
        _currentResult?.Bases is not null ? Visibility.Visible : Visibility.Collapsed;

    public bool HasHistory => History.Count > 0;

    public Visibility HistoryVisibility => HasHistory ? Visibility.Visible : Visibility.Collapsed;

    public Visibility HistoryEmptyVisibility => HasHistory ? Visibility.Collapsed : Visibility.Visible;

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

    public CalculatorStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    /// <summary>切换模式（0 科学、1 进制、2 单位）；取值范围外或与当前相同时忽略。</summary>
    public void SetMode(int index)
    {
        if (index < 0 || index > 2 || index == _modeIndex)
        {
            return;
        }

        _modeIndex = index;
        OnPropertyChanged(nameof(ModeIndex));
        OnPropertyChanged(nameof(InputPlaceholder));
        OnPropertyChanged(nameof(ModeHint));
    }

    /// <summary>重新计算当前输入并刷新界面状态（不写入历史）。</summary>
    public void Recalculate()
    {
        Recalculate(recordHistory: false);
    }

    /// <summary>用户显式计算（Enter 或“计算”按钮）：求值并把成功结果记入本页历史。</summary>
    public void Calculate()
    {
        Recalculate(recordHistory: true);
    }

    /// <summary>清空输入与当前结果；历史保留。</summary>
    public void Clear()
    {
        if (_inputText.Length == 0)
        {
            Recalculate(recordHistory: false);
            return;
        }

        InputText = string.Empty;
    }

    /// <summary>清空本页内存历史。</summary>
    public void ClearHistory()
    {
        if (History.Count == 0)
        {
            ReportHint("当前没有历史记录。");
            return;
        }

        History.Clear();
        NotifyHistoryChanged();
        ReportHint("已清空本页历史。");
    }

    /// <summary>把示例填入输入框并立即计算（记入历史）。</summary>
    public void UseExample(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return;
        }

        InputText = expression;
        Calculate();
    }

    /// <summary>取当前大号结果的文本（用于复制）；无成功结果时返回空串。</summary>
    public string GetResultText() =>
        _currentResult is { Success: true } ? _currentResult.DisplayText : string.Empty;

    /// <summary>取当前辅助进制的文本（dec / hex / bin / oct）；没有时返回空串。</summary>
    public string GetAuxiliaryText(string? radix)
    {
        if (_currentResult?.Bases is not { } bases)
        {
            return string.Empty;
        }

        return (radix ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "dec" or "decimal" => bases.DecimalText,
            "hex" or "hexadecimal" => bases.HexadecimalText,
            "bin" or "binary" => bases.BinaryText,
            "oct" or "octal" => bases.OctalText,
            _ => string.Empty
        };
    }

    public void ReportHint(string message)
    {
        StatusKind = CalculatorStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = CalculatorStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = CalculatorStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = CalculatorStatusKind.None;
        StatusMessage = string.Empty;
    }

    private void Recalculate(bool recordHistory)
    {
        var result = CalculatorEngine.Evaluate(_inputText);
        ApplyResult(result);

        if (!result.Success)
        {
            if (result.Kind == CalculationKind.Empty)
            {
                ReportHint(EmptyHint);
            }
            else
            {
                ReportError(result.ErrorMessage.Length > 0 ? result.ErrorMessage : "无法计算该表达式。");
            }

            return;
        }

        if (recordHistory)
        {
            var added = AddHistory(result);
            ReportSuccess(added ? "已计算并记入本页历史。" : "已计算。");
        }
        else
        {
            DismissStatus();
        }
    }

    private void ApplyResult(CalculatorResult result)
    {
        _currentResult = result;

        if (result.Success)
        {
            ResultDisplayText = result.DisplayText.Length > 0 ? result.DisplayText : "—";
            ResultEquationText = result.EquationText;
            var bases = result.Bases;
            DecimalAuxText = bases?.DecimalText ?? "—";
            HexadecimalAuxText = bases?.HexadecimalText ?? "—";
            BinaryAuxText = bases?.BinaryText ?? "—";
            OctalAuxText = bases?.OctalText ?? "—";
        }
        else
        {
            ResultDisplayText = "—";
            ResultEquationText = result.Kind == CalculationKind.Empty
                ? DefaultEquation
                : "请修正上面的错误后重试。";
            DecimalAuxText = "—";
            HexadecimalAuxText = "—";
            BinaryAuxText = "—";
            OctalAuxText = "—";
        }

        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(AuxiliaryVisibility));
    }

    private bool AddHistory(CalculatorResult result)
    {
        var expression = result.Input;
        if (History.Count > 0
            && History[0].Expression == expression
            && History[0].ResultText == result.DisplayText)
        {
            return false;
        }

        History.Insert(0, new CalculatorHistoryItem
        {
            Expression = expression,
            ResultText = result.DisplayText,
            CopyText = result.DisplayText
        });

        while (History.Count > MaxHistoryItems)
        {
            History.RemoveAt(History.Count - 1);
        }

        NotifyHistoryChanged();
        return true;
    }

    private void NotifyHistoryChanged()
    {
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(HistoryVisibility));
        OnPropertyChanged(nameof(HistoryEmptyVisibility));
    }
}
