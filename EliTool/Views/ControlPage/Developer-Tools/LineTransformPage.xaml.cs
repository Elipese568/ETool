using System;
using System.ComponentModel;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace EliTool.Views.ControlPage.DeveloperTools;

public sealed partial class LineTransformPage : Page
{
    public LineTransformViewModel ViewModel
    {
        get;
    }

    public LineTransformPage()
    {
        ViewModel = App.GetService<LineTransformViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (ActionComboBox.SelectedIndex < 0)
        {
            ActionComboBox.SelectedIndex = 0;
        }

        ViewModel.SetActionByIndex(ActionComboBox.SelectedIndex);
        IgnoreCaseCheckBox.IsChecked = ViewModel.IgnoreCase;
        SyncStatus();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void ActionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ActionComboBox is null || ActionComboBox.SelectedIndex < 0)
        {
            return;
        }

        ViewModel.SetActionByIndex(ActionComboBox.SelectedIndex);
    }

    private void IgnoreCaseCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (IgnoreCaseCheckBox is null)
        {
            return;
        }

        ViewModel.SetIgnoreCase(IgnoreCaseCheckBox.IsChecked == true);
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Apply();
        SyncStatus();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Clear();
        SyncStatus();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void ReplaceInputButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ReplaceInputWithResult();
        SyncStatus();
    }

    private void CopyResultButton_Click(object sender, RoutedEventArgs e)
    {
        var text = ViewModel.GetResultText();

        if (text.Length == 0)
        {
            ViewModel.ReportHint("当前没有可复制的结果。");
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
            ViewModel.ReportSuccess("已复制结果。");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"复制到剪贴板失败：{exception.Message}");
        }

        SyncStatus();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LineTransformViewModel.StatusMessage):
            case nameof(LineTransformViewModel.StatusKind):
            case nameof(LineTransformViewModel.HasStatus):
                SyncStatus();
                break;
        }
    }

    /// <summary>把 ViewModel 的状态映射到 InfoBar：温和提示用 Informational，错误用 Error，成功用 Success。</summary>
    private void SyncStatus()
    {
        if (StatusBar is null)
        {
            return;
        }

        StatusBar.Severity = ViewModel.StatusKind switch
        {
            LineTransformStatusKind.Error => InfoBarSeverity.Error,
            LineTransformStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }
}
