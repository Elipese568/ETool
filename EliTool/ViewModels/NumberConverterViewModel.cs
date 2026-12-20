using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Numbers;

namespace EliTool.ViewModels;

/// <summary>状态条提示类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum NumberConverterStatusKind
{
    /// <summary>不显示提示。</summary>
    None,

    /// <summary>温和提示（空输入等），不是错误。</summary>
    Hint,

    /// <summary>操作成功（例如已复制）。</summary>
    Success,

    /// <summary>解析或操作失败。</summary>
    Error
}

/// <summary>
/// 进制转换器页面交互状态。解析与格式化全部委托给 <see cref="NumberBaseConverter"/>，
/// 本类只负责“输入 → 状态 → 可绑定属性”的映射，不直接操作控件。
/// </summary>
public partial class NumberConverterViewModel : ObservableRecipient
{
    private const string EmptyHint = "请输入要转换的数值，下方会即时显示四种进制的结果。";
    private const string DefaultSummary = "输入后即时显示二、八、十、十六进制结果。";

    private static readonly int[] Radixes = NumberBaseConverter.SupportedRadixes;

    private string _inputText = string.Empty;
    private int _inputRadix = NumberBaseConverter.RadixDecimal;
    private string _binaryText = string.Empty;
    private string _octalText = string.Empty;
    private string _decimalText = string.Empty;
    private string _hexadecimalText = string.Empty;
    private string _summaryText = DefaultSummary;
    private string _statusMessage = string.Empty;
    private NumberConverterStatusKind _statusKind = NumberConverterStatusKind.None;

    public NumberConverterViewModel()
    {
        Recalculate();
    }

    public string PageTitle => "进制转换器";

    public string PageSubtitle => "从一个进制的数字转换到另一个进制的数字 · 支持任意大的整数";

    /// <summary>用户输入的原始文本；每次变更立即重新计算四种进制结果。</summary>
    public string InputText
    {
        get => _inputText;
        set
        {
            if (SetProperty(ref _inputText, value))
            {
                Recalculate();
            }
        }
    }

    /// <summary>当前输入进制（2 / 8 / 10 / 16），默认十进制。</summary>
    public int InputRadix => _inputRadix;

    /// <summary>随进制变化的输入示例，绑定到 TextBox.PlaceholderText。</summary>
    public string InputPlaceholder => _inputRadix switch
    {
        NumberBaseConverter.RadixBinary => "例如 1010 或 1111_0000",
        NumberBaseConverter.RadixOctal => "例如 755 或 -644",
        NumberBaseConverter.RadixHexadecimal => "例如 7E8 或 -1FF",
        _ => "例如 2024 或 -255"
    };

    /// <summary>展示用摘要：二进制位宽与各进制位数；没有结果时给默认说明。</summary>
    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    public string BinaryDisplayText => ToDisplayText(_binaryText);

    public string OctalDisplayText => ToDisplayText(_octalText);

    public string DecimalDisplayText => ToDisplayText(_decimalText);

    public string HexadecimalDisplayText => ToDisplayText(_hexadecimalText);

    /// <summary>是否存在可复制的结果，用于控制复制按钮可用性。</summary>
    public bool HasResult => _binaryText.Length != 0;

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

    public NumberConverterStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    /// <summary>切换输入进制；取值范围外或与当前相同时忽略。</summary>
    public void SetInputRadix(int radix)
    {
        if (!NumberBaseConverter.IsSupportedRadix(radix) || radix == _inputRadix)
        {
            return;
        }

        _inputRadix = radix;
        OnPropertyChanged(nameof(InputRadix));
        OnPropertyChanged(nameof(InputPlaceholder));
        Recalculate();
    }

    /// <summary>按 ComboBox 下标切换输入进制（0=2 进制 … 3=16 进制）。</summary>
    public void SetInputRadixByIndex(int index)
    {
        if (index < 0 || index >= Radixes.Length)
        {
            return;
        }

        SetInputRadix(Radixes[index]);
    }

    /// <summary>清空输入，并回到温和的空输入提示。</summary>
    public void Clear()
    {
        if (_inputText.Length == 0)
        {
            Recalculate();
            return;
        }

        InputText = string.Empty;
    }

    /// <summary>取指定进制的原始结果文本（用于复制）；无结果时返回空串。</summary>
    public string GetResultText(int radix) => radix switch
    {
        NumberBaseConverter.RadixBinary => _binaryText,
        NumberBaseConverter.RadixOctal => _octalText,
        NumberBaseConverter.RadixDecimal => _decimalText,
        NumberBaseConverter.RadixHexadecimal => _hexadecimalText,
        _ => string.Empty
    };

    public void ReportHint(string message)
    {
        StatusKind = NumberConverterStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = NumberConverterStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = NumberConverterStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = NumberConverterStatusKind.None;
        StatusMessage = string.Empty;
    }

    /// <summary>按当前输入文本与进制重新计算结果与状态。</summary>
    private void Recalculate()
    {
        var parsed = NumberBaseConverter.TryParse(
            _inputText,
            _inputRadix,
            out var value,
            out var error,
            out var parseStatus);

        if (!parsed)
        {
            SetResultTexts(string.Empty, string.Empty, string.Empty, string.Empty);
            SummaryText = DefaultSummary;

            // 空输入与“只有正负号”属于输入途中，给温和提示而不是红色错误。
            if (parseStatus is NumberParseStatus.Empty or NumberParseStatus.Incomplete)
            {
                ReportHint(EmptyHint);
            }
            else
            {
                ReportError(error ?? "无法解析当前输入。");
            }

            return;
        }

        var conversion = NumberBaseConverter.Convert(value, _inputRadix);
        SetResultTexts(
            conversion.BinaryText,
            conversion.OctalText,
            conversion.DecimalText,
            conversion.HexadecimalText);
        SummaryText = BuildSummary(conversion);
        DismissStatus();
    }

    private void SetResultTexts(string binary, string octal, string decimalText, string hexadecimal)
    {
        SetResultText(ref _binaryText, binary, nameof(BinaryDisplayText));
        SetResultText(ref _octalText, octal, nameof(OctalDisplayText));
        SetResultText(ref _decimalText, decimalText, nameof(DecimalDisplayText));
        SetResultText(ref _hexadecimalText, hexadecimal, nameof(HexadecimalDisplayText));
        OnPropertyChanged(nameof(HasResult));
    }

    private void SetResultText(ref string field, string value, string displayPropertyName)
    {
        if (field == value)
        {
            return;
        }

        field = value;
        OnPropertyChanged(displayPropertyName);
    }

    private static string ToDisplayText(string text) => text.Length == 0 ? "—" : text;

    private static string BuildSummary(NumberConversion conversion)
    {
        if (conversion.Value.IsZero)
        {
            return "当前值为 0。";
        }

        var sign = conversion.Value.Sign < 0 ? "负值 · " : string.Empty;

        return string.Format(
            CultureInfo.CurrentCulture,
            "{0}二进制 {1} 位 · 八进制 {2} 位 · 十进制 {3} 位 · 十六进制 {4} 位",
            sign,
            CountDigits(conversion.BinaryText),
            CountDigits(conversion.OctalText),
            CountDigits(conversion.DecimalText),
            CountDigits(conversion.HexadecimalText));
    }

    private static int CountDigits(string text) =>
        text.Length > 0 && text[0] == '-' ? text.Length - 1 : text.Length;
}
