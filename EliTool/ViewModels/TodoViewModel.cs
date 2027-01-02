#nullable enable

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Productivity;
using Microsoft.UI.Xaml;

namespace EliTool.ViewModels;

public enum TodoStatusKind { None, Hint, Success, Error }

public sealed class TodoSidebarItem
{
    public string Title { get; init; } = string.Empty;
    public string CountText { get; init; } = string.Empty;
    public bool IsSmart { get; init; }
    public TodoSmartView SmartView { get; init; }
    public Guid? ListId { get; init; }
}

public sealed class TodoTaskItem
{
    public TodoTask Source { get; }
    public TodoTaskItem(TodoTask source, string dueText, string metaText)
    { Source = source; DueText = dueText; MetaText = metaText; }
    public Guid Id => Source.Id;
    public string Title => Source.Title;
    public string DueText { get; }
    public string MetaText { get; }
    public bool IsCompleted => Source.IsCompleted;
    public bool IsImportant => Source.IsImportant;
    public string StarGlyph => Source.IsImportant ? "★" : "☆";
}

public sealed class TodoStepItem
{
    public TodoStep Source { get; }
    public TodoStepItem(TodoStep source) { Source = source; }
    public Guid Id => Source.Id;
    public string Title => Source.Title;
    public bool IsCompleted => Source.IsCompleted;
}

public partial class TodoViewModel : ObservableRecipient
{
    private readonly TodoStore _store = new();
    private readonly TimeProvider _timeProvider = TimeProvider.System;
    private TodoQuickAddResult _quickResult = new();
    private TodoSidebarItem? _selectedSidebar;
    private TodoTaskItem? _selectedTaskItem;
    private TodoSmartView _currentSmart = TodoSmartView.Today;
    private Guid? _currentListId;
    private bool _suppressSidebarChange;
    private bool _initialized;
    private string _newListName = string.Empty;
    private string _quickAddText = string.Empty;
    private string _quickPreviewTitle = string.Empty;
    private string _quickPreviewDetail = string.Empty;
    private string _quickPreviewWarning = string.Empty;
    private bool _hasQuickPreview;
    private bool _canAddQuick;
    private string _quickAddTargetText = string.Empty;
    private string _currentViewTitle = "今日";
    private string _taskCountText = string.Empty;
    private string _emptyText = string.Empty;
    private string _statusMessage = string.Empty;
    private TodoStatusKind _statusKind = TodoStatusKind.None;
    private bool _hasSelectedTask;
    private string _selectedTitle = string.Empty;
    private string _selectedNotes = string.Empty;
    private string _selectedDueText = string.Empty;
    private string _selectedTagsText = string.Empty;
    private bool _selectedImportant;
    private string _newStepText = string.Empty;
    private string _selectedStepsSummary = string.Empty;
    private string _selectedMetaText = string.Empty;
    private bool _canDeleteCurrentList;
    private Visibility _quickPreviewVisibility = Visibility.Collapsed;
    private Visibility _selectedTaskVisibility = Visibility.Collapsed;
    private Visibility _emptyDetailsVisibility = Visibility.Visible;

    public TodoViewModel()
    {
        SidebarItems = new ObservableCollection<TodoSidebarItem>();
        Tasks = new ObservableCollection<TodoTaskItem>();
        SelectedSteps = new ObservableCollection<TodoStepItem>();
    }

    public string PageTitle => "待办清单";
    public string PageSubtitle => "本地清单与任务，到期只在页面内提示；不弹系统提醒，不驻留后台。";
    public ObservableCollection<TodoSidebarItem> SidebarItems { get; }
    public ObservableCollection<TodoTaskItem> Tasks { get; }
    public ObservableCollection<TodoStepItem> SelectedSteps { get; }

    public TodoSidebarItem? SelectedSidebarItem
    {
        get => _selectedSidebar;
        set
        {
            if (SetProperty(ref _selectedSidebar, value) && !_suppressSidebarChange) ApplySidebarSelection(value);
        }
    }

    public TodoTaskItem? SelectedTaskItem
    {
        get => _selectedTaskItem;
        set
        {
            if (SetProperty(ref _selectedTaskItem, value)) LoadSelectedTask(value);
        }
    }

    public string NewListName { get => _newListName; set => SetProperty(ref _newListName, value); }
    public string QuickAddText { get => _quickAddText; set { if (SetProperty(ref _quickAddText, value)) UpdateQuickPreview(); } }
    public string QuickPreviewTitle { get => _quickPreviewTitle; private set => SetProperty(ref _quickPreviewTitle, value); }
    public string QuickPreviewDetail { get => _quickPreviewDetail; private set => SetProperty(ref _quickPreviewDetail, value); }
    public string QuickPreviewWarning { get => _quickPreviewWarning; private set => SetProperty(ref _quickPreviewWarning, value); }
    public bool HasQuickPreview { get => _hasQuickPreview; private set => SetProperty(ref _hasQuickPreview, value); }
    public bool CanAddQuick { get => _canAddQuick; private set => SetProperty(ref _canAddQuick, value); }
    public string QuickAddTargetText { get => _quickAddTargetText; private set => SetProperty(ref _quickAddTargetText, value); }
    public Visibility QuickPreviewVisibility { get => _quickPreviewVisibility; private set => SetProperty(ref _quickPreviewVisibility, value); }
    public string CurrentViewTitle { get => _currentViewTitle; private set => SetProperty(ref _currentViewTitle, value); }
    public string TaskCountText { get => _taskCountText; private set => SetProperty(ref _taskCountText, value); }
    public string EmptyText { get => _emptyText; private set => SetProperty(ref _emptyText, value); }
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }
    public TodoStatusKind StatusKind { get => _statusKind; private set => SetProperty(ref _statusKind, value); }
    public bool HasStatus => StatusKind != TodoStatusKind.None && !string.IsNullOrWhiteSpace(StatusMessage);
    public bool HasSelectedTask { get => _hasSelectedTask; private set { if (SetProperty(ref _hasSelectedTask, value)) { OnPropertyChanged(nameof(SelectedTaskVisibility)); OnPropertyChanged(nameof(EmptyDetailsVisibility)); } } }
    public string SelectedTitle { get => _selectedTitle; set => SetProperty(ref _selectedTitle, value); }
    public string SelectedNotes { get => _selectedNotes; set => SetProperty(ref _selectedNotes, value); }
    public string SelectedDueText { get => _selectedDueText; set => SetProperty(ref _selectedDueText, value); }
    public string SelectedTagsText { get => _selectedTagsText; set => SetProperty(ref _selectedTagsText, value); }
    public bool SelectedImportant { get => _selectedImportant; set => SetProperty(ref _selectedImportant, value); }
    public string NewStepText { get => _newStepText; set => SetProperty(ref _newStepText, value); }
    public string SelectedStepsSummary { get => _selectedStepsSummary; private set => SetProperty(ref _selectedStepsSummary, value); }
    public string SelectedMetaText { get => _selectedMetaText; private set => SetProperty(ref _selectedMetaText, value); }
    public bool CanDeleteCurrentList { get => _canDeleteCurrentList; private set => SetProperty(ref _canDeleteCurrentList, value); }
    public Visibility SelectedTaskVisibility { get => HasSelectedTask ? Visibility.Visible : Visibility.Collapsed; }
    public Visibility EmptyDetailsVisibility { get => HasSelectedTask ? Visibility.Collapsed : Visibility.Visible; }

    public async Task InitializeAsync()
    {
        try
        {
            await _store.LoadAsync();
            _initialized = true;
            if (_currentListId.HasValue && _store.FindList(_currentListId.Value) is null) { _currentListId = null; _currentSmart = TodoSmartView.Today; }
            RefreshSidebar();
            RefreshTasks();
            if (!string.IsNullOrWhiteSpace(_store.LoadWarning)) ReportHint(_store.LoadWarning);
        }
        catch (Exception ex) { ReportError("读取待办失败：" + ex.Message); }
    }

    private DateTimeOffset Now => _timeProvider.GetLocalNow();

    private void ApplySidebarSelection(TodoSidebarItem? item)
    {
        if (item is null) return;
        if (item.IsSmart) { _currentSmart = item.SmartView; _currentListId = null; }
        else { _currentListId = item.ListId; }
        RefreshTasks();
    }

    private void RefreshSidebar()
    {
        var now = Now;
        var tasks = _store.Database.Tasks;
        var selected = SelectedSidebarItem;
        _suppressSidebarChange = true;
        try
        {
            SidebarItems.Clear();
            SidebarItems.Add(new TodoSidebarItem { Title = "今日", CountText = TodoQuery.Count(tasks, TodoSmartView.Today, now).ToString(CultureInfo.InvariantCulture), IsSmart = true, SmartView = TodoSmartView.Today });
            SidebarItems.Add(new TodoSidebarItem { Title = "重要", CountText = TodoQuery.Count(tasks, TodoSmartView.Important, now).ToString(CultureInfo.InvariantCulture), IsSmart = true, SmartView = TodoSmartView.Important });
            SidebarItems.Add(new TodoSidebarItem { Title = "已完成", CountText = TodoQuery.Count(tasks, TodoSmartView.Completed, now).ToString(CultureInfo.InvariantCulture), IsSmart = true, SmartView = TodoSmartView.Completed });
            SidebarItems.Add(new TodoSidebarItem { Title = "全部", CountText = TodoQuery.Count(tasks, TodoSmartView.All, now).ToString(CultureInfo.InvariantCulture), IsSmart = true, SmartView = TodoSmartView.All });
            foreach (var list in _store.Database.Lists.OrderBy(l => l.SortOrder).ThenBy(l => l.CreatedAt))
                SidebarItems.Add(new TodoSidebarItem { Title = list.Name, CountText = tasks.Count(t => t.ListId == list.Id).ToString(CultureInfo.InvariantCulture), ListId = list.Id });
            SelectedSidebarItem = _currentListId.HasValue ? SidebarItems.FirstOrDefault(s => s.ListId == _currentListId) : SidebarItems.FirstOrDefault(s => s.IsSmart && s.SmartView == _currentSmart);
        }
        finally { _suppressSidebarChange = false; }
        var chosen = SelectedSidebarItem;
        if (chosen is not null) ApplySidebarSelection(chosen);
    }

    private TodoList? GetTargetList()
    {
        if (_currentListId.HasValue) return _store.FindList(_currentListId.Value);
        return _store.Database.Lists.OrderBy(l => l.SortOrder).FirstOrDefault();
    }

    private void RefreshTasks()
    {
        var now = Now;
        var keepId = _selectedTaskItem?.Id;
        var tasks = _store.Database.Tasks;
        var title = _currentListId.HasValue ? _store.FindList(_currentListId.Value)?.Name ?? "清单" : TodoQuery.GetDisplayName(_currentSmart);
        var source = _currentListId.HasValue ? TodoQuery.Select(tasks, TodoSmartView.All, now, _currentListId.Value) : TodoQuery.Select(tasks, _currentSmart, now);
        Tasks.Clear();
        foreach (var t in source) Tasks.Add(CreateTaskItem(t, now));
        CurrentViewTitle = title;
        TaskCountText = Tasks.Count.ToString(CultureInfo.InvariantCulture) + " 个任务";
        EmptyText = Tasks.Count == 0 ? "这个视图还没有任务。可在上方输入一行快速添加，或到「全部」里新建。" : string.Empty;
        SelectedTaskItem = keepId.HasValue ? Tasks.FirstOrDefault(t => t.Id == keepId.Value) : null;
        var target = GetTargetList();
        QuickAddTargetText = target is null ? "" : "添加到：" + target.Name + "（在左侧选择自定义清单可切换）";
        CanDeleteCurrentList = _currentListId.HasValue && _store.Database.Lists.Count > 1;
    }

    private TodoTaskItem CreateTaskItem(TodoTask t, DateTimeOffset now)
    {
        var due = t.DueDate.HasValue ? FormatDue(t.DueDate.Value, t.HasDueTime) + (TodoQuery.IsOverdue(t, now) ? " · 已逾期" : TodoQuery.IsDueToday(t, now) ? " · 今天" : "") : "无到期";
        var parts = new List<string>();
        if (t.Steps.Count > 0) parts.Add($"子步骤 {t.Steps.Count(s => s.IsCompleted)}/{t.Steps.Count}");
        if (t.Tags.Count > 0) parts.Add(string.Join(" ", t.Tags.Select(x => "#" + x)));
        if (t.IsCompleted) parts.Add("已完成");
        return new TodoTaskItem(t, due, string.Join(" · ", parts));
    }

    private static string FormatDue(DateTimeOffset due, bool hasTime) => hasTime ? due.ToString("M月d日 HH:mm", CultureInfo.InvariantCulture) : due.ToString("M月d日", CultureInfo.InvariantCulture);

    private void LoadSelectedTask(TodoTaskItem? item)
    {
        SelectedSteps.Clear();
        if (item is null)
        {
            HasSelectedTask = false; SelectedTitle = ""; SelectedNotes = ""; SelectedDueText = ""; SelectedTagsText = ""; SelectedImportant = false; NewStepText = ""; SelectedStepsSummary = ""; SelectedMetaText = ""; return;
        }
        var t = _store.FindTask(item.Id);
        if (t is null) { HasSelectedTask = false; return; }
        HasSelectedTask = true;
        SelectedTitle = t.Title; SelectedNotes = t.Notes; SelectedDueText = t.DueDate.HasValue ? FormatDue(t.DueDate.Value, t.HasDueTime) : ""; SelectedTagsText = string.Join(", ", t.Tags); SelectedImportant = t.IsImportant;
        foreach (var step in t.Steps) SelectedSteps.Add(new TodoStepItem(step));
        SelectedStepsSummary = t.Steps.Count == 0 ? "还没有子步骤" : $"子步骤 {t.Steps.Count(s => s.IsCompleted)}/{t.Steps.Count}";
        SelectedMetaText = (t.IsCompleted ? "已完成 · " : "未完成 · ") + (t.DueDate.HasValue ? FormatDue(t.DueDate.Value, t.HasDueTime) : "无到期");
    }

    private void UpdateQuickPreview()
    {
        var text = QuickAddText.Trim();
        HasQuickPreview = text.Length > 0;
        QuickPreviewVisibility = HasQuickPreview ? Visibility.Visible : Visibility.Collapsed;
        if (!HasQuickPreview) { _quickResult = new TodoQuickAddResult(); QuickPreviewTitle = ""; QuickPreviewDetail = ""; QuickPreviewWarning = ""; CanAddQuick = false; return; }
        _quickResult = TodoQuickAddParser.Parse(text, Now);
        QuickPreviewTitle = _quickResult.IsEmpty ? "标题：需要补充任务标题" : "标题：" + _quickResult.Title;
        QuickPreviewDetail = _quickResult.Chips.Count == 0 ? "未识别日期、标签或重要标记" : string.Join(" · ", _quickResult.Chips);
        QuickPreviewWarning = string.Join(" ", _quickResult.Warnings);
        CanAddQuick = !_quickResult.IsEmpty;
    }

    public async Task AddQuickAsync()
    {
        if (!CanAddQuick) { ReportHint("请先输入任务标题（可带 明天、18:00、#标签、!重要）。"); return; }
        var target = GetTargetList();
        if (target is null) { ReportError("没有可用清单。"); return; }
        var added = _store.AddTask(target.Id, _quickResult.Title, _quickResult.DueDate, _quickResult.HasDueTime, _quickResult.IsImportant, _quickResult.Tags);
        if (added is null) { ReportError("无法添加任务（标题为空或达到上限）。"); return; }
        await PersistAsync("已添加任务：" + added.Title);
        QuickAddText = string.Empty;
        RefreshSidebar(); RefreshTasks();
        SelectedTaskItem = Tasks.FirstOrDefault(x => x.Id == added.Id) ?? SelectedTaskItem;
    }

    public async Task AddListAsync()
    {
        var name = NewListName.Trim();
        if (name.Length == 0) { ReportHint("请输入清单名称。"); return; }
        var list = _store.AddList(name);
        if (list is null) { ReportError("无法新建清单：名称为空、重名或达到 100 个上限。"); return; }
        _currentListId = list.Id; _currentSmart = TodoSmartView.All; NewListName = string.Empty;
        await PersistAsync("已新建清单：" + list.Name);
        RefreshSidebar(); RefreshTasks();
    }

    public async Task DeleteCurrentListAsync()
    {
        if (!_currentListId.HasValue || !CanDeleteCurrentList) { ReportHint("内置智能视图不能删除；请选择一个自定义清单。"); return; }
        var name = _store.FindList(_currentListId.Value)?.Name ?? "清单";
        if (!_store.DeleteList(_currentListId.Value)) { ReportError("无法删除清单。"); return; }
        _currentListId = null; _currentSmart = TodoSmartView.Today; SelectedTaskItem = null;
        await PersistAsync("已删除清单及其中任务：" + name);
        RefreshSidebar(); RefreshTasks();
    }

    public async Task SetTaskCompletedAsync(TodoTaskItem item, bool isCompleted)
    {
        if (!_store.SetTaskCompleted(item.Id, isCompleted)) return;
        await PersistAsync(isCompleted ? "已完成：" + item.Title : "已恢复未完成：" + item.Title);
        RefreshSidebar(); RefreshTasks();
    }

    public async Task ToggleTaskImportantAsync(TodoTaskItem item)
    {
        var task = _store.FindTask(item.Id); if (task is null) return;
        _store.SetTaskImportant(item.Id, !task.IsImportant);
        await PersistAsync(task.IsImportant ? "已标为重要" : "已取消重要");
        RefreshSidebar(); RefreshTasks();
    }

    public async Task DeleteTaskAsync(TodoTaskItem item)
    {
        if (!_store.DeleteTask(item.Id)) return;
        SelectedTaskItem = null;
        await PersistAsync("已删除任务：" + item.Title);
        RefreshSidebar(); RefreshTasks();
    }

    public async Task SaveSelectedTaskAsync()
    {
        if (!_hasSelectedTask || _selectedTaskItem is null) { ReportHint("请先在左侧选择一条任务。"); return; }
        if (!TodoQuickAddParser.TryParseDueInput(SelectedDueText, Now, out var due, out var hasTime, out var error)) { ReportError(error); return; }
        var tags = SelectedTagsText.Split(new[] { ',', '，', ';', '；', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (!_store.UpdateTask(_selectedTaskItem.Id, SelectedTitle, SelectedNotes, due, hasTime, SelectedImportant, tags)) { ReportError("无法保存：标题为空或任务不存在。"); return; }
        await PersistAsync("已保存任务修改。");
        RefreshSidebar(); RefreshTasks();
    }

    public async Task AddStepAsync()
    {
        if (_selectedTaskItem is null) { ReportHint("请先选择任务。"); return; }
        if (string.IsNullOrWhiteSpace(NewStepText)) { ReportHint("请输入子步骤。"); return; }
        var step = _store.AddStep(_selectedTaskItem.Id, NewStepText);
        if (step is null) { ReportError("无法添加子步骤（为空或达到上限）。"); return; }
        NewStepText = string.Empty;
        await PersistAsync("已添加子步骤。");
        RefreshTasks();
    }

    public async Task SetStepCompletedAsync(TodoStepItem item, bool isCompleted)
    {
        if (_selectedTaskItem is null) return;
        _store.SetStepCompleted(_selectedTaskItem.Id, item.Id, isCompleted);
        await PersistAsync(isCompleted ? "已勾选子步骤。" : "已取消勾选子步骤。");
        RefreshTasks();
    }

    public async Task DeleteStepAsync(TodoStepItem item)
    {
        if (_selectedTaskItem is null) return;
        _store.DeleteStep(_selectedTaskItem.Id, item.Id);
        await PersistAsync("已删除子步骤。");
        RefreshTasks();
    }

    private async Task PersistAsync(string successMessage)
    {
        try { await _store.SaveAsync(); ReportSuccess(successMessage); }
        catch (Exception ex) { ReportError("保存待办失败：" + ex.Message); }
    }

    public void ReportHint(string message) { StatusMessage = message; StatusKind = TodoStatusKind.Hint; OnPropertyChanged(nameof(HasStatus)); }
    public void ReportSuccess(string message) { StatusMessage = message; StatusKind = TodoStatusKind.Success; OnPropertyChanged(nameof(HasStatus)); }
    public void ReportError(string message) { StatusMessage = message; StatusKind = TodoStatusKind.Error; OnPropertyChanged(nameof(HasStatus)); }
    public void DismissStatus() { StatusKind = TodoStatusKind.None; StatusMessage = string.Empty; OnPropertyChanged(nameof(HasStatus)); }
}
