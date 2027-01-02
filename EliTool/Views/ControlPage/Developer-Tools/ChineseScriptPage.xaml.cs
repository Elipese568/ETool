using System;
using System.ComponentModel;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace EliTool.Views.ControlPage.DeveloperTools;

public sealed partial class ChineseScriptPage : Page
{
    public ChineseScriptViewModel ViewModel
    {
        get;
    }

    public ChineseScriptPage()
    {
        ViewModel = App.GetService<ChineseScriptViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (DirectionComboBox.SelectedIndex < 0)
        {
            DirectionComboBox.SelectedIndex = 0;
        }

        ViewModel.SetModeByIndex(DirectionComboBox.SelectedIndex);
        SyncStatus();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void DirectionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DirectionComboBox is null || DirectionComboBox.SelectedIndex < 0)
        {
            return;
        }

        ViewModel.SetModeByIndex(DirectionComboBox.SelectedIndex);
    }

    private void ConvertButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Convert();
        SyncStatus();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Clear();
        SyncStatus();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void CopyOutputButton_Click(object sender, RoutedEventArgs e)
    {
        var text = ViewModel.GetOutputText();

        if (text.Length == 0)
        {
            ViewModel.ReportHint("当前没有可复制的转换结果。");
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
            ViewModel.ReportSuccess("已复制转换结果。");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"复制到剪贴板失败：{exception.Message}");
        }

        SyncStatus();
    }

    private void SwapTextButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SwapInputAndOutput();
        SyncStatus();
    }

    private void ReplaceInputButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ReplaceInputWithOutput();
        SyncStatus();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void SwapDirectionButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SwapDirection();
        SyncDirectionComboBox();
        SyncStatus();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ChineseScriptViewModel.StatusMessage):
            case nameof(ChineseScriptViewModel.StatusKind):
            case nameof(ChineseScriptViewModel.HasStatus):
                SyncStatus();
                break;
            case nameof(ChineseScriptViewModel.ModeIndex):
                SyncDirectionComboBox();
                break;
        }
    }

    /// <summary>把方向下拉框的选中项与 ViewModel 的 ModeIndex 对齐（避免重复设置引起循环）。</summary>
    private void SyncDirectionComboBox()
    {
        if (DirectionComboBox is null || DirectionComboBox.SelectedIndex == ViewModel.ModeIndex)
        {
            return;
        }

        DirectionComboBox.SelectedIndex = ViewModel.ModeIndex;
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
            ChineseScriptStatusKind.Error => InfoBarSeverity.Error,
            ChineseScriptStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }
}
