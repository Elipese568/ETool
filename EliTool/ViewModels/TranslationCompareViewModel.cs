#nullable enable

using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Translation;
using Microsoft.UI.Xaml;

namespace EliTool.ViewModels;

/// <summary>翻译对照页 InfoBar 的提示类型。</summary>
public enum TranslationInfoKind
{
    None = 0,
    Info,
    Success,
    Warning,
    Error
}

/// <summary>超时时间下拉框的一个选项。</summary>
public sealed record TranslationTimeoutOption(int Seconds, string Label);

/// <summary>
/// 多引擎翻译对照页的 ViewModel：管理输入、语言方向、提示词预设、自定义提示、术语表与 2 个引擎槽位。
/// 只有用户点击“翻译”后才调用 <see cref="TranslationService"/> 发出请求；两个引擎独立开始、独立结束，
/// 一个失败不会取消或覆盖另一个的译文。ApiKey 仅保存在内存中，不落盘、不写日志。
/// 历史保存默认关闭；开启后成功译文才追加到 T12 的本机 <see cref="TranslationHistoryStore"/>。
/// </summary>
public partial class TranslationCompareViewModel : ObservableRecipient
{
    /// <summary>本页固定的引擎槽位数量（同时最多 2 个请求）。</summary>
    public const int EngineCount = 2;

    private const int DefaultTimeoutIndex = 1;

    private static readonly HttpClient SharedHttpClient = TranslationEngineClient.CreateHttpClient();

    private static readonly int[] TimeoutSecondChoices = { 15, 30, 45, 60 };

    private static readonly string[] TimeoutLabels = { "15 秒", "30 秒（默认）", "45 秒", "60 秒" };

    private readonly TranslationService _service;
    private readonly TranslationEngineSlotViewModel _engineA;
    private readonly TranslationEngineSlotViewModel _engineB;
    private readonly IReadOnlyList<TranslationEngineSlotViewModel> _engines;
    private readonly IReadOnlyList<string> _presetNames;
    private readonly IReadOnlyList<TranslationTimeoutOption> _timeoutOptions;

    private string _sourceText = string.Empty;
    private int _sourceLanguageIndex;
    private int _targetLanguageIndex;
    private int _presetIndex;
    private string _customPrompt = string.Empty;
    private string _glossaryText = string.Empty;
    private GlossaryParseResult _glossary = new(Array.Empty<GlossaryEntry>(), Array.Empty<int>(), 0);
    private int _timeoutIndex = DefaultTimeoutIndex;
    private bool _saveHistory;
    private bool _isTranslating;
    private string _infoMessage = string.Empty;
    private TranslationInfoKind _infoKind = TranslationInfoKind.None;
    private CancellationTokenSource? _translationCancellation;
    private int _runVersion;
    private TranslationHistoryStore? _historyStore;
    private bool _historyWriteFailed;

    public TranslationCompareViewModel()
        : this(new TranslationService(SharedHttpClient))
    {
    }

    /// <summary>供测试或宿主注入服务；页面通过无参构造使用共享 HttpClient。</summary>
    internal TranslationCompareViewModel(TranslationService service)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));

        _engineA = new TranslationEngineSlotViewModel("引擎 1", TranslationEngineKind.OpenAiCompatible, enabled: true);
        _engineB = new TranslationEngineSlotViewModel("引擎 2", TranslationEngineKind.Ollama, enabled: true);
        _engines = new[] { _engineA, _engineB };
        foreach (TranslationEngineSlotViewModel engine in _engines)
        {
            engine.PropertyChanged += Engine_PropertyChanged;
        }

        _presetNames = TranslationPromptBuilder.Presets.Select(preset => preset.DisplayName).Append("自定义").ToArray();
        _timeoutOptions = TimeoutSecondChoices
            .Select((seconds, index) => new TranslationTimeoutOption(seconds, TimeoutLabels[index]))
            .ToArray();

        _sourceLanguageIndex = 0;
        _targetLanguageIndex = FindLanguageIndex(TranslationPromptBuilder.TargetLanguages, "en");
        _presetIndex = 0;
        _timeoutIndex = DefaultTimeoutIndex;
    }

    public string PageTitle => "多引擎翻译对照";

    public string PageSubtitle => "同时调用最多 2 个翻译引擎并排对照 · 支持 OpenAI-compatible 与 Ollama · 仅在点击“翻译”后发送你填写的原文与设置";

    // ---------- 输入与语言 ----------

    /// <summary>待翻译原文；只有点击“翻译”后才会离开本机。</summary>
    public string SourceText
    {
        get => _sourceText;
        set
        {
            if (SetProperty(ref _sourceText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(SourceLengthText));
            }
        }
    }

    /// <summary>输入区右上角的字符数提示。</summary>
    public string SourceLengthText => $"{_sourceText.Length} / {TranslationPromptBuilder.MaxSourceTextLength} 字符";

    /// <summary>源语言下拉选项（含自动检测）。</summary>
    public IReadOnlyList<TranslationLanguage> SourceLanguages => TranslationPromptBuilder.SourceLanguages;

    /// <summary>目标语言下拉选项（不含自动检测）。</summary>
    public IReadOnlyList<TranslationLanguage> TargetLanguages => TranslationPromptBuilder.TargetLanguages;

    /// <summary>源语言下拉框索引（0 = 自动检测）。</summary>
    public int SourceLanguageIndex
    {
        get => _sourceLanguageIndex;
        set
        {
            if (value < 0 || value >= SourceLanguages.Count)
            {
                return;
            }

            if (SetProperty(ref _sourceLanguageIndex, value))
            {
                OnPropertyChanged(nameof(LanguageDirectionText));
            }
        }
    }

    /// <summary>目标语言下拉框索引。</summary>
    public int TargetLanguageIndex
    {
        get => _targetLanguageIndex;
        set
        {
            if (value < 0 || value >= TargetLanguages.Count)
            {
                return;
            }

            if (SetProperty(ref _targetLanguageIndex, value))
            {
                OnPropertyChanged(nameof(LanguageDirectionText));
            }
        }
    }

    /// <summary>当前翻译方向的一行摘要。</summary>
    public string LanguageDirectionText =>
        $"{SourceLanguages[Math.Clamp(_sourceLanguageIndex, 0, SourceLanguages.Count - 1)].DisplayName} → {TargetLanguages[Math.Clamp(_targetLanguageIndex, 0, TargetLanguages.Count - 1)].DisplayName}";

    // ---------- 提示词预设与术语表 ----------

    /// <summary>预设下拉选项：5 个内置预设 + 自定义。</summary>
    public IReadOnlyList<string> PresetNames => _presetNames;

    /// <summary>当前预设索引；最后一项（5）表示自定义提示词。</summary>
    public int PresetIndex
    {
        get => _presetIndex;
        set
        {
            if (value < 0 || value >= _presetNames.Count)
            {
                return;
            }

            if (SetProperty(ref _presetIndex, value))
            {
                OnPropertyChanged(nameof(IsCustomPreset));
                OnPropertyChanged(nameof(CustomPromptVisibility));
                OnPropertyChanged(nameof(SelectedPresetDescription));
            }
        }
    }

    /// <summary>是否选择了“自定义”预设。</summary>
    public bool IsCustomPreset => _presetIndex == TranslationPromptBuilder.Presets.Count;

    /// <summary>自定义提示输入区的可见性。</summary>
    public Visibility CustomPromptVisibility => IsCustomPreset ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>当前预设的一句话说明。</summary>
    public string SelectedPresetDescription => IsCustomPreset
        ? "自定义提示词会作为 system prompt 的正文发送给所选引擎（最多 2000 个字符），随后仍会追加翻译方向与术语表。"
        : TranslationPromptBuilder.Presets[Math.Clamp(_presetIndex, 0, TranslationPromptBuilder.Presets.Count - 1)].Description;

    /// <summary>自定义系统提示词；只在选择“自定义”预设时使用，并会发送给所选引擎。</summary>
    public string CustomPrompt
    {
        get => _customPrompt;
        set => SetProperty(ref _customPrompt, value ?? string.Empty);
    }

    /// <summary>多行术语表原文（每行 源=目标）。不写日志、不持久化。</summary>
    public string GlossaryText
    {
        get => _glossaryText;
        set
        {
            if (SetProperty(ref _glossaryText, value ?? string.Empty))
            {
                _glossary = TranslationPromptBuilder.ParseGlossary(_glossaryText);
                OnPropertyChanged(nameof(GlossarySummary));
                OnPropertyChanged(nameof(GlossaryCountText));
            }
        }
    }

    /// <summary>术语表解析摘要：只显示条数与被忽略的行号，不回显术语内容。</summary>
    public string GlossarySummary
    {
        get
        {
            var parts = new List<string>();
            int count = _glossary.Entries.Count;
            parts.Add(count == 0
                ? "尚未识别到术语；每行一条，格式为 源=目标。"
                : $"已识别 {count} 条术语（上限 {TranslationPromptBuilder.MaxGlossaryEntries} 条）。");
            if (_glossary.IgnoredLineCount > 0)
            {
                string lines = string.Join("、", _glossary.IgnoredLineNumbers.Take(8));
                if (_glossary.IgnoredLineNumbers.Count > 8)
                {
                    lines += " 等";
                }

                parts.Add($"已忽略 {_glossary.IgnoredLineCount} 行格式不正确的内容（第 {lines} 行）。");
            }

            if (_glossary.ExcessEntryCount > 0)
            {
                parts.Add($"另有 {_glossary.ExcessEntryCount} 条超出上限，已忽略。");
            }

            return string.Join(" ", parts);
        }
    }

    /// <summary>术语条数短标签。</summary>
    public string GlossaryCountText => $"术语 {_glossary.Entries.Count} / {TranslationPromptBuilder.MaxGlossaryEntries}";

    // ---------- 引擎与超时 ----------

    /// <summary>两个引擎槽位（固定 2 个）。</summary>
    public IReadOnlyList<TranslationEngineSlotViewModel> Engines => _engines;

    public TranslationEngineSlotViewModel EngineA => _engineA;

    public TranslationEngineSlotViewModel EngineB => _engineB;

    /// <summary>超时时间下拉选项（15/30/45/60 秒）。</summary>
    public IReadOnlyList<TranslationTimeoutOption> TimeoutOptions => _timeoutOptions;

    /// <summary>超时时间下拉索引。</summary>
    public int TimeoutIndex
    {
        get => _timeoutIndex;
        set
        {
            if (value < 0 || value >= _timeoutOptions.Count)
            {
                return;
            }

            if (SetProperty(ref _timeoutIndex, value))
            {
                OnPropertyChanged(nameof(SelectedTimeoutSeconds));
            }
        }
    }

    /// <summary>本次请求使用的超时秒数。</summary>
    public int SelectedTimeoutSeconds => _timeoutOptions[Math.Clamp(_timeoutIndex, 0, _timeoutOptions.Count - 1)].Seconds;

    /// <summary>是否在成功后把译文写入本机翻译历史；默认关闭，只在用户显式开启后生效。</summary>
    public bool SaveHistory
    {
        get => _saveHistory;
        set => SetProperty(ref _saveHistory, value);
    }

    // ---------- 运行状态与 InfoBar ----------

    /// <summary>是否有翻译请求正在进行。</summary>
    public bool IsTranslating
    {
        get => _isTranslating;
        private set
        {
            if (SetProperty(ref _isTranslating, value))
            {
                OnPropertyChanged(nameof(CanTranslate));
                OnPropertyChanged(nameof(CanCancel));
            }
        }
    }

    /// <summary>“翻译”按钮是否可用。</summary>
    public bool CanTranslate => !_isTranslating;

    /// <summary>“取消”按钮是否可用。</summary>
    public bool CanCancel => _isTranslating;

    /// <summary>是否有至少一个可复制的成功译文。</summary>
    public bool HasAnyResult => _engines.Any(engine => engine.HasResult);

    /// <summary>“复制全部结果”按钮是否可用。</summary>
    public bool CopyAllEnabled => HasAnyResult;

    /// <summary>InfoBar 文案。</summary>
    public string InfoMessage => _infoMessage;

    /// <summary>InfoBar 类型。</summary>
    public TranslationInfoKind InfoKind => _infoKind;

    /// <summary>是否显示 InfoBar。</summary>
    public bool HasInfo => _infoKind != TranslationInfoKind.None && _infoMessage.Length > 0;

    // ---------- 操作 ----------

    /// <summary>
    /// 启动一次翻译：每个启用的引擎独立运行、独立更新状态；一个失败不影响另一个。
    /// 不抛出异常到 UI 线程（页面可安全地用 _ = ViewModel.TranslateAsync() 调用）。
    /// </summary>
    public async Task TranslateAsync()
    {
        if (_isTranslating)
        {
            return;
        }

        string text = _sourceText;
        if (string.IsNullOrWhiteSpace(text))
        {
            ReportInfo("请先输入要翻译的文本。");
            return;
        }

        if (text.Length > TranslationPromptBuilder.MaxSourceTextLength)
        {
            ReportError($"待翻译文本超过 {TranslationPromptBuilder.MaxSourceTextLength} 个字符上限，请缩短后重试。");
            return;
        }

        if (IsCustomPreset && string.IsNullOrWhiteSpace(_customPrompt))
        {
            ReportError("已选择“自定义”提示词预设，请填写自定义提示词。");
            return;
        }

        List<TranslationEngineSlotViewModel> enabledEngines = _engines.Where(engine => engine.Enabled).ToList();
        if (enabledEngines.Count == 0)
        {
            ReportInfo("请至少启用一个引擎。");
            return;
        }

        TranslationLanguage source = SourceLanguages[Math.Clamp(_sourceLanguageIndex, 0, SourceLanguages.Count - 1)];
        TranslationLanguage target = TargetLanguages[Math.Clamp(_targetLanguageIndex, 0, TargetLanguages.Count - 1)];
        string presetKey = IsCustomPreset
            ? TranslationPromptBuilder.CustomPresetKey
            : TranslationPromptBuilder.Presets[Math.Clamp(_presetIndex, 0, TranslationPromptBuilder.Presets.Count - 1)].Key;
        var request = new TranslationRequest(
            text,
            source.Code,
            target.Code,
            presetKey,
            IsCustomPreset ? _customPrompt : null,
            _glossary.Entries);

        string? requestError = TranslationPromptBuilder.ValidateRequest(request);
        if (requestError is not null)
        {
            ReportError(requestError);
            return;
        }

        int timeoutSeconds = SelectedTimeoutSeconds;
        var cancellation = new CancellationTokenSource();
        int runVersion = ++_runVersion;
        _translationCancellation = cancellation;
        _historyWriteFailed = false;
        foreach (TranslationEngineSlotViewModel engine in _engines)
        {
            if (engine.Enabled)
            {
                engine.BeginRunning();
            }
            else
            {
                engine.Reset();
            }
        }

        IsTranslating = true;
        DismissInfo();

        bool unexpectedError = false;
        try
        {
            var tasks = new List<Task>(enabledEngines.Count);
            foreach (TranslationEngineSlotViewModel engine in enabledEngines)
            {
                TranslationEngineSlotViewModel slot = engine;
                tasks.Add(RunEngineAsync(slot, request, timeoutSeconds, runVersion, cancellation.Token));
            }

            await Task.WhenAll(tasks);
        }
        catch (Exception)
        {
            // 单个引擎的异常已在 RunEngineAsync 内吸收；这里是最后一道兜底，绝不把异常抛到 UI 线程。
            unexpectedError = true;
        }
        finally
        {
            if (runVersion == _runVersion)
            {
                _translationCancellation = null;
                IsTranslating = false;
                SummarizeOutcome(unexpectedError);
            }

            cancellation.Dispose();
        }
    }

    /// <summary>取消当前翻译请求；已在进行的任务会以“已取消”状态结束。</summary>
    public void CancelTranslation()
    {
        if (!_isTranslating)
        {
            return;
        }

        try
        {
            _translationCancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        ReportInfo("正在取消翻译…");
    }

    /// <summary>清空原文与两个引擎的结果（若正在翻译会先取消）；Endpoint、模型、Key、预设与术语表保留。</summary>
    public void ClearAll()
    {
        bool wasTranslating = _isTranslating;
        _runVersion++;
        CancellationTokenSource? cancellation = _translationCancellation;
        _translationCancellation = null;
        if (cancellation is not null)
        {
            try
            {
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        _sourceText = string.Empty;
        OnPropertyChanged(nameof(SourceText));
        OnPropertyChanged(nameof(SourceLengthText));
        foreach (TranslationEngineSlotViewModel engine in _engines)
        {
            engine.Reset();
        }

        if (wasTranslating)
        {
            IsTranslating = false;
        }

        DismissInfo();
        ReportInfo(wasTranslating ? "已取消翻译并清空输入与结果；引擎设置保留。" : "已清空输入与结果；引擎设置保留。");
    }

    /// <summary>把当前成功的译文按卡片顺序拼成一段文本，供“复制全部结果”使用。</summary>
    public string BuildCombinedResultsText()
    {
        var builder = new StringBuilder();
        foreach (TranslationEngineSlotViewModel engine in _engines)
        {
            if (!engine.HasResult)
            {
                continue;
            }

            if (builder.Length > 0)
            {
                builder.Append("\n\n");
            }

            builder.Append("【").Append(engine.CardTitle).Append("】\n").Append(engine.TranslatedText);
        }

        return builder.ToString();
    }

    /// <summary>InfoBar：普通提示。</summary>
    public void ReportInfo(string message) => SetInfo(TranslationInfoKind.Info, message);

    /// <summary>InfoBar：成功。</summary>
    public void ReportSuccess(string message) => SetInfo(TranslationInfoKind.Success, message);

    /// <summary>InfoBar：警告。</summary>
    public void ReportWarning(string message) => SetInfo(TranslationInfoKind.Warning, message);

    /// <summary>InfoBar：错误。</summary>
    public void ReportError(string message) => SetInfo(TranslationInfoKind.Error, message);

    /// <summary>关闭 InfoBar。</summary>
    public void DismissInfo()
    {
        _infoKind = TranslationInfoKind.None;
        _infoMessage = string.Empty;
        OnPropertyChanged(nameof(InfoKind));
        OnPropertyChanged(nameof(InfoMessage));
        OnPropertyChanged(nameof(HasInfo));
    }

    private void SetInfo(TranslationInfoKind kind, string message)
    {
        _infoKind = kind;
        _infoMessage = message ?? string.Empty;
        OnPropertyChanged(nameof(InfoKind));
        OnPropertyChanged(nameof(InfoMessage));
        OnPropertyChanged(nameof(HasInfo));
    }

    private async Task RunEngineAsync(
        TranslationEngineSlotViewModel slot,
        TranslationRequest request,
        int timeoutSeconds,
        int runVersion,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        TranslationOutcome outcome;
        try
        {
            TranslationEngineConfig config = slot.BuildConfig(timeoutSeconds);
            outcome = await _service.TranslateAsync(config, request, cancellationToken);
        }
        catch (Exception exception)
        {
            outcome = TranslationOutcome.Fail(
                TranslationErrorKind.Network,
                $"翻译请求发生未预期的错误（{exception.GetType().Name}）。");
        }

        stopwatch.Stop();
        if (runVersion != _runVersion)
        {
            return;
        }

        if (outcome.Success)
        {
            slot.ApplySuccess(outcome.Text, stopwatch.Elapsed);
            if (_saveHistory)
            {
                bool saved = await TryAppendHistoryAsync(slot, request, outcome.Text);
                if (!saved)
                {
                    _historyWriteFailed = true;
                }
            }
        }
        else if (outcome.ErrorKind == TranslationErrorKind.Canceled)
        {
            slot.ApplyCanceled();
        }
        else
        {
            string message = string.IsNullOrWhiteSpace(outcome.ErrorMessage) ? "翻译失败。" : outcome.ErrorMessage;
            slot.ApplyError(message, stopwatch.Elapsed);
        }
    }

    private async Task<bool> TryAppendHistoryAsync(
        TranslationEngineSlotViewModel slot,
        TranslationRequest request,
        string translatedText)
    {
        try
        {
            _historyStore ??= new TranslationHistoryStore();
            TranslationLanguage? source = TranslationPromptBuilder.FindLanguage(request.SourceLanguageCode);
            TranslationLanguage? target = TranslationPromptBuilder.FindLanguage(request.TargetLanguageCode);
            var record = new TranslationHistoryRecord
            {
                SourceText = request.Text,
                TranslatedText = translatedText,
                SourceLanguage = source?.DisplayName ?? request.SourceLanguageCode,
                TargetLanguage = target?.DisplayName ?? request.TargetLanguageCode,
                EngineName = $"{slot.CardTitle} · {slot.Model.Trim()}",
                CreatedAt = DateTimeOffset.UtcNow
            };
            await _historyStore.AppendAsync(record);
            return true;
        }
        catch (Exception)
        {
            // 历史写入失败不影响已经显示的译文，也不把异常抛到 UI 线程；错误信息不包含原文或密钥。
            return false;
        }
    }

    private void SummarizeOutcome(bool unexpectedError)
    {
        int succeeded = 0;
        int failed = 0;
        int canceled = 0;
        foreach (TranslationEngineSlotViewModel engine in _engines)
        {
            if (!engine.Enabled)
            {
                continue;
            }

            switch (engine.State)
            {
                case TranslationEngineRunState.Success:
                    succeeded++;
                    break;
                case TranslationEngineRunState.Error:
                    failed++;
                    break;
                case TranslationEngineRunState.Canceled:
                    canceled++;
                    break;
            }
        }

        if (unexpectedError)
        {
            failed++;
        }

        if (failed == 0 && succeeded == 0 && canceled > 0)
        {
            ReportInfo("已取消翻译。");
            return;
        }

        var parts = new List<string>();
        if (succeeded > 0)
        {
            parts.Add($"{succeeded} 个成功");
        }

        if (failed > 0)
        {
            parts.Add($"{failed} 个失败");
        }

        if (canceled > 0)
        {
            parts.Add($"{canceled} 个已取消");
        }

        string summary = string.Join("，", parts);
        if (_historyWriteFailed)
        {
            summary += "；部分译文写入本机历史失败";
        }

        if (failed > 0 && succeeded == 0)
        {
            ReportError($"翻译失败：{summary}。请查看各引擎卡片中的错误信息。");
        }
        else if (failed > 0 || canceled > 0 || _historyWriteFailed)
        {
            ReportWarning($"翻译结束：{summary}。");
        }
        else
        {
            ReportSuccess($"翻译完成：{summary}。");
        }
    }

    private void Engine_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TranslationEngineSlotViewModel.HasResult))
        {
            OnPropertyChanged(nameof(HasAnyResult));
            OnPropertyChanged(nameof(CopyAllEnabled));
        }
    }

    private static int FindLanguageIndex(IReadOnlyList<TranslationLanguage> languages, string code)
    {
        for (int index = 0; index < languages.Count; index++)
        {
            if (string.Equals(languages[index].Code, code, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return 0;
    }
}
