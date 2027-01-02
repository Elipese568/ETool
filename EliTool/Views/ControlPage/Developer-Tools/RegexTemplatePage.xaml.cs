using System;
using System.ComponentModel;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace EliTool.Views.ControlPage.DeveloperTools;

public sealed partial class RegexTemplatePage : Page
{
    public RegexTemplateViewModel ViewModel
    {
        get;
    }

    public RegexTemplatePage()
    {
        ViewModel = App.GetService<RegexTemplateViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        // 默认值已在 XAML 中声明；这里兜底同步到 ViewModel，避免模板或绑定顺序导致的空选。
        if (ModeComboBox.SelectedIndex < 0)
        {
            ModeComboBox.SelectedIndex = ViewModel.ModeIndex;
        }

        if (PresetComboBox.SelectedIndex < 0)
        {
            PresetComboBox.SelectedIndex = ViewModel.PresetIndex;
        }

        ViewModel.SetMode(ModeComboBox.SelectedIndex);
        ViewModel.SetPreset(PresetComboBox.SelectedIndex);
        SyncStatus();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void ModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // InitializeComponent 期间 SelectedIndex 的赋值也会触发本事件，此时页面尚未加载，跳过。
        if (!IsLoaded || ModeComboBox is null || ModeComboBox.SelectedIndex < 0)
        {
            return;
        }

        ViewModel.SetMode(ModeComboBox.SelectedIndex);
    }

    private void PresetComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || PresetComboBox is null || PresetComboBox.SelectedIndex < 0)
        {
            return;
        }

        ViewModel.SetPreset(PresetComboBox.SelectedIndex);
    }

    private void ExecuteButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Execute();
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

    private void ReplaceInputButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ReplaceInputWithOutput();
        InputBox.Focus(FocusState.Programmatic);
    }

    /// <summary>把结果写入剪贴板；没有结果或结果为空时给出提示，失败不抛给上层。</summary>
    private void CopyOutput()
    {
        if (!ViewModel.HasResult)
        {
            ViewModel.ReportHint("当前没有可复制的结果。");
            return;
        }

        var text = ViewModel.GetOutputText();
        if (text.Length == 0)
        {
            ViewModel.ReportHint("当前结果是空文本，没有可复制的内容。");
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
            case nameof(RegexTemplateViewModel.StatusMessage):
            case nameof(RegexTemplateViewModel.StatusKind):
            case nameof(RegexTemplateViewModel.HasStatus):
                SyncStatus();
                break;
        }
    }

    private void StatusBar_CloseButtonClick(InfoBar sender, object args)
    {
        // 用户手动关闭状态条时同步清空 ViewModel 状态，避免下一次属性通知把它重新打开。
        ViewModel.DismissStatus();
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
            RegexTemplateStatusKind.Error => InfoBarSeverity.Error,
            RegexTemplateStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }
}
