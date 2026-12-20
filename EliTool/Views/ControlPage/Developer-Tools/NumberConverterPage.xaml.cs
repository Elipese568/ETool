using System;
using System.ComponentModel;
using EliTool.Core.Numbers;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace EliTool.Views;

public sealed partial class NumberConverterPage : Page
{
    public NumberConverterViewModel ViewModel
    {
        get;
    }

    public NumberConverterPage()
    {
        ViewModel = App.GetService<NumberConverterViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        // 默认十进制；XAML 里已声明 SelectedIndex="2"，这里只兜底，避免模板或绑定顺序导致的空选。
        if (RadixComboBox.SelectedIndex < 0)
        {
            RadixComboBox.SelectedIndex = 2;
        }

        ViewModel.SetInputRadixByIndex(RadixComboBox.SelectedIndex);
        SyncStatus();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void RadixComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RadixComboBox is null || RadixComboBox.SelectedIndex < 0)
        {
            return;
        }

        ViewModel.SetInputRadixByIndex(RadixComboBox.SelectedIndex);
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Clear();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void CopyResultButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is string tag && int.TryParse(tag, out var radix))
        {
            CopyResult(radix);
        }
    }

    /// <summary>把指定进制的结果写入剪贴板，失败时通过状态条提示，不抛给上层。</summary>
    private void CopyResult(int radix)
    {
        var text = ViewModel.GetResultText(radix);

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
            ViewModel.ReportSuccess($"已复制{GetRadixName(radix)}结果。");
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
            case nameof(NumberConverterViewModel.StatusMessage):
            case nameof(NumberConverterViewModel.StatusKind):
            case nameof(NumberConverterViewModel.HasStatus):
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
            NumberConverterStatusKind.Error => InfoBarSeverity.Error,
            NumberConverterStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }

    private static string GetRadixName(int radix) => radix switch
    {
        NumberBaseConverter.RadixBinary => "二进制",
        NumberBaseConverter.RadixOctal => "八进制",
        NumberBaseConverter.RadixDecimal => "十进制",
        NumberBaseConverter.RadixHexadecimal => "十六进制",
        _ => "进制"
    };
}
