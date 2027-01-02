using System;
using System.ComponentModel;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace EliTool.Views.ControlPage.DeveloperTools;

public sealed partial class TextCleanupPage : Page
{
    public TextCleanupViewModel ViewModel
    {
        get;
    }

    public TextCleanupPage()
    {
        ViewModel = App.GetService<TextCleanupViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        SyncStatus();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void CleanButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Clean();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Clear();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void CopyOutputButton_Click(object sender, RoutedEventArgs e)
    {
        var text = ViewModel.GetOutputText();

        if (text.Length == 0)
        {
            ViewModel.ReportHint("当前没有可复制的清理结果。");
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
            ViewModel.ReportSuccess("已复制清理结果。");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"复制到剪贴板失败：{exception.Message}");
        }
    }

    private void ReplaceInputButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ReplaceInputWithOutput();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TextCleanupViewModel.StatusMessage):
            case nameof(TextCleanupViewModel.StatusKind):
            case nameof(TextCleanupViewModel.HasStatus):
                SyncStatus();
                break;
        }
    }

    /// <summary>把 ViewModel 的状态映射到 InfoBar：温和提示用 Informational，错误用 Error。</summary>
    private void SyncStatus()
    {
        if (StatusBar is null)
        {
            return;
        }

        StatusBar.Severity = ViewModel.StatusKind switch
        {
            TextCleanupStatusKind.Error => InfoBarSeverity.Error,
            TextCleanupStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }
}
