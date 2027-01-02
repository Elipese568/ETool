using System.ComponentModel;
using EliTool.Core.Imaging;
using EliTool.Services;
using EliTool.ViewModels;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIEx;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 拼图工作台页面：文件多选（最多 9 张）、图片列表操作（旋转/上移/下移/移除）、布局与样式选项、
/// Win2D CanvasControl 实时预览、另存 PNG 与复制图像。
/// 所有状态与合成逻辑在 <see cref="CollageViewModel"/> / <see cref="CollageRenderer"/>；
/// 这里只负责文件选择器、控件事件与 InfoBar 映射。不使用 async void：事件处理器以丢弃 Task 的方式调用异步方法，
/// 异步方法内部捕获并报告异常。
/// </summary>
public sealed partial class CollagePage : Page
{
    /// <summary>文件选择器过滤的扩展名；实际能否解码取决于系统 WIC 编解码器，失败会在 InfoBar 中说明。</summary>
    private static readonly string[] ImageFileExtensions =
    {
        ".png", ".jpg", ".jpeg", ".jfif", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif"
    };

    private bool _isReloadingForDevice;
    private bool _drawErrorReported;

    public CollageViewModel ViewModel { get; }

    public CollagePage()
    {
        ViewModel = App.GetService<CollageViewModel>();
        InitializeComponent();
        ViewModel.LayoutChanged += ViewModel_LayoutChanged;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        SyncStatus();
        PreviewCanvas.Invalidate();
    }

    private void ViewModel_LayoutChanged(object? sender, EventArgs e)
    {
        _drawErrorReported = false;
        PreviewCanvas.Invalidate();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(CollageViewModel.StatusMessage):
            case nameof(CollageViewModel.StatusKind):
            case nameof(CollageViewModel.HasStatus):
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
            CollageStatusKind.Error => InfoBarSeverity.Error,
            CollageStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }

    // ------------------------------------------------------------ 按钮与下拉框

    private void AddImagesButton_Click(object sender, RoutedEventArgs e) => _ = AddImagesAsync();

    private void ClearImagesButton_Click(object sender, RoutedEventArgs e) => ViewModel.ClearImages();

    private void RotateImageButton_Click(object sender, RoutedEventArgs e) => ViewModel.RotateImage(GetItem(sender));

    private void MoveImageUpButton_Click(object sender, RoutedEventArgs e) => ViewModel.MoveImageUp(GetItem(sender));

    private void MoveImageDownButton_Click(object sender, RoutedEventArgs e) => ViewModel.MoveImageDown(GetItem(sender));

    private void RemoveImageButton_Click(object sender, RoutedEventArgs e) => ViewModel.RemoveImage(GetItem(sender));

    private void ExportButton_Click(object sender, RoutedEventArgs e) => _ = ExportAsync();

    private void CopyImageButton_Click(object sender, RoutedEventArgs e) => _ = ViewModel.CopyImageAsync();

    private void LayoutComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox comboBox)
        {
            ViewModel.SetLayoutIndex(comboBox.SelectedIndex);
        }
    }

    private void BackgroundComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox comboBox)
        {
            ViewModel.SetBackgroundIndex(comboBox.SelectedIndex);
        }
    }

    private void GapComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox comboBox)
        {
            ViewModel.SetGapIndex(comboBox.SelectedIndex);
        }
    }

    private void PaddingComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox comboBox)
        {
            ViewModel.SetPaddingIndex(comboBox.SelectedIndex);
        }
    }

    private void CornerRadiusComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox comboBox)
        {
            ViewModel.SetCornerRadiusIndex(comboBox.SelectedIndex);
        }
    }

    private static CollageImageItem? GetItem(object sender) =>
        (sender as FrameworkElement)?.DataContext as CollageImageItem;

    // ------------------------------------------------------------ 文件选择与导出对话框

    /// <summary>打开文件选择器（多选），把选中的文件交给 ViewModel 逐张校验、解码与添加。</summary>
    private async Task AddImagesAsync()
    {
        if (ViewModel.IsBusy)
        {
            return;
        }

        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                ViewMode = PickerViewMode.Thumbnail
            };
            foreach (string extension in ImageFileExtensions)
            {
                picker.FileTypeFilter.Add(extension);
            }

            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindow.GetWindowHandle());
            IReadOnlyList<StorageFile> files = await picker.PickMultipleFilesAsync();
            if (files is null || files.Count == 0)
            {
                return;
            }

            await ViewModel.AddFilesAsync(files);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"无法打开文件选择器：{exception.Message}");
        }
    }

    /// <summary>打开保存对话框并让 ViewModel 合成 PNG 写入所选文件（不会默认覆盖原图）。</summary>
    private async Task ExportAsync()
    {
        if (ViewModel.IsBusy || ViewModel.Layout is null)
        {
            return;
        }

        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                SuggestedFileName = $"拼图_{DateTime.Now:yyyyMMdd_HHmmss}",
                DefaultFileExtension = ".png"
            };
            picker.FileTypeChoices.Add("PNG 图片", new List<string> { ".png" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindow.GetWindowHandle());
            StorageFile? file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            await ViewModel.ExportPngAsync(file);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"无法打开保存对话框：{exception.Message}");
        }
    }

    // ------------------------------------------------------------ 预览画布

    /// <summary>CanvasControl 首次创建资源无需处理（共享设备）；设备丢失重建时从原文件重新解码预览位图。</summary>
    private void PreviewCanvas_CreateResources(CanvasControl sender, CanvasCreateResourcesEventArgs args)
    {
        if (args.Reason == CanvasCreateResourcesReason.NewDevice && ViewModel.HasImages)
        {
            _ = ReloadForNewDeviceAsync(sender.Device);
        }
    }

    private async Task ReloadForNewDeviceAsync(CanvasDevice device)
    {
        if (_isReloadingForDevice)
        {
            return;
        }

        _isReloadingForDevice = true;
        try
        {
            await ViewModel.ReloadPreviewsForDeviceAsync(device);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"图形设备重置后重新载入图片失败：{exception.Message}");
        }
        finally
        {
            _isReloadingForDevice = false;
            PreviewCanvas.Invalidate();
        }
    }

    /// <summary>实时预览：在控件范围内等比居中绘制当前布局；异常只报告一次，不冒到 UI 线程。</summary>
    private void PreviewCanvas_Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_isReloadingForDevice)
        {
            return;
        }

        CollageLayoutResult? layout = ViewModel.Layout;
        if (layout is null || layout.Slots.Count == 0)
        {
            return;
        }

        try
        {
            CollageRenderer.Draw(
                args.DrawingSession,
                new Rect(0, 0, sender.ActualWidth, sender.ActualHeight),
                layout,
                ViewModel.GetPreviewBitmaps(),
                isPreview: true);
            _drawErrorReported = false;
        }
        catch (Exception exception)
        {
            if (!_drawErrorReported)
            {
                _drawErrorReported = true;
                ViewModel.ReportError($"预览绘制失败：{exception.Message}");
            }
        }
    }
}
