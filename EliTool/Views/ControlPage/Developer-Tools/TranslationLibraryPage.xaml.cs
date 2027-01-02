using System.ComponentModel;
using CommunityToolkit.WinUI.Controls;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 翻译记录与词典页面。存储、搜索、导出、词典解析全部在 Core 与 ViewModel 中完成；
/// 这里只转发界面事件、打开保存文件对话框、把状态映射到 InfoBar 以及写导出文件。
/// 事件处理器保持同步 void，异步工作通过返回 Task 的方法以 fire-and-forget 方式启动，方法内部捕获异常。
/// 本页不注册热键、不在后台监听剪贴板；只有点击“查询”/按 Enter 才会发起词典请求。
/// </summary>
public sealed partial class TranslationLibraryPage : Page
{
    public TranslationLibraryViewModel ViewModel
    {
        get;
    }

    public TranslationLibraryPage()
    {
        ViewModel = App.GetService<TranslationLibraryViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (ModeSegmented.SelectedIndex < 0)
        {
            ModeSegmented.SelectedIndex = 0;
        }

        ViewModel.SetMode(ModeSegmented.SelectedIndex);
        SyncStatus();
        _ = ViewModel.LoadAsync();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        // 离开页面时取消尚未完成的词典请求，不留下后台网络任务。
        ViewModel.CancelLookup();
    }

    private void ModeSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Segmented 在模板应用阶段会先更新 SelectedIndex；此时 IsLoaded 为 false，只读取 SelectedIndex 即可。
        if (!IsLoaded || sender is not Segmented segmented || segmented.SelectedIndex < 0)
        {
            return;
        }

        ViewModel.SetMode(segmented.SelectedIndex);
    }

    private void StatusBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        ViewModel.DismissStatus();
    }

    // ---------- 历史记录 ----------

    private void RefreshHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ViewModel.RefreshHistoryAsync();
    }

    private void DeleteHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TranslationHistoryItem item })
        {
            _ = ViewModel.DeleteHistoryAsync(item.Id);
        }
    }

    private void ClearHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ConfirmAndClearHistoryAsync();
    }

    /// <summary>清空是破坏性操作：先弹 ContentDialog 确认，再委托 ViewModel 清空。</summary>
    private async Task ConfirmAndClearHistoryAsync()
    {
        try
        {
            if (ViewModel.HistoryItems.Count == 0)
            {
                ViewModel.ReportHint("当前没有翻译历史可清空。");
                return;
            }

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "清空翻译历史？",
                Content = "将删除本机保存的全部翻译历史，且无法恢复。生词本不受影响。",
                PrimaryButtonText = "清空",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close
            };

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                await ViewModel.ClearHistoryAsync();
            }
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"无法显示确认对话框：{exception.Message}");
        }
    }

    private void ExportHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ExportHistoryAsync();
    }

    private async Task ExportHistoryAsync()
    {
        try
        {
            if (!ViewModel.CanExportHistory)
            {
                ViewModel.ReportHint("当前没有可导出的翻译历史。");
                return;
            }

            var bytes = ViewModel.GetHistoryCsvBytes();
            var file = await PickSaveFileAsync("CSV 文件", ".csv", ViewModel.SuggestedHistoryFileName);
            if (file is null)
            {
                return;
            }

            await FileIO.WriteBytesAsync(file, bytes);
            ViewModel.ReportSuccess($"已导出 {ViewModel.HistoryItems.Count} 条历史到：{file.Name}");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"导出翻译历史失败：{exception.Message}");
        }
    }

    // ---------- 生词本 ----------

    private void AddVocabularyButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ViewModel.AddVocabularyAsync();
    }

    private void DeleteVocabularyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: VocabularyItem item })
        {
            _ = ViewModel.DeleteVocabularyAsync(item.Id);
        }
    }

    private void ExportVocabularyCsvButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ExportVocabularyAsync(ankiTsv: false);
    }

    private void ExportVocabularyAnkiButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ExportVocabularyAsync(ankiTsv: true);
    }

    private async Task ExportVocabularyAsync(bool ankiTsv)
    {
        try
        {
            if (!ViewModel.CanExportVocabulary)
            {
                ViewModel.ReportHint("生词本为空，没有可导出的内容。");
                return;
            }

            var bytes = ankiTsv ? ViewModel.GetVocabularyAnkiTsvBytes() : ViewModel.GetVocabularyCsvBytes();
            var file = ankiTsv
                ? await PickSaveFileAsync("Anki TSV 文件", ".tsv", ViewModel.SuggestedVocabularyAnkiFileName)
                : await PickSaveFileAsync("CSV 文件", ".csv", ViewModel.SuggestedVocabularyCsvFileName);
            if (file is null)
            {
                return;
            }

            await FileIO.WriteBytesAsync(file, bytes);
            ViewModel.ReportSuccess(ankiTsv
                ? $"已导出 {ViewModel.VocabularyItems.Count} 个生词到 Anki TSV：{file.Name}"
                : $"已导出 {ViewModel.VocabularyItems.Count} 个生词到 CSV：{file.Name}");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"导出生词本失败：{exception.Message}");
        }
    }

    // ---------- 英文词典 ----------

    private void LookupButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ViewModel.LookupAsync();
    }

    private void DictionaryWordBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        if (ViewModel.CanLookupWord)
        {
            _ = ViewModel.LookupAsync();
        }
    }

    private void CancelLookupButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CancelLookup();
    }

    private void AddDictionaryWordButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ViewModel.AddDictionaryWordToVocabularyAsync();
    }

    // ---------- 保存文件对话框与状态条 ----------

    /// <summary>打开 FileSavePicker（必须先用主窗口 HWND 初始化）；用户取消时返回 null。</summary>
    private async Task<StorageFile?> PickSaveFileAsync(string typeLabel, string extension, string suggestedFileName)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = suggestedFileName
        };
        picker.FileTypeChoices.Add(typeLabel, new List<string> { extension });

        // 参照现有页面：WinUI 3 的 FileSavePicker 必须先用主窗口 HWND 初始化。
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindow.GetWindowHandle());
        return await picker.PickSaveFileAsync();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TranslationLibraryViewModel.StatusMessage):
            case nameof(TranslationLibraryViewModel.StatusKind):
            case nameof(TranslationLibraryViewModel.HasStatus):
                SyncStatus();
                break;
        }
    }

    /// <summary>把 ViewModel 的状态映射到 InfoBar：提示用 Informational，成功用 Success，错误用 Error。</summary>
    private void SyncStatus()
    {
        if (StatusBar is null)
        {
            return;
        }

        StatusBar.Severity = ViewModel.StatusKind switch
        {
            TranslationLibraryStatusKind.Error => InfoBarSeverity.Error,
            TranslationLibraryStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }
}
