#nullable enable

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Translation;
using Microsoft.UI.Xaml;

namespace EliTool.ViewModels;

/// <summary>一个引擎卡片的运行状态。</summary>
public enum TranslationEngineRunState
{
    /// <summary>尚未翻译，或已手动清空。</summary>
    Idle = 0,

    /// <summary>请求进行中。</summary>
    Running,

    /// <summary>已得到译文。</summary>
    Success,

    /// <summary>配置、网络、HTTP、超时或响应解析失败。</summary>
    Error,

    /// <summary>用户取消了本次翻译。</summary>
    Canceled
}

/// <summary>
/// 多引擎翻译对照页里单个引擎槽位（最多 2 个）的配置与运行状态。
/// ApiKey 只存在于本对象的内存中：不持久化、不写日志、不会出现在错误信息里。
/// 本类不做网络请求，也不捕获页面事件；翻译由 <see cref="TranslationCompareViewModel"/> 调度。
/// </summary>
public sealed partial class TranslationEngineSlotViewModel : ObservableObject
{
    /// <summary>OpenAI-compatible 在类型下拉框中的索引。</summary>
    public const int OpenAiKindIndex = 0;

    /// <summary>Ollama 在类型下拉框中的索引。</summary>
    public const int OllamaKindIndex = 1;

    private static readonly string[] KindNameList = { "OpenAI-compatible", "Ollama" };

    private string _endpoint;
    private string _model;
    private string _apiKey = string.Empty;
    private bool _enabled;
    private int _kindIndex;
    private TranslationEngineRunState _state = TranslationEngineRunState.Idle;
    private string _translatedText = string.Empty;
    private string _errorMessage = string.Empty;
    private string _elapsedText = string.Empty;

    /// <summary>创建一个引擎槽位；Ollama 的 Endpoint 留空时默认 http://localhost:11434。</summary>
    public TranslationEngineSlotViewModel(
        string slotName,
        TranslationEngineKind kind,
        bool enabled,
        string? endpoint = null,
        string? model = null)
    {
        SlotName = string.IsNullOrWhiteSpace(slotName) ? "引擎" : slotName;
        _kindIndex = kind == TranslationEngineKind.Ollama ? OllamaKindIndex : OpenAiKindIndex;
        _endpoint = endpoint ?? (_kindIndex == OllamaKindIndex ? TranslationEngineClient.DefaultOllamaEndpoint : string.Empty);
        _model = model ?? string.Empty;
        _enabled = enabled;
    }

    /// <summary>槽位名（引擎 1 / 引擎 2），创建后不变。</summary>
    public string SlotName { get; }

    /// <summary>接口类型下拉框的选项（固定两项）。</summary>
    public IReadOnlyList<string> KindOptions => KindNameList;

    /// <summary>是否参与下一次“翻译”。默认两个引擎都启用。</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (SetProperty(ref _enabled, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    /// <summary>接口类型索引：0 = OpenAI-compatible，1 = Ollama。切换类型时只调整默认 Endpoint，不改动用户填写的其它地址。</summary>
    public int KindIndex
    {
        get => _kindIndex;
        set
        {
            if (value != OpenAiKindIndex && value != OllamaKindIndex)
            {
                return;
            }

            if (!SetProperty(ref _kindIndex, value))
            {
                return;
            }

            if (value == OllamaKindIndex && string.IsNullOrWhiteSpace(_endpoint))
            {
                Endpoint = TranslationEngineClient.DefaultOllamaEndpoint;
            }
            else if (value == OpenAiKindIndex
                && string.Equals(_endpoint.Trim(), TranslationEngineClient.DefaultOllamaEndpoint, StringComparison.OrdinalIgnoreCase))
            {
                Endpoint = string.Empty;
            }

            OnPropertyChanged(nameof(Kind));
            OnPropertyChanged(nameof(KindDisplayName));
            OnPropertyChanged(nameof(CardTitle));
            OnPropertyChanged(nameof(EndpointPlaceholder));
            OnPropertyChanged(nameof(KindHint));
        }
    }

    /// <summary>当前接口类型。</summary>
    public TranslationEngineKind Kind => _kindIndex == OllamaKindIndex
        ? TranslationEngineKind.Ollama
        : TranslationEngineKind.OpenAiCompatible;

    /// <summary>接口类型显示名。</summary>
    public string KindDisplayName => KindNameList[_kindIndex];

    /// <summary>结果卡片标题：槽位名 + 接口类型。</summary>
    public string CardTitle => $"{SlotName} · {KindDisplayName}";

    /// <summary>用户填写的 Endpoint（base URL 或完整地址）；只在内存中。</summary>
    public string Endpoint
    {
        get => _endpoint;
        set => SetProperty(ref _endpoint, value ?? string.Empty);
    }

    /// <summary>用户填写的模型名。</summary>
    public string Model
    {
        get => _model;
        set
        {
            if (SetProperty(ref _model, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(ModelDisplayText));
            }
        }
    }

    /// <summary>结果卡片上显示的模型摘要。</summary>
    public string ModelDisplayText => string.IsNullOrWhiteSpace(_model) ? "未填写模型" : $"模型：{_model.Trim()}";

    /// <summary>用户填写的 API Key。只保存在内存中，不持久化、不写日志。</summary>
    public string ApiKey
    {
        get => _apiKey;
        set => SetProperty(ref _apiKey, value ?? string.Empty);
    }

    /// <summary>Endpoint 输入框的占位提示，随接口类型变化。</summary>
    public string EndpointPlaceholder => _kindIndex == OllamaKindIndex
        ? "http://localhost:11434（留空使用默认）"
        : "https://api.example.com/v1 或完整 /chat/completions 地址";

    /// <summary>接口类型说明。</summary>
    public string KindHint => _kindIndex == OllamaKindIndex
        ? "Ollama：留空使用 http://localhost:11434；可填 base URL 或完整 /api/chat 地址。"
        : "OpenAI-compatible：可填 base URL（自动补 /chat/completions）或完整 /chat/completions 地址。";

    /// <summary>最近一次运行的译文；失败、运行中或已取消时为空。</summary>
    public string TranslatedText => _translatedText;

    /// <summary>最近一次失败的中文说明；已脱敏，不含 API Key 或请求体。</summary>
    public string ErrorMessage => _errorMessage;

    /// <summary>耗时文本（例如“耗时 1.2 秒”）；尚未完成时为空。</summary>
    public string ElapsedText => _elapsedText;

    /// <summary>当前运行状态。</summary>
    public TranslationEngineRunState State => _state;

    /// <summary>是否正在翻译。</summary>
    public bool IsRunning => _state == TranslationEngineRunState.Running;

    /// <summary>是否有可复制的成功译文。</summary>
    public bool HasResult => _state == TranslationEngineRunState.Success && _translatedText.Length > 0;

    /// <summary>是否显示了错误信息。</summary>
    public bool HasError => _state == TranslationEngineRunState.Error && _errorMessage.Length > 0;

    /// <summary>进度环可见性。</summary>
    public Visibility RunningVisibility => IsRunning ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>错误 InfoBar 可见性。</summary>
    public Visibility ErrorVisibility => HasError ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>复制按钮是否可用。</summary>
    public bool CopyButtonEnabled => HasResult;

    /// <summary>卡片顶部的状态文案。</summary>
    public string StatusText => _state switch
    {
        TranslationEngineRunState.Running => "正在翻译…",
        TranslationEngineRunState.Success => "翻译完成",
        TranslationEngineRunState.Error => "翻译失败",
        TranslationEngineRunState.Canceled => "已取消",
        _ => _enabled ? "尚未翻译" : "未启用"
    };

    /// <summary>用当前槽位配置生成 Core 的引擎配置（超时秒数由页面统一选择）。</summary>
    public TranslationEngineConfig BuildConfig(int timeoutSeconds) =>
        new(Kind, _endpoint, _model, _apiKey, timeoutSeconds);

    /// <summary>开始一次新请求：清空上一次的译文、错误与耗时。</summary>
    public void BeginRunning()
    {
        _state = TranslationEngineRunState.Running;
        _translatedText = string.Empty;
        _errorMessage = string.Empty;
        _elapsedText = string.Empty;
        RaiseStateChanged();
    }

    /// <summary>写入成功译文与耗时。</summary>
    public void ApplySuccess(string text, TimeSpan elapsed)
    {
        _state = TranslationEngineRunState.Success;
        _translatedText = text ?? string.Empty;
        _errorMessage = string.Empty;
        _elapsedText = FormatElapsed(elapsed);
        RaiseStateChanged();
    }

    /// <summary>写入错误说明与耗时；译文被清空，避免把旧译文误认为本次结果。</summary>
    public void ApplyError(string message, TimeSpan elapsed)
    {
        _state = TranslationEngineRunState.Error;
        _translatedText = string.Empty;
        _errorMessage = message ?? string.Empty;
        _elapsedText = FormatElapsed(elapsed);
        RaiseStateChanged();
    }

    /// <summary>标记为已取消：清空译文、错误与耗时。</summary>
    public void ApplyCanceled()
    {
        _state = TranslationEngineRunState.Canceled;
        _translatedText = string.Empty;
        _errorMessage = string.Empty;
        _elapsedText = string.Empty;
        RaiseStateChanged();
    }

    /// <summary>回到尚未翻译的初始状态。</summary>
    public void Reset()
    {
        _state = TranslationEngineRunState.Idle;
        _translatedText = string.Empty;
        _errorMessage = string.Empty;
        _elapsedText = string.Empty;
        RaiseStateChanged();
    }

    private static string FormatElapsed(TimeSpan elapsed)
    {
        double seconds = elapsed.TotalSeconds;
        if (seconds < 0)
        {
            seconds = 0;
        }

        return string.Create(CultureInfo.InvariantCulture, $"耗时 {seconds:0.0} 秒");
    }

    private void RaiseStateChanged()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(RunningVisibility));
        OnPropertyChanged(nameof(ErrorVisibility));
        OnPropertyChanged(nameof(CopyButtonEnabled));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(TranslatedText));
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(ElapsedText));
    }
}
