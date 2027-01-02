using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Productivity;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;

namespace EliTool.ViewModels;

/// <summary>状态条提示类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum ClipboardStatusKind
{
    /// <summary>不显示提示。</summary>
    None,

    /// <summary>温和提示（没有可读取内容、历史为空等），不是错误。</summary>
    Hint,

    /// <summary>操作成功（读取、复制、删除、清空、保存编辑等）。</summary>
    Success,

    /// <summary>可以继续但需要注意（文件损坏、部分格式被跳过等）。</summary>
    Warning,

    /// <summary>读取/写入剪贴板失败、保存失败、超过上限等。</summary>
    Error
}

/// <summary>
/// 剪贴板工作台的交互状态：内存历史、搜索/类型筛选、选中与预览、置顶/编辑/删除/清空、
/// 多选文本合并与“保存到本地”开关。
/// 本类不读取也不写入系统剪贴板（页面只在用户点击按钮时调用 ClipboardReaderService / ClipboardWriterService）；
/// 不监听剪贴板变化、不注册热键、不联网、不写日志。历史默认只在本次页面实例的内存中；
/// 只有用户显式开启“保存到本地”后才会把文本类条目写入本机 JSON（图片永远不落盘）。
/// </summary>
public partial class ClipboardWorkbenchViewModel : ObservableRecipient
{
    /// <summary>详情预览里文本最多显示的字符数（复制/合并/编辑使用完整文本）。</summary>
    public const int MaxPreviewChars = 20_000;

    /// <summary>详情预览里 HTML 源码最多显示的字符数。</summary>
    public const int MaxHtmlPreviewChars = 4_000;

    /// <summary>页面内可编辑文本的最大字符数；更大的文本请复制后到其它编辑器修改。</summary>
    public const int MaxEditableChars = 200_000;

    private readonly ClipboardHistory _history = new(ClipboardLimits.MaxEntries, TimeProvider.System);
    private readonly ClipboardHistoryStore _store = new();
    private readonly SemaphoreSlim _persistGate = new(1, 1);
    private readonly ObservableCollection<ClipboardEntryItem> _visibleEntries = new();
    private readonly ObservableCollection<string> _previewFilePaths = new();
    private readonly List<string> _selectedIds = new();

    private string _searchQuery = string.Empty;
    private int _filterIndex;
    private bool _isPersistenceEnabled;
    private bool _isInitialized;
    private string _statusMessage = string.Empty;
    private ClipboardStatusKind _statusKind = ClipboardStatusKind.None;

    private ClipboardEntry? _selectedEntry;
    private bool _canMergeSelected;
    private int _previewGeneration;
    private string _previewHeaderText = string.Empty;
    private string _previewText = string.Empty;
    private Visibility _previewTextVisibility = Visibility.Collapsed;
    private string _previewHtmlText = string.Empty;
    private Visibility _previewHtmlVisibility = Visibility.Collapsed;
    private Visibility _previewFilesVisibility = Visibility.Collapsed;
    private BitmapImage? _previewImage;
    private Visibility _previewImageVisibility = Visibility.Collapsed;
    private string _previewNoteText = string.Empty;
    private Visibility _previewNoteVisibility = Visibility.Collapsed;
    private Visibility _previewContentVisibility = Visibility.Collapsed;
    private Visibility _previewEmptyVisibility = Visibility.Visible;

    // ---------- 静态文案 ----------

    public string PageTitle => "剪贴板工作台";

    public string PageSubtitle => "手动读取当前剪贴板，管理、搜索、合并并复制历史条目";

    public string SafetyTitle => "只在你点击时读取剪贴板";

    public string SafetyNote =>
        "本页不监听剪贴板变化、不轮询、不注册全局热键，也不会自动粘贴或向其它程序输入。只有点击“读取当前剪贴板”才会读取一次当前内容。剪贴板可能含密码等敏感信息：默认只保存在本次会话内存中，可随时一键清空；不写日志、不联网。";

    public string ReadHelpText =>
        "一次读取只生成一个条目，优先级：文件列表 → 图片 → HTML（同时保留纯文本后备）→ 纯文本。颜色格式暂不支持；相同内容不会自动去重。";

    public string StorageNote =>
        "历史默认只保存在本次会话内存中，离开本页后即丢弃。开启“保存到本地”后，文本、HTML、文件路径、置顶与编辑标记会写入本机 JSON；图片始终只在内存中。";

    public string PersistenceNote =>
        "默认关闭。开启后写入 %LOCALAPPDATA%\\ETool\\clipboard\\history.json（只含文本、HTML 与文件路径，不含图片）；关闭开关会立即删除该本地文件，内存中的条目仍保留到离开页面。";

    public string MergeHelpText =>
        "在列表里点击选择一条或多条条目（再次点击取消）。合并按列表从上到下的顺序拼接，只取文本与 HTML 的纯文本后备；空项、图片、文件条目不参与，也不会留下多余的分隔符。合并结果会复制到剪贴板并作为新的文本条目加入历史；超过 2 MiB 时整体失败、不截断。";

    public string PreviewEmptyText => "在列表中点击条目即可在这里预览；可多选后合并复制。";

    public string LimitsNote =>
        "上限：历史 200 条（超过时淘汰最旧的未置顶条目；置顶条目不参与自动淘汰，200 条全部置顶时新条目会被拒绝）；单条文本 / HTML 2 MiB；单条图片 16 MiB（图片只存内存、不落盘，未设图片总量上限）；文件列表最多 200 个路径；合并结果 2 MiB；单条文本超过 200,000 字符时暂不支持在页面内编辑。";

    // ---------- 搜索 / 筛选 / 列表 ----------

    /// <summary>当前筛选后显示的条目（置顶优先，其次从新到旧）。</summary>
    public ObservableCollection<ClipboardEntryItem> VisibleEntries => _visibleEntries;

    /// <summary>搜索关键词（TwoWay 绑定）；变化时立即刷新列表。匹配 Text / Html / 文件路径，不区分大小写。</summary>
    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _searchQuery, text))
            {
                RefreshVisible();
            }
        }
    }

    /// <summary>类型筛选下标：0 全部、1 文本、2 HTML、3 图片、4 文件。</summary>
    public int FilterIndex
    {
        get => _filterIndex;
        set
        {
            var index = Math.Clamp(value, 0, 4);
            if (SetProperty(ref _filterIndex, index))
            {
                RefreshVisible();
            }
        }
    }

    /// <summary>历史总数（不受筛选影响）。</summary>
    public int HistoryCount => _history.Count;

    /// <summary>当前显示的条目数。</summary>
    public int VisibleCount => _visibleEntries.Count;

    /// <summary>汇总：历史条数、置顶条数与当前显示条数。</summary>
    public string SummaryText
    {
        get
        {
            var text = string.Create(
                CultureInfo.InvariantCulture,
                $"历史 {_history.Count} 条（置顶 {_history.PinnedCount} 条）");
            if (_visibleEntries.Count != _history.Count)
            {
                text += $" · 当前显示 {_visibleEntries.Count} 条";
            }

            return text;
        }
    }

    public string EmptyText => _history.Count == 0
        ? "还没有历史条目。点击“读取当前剪贴板”把当前内容加入历史；只读取这一次，不会持续监听。"
        : "没有符合搜索或类型筛选条件的条目。";

    public Visibility EmptyVisibility => _visibleEntries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ListVisibility => _visibleEntries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

    // ---------- 选中 / 操作按钮 ----------

    /// <summary>当前预览的条目：选中一条时就是它；多选时为列表中最靠前的一条。</summary>
    public ClipboardEntry? SelectedEntry => _selectedEntry;

    /// <summary>已选条目数。</summary>
    public int SelectedCount => _selectedIds.Count;

    public bool HasSelection => _selectedIds.Count > 0;

    public bool HasSingleSelection => _selectedIds.Count == 1 && _selectedEntry is not null;

    public bool CanCopySelected => HasSingleSelection;

    public bool CanPinSelected => HasSingleSelection;

    public bool CanDeleteSelected => HasSelection;

    public bool CanEditSelected => HasSingleSelection
        && _selectedEntry is not null
        && IsEditableKind(_selectedEntry.Kind)
        && _selectedEntry.Text.Length <= MaxEditableChars;

    public bool CanMergeSelected => _canMergeSelected;

    public string PinButtonText => _selectedEntry?.IsPinned == true ? "取消置顶" : "置顶";

    public string DeleteButtonText => SelectedCount > 1 ? $"删除所选（{SelectedCount} 条）" : "删除";

    public string MergeButtonText => SelectedCount > 0 ? $"合并并复制所选（{SelectedCount} 条）" : "合并并复制所选";

    public string SelectionSummaryText
    {
        get
        {
            if (_selectedIds.Count == 0)
            {
                return "未选中条目：在列表中点击可单选，继续点击其它条目可多选。";
            }

            if (_selectedIds.Count == 1)
            {
                var entry = _selectedEntry;
                var kind = entry is null ? string.Empty : ClipboardEntryDisplay.GetKindLabel(entry.Kind);
                var suffix = entry is not null
                    && (entry.Kind == ClipboardEntryKind.Text || entry.Kind == ClipboardEntryKind.Html)
                    && entry.Text.Length > MaxEditableChars
                    ? "（文本超过 200,000 字符，暂不支持在页面内编辑）"
                    : string.Empty;
                return $"已选 1 条（{kind}）：可用下方按钮复制、置顶、编辑或删除。{suffix}";
            }

            return $"已选 {_selectedIds.Count} 条：按列表从上到下的顺序合并文本；图片、文件与空文本不参与合并。";
        }
    }

    // ---------- 预览 ----------

    public string PreviewHeaderText => _previewHeaderText;

    public string PreviewText => _previewText;

    public Visibility PreviewTextVisibility => _previewTextVisibility;

    public string PreviewHtmlText => _previewHtmlText;

    public Visibility PreviewHtmlVisibility => _previewHtmlVisibility;

    /// <summary>文件条目的路径列表（预览用）。</summary>
    public ObservableCollection<string> PreviewFilePaths => _previewFilePaths;

    public Visibility PreviewFilesVisibility => _previewFilesVisibility;

    /// <summary>图片条目的预览位图（仅 UI 线程创建）。</summary>
    public BitmapImage? PreviewImage => _previewImage;

    public Visibility PreviewImageVisibility => _previewImageVisibility;

    public string PreviewNoteText => _previewNoteText;

    public Visibility PreviewNoteVisibility => _previewNoteVisibility;

    public Visibility PreviewContentVisibility => _previewContentVisibility;

    public Visibility PreviewEmptyVisibility => _previewEmptyVisibility;

    // ---------- 持久化 ----------

    /// <summary>是否开启“保存到本地”。默认 false；只有本地历史文件存在（用户之前开启过）时才在初始化后变为 true。</summary>
    public bool IsPersistenceEnabled => _isPersistenceEnabled;

    /// <summary>本地历史文件的绝对路径（仅用于提示）。</summary>
    public string StorePathText => _store.FilePath;

    // ---------- 状态条 ----------

    public string StatusMessage => _statusMessage;

    public ClipboardStatusKind StatusKind => _statusKind;

    public bool HasStatus => _statusKind != ClipboardStatusKind.None && _statusMessage.Length > 0;

    // ---------- 生命周期 ----------

    /// <summary>
    /// 页面首次加载时调用一次：如果本地历史文件存在（说明用户之前显式开启过“保存到本地”），
    /// 就打开开关并把文本类条目载入内存。文件不存在时保持默认关闭与空历史。不抛异常。
    /// </summary>
    public async Task InitializeAsync()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;
        try
        {
            if (!_store.Exists)
            {
                return;
            }

            var result = await _store.LoadAsync();
            if (!result.FileExists)
            {
                return;
            }

            _isPersistenceEnabled = true;
            OnPropertyChanged(nameof(IsPersistenceEnabled));

            if (result.ErrorMessage is not null && !result.WasCorrupt)
            {
                ReportWarning($"读取本地历史失败：{result.ErrorMessage}");
                return;
            }

            _history.Load(result.Entries);
            RefreshVisible();

            if (result.WasCorrupt)
            {
                ReportWarning("本地历史文件已损坏或格式不正确，损坏内容已忽略；下次保存时会用当前历史覆盖该文件。");
            }
            else if (_history.Count > 0)
            {
                var skipped = result.SkippedCount > 0 ? $"（跳过 {result.SkippedCount} 条无效或图片条目）" : string.Empty;
                ReportHint($"已从本地文件载入 {_history.Count} 条历史{skipped}；只包含文本、HTML 与文件路径，图片不落盘。");
            }
            else
            {
                ReportHint("已开启“保存到本地”，但本地历史文件当前为空。");
            }
        }
        catch (Exception exception)
        {
            ReportWarning($"读取本地历史失败：{exception.Message}");
        }
    }

    // ---------- 读取后加入历史 ----------

    /// <summary>把一次手动读取得到的条目加入历史（自动选中并持久化到已开启的本地文件）。不抛异常。</summary>
    public async Task AddReadEntryAsync(ClipboardEntry? entry)
    {
        try
        {
            if (entry is null)
            {
                ReportHint("当前剪贴板没有可加入历史的内容。");
                return;
            }

            var validation = ClipboardHistory.Validate(entry);
            if (validation is not null)
            {
                ReportError($"未能加入历史：{validation}");
                return;
            }

            var stored = _history.Add(entry);
            if (stored is null)
            {
                ReportError($"未能加入历史：{_history.MaxEntries} 条历史全部已置顶，请先取消部分置顶或删除条目。");
                return;
            }

            _selectedIds.Clear();
            _selectedIds.Add(stored.Id);
            RefreshVisible();

            var label = ClipboardEntryDisplay.GetKindLabel(stored.Kind);
            var size = ClipboardEntryDisplay.GetSizeText(stored);
            if (IsSelected(stored.Id))
            {
                ReportSuccess($"已读取当前剪贴板并加入历史：{label} · {size}。只读取这一次，未开启监听。");
            }
            else
            {
                ReportWarning($"已读取当前剪贴板并加入历史（{label} · {size}），但当前搜索/筛选条件下不显示它。");
            }

            await PersistIfEnabledAsync();
        }
        catch (Exception exception)
        {
            ReportError($"加入历史失败：{exception.Message}");
        }
    }

    // ---------- 选中 ----------

    /// <summary>是否已选中指定 Id（页面恢复 ListView 选中状态时使用）。</summary>
    public bool IsSelected(string? id) => !string.IsNullOrEmpty(id) && _selectedIds.Contains(id);

    /// <summary>由页面在 ListView.SelectionChanged 或恢复选中时调用；传入顺序即列表展示顺序。</summary>
    public async Task UpdateSelectionAsync(IReadOnlyList<ClipboardEntry>? entries)
    {
        _selectedIds.Clear();
        if (entries is not null)
        {
            foreach (var entry in entries)
            {
                if (entry is not null && !_selectedIds.Contains(entry.Id))
                {
                    _selectedIds.Add(entry.Id);
                }
            }
        }

        SyncSelectionState();
        var generation = _previewGeneration;
        await LoadPreviewImageAsync(_selectedEntry, generation);
    }

    // ---------- 条目操作 ----------

    /// <summary>切换唯一选中条目的置顶状态。不抛异常。</summary>
    public async Task TogglePinSelectedAsync()
    {
        try
        {
            if (_selectedIds.Count != 1 || _selectedEntry is null)
            {
                ReportHint("请只选中一条条目再置顶。");
                return;
            }

            var entry = _history.Find(_selectedEntry.Id);
            if (entry is null)
            {
                ReportError("找不到选中的条目。");
                return;
            }

            var target = !entry.IsPinned;
            _history.SetPinned(entry.Id, target);
            RefreshVisible();
            ReportSuccess(target ? "已置顶该条目；置顶条目不会被数量上限自动淘汰。" : "已取消置顶该条目。");
            await PersistIfEnabledAsync();
        }
        catch (Exception exception)
        {
            ReportError($"置顶操作失败：{exception.Message}");
        }
    }

    /// <summary>删除全部选中的条目（不会修改系统剪贴板）。不抛异常。</summary>
    public async Task DeleteSelectedAsync()
    {
        try
        {
            if (_selectedIds.Count == 0)
            {
                ReportHint("请先选中要删除的条目。");
                return;
            }

            var ids = _selectedIds.ToList();
            var removed = 0;
            foreach (var id in ids)
            {
                if (_history.Delete(id))
                {
                    removed++;
                }
            }

            _selectedIds.Clear();
            RefreshVisible();
            if (removed > 0)
            {
                ReportSuccess($"已从历史中删除 {removed} 条（不会修改系统剪贴板）。");
            }
            else
            {
                ReportHint("没有可删除的条目。");
            }

            await PersistIfEnabledAsync();
        }
        catch (Exception exception)
        {
            ReportError($"删除失败：{exception.Message}");
        }
    }

    /// <summary>一键清空全部历史（只清空本页历史，不修改系统剪贴板）。不抛异常。</summary>
    public async Task ClearAllAsync()
    {
        try
        {
            var count = _history.Count;
            if (count == 0)
            {
                ReportHint("历史已经是空的。");
                return;
            }

            _history.Clear();
            _selectedIds.Clear();
            RefreshVisible();
            var saved = _isPersistenceEnabled ? "本地历史文件也已清空。" : string.Empty;
            ReportSuccess($"已清空 {count} 条历史（只清空本页历史，不会修改系统剪贴板）。{saved}");
            await PersistIfEnabledAsync();
        }
        catch (Exception exception)
        {
            ReportError($"清空失败：{exception.Message}");
        }
    }

    /// <summary>保存对唯一选中条目的文本编辑（仅 Text / Html；Html 改的是纯文本后备）。不抛异常。</summary>
    public async Task<bool> EditSelectedTextAsync(string? text)
    {
        try
        {
            if (_selectedIds.Count != 1 || _selectedEntry is null)
            {
                ReportHint("请只选中一条条目再编辑。");
                return false;
            }

            var entry = _history.Find(_selectedEntry.Id);
            if (entry is null)
            {
                ReportError("找不到选中的条目。");
                return false;
            }

            if (!IsEditableKind(entry.Kind))
            {
                ReportHint("只有文本与 HTML 条目可以编辑文本；图片与文件条目不可编辑。");
                return false;
            }

            if (text is null || string.IsNullOrWhiteSpace(text))
            {
                ReportHint("文本不能为空，未保存编辑。");
                return false;
            }

            if (ClipboardLimits.Utf8ByteCount(text) > ClipboardLimits.MaxTextBytes)
            {
                ReportError("文本超过 2 MiB 上限，未保存编辑。");
                return false;
            }

            if (!_history.UpdateText(entry.Id, text))
            {
                ReportError("保存编辑失败。");
                return false;
            }

            RefreshVisible();
            ReportSuccess(entry.Kind == ClipboardEntryKind.Html
                ? "已保存编辑后的纯文本后备（HTML 源码保持不变；未修改系统剪贴板）。"
                : "已保存编辑后的文本（未修改系统剪贴板）。");
            await PersistIfEnabledAsync();
            return true;
        }
        catch (Exception exception)
        {
            ReportError($"保存编辑失败：{exception.Message}");
            return false;
        }
    }

    // ---------- 合并 ----------

    /// <summary>按列表从上到下的顺序，把当前选中的文本类条目合并为一段文本（不写剪贴板）。</summary>
    public ClipboardMergeResult BuildMergeResult(string? separator)
    {
        var entries = new List<ClipboardEntry>();
        foreach (var item in _visibleEntries)
        {
            if (_selectedIds.Contains(item.Id))
            {
                entries.Add(item.Entry);
            }
        }

        return ClipboardMergeService.MergeEntries(entries, separator);
    }

    /// <summary>合并文本已复制到剪贴板后调用：把合并结果作为新文本条目加入历史并持久化。不抛异常。</summary>
    public async Task CommitMergedTextAsync(ClipboardMergeResult? result)
    {
        try
        {
            if (result is null || !result.Succeeded || result.Text.Length == 0)
            {
                return;
            }

            var stored = _history.Add(ClipboardEntry.CreateText(result.Text));
            var message = $"已按列表顺序合并 {result.IncludedCount} 条文本并复制到剪贴板（跳过 {result.SkippedCount} 条空项/非文本项）。";
            _selectedIds.Clear();
            if (stored is null)
            {
                RefreshVisible();
                ReportWarning(message + " 但合并结果未能加入历史（超过上限，或历史已满且全部置顶）；剪贴板中的合并文本不受影响。");
            }
            else
            {
                _selectedIds.Add(stored.Id);
                RefreshVisible();
                ReportSuccess(message + "合并结果已作为新条目加入历史。");
            }

            await PersistIfEnabledAsync();
        }
        catch (Exception exception)
        {
            ReportError($"记录合并结果失败：{exception.Message}");
        }
    }

    // ---------- 保存到本地开关 ----------

    /// <summary>开启时把当前文本类历史写入本地 JSON；关闭时删除本地历史文件（内存条目保留）。不抛异常。</summary>
    public async Task SetPersistenceAsync(bool enabled)
    {
        if (enabled == _isPersistenceEnabled)
        {
            return;
        }

        if (enabled)
        {
            try
            {
                await SaveHistoryAsync();
                _isPersistenceEnabled = true;
                OnPropertyChanged(nameof(IsPersistenceEnabled));
                ReportSuccess($"已开启“保存到本地”：文本、HTML 与文件路径会写入 {_store.FilePath}；图片仍只保存在内存中。");
            }
            catch (Exception exception)
            {
                ReportError($"无法开启“保存到本地”：{exception.Message}");
            }

            return;
        }

        _isPersistenceEnabled = false;
        OnPropertyChanged(nameof(IsPersistenceEnabled));
        try
        {
            await _store.DeleteAsync();
            ReportHint("已关闭“保存到本地”，并删除本地历史文件；当前会话内存中的条目仍保留，离开页面后消失。");
        }
        catch (Exception exception)
        {
            ReportWarning($"已关闭“保存到本地”，但删除本地历史文件失败：{exception.Message}。可稍后手动删除该文件。");
        }
    }

    // ---------- 状态 ----------

    public void ReportHint(string message) => SetStatus(ClipboardStatusKind.Hint, message);

    public void ReportSuccess(string message) => SetStatus(ClipboardStatusKind.Success, message);

    public void ReportWarning(string message) => SetStatus(ClipboardStatusKind.Warning, message);

    public void ReportError(string message) => SetStatus(ClipboardStatusKind.Error, message);

    public void DismissStatus() => SetStatus(ClipboardStatusKind.None, string.Empty);

    // ---------- 内部 ----------

    private static bool IsEditableKind(ClipboardEntryKind kind) =>
        kind == ClipboardEntryKind.Text || kind == ClipboardEntryKind.Html;

    private void SetStatus(ClipboardStatusKind kind, string message)
    {
        _statusKind = kind;
        _statusMessage = message ?? string.Empty;
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(StatusKind));
        OnPropertyChanged(nameof(HasStatus));
    }

    private void RefreshVisible()
    {
        var filter = _filterIndex switch
        {
            1 => ClipboardKindFilter.Text,
            2 => ClipboardKindFilter.Html,
            3 => ClipboardKindFilter.Image,
            4 => ClipboardKindFilter.Files,
            _ => ClipboardKindFilter.All
        };

        var matches = _history.Search(_searchQuery, filter);
        _visibleEntries.Clear();
        foreach (var entry in matches)
        {
            _visibleEntries.Add(new ClipboardEntryItem(entry));
        }

        SyncSelectionState();
        OnPropertyChanged(nameof(HistoryCount));
        OnPropertyChanged(nameof(VisibleCount));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(EmptyVisibility));
        OnPropertyChanged(nameof(ListVisibility));
    }

    private void SyncSelectionState()
    {
        var visible = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in _visibleEntries)
        {
            visible.Add(item.Id);
        }

        _selectedIds.RemoveAll(id => !visible.Contains(id));

        var selected = new List<ClipboardEntry>();
        foreach (var item in _visibleEntries)
        {
            if (_selectedIds.Contains(item.Id))
            {
                selected.Add(item.Entry);
            }
        }

        _selectedIds.Clear();
        foreach (var entry in selected)
        {
            _selectedIds.Add(entry.Id);
        }

        _selectedEntry = selected.Count > 0 ? selected[0] : null;
        _canMergeSelected = false;
        foreach (var entry in selected)
        {
            if ((entry.Kind == ClipboardEntryKind.Text || entry.Kind == ClipboardEntryKind.Html)
                && !string.IsNullOrWhiteSpace(entry.Text))
            {
                _canMergeSelected = true;
                break;
            }
        }

        UpdatePreviewProperties(_selectedEntry);
        NotifySelectionChanged();
    }

    private void UpdatePreviewProperties(ClipboardEntry? entry)
    {
        _previewGeneration++;
        _previewFilePaths.Clear();
        _previewImage = null;
        _previewImageVisibility = Visibility.Collapsed;
        _previewText = string.Empty;
        _previewTextVisibility = Visibility.Collapsed;
        _previewHtmlText = string.Empty;
        _previewHtmlVisibility = Visibility.Collapsed;
        _previewFilesVisibility = Visibility.Collapsed;
        _previewNoteText = string.Empty;
        _previewNoteVisibility = Visibility.Collapsed;

        if (entry is null)
        {
            _previewHeaderText = string.Empty;
            _previewContentVisibility = Visibility.Collapsed;
            _previewEmptyVisibility = Visibility.Visible;
            return;
        }

        _previewContentVisibility = Visibility.Visible;
        _previewEmptyVisibility = Visibility.Collapsed;

        var header = $"{ClipboardEntryDisplay.GetKindLabel(entry.Kind)} · {ClipboardEntryDisplay.GetSizeText(entry)} · {ClipboardEntryDisplay.FormatCreatedAt(entry.CreatedAt)}";
        if (entry.IsPinned)
        {
            header += " · 置顶";
        }

        if (entry.IsEdited)
        {
            header += " · 已编辑";
        }

        _previewHeaderText = header;
        var notes = new List<string>();

        switch (entry.Kind)
        {
            case ClipboardEntryKind.Text:
            case ClipboardEntryKind.Html:
                var text = entry.Text ?? string.Empty;
                if (text.Length == 0)
                {
                    _previewText = "（该 HTML 条目没有纯文本后备，可查看下方 HTML 源码。）";
                    _previewTextVisibility = Visibility.Visible;
                }
                else if (text.Length > MaxPreviewChars)
                {
                    _previewText = text[..MaxPreviewChars];
                    _previewTextVisibility = Visibility.Visible;
                    notes.Add($"预览只显示前 {MaxPreviewChars.ToString("N0", CultureInfo.InvariantCulture)} 个字符（共 {text.Length.ToString("N0", CultureInfo.InvariantCulture)} 个）；复制、合并与编辑使用完整文本。");
                }
                else
                {
                    _previewText = text;
                    _previewTextVisibility = Visibility.Visible;
                }

                if (entry.Kind == ClipboardEntryKind.Html)
                {
                    var html = entry.Html ?? string.Empty;
                    _previewHtmlText = html.Length > MaxHtmlPreviewChars
                        ? html[..MaxHtmlPreviewChars] + "…"
                        : html;
                    _previewHtmlVisibility = Visibility.Visible;
                    notes.Add($"HTML 源码 {html.Length.ToString("N0", CultureInfo.InvariantCulture)} 个字符（这里只显示前 {MaxHtmlPreviewChars.ToString("N0", CultureInfo.InvariantCulture)} 个）；复制时同时写入 HTML 与纯文本格式。");
                }

                break;
            case ClipboardEntryKind.Image:
                if (entry.ImageWidth > 0 && entry.ImageHeight > 0)
                {
                    notes.Add($"图片尺寸 {entry.ImageWidth} × {entry.ImageHeight} 像素；数据 {ClipboardEntryDisplay.GetSizeText(entry)}。");
                }

                break;
            case ClipboardEntryKind.Files:
                foreach (var path in entry.FilePaths)
                {
                    _previewFilePaths.Add(path);
                }

                _previewFilesVisibility = Visibility.Visible;
                notes.Add($"共 {entry.FilePaths.Count} 个路径。复制时写入的是路径文本（每行一个路径），不会重新写回文件对象。");
                break;
        }

        _previewNoteText = string.Join(" ", notes);
        _previewNoteVisibility = _previewNoteText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task LoadPreviewImageAsync(ClipboardEntry? entry, int generation)
    {
        if (entry is null || entry.Kind != ClipboardEntryKind.Image || entry.ImageBytes is null || entry.ImageBytes.Length == 0)
        {
            return;
        }

        try
        {
            var bitmap = new BitmapImage { DecodePixelWidth = 960 };
            using (var stream = new MemoryStream(entry.ImageBytes, writable: false).AsRandomAccessStream())
            {
                await bitmap.SetSourceAsync(stream);
            }

            if (generation != _previewGeneration)
            {
                return;
            }

            _previewImage = bitmap;
            _previewImageVisibility = Visibility.Visible;
            OnPropertyChanged(nameof(PreviewImage));
            OnPropertyChanged(nameof(PreviewImageVisibility));
        }
        catch (Exception exception)
        {
            if (generation != _previewGeneration)
            {
                return;
            }

            _previewImage = null;
            _previewImageVisibility = Visibility.Collapsed;
            _previewNoteText = $"无法预览图片：{exception.Message}";
            _previewNoteVisibility = Visibility.Visible;
            OnPropertyChanged(nameof(PreviewImage));
            OnPropertyChanged(nameof(PreviewImageVisibility));
            OnPropertyChanged(nameof(PreviewNoteText));
            OnPropertyChanged(nameof(PreviewNoteVisibility));
        }
    }

    private void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedEntry));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasSingleSelection));
        OnPropertyChanged(nameof(CanCopySelected));
        OnPropertyChanged(nameof(CanPinSelected));
        OnPropertyChanged(nameof(CanDeleteSelected));
        OnPropertyChanged(nameof(CanEditSelected));
        OnPropertyChanged(nameof(CanMergeSelected));
        OnPropertyChanged(nameof(PinButtonText));
        OnPropertyChanged(nameof(DeleteButtonText));
        OnPropertyChanged(nameof(MergeButtonText));
        OnPropertyChanged(nameof(SelectionSummaryText));
        OnPropertyChanged(nameof(PreviewHeaderText));
        OnPropertyChanged(nameof(PreviewText));
        OnPropertyChanged(nameof(PreviewTextVisibility));
        OnPropertyChanged(nameof(PreviewHtmlText));
        OnPropertyChanged(nameof(PreviewHtmlVisibility));
        OnPropertyChanged(nameof(PreviewFilesVisibility));
        OnPropertyChanged(nameof(PreviewImage));
        OnPropertyChanged(nameof(PreviewImageVisibility));
        OnPropertyChanged(nameof(PreviewNoteText));
        OnPropertyChanged(nameof(PreviewNoteVisibility));
        OnPropertyChanged(nameof(PreviewContentVisibility));
        OnPropertyChanged(nameof(PreviewEmptyVisibility));
    }

    private async Task PersistIfEnabledAsync()
    {
        if (!_isPersistenceEnabled)
        {
            return;
        }

        try
        {
            await SaveHistoryAsync();
        }
        catch (Exception exception)
        {
            ReportError($"保存本地历史失败：{exception.Message}");
        }
    }

    private async Task SaveHistoryAsync()
    {
        var snapshot = _history.Entries.ToList();
        await _persistGate.WaitAsync();
        try
        {
            await _store.SaveAsync(snapshot);
        }
        finally
        {
            _persistGate.Release();
        }
    }
}
