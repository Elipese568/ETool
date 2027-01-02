using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Translation;
using Microsoft.UI.Xaml;

namespace EliTool.ViewModels;

/// <summary>页面状态条的类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum TranslationLibraryStatusKind
{
    None,
    Hint,
    Success,
    Error
}

/// <summary>翻译历史列表的一条展示项：把 Core 记录映射为可绑定的文本。</summary>
public sealed class TranslationHistoryItem
{
    public TranslationHistoryItem(TranslationHistoryRecord record)
    {
        Record = record;
    }

    public TranslationHistoryRecord Record { get; }

    public string Id => Record.Id;

    public string SourceText => Record.SourceText;

    public string TranslatedText => Record.TranslatedText;

    public string LanguageText
    {
        get
        {
            var source = Record.SourceLanguage.Length > 0 ? Record.SourceLanguage : "自动";
            var target = Record.TargetLanguage.Length > 0 ? Record.TargetLanguage : "未指定";
            return $"{source} → {target}";
        }
    }

    public string EngineText => Record.EngineName.Length > 0 ? Record.EngineName : "未知引擎";

    public string CreatedAtText => Record.CreatedAt == default
        ? string.Empty
        : Record.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
}

/// <summary>生词本列表的一条展示项。</summary>
public sealed class VocabularyItem
{
    public VocabularyItem(VocabularyEntry entry)
    {
        Entry = entry;
    }

    public VocabularyEntry Entry { get; }

    public string Id => Entry.Id;

    public string Word => Entry.Word;

    public string Phonetic => Entry.Phonetic;

    public string Meaning => Entry.Meaning;

    public string Note => Entry.Note;
}

/// <summary>
/// 翻译记录与词典页面：三个页签（历史记录 / 生词本 / 英文词典）。
/// 历史的读写、搜索、导出与生词本 CRUD 全部委托给 <see cref="TranslationHistoryStore"/>、
/// <see cref="VocabularyStore"/> 与 <see cref="TranslationExportService"/>；词典解析与联网只在点击“查询”后发生。
/// 本类只负责输入状态、列表投影、忙碌状态与状态条。
/// </summary>
public partial class TranslationLibraryViewModel : ObservableRecipient
{
    private const string DictionaryIdleHint = "输入 2–36 个英文字母组成的英文单词（可含词内连字符或撇号）。";
    private const string DictionaryEmptyHint = "输入英文单词并点击“查询”，音标、词性与释义会显示在这里。";
    private const string DictionaryNotEligibleHint = "仅支持 2–36 个 ASCII 英文字母组成的单词，可含词内连字符 - 或撇号 '。";
    private const string DictionaryReadyHint = "点击“查询”或按 Enter 后才会联网请求 api.dictionaryapi.dev。";
    private const string VocabularyEmptyHint = "生词本还是空的。可在上方手动添加，或在“词典”页把查询结果加入生词本。";
    private const string HistoryEmptyDefaultText = "暂无翻译历史。翻译对照页默认不保存历史；只有用户在翻译对照页开启保存后，成功译文才会出现在这里。";
    private const string HistoryNoMatchText = "没有匹配当前搜索条件的历史记录。";

    private readonly TranslationHistoryStore _historyStore = new();
    private readonly VocabularyStore _vocabularyStore = new();
    private readonly EnglishDictionaryService _dictionaryService = new();
    private readonly List<TranslationHistoryRecord> _allHistory = new();
    private readonly List<VocabularyEntry> _allVocabulary = new();
    private readonly ObservableCollection<DictionaryMeaningGroup> _dictionaryMeanings = new();

    private int _modeIndex;
    private string _historyQuery = string.Empty;
    private string _newWord = string.Empty;
    private string _newPhonetic = string.Empty;
    private string _newMeaning = string.Empty;
    private string _newNote = string.Empty;
    private string _dictionaryWord = string.Empty;
    private bool _isLookingUp;
    private bool _isVocabularyBusy;
    private CancellationTokenSource? _lookupCancellation;
    private DictionaryLookupResult? _lastLookup;
    private string _dictionaryResultWord = string.Empty;
    private string _dictionaryPhonetic = string.Empty;
    private string _statusMessage = string.Empty;
    private TranslationLibraryStatusKind _statusKind = TranslationLibraryStatusKind.None;

    public TranslationLibraryViewModel()
    {
        HistoryItems = new ObservableCollection<TranslationHistoryItem>();
        VocabularyItems = new ObservableCollection<VocabularyItem>();
    }

    public string PageTitle => "翻译记录与词典";

    public string PageSubtitle => "本地翻译历史 · 生词本 CSV / Anki 导出 · 英文词典查询（仅点击“查询”时联网）";

    // ---------- 页签 ----------

    public ObservableCollection<TranslationHistoryItem> HistoryItems { get; }

    public ObservableCollection<VocabularyItem> VocabularyItems { get; }

    /// <summary>词典查询结果（按词性分组的释义）。</summary>
    public ObservableCollection<DictionaryMeaningGroup> DictionaryMeanings => _dictionaryMeanings;

    /// <summary>当前页签：0 历史记录，1 生词本，2 英文词典。</summary>
    public int ModeIndex => _modeIndex;

    public Visibility HistoryTabVisibility => _modeIndex == 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility VocabularyTabVisibility => _modeIndex == 1 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility DictionaryTabVisibility => _modeIndex == 2 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>切换页签（0 历史记录，1 生词本，2 英文词典）；范围外或与当前相同时忽略。</summary>
    public void SetMode(int index)
    {
        if (index < 0 || index > 2 || index == _modeIndex)
        {
            return;
        }

        _modeIndex = index;
        OnPropertyChanged(nameof(ModeIndex));
        OnPropertyChanged(nameof(HistoryTabVisibility));
        OnPropertyChanged(nameof(VocabularyTabVisibility));
        OnPropertyChanged(nameof(DictionaryTabVisibility));
        DismissStatus();
    }

    // ---------- 首次加载与刷新 ----------

    /// <summary>从磁盘重新读取历史与生词本；页面 Loaded 时调用，内部捕获异常并通过状态条提示。</summary>
    public async Task LoadAsync()
    {
        try
        {
            var records = await _historyStore.LoadAsync();
            ReplaceHistory(records);
        }
        catch (Exception exception)
        {
            ReportError($"读取翻译历史失败：{exception.Message}");
        }

        try
        {
            var entries = await _vocabularyStore.LoadAsync();
            ReplaceVocabulary(entries);
        }
        catch (Exception exception)
        {
            ReportError($"读取生词本失败：{exception.Message}");
        }
    }

    /// <summary>刷新翻译历史（例如在翻译对照页保存了新记录后回到本页）。</summary>
    public async Task RefreshHistoryAsync()
    {
        try
        {
            var records = await _historyStore.LoadAsync();
            ReplaceHistory(records);
            ReportSuccess($"已刷新翻译历史，当前显示 {HistoryItems.Count} 条。");
        }
        catch (Exception exception)
        {
            ReportError($"刷新翻译历史失败：{exception.Message}");
        }
    }

    // ---------- 历史记录 ----------

    public string HistoryQuery
    {
        get => _historyQuery;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _historyQuery, text))
            {
                ApplyHistoryFilter();
                DismissStatus();
            }
        }
    }

    public bool HasHistoryItems => HistoryItems.Count > 0;

    public Visibility HistoryListVisibility => HasHistoryItems ? Visibility.Visible : Visibility.Collapsed;

    public Visibility HistoryEmptyVisibility => HasHistoryItems ? Visibility.Collapsed : Visibility.Visible;

    public string HistoryEmptyText => _allHistory.Count == 0 ? HistoryEmptyDefaultText : HistoryNoMatchText;

    public string HistorySummaryText
    {
        get
        {
            var total = _allHistory.Count;
            if (total == 0)
            {
                return "共 0 条";
            }

            return HistoryItems.Count == total
                ? $"共 {total} 条"
                : $"筛选后 {HistoryItems.Count} 条 / 共 {total} 条";
        }
    }

    public bool CanExportHistory => HistoryItems.Count > 0;

    /// <summary>删除一条翻译历史；失败只写状态条，不向页面抛异常。</summary>
    public async Task DeleteHistoryAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        try
        {
            var removed = await _historyStore.DeleteAsync(id);
            if (!removed)
            {
                var records = await _historyStore.LoadAsync();
                ReplaceHistory(records);
                ReportHint("这条记录已不存在，列表已刷新。");
                return;
            }

            _allHistory.RemoveAll(record => string.Equals(record.Id, id, StringComparison.Ordinal));
            ApplyHistoryFilter();
            ReportSuccess("已删除该条翻译记录。");
        }
        catch (Exception exception)
        {
            ReportError($"删除翻译记录失败：{exception.Message}");
        }
    }

    /// <summary>清空全部翻译历史（页面先做二次确认再调用）。</summary>
    public async Task ClearHistoryAsync()
    {
        if (_allHistory.Count == 0)
        {
            ReportHint("当前没有翻译历史可清空。");
            return;
        }

        try
        {
            await _historyStore.ClearAsync();
            _allHistory.Clear();
            ApplyHistoryFilter();
            ReportSuccess("已清空全部翻译历史。");
        }
        catch (Exception exception)
        {
            ReportError($"清空翻译历史失败：{exception.Message}");
        }
    }

    /// <summary>导出当前筛选后显示的历史（CSV 字节，UTF-8 BOM）；没有记录时返回空数组。</summary>
    public byte[] GetHistoryCsvBytes() =>
        TranslationExportService.ExportHistoryCsvBytes(HistoryItems.Select(item => item.Record));

    public string SuggestedHistoryFileName =>
        $"ETool-translation-history-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.csv";

    // ---------- 生词本 ----------

    public string NewWord
    {
        get => _newWord;
        set
        {
            if (SetProperty(ref _newWord, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(CanAddVocabulary));
            }
        }
    }

    public string NewPhonetic
    {
        get => _newPhonetic;
        set => SetProperty(ref _newPhonetic, value ?? string.Empty);
    }

    public string NewMeaning
    {
        get => _newMeaning;
        set => SetProperty(ref _newMeaning, value ?? string.Empty);
    }

    public string NewNote
    {
        get => _newNote;
        set => SetProperty(ref _newNote, value ?? string.Empty);
    }

    public bool CanAddVocabulary => !_isVocabularyBusy && _newWord.Trim().Length > 0;

    public bool HasVocabularyItems => VocabularyItems.Count > 0;

    public Visibility VocabularyListVisibility => HasVocabularyItems ? Visibility.Visible : Visibility.Collapsed;

    public Visibility VocabularyEmptyVisibility => HasVocabularyItems ? Visibility.Collapsed : Visibility.Visible;

    public string VocabularyEmptyText => VocabularyEmptyHint;

    public string VocabularySummaryText => $"共 {VocabularyItems.Count} 个生词";

    public bool CanExportVocabulary => VocabularyItems.Count > 0;

    /// <summary>手动添加生词（Word 必填；同名单词会更新而非重复添加）。</summary>
    public async Task AddVocabularyAsync()
    {
        if (_isVocabularyBusy)
        {
            return;
        }

        var word = _newWord.Trim();
        if (word.Length == 0)
        {
            ReportHint("请输入要加入生词本的单词。");
            return;
        }

        if (word.Length > 200)
        {
            ReportError("单词过长，请控制在 200 个字符以内。");
            return;
        }

        _isVocabularyBusy = true;
        OnPropertyChanged(nameof(CanAddVocabulary));
        try
        {
            var existed = _allVocabulary.Any(entry => string.Equals(entry.Word, word, StringComparison.OrdinalIgnoreCase));
            await _vocabularyStore.AddAsync(new VocabularyEntry
            {
                Word = word,
                Phonetic = _newPhonetic,
                Meaning = _newMeaning,
                Note = _newNote
            });
            await ReloadVocabularyCoreAsync();
            NewWord = string.Empty;
            NewPhonetic = string.Empty;
            NewMeaning = string.Empty;
            NewNote = string.Empty;
            ReportSuccess(existed ? $"“{word}”已在生词本中，已更新内容。" : $"已将“{word}”加入生词本。");
        }
        catch (Exception exception)
        {
            ReportError($"加入生词本失败：{exception.Message}");
        }
        finally
        {
            _isVocabularyBusy = false;
            OnPropertyChanged(nameof(CanAddVocabulary));
        }
    }

    /// <summary>按 Id 删除一个生词；失败只写状态条。</summary>
    public async Task DeleteVocabularyAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        try
        {
            var removed = await _vocabularyStore.DeleteAsync(id);
            await ReloadVocabularyCoreAsync();
            if (removed)
            {
                ReportSuccess("已删除该生词。");
            }
            else
            {
                ReportHint("该生词已不存在，列表已刷新。");
            }
        }
        catch (Exception exception)
        {
            ReportError($"删除生词失败：{exception.Message}");
        }
    }

    /// <summary>把当前词典查询结果加入生词本（同名单词会更新释义/音标）。</summary>
    public async Task AddDictionaryWordToVocabularyAsync()
    {
        if (_lastLookup is not { Success: true } result)
        {
            ReportHint("请先查询一个单词，再把结果加入生词本。");
            return;
        }

        if (_isVocabularyBusy)
        {
            return;
        }

        _isVocabularyBusy = true;
        try
        {
            var existed = _allVocabulary.Any(entry => string.Equals(entry.Word, result.Word, StringComparison.OrdinalIgnoreCase));
            await _vocabularyStore.AddAsync(new VocabularyEntry
            {
                Word = result.Word,
                Phonetic = result.PhoneticDisplay,
                Meaning = result.MeaningSummary,
                Note = string.Empty
            });
            await ReloadVocabularyCoreAsync();
            ReportSuccess(existed ? $"“{result.Word}”已在生词本中，已更新释义。" : $"已将“{result.Word}”加入生词本。");
        }
        catch (Exception exception)
        {
            ReportError($"加入生词本失败：{exception.Message}");
        }
        finally
        {
            _isVocabularyBusy = false;
            OnPropertyChanged(nameof(CanAddVocabulary));
        }
    }

    /// <summary>导出全部生词为 CSV（UTF-8 BOM）。</summary>
    public byte[] GetVocabularyCsvBytes() =>
        TranslationExportService.ExportVocabularyCsvBytes(VocabularyItems.Select(item => item.Entry));

    /// <summary>导出全部生词为 Anki TSV（UTF-8 BOM，word / phonetic / 释义 / 备注）。</summary>
    public byte[] GetVocabularyAnkiTsvBytes() =>
        TranslationExportService.ExportVocabularyAnkiTsvBytes(VocabularyItems.Select(item => item.Entry));

    public string SuggestedVocabularyCsvFileName =>
        $"ETool-vocabulary-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.csv";

    public string SuggestedVocabularyAnkiFileName =>
        $"ETool-vocabulary-anki-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.tsv";

    // ---------- 英文词典 ----------

    public string DictionaryWord
    {
        get => _dictionaryWord;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _dictionaryWord, text))
            {
                OnPropertyChanged(nameof(CanLookupWord));
                OnPropertyChanged(nameof(DictionaryInputHint));
                if (!_isLookingUp)
                {
                    ClearDictionaryResult();
                }

                DismissStatus();
            }
        }
    }

    public string DictionaryInputHint
    {
        get
        {
            if (_dictionaryWord.Trim().Length == 0)
            {
                return DictionaryIdleHint;
            }

            return EnglishDictionaryService.IsEligibleWord(_dictionaryWord)
                ? DictionaryReadyHint
                : DictionaryNotEligibleHint;
        }
    }

    public bool IsLookingUp
    {
        get => _isLookingUp;
        private set
        {
            if (SetProperty(ref _isLookingUp, value))
            {
                OnPropertyChanged(nameof(CanLookupWord));
                OnPropertyChanged(nameof(CanEditDictionaryWord));
                OnPropertyChanged(nameof(CanCancelLookup));
                OnPropertyChanged(nameof(LookupButtonText));
                OnPropertyChanged(nameof(DictionaryProgressVisibility));
                OnPropertyChanged(nameof(DictionaryEmptyVisibility));
            }
        }
    }

    public bool CanEditDictionaryWord => !_isLookingUp;

    public bool CanLookupWord => !_isLookingUp && EnglishDictionaryService.IsEligibleWord(_dictionaryWord);

    public bool CanCancelLookup => _isLookingUp;

    public string LookupButtonText => _isLookingUp ? "查询中…" : "查询";

    public Visibility DictionaryProgressVisibility => _isLookingUp ? Visibility.Visible : Visibility.Collapsed;

    public bool HasDictionaryResult => _lastLookup is { Success: true };

    public Visibility DictionaryResultVisibility => HasDictionaryResult ? Visibility.Visible : Visibility.Collapsed;

    public Visibility DictionaryEmptyVisibility =>
        !HasDictionaryResult && !_isLookingUp ? Visibility.Visible : Visibility.Collapsed;

    public string DictionaryEmptyText => DictionaryEmptyHint;

    public string DictionaryResultWord
    {
        get => _dictionaryResultWord;
        private set => SetProperty(ref _dictionaryResultWord, value);
    }

    public string DictionaryPhoneticText
    {
        get => _dictionaryPhonetic;
        private set => SetProperty(ref _dictionaryPhonetic, value);
    }

    public bool CanAddDictionaryWordToVocabulary => HasDictionaryResult;

    /// <summary>
    /// 点击“查询”（或按 Enter）后查询当前单词。输入不合格时不发任何请求；取消时显示提示；
    /// 所有异常都在内部处理，不向页面抛出。
    /// </summary>
    public async Task LookupAsync()
    {
        if (_isLookingUp)
        {
            return;
        }

        var normalized = EnglishDictionaryService.NormalizeWord(_dictionaryWord);
        if (!EnglishDictionaryService.IsEligibleWord(normalized))
        {
            ReportHint("请输入 2–36 个英文字母组成的英文单词（可含词内连字符 - 或撇号 '）。");
            return;
        }

        ClearDictionaryResult();
        DismissStatus();

        var cancellation = new CancellationTokenSource();
        _lookupCancellation = cancellation;
        IsLookingUp = true;
        try
        {
            var result = await _dictionaryService.LookupAsync(normalized, cancellation.Token);
            if (!string.Equals(normalized, EnglishDictionaryService.NormalizeWord(_dictionaryWord), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ApplyDictionaryResult(result);
            if (result.Success)
            {
                ReportSuccess($"已查到“{result.Word}”。");
            }
            else
            {
                ReportError(result.ErrorMessage.Length > 0 ? result.ErrorMessage : "未找到该单词，请检查拼写后重试。");
            }
        }
        catch (OperationCanceledException)
        {
            ReportHint("已取消查询。");
        }
        catch (Exception exception)
        {
            ReportError($"查询词典时出现意外错误：{exception.Message}");
        }
        finally
        {
            IsLookingUp = false;
            _lookupCancellation = null;
            cancellation.Dispose();
        }
    }

    /// <summary>取消正在进行的词典查询；未在查询时无操作。</summary>
    public void CancelLookup()
    {
        var cancellation = _lookupCancellation;
        if (cancellation is null)
        {
            return;
        }

        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void ApplyDictionaryResult(DictionaryLookupResult result)
    {
        _lastLookup = result.Success ? result : null;
        _dictionaryMeanings.Clear();
        if (result.Success)
        {
            DictionaryResultWord = result.Word;
            DictionaryPhoneticText = result.PhoneticDisplay;
            foreach (var group in result.Meanings)
            {
                _dictionaryMeanings.Add(group);
            }
        }
        else
        {
            DictionaryResultWord = string.Empty;
            DictionaryPhoneticText = string.Empty;
        }

        OnPropertyChanged(nameof(HasDictionaryResult));
        OnPropertyChanged(nameof(DictionaryResultVisibility));
        OnPropertyChanged(nameof(DictionaryEmptyVisibility));
        OnPropertyChanged(nameof(CanAddDictionaryWordToVocabulary));
    }

    private void ClearDictionaryResult()
    {
        if (_lastLookup is null
            && _dictionaryMeanings.Count == 0
            && _dictionaryResultWord.Length == 0
            && _dictionaryPhonetic.Length == 0)
        {
            return;
        }

        _lastLookup = null;
        _dictionaryMeanings.Clear();
        _dictionaryResultWord = string.Empty;
        _dictionaryPhonetic = string.Empty;
        OnPropertyChanged(nameof(DictionaryResultWord));
        OnPropertyChanged(nameof(DictionaryPhoneticText));
        OnPropertyChanged(nameof(HasDictionaryResult));
        OnPropertyChanged(nameof(DictionaryResultVisibility));
        OnPropertyChanged(nameof(DictionaryEmptyVisibility));
        OnPropertyChanged(nameof(CanAddDictionaryWordToVocabulary));
    }

    // ---------- 状态条 ----------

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

    public TranslationLibraryStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    public void ReportHint(string message)
    {
        StatusKind = TranslationLibraryStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = TranslationLibraryStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = TranslationLibraryStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = TranslationLibraryStatusKind.None;
        StatusMessage = string.Empty;
    }

    // ---------- 内部刷新 ----------

    private void ReplaceHistory(IReadOnlyList<TranslationHistoryRecord> records)
    {
        _allHistory.Clear();
        _allHistory.AddRange(records);
        ApplyHistoryFilter();
    }

    private void ApplyHistoryFilter()
    {
        HistoryItems.Clear();
        foreach (var record in _allHistory)
        {
            if (TranslationHistoryStore.Matches(record, _historyQuery))
            {
                HistoryItems.Add(new TranslationHistoryItem(record));
            }
        }

        NotifyHistoryChanged();
    }

    private void NotifyHistoryChanged()
    {
        OnPropertyChanged(nameof(HasHistoryItems));
        OnPropertyChanged(nameof(HistoryListVisibility));
        OnPropertyChanged(nameof(HistoryEmptyVisibility));
        OnPropertyChanged(nameof(HistoryEmptyText));
        OnPropertyChanged(nameof(HistorySummaryText));
        OnPropertyChanged(nameof(CanExportHistory));
    }

    private async Task ReloadVocabularyCoreAsync()
    {
        var entries = await _vocabularyStore.LoadAsync();
        ReplaceVocabulary(entries);
    }

    private void ReplaceVocabulary(IReadOnlyList<VocabularyEntry> entries)
    {
        _allVocabulary.Clear();
        _allVocabulary.AddRange(entries);
        VocabularyItems.Clear();
        foreach (var entry in _allVocabulary)
        {
            VocabularyItems.Add(new VocabularyItem(entry));
        }

        OnPropertyChanged(nameof(HasVocabularyItems));
        OnPropertyChanged(nameof(VocabularyListVisibility));
        OnPropertyChanged(nameof(VocabularyEmptyVisibility));
        OnPropertyChanged(nameof(VocabularySummaryText));
        OnPropertyChanged(nameof(CanExportVocabulary));
    }
}
