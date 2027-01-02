using EliTool.Core.FileTools;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace EliTool.Services;

/// <summary>
/// 一个已打开的 PDF 预览会话：持有 PdfDocument，按页渲染为 PNG 解码后的 SoftwareBitmap。
/// 页面在每次请求时现取现放（PdfPage 实现 IDisposable），渲染宽度由 FilePreviewPdfRules 限制。
/// </summary>
public sealed class FilePreviewPdfSession
{
    private readonly PdfDocument _document;

    internal FilePreviewPdfSession(PdfDocument document, string filePath, int pageCount)
    {
        _document = document;
        FilePath = filePath;
        PageCount = pageCount;
    }

    public string FilePath { get; }

    public int PageCount { get; }

    /// <summary>
    /// 渲染从 0 开始的指定页。返回的 FilePreviewPdfPageImage 持有 SoftwareBitmap，调用方用完必须 Dispose。
    /// 取消以 OperationCanceledException 抛出；渲染失败以带中文说明的 InvalidDataException 抛出。
    /// </summary>
    public async Task<FilePreviewPdfPageImage> RenderPageAsync(int pageIndex, CancellationToken cancellationToken = default)
    {
        if (pageIndex < 0 || pageIndex >= PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using PdfPage page = _document.GetPage((uint)pageIndex);
            int renderWidth = FilePreviewPdfRules.ComputeRenderWidth(page.Size.Width);
            PdfPageRenderOptions options = new PdfPageRenderOptions
            {
                DestinationWidth = (uint)renderWidth,
                BitmapEncoderId = BitmapEncoder.PngEncoderId
            };

            using InMemoryRandomAccessStream stream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(stream, options).AsTask(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            stream.Seek(0);
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken);
            int pixelWidth = (int)decoder.PixelWidth;
            int pixelHeight = (int)decoder.PixelHeight;
            SoftwareBitmap bitmap;
            if (pixelWidth > FilePreviewPdfRules.MaxRenderWidth && pixelHeight > 0)
            {
                // Windows.Data.Pdf 的 DestinationWidth 按 DIP 解释，高 DPI 下实际像素宽度会更大；
                // 因此解码后再按上限等比缩小，保证最终位图宽度不超过 MaxRenderWidth。
                double scale = (double)FilePreviewPdfRules.MaxRenderWidth / pixelWidth;
                BitmapTransform transform = new BitmapTransform
                {
                    ScaledWidth = (uint)FilePreviewPdfRules.MaxRenderWidth,
                    ScaledHeight = (uint)Math.Max(1, Math.Round(pixelHeight * scale)),
                    InterpolationMode = BitmapInterpolationMode.Fant
                };
                bitmap = await decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                    ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(cancellationToken);
            }
            else
            {
                bitmap = await decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied).AsTask(cancellationToken);
            }

            return new FilePreviewPdfPageImage(bitmap, pageIndex);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException($"无法渲染 PDF 第 {pageIndex + 1} 页：页面可能已损坏，或使用了不支持的格式。", exception);
        }
    }
}

/// <summary>一页 PDF 的渲染结果：SoftwareBitmap 与像素尺寸。调用方用完必须 Dispose。</summary>
public sealed class FilePreviewPdfPageImage : IDisposable
{
    public FilePreviewPdfPageImage(SoftwareBitmap bitmap, int pageIndex)
    {
        Bitmap = bitmap;
        PixelWidth = bitmap.PixelWidth;
        PixelHeight = bitmap.PixelHeight;
        PageIndex = pageIndex;
    }

    public SoftwareBitmap Bitmap { get; }

    /// <summary>最终位图像素宽度（已保证不超过 FilePreviewPdfRules.MaxRenderWidth）。</summary>
    public int PixelWidth { get; }

    public int PixelHeight { get; }

    /// <summary>从 0 开始的页码。</summary>
    public int PageIndex { get; }

    public void Dispose()
    {
        Bitmap.Dispose();
    }
}
