using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Text;

namespace EliTool.ViewModels;

/// <summary>状态条提示类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum TimestampConverterStatusKind
{
    /// <summary>不显示提示。</summary>
    None,

    /// <summary>温和提示（空输入、没有可复制结果等），不是错误。</summary>
    Hint,

    /// <summary>操作成功（例如已复制）。</summary>
    Success,

    /// <summary>解析或操作失败。</summary>
    Error
}

/// <summary>
/// 时间戳转换页面的交互状态。识别、换算与错误文案全部来自 <see cref="TimestampConverterService"/>，
/// 本类只负责“输入 → 状态 → 可绑定属性”的映射，以及复制操作的提示。
/// </summary>
public partial class TimestampConverterViewModel : ObservableRecipient
{
    private const string DefaultSummary = "支持 Unix 秒/毫秒时间戳与本地日期时间文本，输入后即时双向转换。";
    private const string EmptyHint = "请输入 Unix 时间戳或本地日期时间，结果会自动显示在这里。";
    private const string EmptyDisplay = "—";

    private readonly TimeZoneInfo _timeZone;
    private string _inputText = string.Empty;
    private TimestampConversionResult _result = new();
    private string _summaryText = DefaultSummary;
    private string _statusMessage = string.Empty;
    private TimestampConverterStatusKind _statusKind = TimestampConverterStatusKind.None;

    public TimestampConverterViewModel() : this(TimeZoneInfo.Local)
    {
    }

    /// <summary>程序集内显式注入时区时使用；常规 DI 使用无参构造函数（本地时区）。</summary>
    internal TimestampConverterViewModel(TimeZoneInfo timeZone)
    {
        _timeZone = timeZone ?? TimeZoneInfo.Local;
        TimeZoneLabel = "当前本地时区：" + TimestampConverterService.DescribeTimeZone(_timeZone, DateTimeOffset.Now);
        Recalculate();
    }

    public string PageTitle => "时间戳转换";

    public string PageSubtitle => "Unix 秒/毫秒与本地日期时间双向转换 · 自动识别输入类型 · 完全离线";

    /// <summary>页面顶部展示的当前本地时区，例如“当前本地时区：Asia/Hong_Kong（UTC+08:00）”。</summary>
    public string TimeZoneLabel
    {
        get;
    }

    /// <summary>用户输入的原始文本；每次变更立即重新识别并换算。</summary>
    public string InputText
    {
        get => _inputText;
        set
        {
            if (SetProperty(ref _inputText, value ?? string.Empty))
            {
                Recalculate();
            }
        }
    }

    /// <summary>随语言习惯保持中文的输入示例，绑定到 TextBox.PlaceholderText。</summary>
    public string InputPlaceholder => "例如 1704067200、1704067200123 或 2024-01-01 08:00:00";

    /// <summary>结果主文本：本地日期时间或 Unix 数字；没有结果时显示占位符。</summary>
    public string ResultDisplayText => _result.IsSuccess ? _result.ResultText : EmptyDisplay;

    /// <summary>是否存在可复制的成功结果，用于控制复制按钮可用性。</summary>
    public bool HasResult => _result.IsSuccess;

    /// <summary>结果卡片标题：本地日期时间 / Unix 时间戳 / 转换结果。</summary>
    public string ResultTitle => _result.IsSuccess
        ? (_result.Direction == TimestampConversionDirection.UnixToLocal ? "本地日期时间" : "Unix 时间戳")
        : "转换结果";

    /// <summary>方向与单位徽标文案，例如“Unix 毫秒 → 本地时间”。</summary>
    public string ResultKindText => _result.IsSuccess
        ? (_result.Direction == TimestampConversionDirection.UnixToLocal
            ? (_result.Unit == TimestampUnit.Milliseconds ? "Unix 毫秒 → 本地时间" : "Unix 秒 → 本地时间")
            : (_result.Unit == TimestampUnit.Milliseconds ? "本地时间 → Unix 毫秒" : "本地时间 → Unix 秒"))
        : "等待输入";

    /// <summary>成功时的中文说明（单位、时区）；失败或空输入时为默认说明。</summary>
    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    /// <summary>成功时的 UTC 对照信息；没有结果时为空串。</summary>
    public string UtcDisplayText => _result.IsSuccess && !string.IsNullOrEmpty(_result.UtcText)
        ? "UTC 对照：" + _result.UtcText
        : string.Empty;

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

    public TimestampConverterStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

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

    /// <summary>取主结果文本（用于复制）；没有成功结果时返回空串。</summary>
    public string GetResultText() => _result.IsSuccess ? _result.ResultText : string.Empty;

    public void ReportHint(string message)
    {
        StatusKind = TimestampConverterStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = TimestampConverterStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = TimestampConverterStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = TimestampConverterStatusKind.None;
        StatusMessage = string.Empty;
    }

    /// <summary>按当前输入与本地时区重新识别、换算并更新所有可绑定状态。</summary>
    private void Recalculate()
    {
        var result = TimestampConverterService.Convert(_inputText, _timeZone);
        _result = result;

        switch (result.Status)
        {
            case TimestampConversionStatus.Empty:
                SummaryText = DefaultSummary;
                ReportHint(EmptyHint);
                break;
            case TimestampConversionStatus.Success:
                SummaryText = result.Summary;
                DismissStatus();
                break;
            default:
                SummaryText = string.Empty;
                ReportError(result.ErrorMessage ?? "无法转换当前输入。");
                break;
        }

        NotifyResultChanged();
    }

    private void NotifyResultChanged()
    {
        OnPropertyChanged(nameof(ResultDisplayText));
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(ResultTitle));
        OnPropertyChanged(nameof(ResultKindText));
        OnPropertyChanged(nameof(UtcDisplayText));
    }
}
