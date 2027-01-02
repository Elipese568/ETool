using System.ComponentModel;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 文件占用检测页面。路径校验、Restart Manager 扫描与风险分类都在 Core / Service / ViewModel 中完成；
/// 这里只转发界面事件、打开单选文件对话框、把状态映射到 InfoBar。
/// 事件处理器保持同步 void，异步工作通过返回 Task 的方法以 fire-and-forget 方式启动，方法内部捕获异常。
/// 本页没有结束进程、解锁或写文件入口。
/// </summary>
public sealed partial class FileLockPage : Page
{
    public FileLockViewModel ViewModel
    {
        get;
    }

    public FileLockPage()
    {
        ViewModel = App.GetService<FileLockViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        SyncStatus();
        PathInputBox.Focus(FocusState.Programmatic);
    }

    private void PickFileButton_Click(object sender, RoutedEventArgs e)
    {
        _ = PickFileAsync();
    }

    /// <summary>打开单选 FileOpenPicker，把所选文件的完整路径填入 ViewModel；异常通过状态条反馈。</summary>
    private async Task PickFileAsync()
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

            // WinUI 3 的 FileOpenPicker 必须先用主窗口 HWND 初始化（与仓库其它页面一致）。
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindow.GetWindowHandle());

            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            ViewModel.ApplyPickedFile(file.Path);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"无法打开文件选择器：{exception.Message}");
        }
    }

    private void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ViewModel.ScanAsync();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Cancel();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Clear();
        if (ViewModel.CanEditPath)
        {
            PathInputBox.Focus(FocusState.Programmatic);
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(FileLockViewModel.StatusMessage):
            case nameof(FileLockViewModel.StatusKind):
            case nameof(FileLockViewModel.HasStatus):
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
            FileLockStatusKind.Error => InfoBarSeverity.Error,
            FileLockStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }
}
