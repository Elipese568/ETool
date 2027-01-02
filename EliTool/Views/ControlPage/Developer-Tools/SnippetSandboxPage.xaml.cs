using System.ComponentModel;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 短语模板沙盒页面。展开全部由 Core 的 SnippetTemplateEngine 与 ViewModel 完成；
/// 这里只转发点击事件、在用户显式点击时读取或写入剪贴板，并把状态映射到 InfoBar。
/// 不注册热键、不监听键盘、不向其它程序输入。
/// </summary>
public sealed partial class SnippetSandboxPage : Page
{
    private bool _isReadingClipboard;

    public SnippetSandboxViewModel ViewModel
    {
        get;
    }

    public SnippetSandboxPage()
    {
        ViewModel = App.GetService<SnippetSandboxViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        SyncSampleSelection();
        SyncStatus();
        TemplateBox.Focus(FocusState.Programmatic);
    }

    private void SampleList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || SampleList.SelectedIndex < 0)
        {
            return;
        }

        ViewModel.SelectSample(SampleList.SelectedIndex);
    }

    private void ExpandButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Expand();
        SyncStatus();
    }

    private void ClearTemplateButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearTemplate();
        SyncStatus();
        TemplateBox.Focus(FocusState.Programmatic);
    }

    private void ResetSampleButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ResetSelectedSample();
        SyncStatus();
    }

    private void CopyPreviewButton_Click(object sender, RoutedEventArgs e)
    {
        var text = ViewModel.GetPreviewText();
        if (text.Length == 0)
        {
            ViewModel.ReportHint("当前没有可复制的展开结果。");
            SyncStatus();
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
            ViewModel.ReportSuccess("已复制展开结果（不含光标占位标记）。");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"复制到剪贴板失败：{exception.Message}");
        }

        SyncStatus();
    }

    private void ReadClipboardButton_Click(object sender, RoutedEventArgs e)
    {
        // 事件处理器保持同步；异步读取放在返回 Task 的方法里，避免 async void。
        _ = ReadClipboardAsync();
    }

    /// <summary>只在用户点击“读取剪贴板”后读取当前文本；失败通过状态条提示，不向外抛异常。</summary>
    private async Task ReadClipboardAsync()
    {
        if (_isReadingClipboard)
        {
            return;
        }

        _isReadingClipboard = true;
        ReadClipboardButton.IsEnabled = false;

        try
        {
            var view = Clipboard.GetContent();
            if (!view.Contains(StandardDataFormats.Text))
            {
                ViewModel.ReportHint("剪贴板中没有文本内容。本页只读取文本，不读取图片或文件。");
                return;
            }

            var text = await view.GetTextAsync();
            if (string.IsNullOrEmpty(text))
            {
                ViewModel.ReportHint("剪贴板中没有文本内容。");
                return;
            }

            ViewModel.SetClipboardText(text);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"读取剪贴板失败：{exception.Message}");
        }
        finally
        {
            _isReadingClipboard = false;
            ReadClipboardButton.IsEnabled = true;
            SyncStatus();
        }
    }

    private void ClearClipboardButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearClipboard();
        SyncStatus();
    }

    private void StatusBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        ViewModel.DismissStatus();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SnippetSandboxViewModel.StatusMessage):
            case nameof(SnippetSandboxViewModel.StatusKind):
            case nameof(SnippetSandboxViewModel.HasStatus):
                SyncStatus();
                break;
            case nameof(SnippetSandboxViewModel.SelectedSampleIndex):
                SyncSampleSelection();
                break;
        }
    }

    /// <summary>把列表的选中项与 ViewModel 的 SelectedSampleIndex 对齐（避免重复设置引起循环）。</summary>
    private void SyncSampleSelection()
    {
        if (SampleList is null
            || SampleList.SelectedIndex == ViewModel.SelectedSampleIndex
            || ViewModel.SelectedSampleIndex < 0
            || ViewModel.SelectedSampleIndex >= ViewModel.Samples.Count)
        {
            return;
        }

        SampleList.SelectedIndex = ViewModel.SelectedSampleIndex;
    }

    /// <summary>把 ViewModel 的状态映射到 InfoBar：提示用 Informational，警告用 Warning，成功用 Success，错误用 Error。</summary>
    private void SyncStatus()
    {
        if (StatusBar is null)
        {
            return;
        }

        StatusBar.Severity = ViewModel.StatusKind switch
        {
            SnippetStatusKind.Error => InfoBarSeverity.Error,
            SnippetStatusKind.Success => InfoBarSeverity.Success,
            SnippetStatusKind.Warning => InfoBarSeverity.Warning,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }
}
