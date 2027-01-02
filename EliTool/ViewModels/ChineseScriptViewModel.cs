using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Text;

namespace EliTool.ViewModels;

/// <summary>状态条提示类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum ChineseScriptStatusKind
{
    /// <summary>不显示提示。</summary>
    None,

    /// <summary>温和提示（空输入、没有可复制结果等），不是错误。</summary>
    Hint,

    /// <summary>操作成功（转换完成、已复制等）。</summary>
    Success,

    /// <summary>输入过长或转换失败。</summary>
    Error
}

/// <summary>
/// 简繁转换页面的交互状态。转换规则全部委托给 <see cref="ChineseScriptService"/>
/// （Windows LCMapStringEx 字符级映射），本类只负责方向选择 → 结果、状态条与可绑定属性的映射，
/// 以及本地复制提示。转换是同步的，但输入长度受 <see cref="ChineseScriptService.MaxInputLength"/> 保护。
/// 不读写文件、不联网、不注册全局热键。
/// </summary>
public partial class ChineseScriptViewModel : ObservableRecipient
{
    private const string EmptyHint = "请先输入要转换的文本。";

    private string _inputText = string.Empty;
    private string _outputText = string.Empty;
    private string _statusMessage = string.Empty;
    private ChineseScriptStatusKind _statusKind = ChineseScriptStatusKind.None;
    private int _modeIndex;

    public ChineseScriptViewModel()
    {
    }

    public string PageTitle => "简繁转换";

    public string PageSubtitle => "Windows 系统字符级转换 · 自动判断 / 简体 → 繁体 / 繁体 → 简体 · 完全离线";

    public string InputPlaceholder => "在这里粘贴或输入要转换的简体或繁体中文文本，再点击“转换”。";

    public string OutputPlaceholder => "转换结果会显示在这里（只读）。";

    /// <summary>引擎说明：强调使用 Windows 系统转换、完全离线、无全局副作用。</summary>
    public string EngineNote => "使用 Windows 系统 API LCMapStringEx 在本机完成字符级简繁映射，完全离线：不联网、不写入文件、不保存输入，也没有剪贴板监听或全局热键。";

    /// <summary>自动模式的判断规则说明。</summary>
    public string AutoModeNote => "自动判断规则：先用系统 API 分别试算「转简体」与「转繁体」，统计各有多少个字符会改变——会因转简体而改变的是繁体特征字，会因转繁体而改变的是简体特征字。繁体特征字更多时转简体，否则转繁体；两者相等或都没有差异时默认「简体 → 繁体」。这是按用字数量判断的启发式规则，不做语义理解。";

    /// <summary>与 OpenCC 的能力差异说明。</summary>
    public string LimitationNote => "LCMapStringEx 是逐字映射，不等同于 OpenCC：不做词组或语境消歧，也不做地区用词转换。例如「头发」会得到「頭發」而不是「頭髮」，「软件」得到「軟件」而不是「軟體」；一简对多繁的字只按 Windows 的规则给出一个字形。";

    /// <summary>长度上限说明。</summary>
    public string LimitNote => string.Format(
        CultureInfo.CurrentCulture,
        "上限：最多 {0:N0} 个 UTF-16 码元；超长时不会转换并会提示。换行、空白、标点、emoji 与其它非汉字内容原样保留。",
        ChineseScriptService.MaxInputLength);

    /// <summary>用户输入的文本；改变时旧的转换结果会失效并清空。</summary>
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

    /// <summary>转换后的只读结果；未转换或输入/方向变化后为空串。</summary>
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

    /// <summary>是否已有非空结果，用于启用复制、交换和“用结果替换输入”。</summary>
    public bool HasOutput => _outputText.Length > 0;

    /// <summary>输入长度提示；超限时明确提示需要缩短。</summary>
    public string InputLengthText
    {
        get
        {
            var current = _inputText.Length.ToString("N0", CultureInfo.CurrentCulture);
            var max = ChineseScriptService.MaxInputLength.ToString("N0", CultureInfo.CurrentCulture);
            return IsInputTooLong
                ? string.Format(CultureInfo.CurrentCulture, "{0} / {1} 字符 · 已超过上限，请缩短后再转换", current, max)
                : string.Format(CultureInfo.CurrentCulture, "{0} / {1} 字符", current, max);
        }
    }

    /// <summary>当前输入是否超过同步转换的长度上限。</summary>
    public bool IsInputTooLong => _inputText.Length > ChineseScriptService.MaxInputLength;

    /// <summary>方向下拉框的选中项：0 = 自动判断，1 = 简体 → 繁体，2 = 繁体 → 简体。</summary>
    public int ModeIndex
    {
        get => _modeIndex;
        set
        {
            var index = value is >= 0 and <= 2 ? value : 0;
            if (SetProperty(ref _modeIndex, index))
            {
                OnPropertyChanged(nameof(ModeHint));
                OnPropertyChanged(nameof(CanSwapDirection));
                InvalidateResult();
            }
        }
    }

    /// <summary>自动模式下方向由系统判断，“交换方向”按钮不可用。</summary>
    public bool CanSwapDirection => _modeIndex != 0;

    /// <summary>当前方向的中文规则说明。</summary>
    public string ModeHint => _modeIndex switch
    {
        1 => "简体 → 繁体：逐字映射为 Windows 繁体字形；不处理地区用词与词组歧义。",
        2 => "繁体 → 简体：逐字映射为 Windows 简体字形；一简对多繁的字会被合并为同一个简体字。",
        _ => "自动判断：分别试算转简体与转繁体，统计各有多少字会改变；繁体特征字更多就转简体，否则转繁体（没有明显差异或数量相等时默认转繁体）。"
    };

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

    public ChineseScriptStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    private ChineseScriptMode SelectedMode => _modeIndex switch
    {
        1 => ChineseScriptMode.SimplifiedToTraditional,
        2 => ChineseScriptMode.TraditionalToSimplified,
        _ => ChineseScriptMode.Auto
    };

    /// <summary>由代码后置按方向下拉框的索引设置方向。</summary>
    public void SetModeByIndex(int index) => ModeIndex = index;

    /// <summary>按当前输入与方向执行转换并更新结果与状态条。</summary>
    public void Convert()
    {
        var input = _inputText;
        if (input.Length == 0)
        {
            ClearResult();
            ReportHint(EmptyHint);
            return;
        }

        if (input.Length > ChineseScriptService.MaxInputLength)
        {
            ClearResult();
            ReportError(string.Format(
                CultureInfo.CurrentCulture,
                "输入过长：最多支持 {0:N0} 个字符，当前 {1:N0} 个字符。请缩短文本后再转换。",
                ChineseScriptService.MaxInputLength,
                input.Length));
            return;
        }

        var result = ChineseScriptService.Convert(input, SelectedMode);
        if (!result.IsSuccess)
        {
            ClearResult();
            if (result.Status == ChineseScriptStatus.EmptyInput)
            {
                ReportHint(EmptyHint);
            }
            else
            {
                ReportError(result.ErrorMessage ?? "简繁转换失败，请稍后重试。");
            }

            return;
        }

        OutputText = result.Text;
        ReportSuccess(BuildSuccessMessage(result, input.Length));
    }

    /// <summary>清空输入、结果和状态条（保留当前方向）。</summary>
    public void Clear()
    {
        _inputText = string.Empty;
        OnPropertyChanged(nameof(InputText));
        OnPropertyChanged(nameof(InputLengthText));
        OnPropertyChanged(nameof(IsInputTooLong));
        ClearResult();
        DismissStatus();
    }

    /// <summary>交换输入与只读结果（要求已有结果）。</summary>
    public void SwapInputAndOutput()
    {
        if (_outputText.Length == 0)
        {
            ReportHint("当前没有可交换的结果，请先转换。");
            return;
        }

        var previousInput = _inputText;
        _inputText = _outputText;
        _outputText = previousInput;
        OnPropertyChanged(nameof(InputText));
        OnPropertyChanged(nameof(InputLengthText));
        OnPropertyChanged(nameof(IsInputTooLong));
        OnPropertyChanged(nameof(OutputText));
        OnPropertyChanged(nameof(HasOutput));
        DismissStatus();
        ReportSuccess("已交换输入与结果。");
    }

    /// <summary>在「简体 → 繁体」与「繁体 → 简体」之间切换；自动模式下不改变方向。</summary>
    public void SwapDirection()
    {
        if (_modeIndex == 0)
        {
            ReportHint("自动模式下由系统判断方向，请先选择「简体 → 繁体」或「繁体 → 简体」。");
            return;
        }

        ModeIndex = _modeIndex == 1 ? 2 : 1;
        ReportHint(string.Format(CultureInfo.CurrentCulture, "已切换为「{0}」，请点击“转换”。", DescribeDirection(SelectedMode)));
    }

    /// <summary>把当前结果写回输入框，便于继续调整方向后再次转换。</summary>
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
        ReportSuccess("已将结果写回输入，可继续转换。");
    }

    /// <summary>取当前输出文本（用于复制）；没有结果时返回空串。</summary>
    public string GetOutputText() => _outputText;

    public void ReportHint(string message)
    {
        StatusKind = ChineseScriptStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = ChineseScriptStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = ChineseScriptStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = ChineseScriptStatusKind.None;
        StatusMessage = string.Empty;
    }

    private string BuildSuccessMessage(ChineseScriptResult result, int inputLength)
    {
        var direction = DescribeDirection(result.EffectiveMode ?? ChineseScriptMode.SimplifiedToTraditional);

        if (result.RequestedMode == ChineseScriptMode.Auto)
        {
            var simplifiedCount = result.SimplifiedCharacterCount ?? 0;
            var traditionalCount = result.TraditionalCharacterCount ?? 0;
            if (simplifiedCount == 0 && traditionalCount == 0)
            {
                return result.Changed
                    ? string.Format(CultureInfo.CurrentCulture, "转换完成：未发现明显的简繁用字差异，已按「{0}」处理。", direction)
                    : string.Format(CultureInfo.CurrentCulture, "转换完成：未发现明显的简繁用字差异，默认按「{0}」处理，文本保持不变。", direction);
            }

            return result.Changed
                ? string.Format(CultureInfo.CurrentCulture, "转换完成：自动判断为「{0}」（简体特征 {1:N0} 字，繁体特征 {2:N0} 字）。", direction, simplifiedCount, traditionalCount)
                : string.Format(CultureInfo.CurrentCulture, "转换完成：自动判断为「{0}」（简体特征 {1:N0} 字，繁体特征 {2:N0} 字），文本保持不变。", direction, simplifiedCount, traditionalCount);
        }

        return result.Changed
            ? string.Format(CultureInfo.CurrentCulture, "转换完成：{0}，共 {1:N0} → {2:N0} 个字符。", direction, inputLength, result.Text.Length)
            : string.Format(CultureInfo.CurrentCulture, "转换完成：{0}，未发现需要转换的字符，文本保持不变。", direction);
    }

    private static string DescribeDirection(ChineseScriptMode mode) =>
        mode == ChineseScriptMode.TraditionalToSimplified ? "繁体 → 简体" : "简体 → 繁体";

    private void ClearResult()
    {
        OutputText = string.Empty;
    }

    private void InvalidateResult()
    {
        ClearResult();
        DismissStatus();
    }
}
