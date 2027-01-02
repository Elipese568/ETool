using System.ComponentModel;
using CommunityToolkit.WinUI.Controls;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 计算器与单位换算页面。所有解析、换算、错误文本都来自 Core 与 ViewModel；
/// 这里只转发点击事件、把状态映射到 InfoBar、以及把结果写入剪贴板。
/// </summary>
public sealed partial class CalculatorPage : Page
{
    public CalculatorViewModel ViewModel
    {
        get;
    }

    public CalculatorPage()
    {
        ViewModel = App.GetService<CalculatorViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (ModeSegmented.SelectedIndex < 0)
        {
            ModeSegmented.SelectedIndex = 0;
        }

        ViewModel.SetMode(ModeSegmented.SelectedIndex);
        SyncStatus();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void ModeSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Segmented 在模板应用阶段会先更新 SelectedIndex；此时 IsLoaded 为 false，只读取 SelectedIndex 即可。
        if (!IsLoaded || sender is not Segmented segmented || segmented.SelectedIndex < 0)
        {
            return;
        }

        ViewModel.SetMode(segmented.SelectedIndex);
    }

    private void InputBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            ViewModel.Calculate();
            e.Handled = true;
        }
    }

    private void CalculateButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Calculate();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Clear();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void ExampleButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is string example)
        {
            ViewModel.UseExample(example);
            InputBox.Focus(FocusState.Programmatic);
        }
    }

    private void CopyResultButton_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboard(ViewModel.GetResultText(), "已复制结果。");
    }

    private void CopyAuxiliaryButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.Tag is not string radix)
        {
            return;
        }

        var text = ViewModel.GetAuxiliaryText(radix);
        if (text.Length == 0)
        {
            ViewModel.ReportHint("当前没有可复制的进制结果。");
            return;
        }

        CopyToClipboard(text, $"已复制 {radix.ToUpperInvariant()} 结果。");
    }

    private void HistoryCopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CalculatorHistoryItem item })
        {
            CopyToClipboard(item.CopyText, "已复制历史结果。");
        }
    }

    private void HistoryReuseButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CalculatorHistoryItem item })
        {
            ViewModel.UseExample(item.Expression);
            InputBox.Focus(FocusState.Programmatic);
        }
    }

    private void ClearHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearHistory();
    }

    /// <summary>把文本写入剪贴板；失败时通过状态条提示，不把异常抛到上层。</summary>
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
            case nameof(CalculatorViewModel.StatusMessage):
            case nameof(CalculatorViewModel.StatusKind):
            case nameof(CalculatorViewModel.HasStatus):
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
            CalculatorStatusKind.Error => InfoBarSeverity.Error,
            CalculatorStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }
}
