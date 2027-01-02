using EliTool.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 「通用文件预览」页：路径输入、文件选择、文本 / 图片 / PDF 只读预览与 PDF 翻页。
/// 所有逻辑、异步操作与错误处理都在 FilePreviewViewModel 中；本文件不使用 async void。
/// </summary>
public sealed partial class FilePreviewPage : Page
{
    public FilePreviewViewModel ViewModel { get; }

    public FilePreviewPage()
    {
        ViewModel = App.GetService<FilePreviewViewModel>();
        InitializeComponent();
    }
}
