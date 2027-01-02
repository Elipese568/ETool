using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using EliTool.Core.Color;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 取色与色值转换页面。纯逻辑（解析、八格式、BGRA 采样、显示坐标映射）全部在 Core；
/// 这里只负责 WinUI 控件事件、文件/剪贴板读取、BitmapDecoder 解码与预览位图。
/// 不使用 async void：异步操作都是返回 Task 的方法，由事件处理器以丢弃任务的方式启动，并在方法内捕获并报告异常。
/// </summary>
public sealed partial class ColorPickerPage : Page
{
    private static readonly string[] ImageFileExtensions =
    {
        ".png", ".jpg", ".jpeg", ".jfif", ".bmp", ".gif", ".tif", ".tiff", ".heic"
    };

    private bool _isImageBusy;

    public ColorPickerViewModel ViewModel { get; }

    public ColorPickerPage()
    {
        ViewModel = App.GetService<ColorPickerViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        SyncStatus();
        ManualInputBox.Focus(FocusState.Programmatic);
    }

    private void ClearManualButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearManualInput();
        ManualInputBox.Focus(FocusState.Programmatic);
    }

    private void PickImageButton_Click(object sender, RoutedEventArgs e)
    {
        _ = PickImageAsync();
    }

    private void PasteImageButton_Click(object sender, RoutedEventArgs e)
    {
        _ = PasteImageAsync();
    }

    private void ClearImageButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearImage();
        PreviewImage.Source = null;
        HideSampleMarker();
        ViewModel.ReportHint("已清除图片；当前颜色保持不变。");
    }

    private void CopyFormatButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.Tag is not string key || key.Length == 0)
        {
            return;
        }

        string text = ViewModel.GetFormatText(key);
        if (text.Length == 0)
        {
            ViewModel.ReportHint("当前没有可复制的格式文本。");
            return;
        }

        string label = ViewModel.GetFormatLabel(key);
        CopyToClipboard(text, $"已复制 {(label.Length > 0 ? label : key)} 格式。");
    }

    /// <summary>从文件选择器打开图片：编码数据有 32 MB 上限；解码失败、过大都会通过 InfoBar 报告。</summary>
    private async Task PickImageAsync()
    {
        if (_isImageBusy)
        {
            return;
        }

        _isImageBusy = true;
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
            StorageFile? file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            byte[] encodedBytes;
            using (IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read))
            using (Stream netStream = stream.AsStreamForRead())
            {
                encodedBytes = await ReadBytesWithLimitAsync(netStream);
            }

            await LoadImageAsync(encodedBytes, $"文件 {file.Name}");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"无法打开图片：{exception.Message}");
        }
        finally
        {
            _isImageBusy = false;
        }
    }

    /// <summary>读取剪贴板当前位图（与 PictureConverter 相同的 StandardDataFormats.Bitmap 路径），再交给 BitmapDecoder 解码。</summary>
    private async Task PasteImageAsync()
    {
        if (_isImageBusy)
        {
            return;
        }

        _isImageBusy = true;
        try
        {
            DataPackageView package = Clipboard.GetContent();
            if (!package.Contains(StandardDataFormats.Bitmap))
            {
                ViewModel.ReportHint("剪贴板中没有图片。请先复制一张图片，再点击“粘贴图片”。");
                return;
            }

            RandomAccessStreamReference? reference = await package.GetBitmapAsync();
            if (reference is null)
            {
                ViewModel.ReportHint("剪贴板里没有可读取的位图数据。");
                return;
            }

            byte[] encodedBytes;
            using (IRandomAccessStreamWithContentType stream = await reference.OpenReadAsync())
            using (Stream netStream = stream.AsStreamForRead())
            {
                encodedBytes = await ReadBytesWithLimitAsync(netStream);
            }

            await LoadImageAsync(encodedBytes, "剪贴板图片");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"无法读取剪贴板图片：{exception.Message}");
        }
        finally
        {
            _isImageBusy = false;
        }
    }

    /// <summary>逐块读取流并检查 32 MB 上限；不会把超限内容整体读入内存。</summary>
    private static async Task<byte[]> ReadBytesWithLimitAsync(Stream source)
    {
        using var memory = new MemoryStream();
        byte[] buffer = new byte[81920];
        while (true)
        {
            int read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length));
            if (read <= 0)
            {
                break;
            }

            if (memory.Length + read > ColorPickerViewModel.MaxImageEncodedBytes)
            {
                throw new InvalidDataException(
                    $"图片数据超过 {ColorPickerViewModel.MaxImageEncodedBytes / (1024 * 1024)} MB 上限，请先缩小或压缩图片。");
            }

            memory.Write(buffer, 0, read);
        }

        if (memory.Length == 0)
        {
            throw new InvalidDataException("图片数据为空。");
        }

        return memory.ToArray();
    }

    /// <summary>
    /// 用 BitmapDecoder 统一解码为 Bgra8 / Straight alpha、应用 EXIF 方向并转换到 sRGB。
    /// 解码前先按 OrientedPixelWidth/Height 检查 16 MP 与单边 8192 像素的内存保护上限；
    /// 成功后才更新 VM 的采样缓冲区和 PreviewImage 的写位图预览，失败不替换已有的当前颜色或图片。
    /// </summary>
    private async Task LoadImageAsync(byte[] encodedBytes, string sourceLabel)
    {
        try
        {
            using IRandomAccessStream randomAccess = new MemoryStream(encodedBytes, writable: false).AsRandomAccessStream();
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(randomAccess);
            uint orientedWidth = decoder.OrientedPixelWidth;
            uint orientedHeight = decoder.OrientedPixelHeight;
            if (orientedWidth == 0 || orientedHeight == 0)
            {
                throw new InvalidDataException("图片的像素尺寸为 0，无法取色。");
            }

            if (orientedWidth > ColorPickerViewModel.MaxImageEdge
                || orientedHeight > ColorPickerViewModel.MaxImageEdge
                || (ulong)orientedWidth * orientedHeight > (ulong)ColorPickerViewModel.MaxImagePixelCount)
            {
                throw new InvalidDataException(
                    $"图片过大（{orientedWidth} × {orientedHeight} 像素）。宽高不得超过 {ColorPickerViewModel.MaxImageEdge} 像素，总像素不得超过 16 MP（16,777,216 像素）；请先缩小图片后再试。");
            }

            PixelDataProvider pixelDataProvider = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Straight,
                new BitmapTransform(),
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.ColorManageToSRgb);
            byte[] pixels = pixelDataProvider.DetachPixelData();
            ulong expectedByteCount = (ulong)orientedWidth * orientedHeight * 4UL;
            if ((ulong)pixels.Length != expectedByteCount)
            {
                throw new InvalidDataException("解码得到的像素数据长度与图片尺寸不一致，无法安全取色。");
            }

            int width = checked((int)orientedWidth);
            int height = checked((int)orientedHeight);
            WriteableBitmap preview = CreatePreviewBitmap(pixels, width, height);

            ViewModel.SetImage(pixels, width, height, sourceLabel);
            PreviewImage.Source = preview;
            HideSampleMarker();
            ViewModel.ReportSuccess($"已载入图片（{sourceLabel}，{width} × {height} 像素）。点击预览即可取色。");
        }
        catch (InvalidDataException exception)
        {
            ViewModel.ReportError($"无法加载图片：{exception.Message}");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"无法解码图片：格式不受支持、文件已损坏或缺少解码器（{exception.Message}）");
        }
    }

    /// <summary>把直通道 BGRA8 采样缓冲转成 WriteableBitmap 预览：仅给预览副本预乘 alpha，采样缓冲保持直通道。</summary>
    private static WriteableBitmap CreatePreviewBitmap(byte[] straightBgra, int width, int height)
    {
        byte[] premultiplied = new byte[straightBgra.Length];
        for (int i = 0; i + 3 < straightBgra.Length; i += 4)
        {
            int alpha = straightBgra[i + 3];
            premultiplied[i + 3] = (byte)alpha;
            if (alpha == 255)
            {
                premultiplied[i] = straightBgra[i];
                premultiplied[i + 1] = straightBgra[i + 1];
                premultiplied[i + 2] = straightBgra[i + 2];
            }
            else if (alpha != 0)
            {
                premultiplied[i] = (byte)((straightBgra[i] * alpha + 127) / 255);
                premultiplied[i + 1] = (byte)((straightBgra[i + 1] * alpha + 127) / 255);
                premultiplied[i + 2] = (byte)((straightBgra[i + 2] * alpha + 127) / 255);
            }
        }

        var bitmap = new WriteableBitmap(width, height);
        using (Stream pixelStream = bitmap.PixelBuffer.AsStream())
        {
            pixelStream.Write(premultiplied, 0, premultiplied.Length);
        }

        bitmap.Invalidate();
        return bitmap;
    }

    /// <summary>点击预览图取色：位置相对 Image 控件，尺寸用 ActualWidth/ActualHeight（DIP）；映射与采样在 VM/Core 完成。</summary>
    private void PreviewImage_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(PreviewImage);
        if (ViewModel.PickImageColor(
                point.Position.X,
                point.Position.Y,
                PreviewImage.ActualWidth,
                PreviewImage.ActualHeight,
                out int pixelX,
                out int pixelY))
        {
            UpdateSampleMarker();
            e.Handled = true;
        }
    }

    private void PreviewImage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateSampleMarker();
    }

    /// <summary>把最近一次源像素采样的中心映射到当前显示尺寸下的 Canvas 坐标，并显示标记。</summary>
    private void UpdateSampleMarker()
    {
        if (ViewModel.HasImage
            && ViewModel.HasSamplePoint
            && ColorImageSampler.TryMapPixelToDisplay(
                ViewModel.LastSamplePixelX,
                ViewModel.LastSamplePixelY,
                PreviewImage.ActualWidth,
                PreviewImage.ActualHeight,
                ViewModel.ImagePixelWidth,
                ViewModel.ImagePixelHeight,
                out double centerX,
                out double centerY))
        {
            Canvas.SetLeft(SampleMarker, centerX - (SampleMarker.Width / 2d));
            Canvas.SetTop(SampleMarker, centerY - (SampleMarker.Height / 2d));
            SampleMarker.Visibility = Visibility.Visible;
            return;
        }

        HideSampleMarker();
    }

    private void HideSampleMarker()
    {
        SampleMarker.Visibility = Visibility.Collapsed;
    }

    /// <summary>把文本写入剪贴板；失败时通过 InfoBar 报告，不把异常抛到上层。</summary>
    private void CopyToClipboard(string text, string successMessage)
    {
        if (text.Length == 0)
        {
            ViewModel.ReportHint("当前没有可复制的格式文本。");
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
            case nameof(ColorPickerViewModel.StatusMessage):
            case nameof(ColorPickerViewModel.StatusKind):
            case nameof(ColorPickerViewModel.HasStatus):
                SyncStatus();
                break;
            case nameof(ColorPickerViewModel.HasSamplePoint):
            case nameof(ColorPickerViewModel.HasImage):
                UpdateSampleMarker();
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
            ColorPickerStatusKind.Error => InfoBarSeverity.Error,
            ColorPickerStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }
}
