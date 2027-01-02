using System.ComponentModel;
using EliTool.Core.Productivity;
using EliTool.Services;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 剪贴板工作台页面。只在用户点击“读取当前剪贴板”时通过 ClipboardReaderService 读取一次当前剪贴板；
/// 只在用户点击“复制”/“合并并复制”时通过 ClipboardWriterService 写回剪贴板。
/// 不监听剪贴板变化、不轮询、不注册全局热键、不自动粘贴；这里只转发按钮事件并把 ViewModel 的状态映射到 InfoBar。
/// </summary>
public sealed partial class ClipboardWorkbenchPage : Page
{
    private readonly ClipboardReaderService _reader = new();
    private readonly ClipboardWriterService _writer = new();
    private bool _isReading;
    private bool _isInitialized;
    private bool _suppressSelectionChanged;
    private bool _syncingPersistenceSwitch;

    public ClipboardWorkbenchViewModel ViewModel
    {
        get;
    }

    public ClipboardWorkbenchPage()
    {
        ViewModel = App.GetService<ClipboardWorkbenchViewModel>();
        InitializeComponent();
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        SyncStatus();
        SyncPersistenceSwitch();
        if (!_isInitialized)
        {
            _isInitialized = true;
            _ = InitializeAsync();
        }
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
    }

    private async Task InitializeAsync()
    {
        try
        {
            await ViewModel.InitializeAsync();
        }
        catch (Exception exception)
        {
            ViewModel.ReportWarning($"初始化失败：{exception.Message}");
        }

        SyncStatus();
        SyncPersistenceSwitch();
    }

    // ---------- 读取当前剪贴板（只在点击时） ----------

    private void ReadClipboardButton_Click(object sender, RoutedEventArgs e)
    {
        // 事件处理器保持同步；异步读取放在返回 Task 的方法里，避免 async void。
        _ = ReadClipboardAsync();
    }

    private async Task ReadClipboardAsync()
    {
        if (_isReading)
        {
            return;
        }

        _isReading = true;
        ReadClipboardButton.IsEnabled = false;
        try
        {
            var result = await _reader.ReadAsync();
            if (result.Error is not null)
            {
                ViewModel.ReportError(result.Error);
                return;
            }

            if (result.Entry is null)
            {
                ViewModel.ReportHint(result.Notes.Count > 0
                    ? string.Join(" ", result.Notes)
                    : "当前剪贴板没有可读取的文本、HTML、图片或文件列表。");
                return;
            }

            await RunMutationAsync(() => ViewModel.AddReadEntryAsync(result.Entry));

            if (result.Notes.Count > 0 && ViewModel.StatusKind != ClipboardStatusKind.Error)
            {
                ViewModel.ReportWarning("已读取当前剪贴板。补充提示：" + string.Join(" ", result.Notes));
            }
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"读取剪贴板失败：{exception.Message}");
        }
        finally
        {
            _isReading = false;
            ReadClipboardButton.IsEnabled = true;
            SyncStatus();
        }
    }

    // ---------- 清空 / 置顶 / 删除 ----------

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ClearAllAsync();
    }

    private async Task ClearAllAsync()
    {
        await RunMutationAsync(() => ViewModel.ClearAllAsync());
    }

    private void PinSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        _ = RunMutationAsync(() => ViewModel.TogglePinSelectedAsync());
    }

    private void DeleteSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        _ = RunMutationAsync(() => ViewModel.DeleteSelectedAsync());
    }

    // ---------- 复制所选条目 ----------

    private void CopySelectedButton_Click(object sender, RoutedEventArgs e)
    {
        _ = CopySelectedAsync();
    }

    private async Task CopySelectedAsync()
    {
        var entry = ViewModel.SelectedEntry;
        if (entry is null || ViewModel.SelectedCount != 1)
        {
            ViewModel.ReportHint("请只选中一条条目再复制。");
            SyncStatus();
            return;
        }

        try
        {
            var result = await _writer.CopyEntryAsync(entry);
            if (result.Success)
            {
                ViewModel.ReportSuccess(result.Message);
            }
            else
            {
                ViewModel.ReportError(result.Message);
            }
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"复制到剪贴板失败：{exception.Message}");
        }

        SyncStatus();
    }

    // ---------- 编辑文本 ----------

    private void EditSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        _ = EditSelectedAsync();
    }

    private async Task EditSelectedAsync()
    {
        var entry = ViewModel.SelectedEntry;
        if (entry is null || ViewModel.SelectedCount != 1)
        {
            ViewModel.ReportHint("请只选中一条条目再编辑。");
            SyncStatus();
            return;
        }

        if (!ViewModel.CanEditSelected)
        {
            ViewModel.ReportHint(entry.Kind is ClipboardEntryKind.Text or ClipboardEntryKind.Html
                ? $"这条文本超过 {ClipboardWorkbenchViewModel.MaxEditableChars:N0} 字符，暂不支持在页面内编辑；可复制后到其它编辑器修改。"
                : "只有文本与 HTML 条目可以编辑文本；图片与文件条目不可编辑。");
            SyncStatus();
            return;
        }

        var box = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Text = entry.Text,
            MinWidth = 420,
            MaxWidth = 520,
            MinHeight = 160,
            MaxHeight = 320,
            FontFamily = new FontFamily("Consolas")
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = entry.Kind == ClipboardEntryKind.Html ? "编辑纯文本后备" : "编辑文本",
            Content = box,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        ContentDialogResult dialogResult;
        try
        {
            dialogResult = await dialog.ShowAsync();
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"无法打开编辑对话框：{exception.Message}");
            SyncStatus();
            return;
        }

        if (dialogResult != ContentDialogResult.Primary)
        {
            return;
        }

        await RunMutationAsync(() => ViewModel.EditSelectedTextAsync(box.Text));
    }

    // ---------- 合并所选文本并复制 ----------

    private void MergeButton_Click(object sender, RoutedEventArgs e)
    {
        _ = MergeSelectedAsync();
    }

    private string GetSelectedSeparator()
    {
        if (SeparatorCombo is null)
        {
            return ClipboardMergeService.DefaultSeparator;
        }

        return SeparatorCombo.SelectedIndex switch
        {
            1 => "\n\n",
            2 => " ",
            3 => ", ",
            4 => CustomSeparatorBox?.Text ?? string.Empty,
            _ => ClipboardMergeService.DefaultSeparator
        };
    }

    private void SeparatorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CustomSeparatorBox is null)
        {
            return;
        }

        CustomSeparatorBox.Visibility = SeparatorCombo.SelectedIndex == 4 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task MergeSelectedAsync()
    {
        var result = ViewModel.BuildMergeResult(GetSelectedSeparator());
        if (!result.Succeeded)
        {
            ViewModel.ReportError(result.ErrorMessage ?? "合并失败。");
            SyncStatus();
            return;
        }

        if (result.Text.Length == 0)
        {
            ViewModel.ReportHint("所选条目里没有可合并的文本：图片、文件与空文本不参与合并。");
            SyncStatus();
            return;
        }

        ClipboardWriteResult write;
        try
        {
            write = _writer.CopyText(result.Text);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"合并结果复制到剪贴板失败：{exception.Message}");
            SyncStatus();
            return;
        }

        if (!write.Success)
        {
            ViewModel.ReportError(write.Message);
            SyncStatus();
            return;
        }

        await RunMutationAsync(() => ViewModel.CommitMergedTextAsync(result));
    }

    // ---------- 保存到本地开关 ----------

    private void PersistenceSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingPersistenceSwitch)
        {
            return;
        }

        var isOn = PersistenceSwitch.IsOn;
        if (isOn == ViewModel.IsPersistenceEnabled)
        {
            return;
        }

        _ = TogglePersistenceAsync(isOn);
    }

    private async Task TogglePersistenceAsync(bool enabled)
    {
        try
        {
            await ViewModel.SetPersistenceAsync(enabled);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"切换“保存到本地”失败：{exception.Message}");
        }

        SyncPersistenceSwitch();
        SyncStatus();
    }

    private void SyncPersistenceSwitch()
    {
        if (PersistenceSwitch is null || _syncingPersistenceSwitch)
        {
            return;
        }

        if (PersistenceSwitch.IsOn == ViewModel.IsPersistenceEnabled)
        {
            return;
        }

        _syncingPersistenceSwitch = true;
        try
        {
            PersistenceSwitch.IsOn = ViewModel.IsPersistenceEnabled;
        }
        finally
        {
            _syncingPersistenceSwitch = false;
        }
    }

    // ---------- 选中同步 ----------

    private void HistoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionChanged)
        {
            return;
        }

        _ = ApplyListSelectionAsync();
    }

    private async Task ApplyListSelectionAsync()
    {
        var selected = new List<ClipboardEntry>();
        foreach (var item in ViewModel.VisibleEntries)
        {
            if (HistoryList.SelectedItems.Contains(item))
            {
                selected.Add(item.Entry);
            }
        }

        try
        {
            await ViewModel.UpdateSelectionAsync(selected);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"更新选中状态失败：{exception.Message}");
        }
    }

    /// <summary>执行会重建列表的 ViewModel 操作：期间忽略 ListView 的选中清空事件，完成后按 ViewModel 记录的 Id 恢复选中。</summary>
    private async Task RunMutationAsync(Func<Task> action)
    {
        _suppressSelectionChanged = true;
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"操作失败：{exception.Message}");
        }
        finally
        {
            _suppressSelectionChanged = false;
        }

        await RestoreListSelectionAsync();
        SyncStatus();
    }

    private async Task RestoreListSelectionAsync()
    {
        if (HistoryList is null)
        {
            return;
        }

        _suppressSelectionChanged = true;
        var selected = new List<ClipboardEntry>();
        try
        {
            HistoryList.SelectedItems.Clear();
            foreach (var item in ViewModel.VisibleEntries)
            {
                if (ViewModel.IsSelected(item.Id))
                {
                    HistoryList.SelectedItems.Add(item);
                    selected.Add(item.Entry);
                }
            }
        }
        finally
        {
            _suppressSelectionChanged = false;
        }

        try
        {
            await ViewModel.UpdateSelectionAsync(selected);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"更新选中状态失败：{exception.Message}");
        }
    }

    // ---------- 状态条同步 ----------

    private void StatusBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        ViewModel.DismissStatus();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ClipboardWorkbenchViewModel.StatusMessage):
            case nameof(ClipboardWorkbenchViewModel.StatusKind):
            case nameof(ClipboardWorkbenchViewModel.HasStatus):
                SyncStatus();
                break;
            case nameof(ClipboardWorkbenchViewModel.IsPersistenceEnabled):
                SyncPersistenceSwitch();
                break;
        }
    }

    private void SyncStatus()
    {
        if (StatusBar is null)
        {
            return;
        }

        StatusBar.Severity = ViewModel.StatusKind switch
        {
            ClipboardStatusKind.Error => InfoBarSeverity.Error,
            ClipboardStatusKind.Success => InfoBarSeverity.Success,
            ClipboardStatusKind.Warning => InfoBarSeverity.Warning,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }
}
