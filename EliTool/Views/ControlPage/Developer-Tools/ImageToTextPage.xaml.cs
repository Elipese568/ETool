using System.ComponentModel;
using CommunityToolkit.WinUI.Controls;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 图片转文字页面：只负责文件选择器、把状态映射到 InfoBar、复制到剪贴板与控件事件转发。
/// 图片读取、预览、OCR 调用、取消与格式化都在 ViewModel / Core 中完成；
/// 事件处理器保持同步 void，异步工作由返回 Task 的方法以丢弃任务的方式启动，并在方法内部捕获异常。
/// 不使用 async void，不注册全局热键，不做截屏或屏幕覆盖层。
/// </summary>
public sealed partial class ImageToTextPage : Page
{
    private static readonly string[] ImageFileExtensions =
    {
        ".png", ".jpg", ".jpeg", ".jfif", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".heic", ".heif", ".webp"
    };

    private bool _isPickerOpen;

    public ImageToTextViewModel ViewModel
    {
        get;
    }

    public ImageToTextPage()
    {
        ViewModel = App.GetService<ImageToTextViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        SyncStatus();
        SyncLanguageSelection();
        SyncResultViewSelection();
        _ = InitializeAsync();
    }

    /// <summary>把 ViewModel 的当前结果视图同步到 Segmented 控件（重新识别或清空后回到纯文本）。</summary>
    private void SyncResultViewSelection()
    {
        if (ResultViewSegmented is null) return;
        var index = ViewModel.ResultViewIndex;
        if (index >= 0 && index <= 1 && ResultViewSegmented.SelectedIndex != index)
            ResultViewSegmented.SelectedIndex = index;
    }

    private void ResultViewSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || sender is not Segmented segmented || segmented.SelectedIndex < 0) return;
        ViewModel.SetResultViewIndex(segmented.SelectedIndex);
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        // 离开页面时请求取消：OCR 结果会在当前步骤完成后被丢弃，不更新已离开的页面状态。
        ViewModel.CancelRecognition();
    }

    private async Task InitializeAsync()
    {
        try
        {
            await ViewModel.InitializeAsync();
            SyncLanguageSelection();
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"初始化 OCR 语言列表失败：{exception.Message}");
        }
    }

    /// <summary>把 ViewModel 记住的语言下标同步到 ComboBox（集合刷新后 SelectedIndex 可能被重置为 -1）。</summary>
    private void SyncLanguageSelection()
    {
        if (LanguageComboBox is null)
        {
            return;
        }

        var index = ViewModel.SelectedLanguageIndex;
        if (index >= 0
            && index < ViewModel.Languages.Count
            && LanguageComboBox.SelectedIndex != index)
        {
            LanguageComboBox.SelectedIndex = index;
        }
    }

    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox comboBox && comboBox.SelectedIndex >= 0)
        {
            ViewModel.SelectedLanguageIndex = comboBox.SelectedIndex;
        }
    }

    // ---------- 图片来源 ----------

    private void PickImageButton_Click(object sender, RoutedEventArgs e)
    {
        _ = PickImageAsync();
    }

    /// <summary>打开单选图片 FileOpenPicker（按系统解码器可解码的常见格式），把文件交给 ViewModel。</summary>
    private async Task PickImageAsync()
    {
        if (_isPickerOpen || ViewModel.IsBusy)
        {
            return;
        }

        _isPickerOpen = true;
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                ViewMode = PickerViewMode.Thumbnail
            };
            foreach (var extension in ImageFileExtensions)
            {
                picker.FileTypeFilter.Add(extension);
            }

            // 参照现有页面：WinUI 3 的 FileOpenPicker 必须先用主窗口 HWND 初始化。
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindow.GetWindowHandle());

            StorageFile? file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            await ViewModel.LoadImageFromFileAsync(file);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"无法打开文件选择器：{exception.Message}");
        }
        finally
        {
            _isPickerOpen = false;
        }
    }

    private void PasteImageButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ViewModel.PasteImageFromClipboardAsync();
    }

    private void ClearImageButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearImage();
    }

    // ---------- 识别 / 取消 / 清空 ----------

    private void RecognizeButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ViewModel.RecognizeAsync();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CancelRecognition();
    }

    private void ClearResultButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearResult();
    }

    // ---------- 复制 ----------

    private void CopyAllButton_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboard(ViewModel.GetCopyText(), "已复制全部识别结果。");
    }

    private void CopyLineButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: OcrResultLineItem item })
        {
            CopyToClipboard(item.Text, "已复制该行文本。");
        }
    }

    private void CopyTableMarkdownButton_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboard(ViewModel.GetTableMarkdown(), "已复制表格 Markdown。");
    }

    private void CopyTableCsvButton_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboard(ViewModel.GetTableCsv(), "已复制表格 CSV。");
    }

    private void SaveTableCsvButton_Click(object sender, RoutedEventArgs e)
    {
        _ = SaveTableCsvAsync();
    }

    private async Task SaveTableCsvAsync()
    {
        try
        {
            var bytes = ViewModel.GetTableCsvBytes();
            if (bytes.Length == 0)
            {
                ViewModel.ReportHint("当前没有可导出的表格。");
                return;
            }

            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = "ocr-table"
            };
            picker.FileTypeChoices.Add("CSV 文件", new List<string> { ".csv" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindow.GetWindowHandle());
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            await FileIO.WriteBytesAsync(file, bytes);
            ViewModel.ReportSuccess($"已导出 OCR 表格 CSV：{file.Name}");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"导出 OCR 表格 CSV 失败：{exception.Message}");
        }
    }

    /// <summary>把文本写入剪贴板；空文本按提示处理，异常通过状态条反馈，不向事件循环抛出。</summary>
    private void CopyToClipboard(string text, string successMessage)
    {
        if (text.Length == 0)
        {
            ViewModel.ReportHint("当前没有可复制的识别结果。");
            return;
        }

        try
        {
            var package = new DataPackage
            {
                RequestedOperation = DataPackageOperation.Copy
            };
            package.SetText(text);
            Clipboard.SetContent(package);
            ViewModel.ReportSuccess(successMessage);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"复制到剪贴板失败：{exception.Message}");
        }
    }

    // ---------- 状态条 ----------

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ImageToTextViewModel.StatusMessage):
            case nameof(ImageToTextViewModel.StatusKind):
            case nameof(ImageToTextViewModel.HasStatus):
                SyncStatus();
                break;
            case nameof(ImageToTextViewModel.SelectedLanguageIndex):
                SyncLanguageSelection();
                break;
            case nameof(ImageToTextViewModel.ResultViewIndex):
            case nameof(ImageToTextViewModel.HasResult):
                SyncResultViewSelection();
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
            ImageToTextStatusKind.Error => InfoBarSeverity.Error,
            ImageToTextStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }
}
