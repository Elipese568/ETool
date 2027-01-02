using System.ComponentModel;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 多引擎翻译对照页面：只负责 WinUI 事件、剪贴板与 InfoBar 映射；
/// 网络请求、取消、超时、脱敏与历史写入都在 ViewModel / Core 中完成。
/// 不使用 async void：按钮事件以丢弃任务的方式启动返回 Task 的方法，异常在方法内被吸收并报告。
/// </summary>
public sealed partial class TranslationComparePage : Page
{
    public TranslationCompareViewModel ViewModel { get; }

    public TranslationComparePage()
    {
        ViewModel = App.GetService<TranslationCompareViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        SyncStatus();
        SourceTextBox.Focus(FocusState.Programmatic);
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        // 离开页面时取消仍在进行的请求，避免后台继续等待网络。
        if (ViewModel.IsTranslating)
        {
            ViewModel.CancelTranslation();
        }
    }

    private void TranslateButton_Click(object sender, RoutedEventArgs e)
    {
        _ = TranslateSafelyAsync();
    }

    /// <summary>启动翻译；ViewModel 已吸收单个引擎的异常，这里再兜底一次，绝不把异常抛到 UI 线程。</summary>
    private async Task TranslateSafelyAsync()
    {
        try
        {
            await ViewModel.TranslateAsync();
        }
        catch (Exception)
        {
            ViewModel.ReportError("翻译请求发生未预期的错误，请重试。");
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CancelTranslation();
    }

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearAll();
    }

    /// <summary>结果卡片里的“复制”：从按钮所在数据项的槽位取当前译文。</summary>
    private void CopyResultButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not TranslationEngineSlotViewModel slot)
        {
            return;
        }

        CopyToClipboard(slot.TranslatedText, $"已复制 {slot.SlotName} 的译文。");
    }

    private void CopyAllButton_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboard(ViewModel.BuildCombinedResultsText(), "已复制全部成功译文。");
    }

    /// <summary>
    /// API Key 输入框（DataTemplate 内的 PasswordBox）把密码直接写进槽位 ViewModel 的内存字段；
    /// 不写入设置、不写日志、不做任何持久化。
    /// </summary>
    private void ApiKeyPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox box && box.DataContext is TranslationEngineSlotViewModel slot)
        {
            slot.ApiKey = box.Password;
        }
    }

    /// <summary>把文本写入剪贴板；失败时通过 InfoBar 报告，不把异常抛到上层。</summary>
    private void CopyToClipboard(string text, string successMessage)
    {
        if (string.IsNullOrEmpty(text))
        {
            ViewModel.ReportInfo("当前没有可复制的译文。");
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
        catch (Exception)
        {
            ViewModel.ReportError("复制到剪贴板失败，请重试。");
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TranslationCompareViewModel.InfoMessage):
            case nameof(TranslationCompareViewModel.InfoKind):
            case nameof(TranslationCompareViewModel.HasInfo):
                SyncStatus();
                break;
        }
    }

    /// <summary>把 ViewModel 的 InfoBar 状态映射到页面顶部 StatusBar。</summary>
    private void SyncStatus()
    {
        if (StatusBar is null)
        {
            return;
        }

        StatusBar.Severity = ViewModel.InfoKind switch
        {
            TranslationInfoKind.Error => InfoBarSeverity.Error,
            TranslationInfoKind.Warning => InfoBarSeverity.Warning,
            TranslationInfoKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.InfoMessage;
        StatusBar.IsOpen = ViewModel.HasInfo;
    }
}
