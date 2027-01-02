using System.ComponentModel;
using CommunityToolkit.WinUI.Controls;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 路径与文件哈希页面。解析、哈希、限制与格式化都在 Core 与 ViewModel 中完成；
/// 这里只转发界面事件、打开多选文件对话框、把状态映射到 InfoBar 以及写剪贴板。
/// 事件处理器保持同步 void，异步工作通过返回 Task 的方法以 fire-and-forget 方式启动，方法内部捕获异常。
/// </summary>
public sealed partial class FileHashPage : Page
{
    public FileHashViewModel ViewModel
    {
        get;
    }

    public FileHashPage()
    {
        ViewModel = App.GetService<FileHashViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (ModeSegmented.SelectedIndex != ViewModel.ModeIndex)
        {
            ModeSegmented.SelectedIndex = ViewModel.ModeIndex;
        }

        ViewModel.SetMode(ModeSegmented.SelectedIndex);
        SyncStatus();

        if (ViewModel.ModeIndex == 0)
        {
            PathInputBox.Focus(FocusState.Programmatic);
        }
        else
        {
            HashInputBox.Focus(FocusState.Programmatic);
        }
    }

    private void ModeSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || sender is not Segmented segmented || segmented.SelectedIndex < 0)
        {
            return;
        }

        ViewModel.SetMode(segmented.SelectedIndex);
    }

    // ---------- 模式一：路径 / 文件名提取 ----------

    private void ExtractFullPathsButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ExtractFullPaths();
    }

    private void ExtractFileNamesButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ExtractFileNames();
    }

    private void ClearPathButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearPaths();
        PathInputBox.Focus(FocusState.Programmatic);
    }

    private void CopyPathOutputButton_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboard(ViewModel.GetPathOutputText(), "已复制提取结果。");
    }

    // ---------- 模式二：文件哈希 ----------

    private void PickFilesButton_Click(object sender, RoutedEventArgs e)
    {
        _ = PickFilesAsync();
    }

    /// <summary>打开支持多选的 FileOpenPicker，把所选文件的完整路径合并到路径输入框。</summary>
    private async Task PickFilesAsync()
    {
        if (ViewModel.IsBusy)
        {
            return;
        }

        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                ViewMode = PickerViewMode.List
            };
            picker.FileTypeFilter.Add("*");

            // 参照现有页面：WinUI 3 的 FileOpenPicker 必须先用主窗口 HWND 初始化。
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindow.GetWindowHandle());

            var files = await picker.PickMultipleFilesAsync();
            if (files is null || files.Count == 0)
            {
                return;
            }

            ViewModel.AddPickedPaths(files.Select(file => file.Path));
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"无法打开文件选择器：{exception.Message}");
        }
    }

    private void ComputeHashButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ViewModel.ComputeHashesAsync();
    }

    private void CancelHashButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CancelHash();
    }

    private void ClearHashButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearHash();
        if (ViewModel.CanEditHashInput)
        {
            HashInputBox.Focus(FocusState.Programmatic);
        }
    }

    private void CopyAllHashesButton_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboard(ViewModel.GetHashCopyText(), "已复制全部哈希结果。");
    }

    private void CopySha256Button_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FileHashDisplayItem item })
        {
            CopyToClipboard(item.Sha256Hex, "已复制 SHA-256。");
        }
    }

    private void CopyMd5Button_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FileHashDisplayItem item })
        {
            CopyToClipboard(item.Md5Hex, "已复制 MD5（非安全用途）。");
        }
    }

    /// <summary>把文本写入剪贴板；空文本按提示处理，异常通过状态条反馈，不向事件循环抛出。</summary>
    private void CopyToClipboard(string text, string successMessage)
    {
        if (text.Length == 0)
        {
            ViewModel.ReportHint("当前没有可复制的结果。");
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

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(FileHashViewModel.StatusMessage):
            case nameof(FileHashViewModel.StatusKind):
            case nameof(FileHashViewModel.HasStatus):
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
            FileHashStatusKind.Error => InfoBarSeverity.Error,
            FileHashStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }
}
