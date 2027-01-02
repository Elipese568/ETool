using System;
using System.ComponentModel;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace EliTool.Views.ControlPage.DeveloperTools;

public sealed partial class EncodingJsonPage : Page
{
    public EncodingJsonViewModel ViewModel
    {
        get;
    }

    public EncodingJsonPage()
    {
        ViewModel = App.GetService<EncodingJsonViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        // 默认选中第一个操作；XAML 已声明 SelectedIndex="0"，这里兜底，避免模板或绑定顺序导致的空选。
        if (OperationComboBox.SelectedIndex < 0)
        {
            OperationComboBox.SelectedIndex = 0;
        }

        ViewModel.SetOperation(OperationComboBox.SelectedIndex);
        SyncStatus();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void OperationComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // InitializeComponent 期间 SelectedIndex 的赋值也会触发本事件，此时页面尚未加载，跳过。
        if (!IsLoaded || OperationComboBox is null || OperationComboBox.SelectedIndex < 0)
        {
            return;
        }

        ViewModel.SetOperation(OperationComboBox.SelectedIndex);
    }

    private void ConvertButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Convert();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Clear();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        CopyOutput();
    }

    /// <summary>把结果写入剪贴板，失败时通过状态条提示，不抛给上层。</summary>
    private void CopyOutput()
    {
        var text = ViewModel.OutputText;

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
            ViewModel.ReportSuccess("已复制结果到剪贴板。");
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
            case nameof(EncodingJsonViewModel.StatusMessage):
            case nameof(EncodingJsonViewModel.StatusKind):
            case nameof(EncodingJsonViewModel.HasStatus):
                SyncStatus();
                break;
        }
    }

    /// <summary>把 ViewModel 的状态映射到 InfoBar：温和提示用 Informational，错误用 Error，复制成功用 Success。</summary>
    private void SyncStatus()
    {
        if (StatusBar is null)
        {
            return;
        }

        StatusBar.Severity = ViewModel.StatusKind switch
        {
            EncodingJsonStatusKind.Error => InfoBarSeverity.Error,
            EncodingJsonStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }

    private void StatusBar_CloseButtonClick(InfoBar sender, object args)
    {
        // 用户手动关闭状态条时同步清空 ViewModel 状态，避免下一次属性通知把它重新打开。
        ViewModel.DismissStatus();
    }
}
