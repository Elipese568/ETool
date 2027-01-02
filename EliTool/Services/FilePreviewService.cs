using EliTool.Core.FileTools;
using EliTool.Core.Imaging;
using Windows.Data.Pdf;
using Windows.Storage;

namespace EliTool.Services;

/// <summary>
/// 「通用文件预览」的平台层服务：调用 Core 分类与文本加载、复用图片查看器的 WIC 解码，
/// 并用 Windows.Data.Pdf 只读打开 PDF、逐页渲染为 SoftwareBitmap。
/// 不调用 Office/COM，不写文件，不联网。
/// </summary>
public sealed class FilePreviewService
{
    private readonly ImageViewerService _imageViewerService = new();

    /// <summary>分类文件（只读）；未知 / 不支持的类型以 Unsupported 结果返回，不抛异常。</summary>
    public FilePreviewClassification Classify(string? path)
    {
        return FilePreviewClassifier.ClassifyFile(path);
    }

    /// <summary>读取文本 / 代码 / Markdown 的前 1 MB 并解码；IO 与取消异常由调用方处理。</summary>
    public Task<FilePreviewTextResult> LoadTextAsync(string path, CancellationToken cancellationToken = default)
    {
        return FilePreviewTextLoader.LoadAsync(path, cancellationToken);
    }

    /// <summary>
    /// 用 WIC 解码图片（EXIF 方向校正、按显示上限降采样）。返回的对象由调用方 Dispose。
    /// 文件大小 / 像素越界与解码失败以带中文说明的 InvalidDataException 抛出。
    /// </summary>
    public async Task<ImageViewerDecodedImage> LoadImageAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ImageViewerDecodedImage decoded = await _imageViewerService.DecodeAsync(path);
        if (cancellationToken.IsCancellationRequested)
        {
            decoded.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
        }

        return decoded;
    }

    /// <summary>
    /// 只读打开 PDF 并校验文件大小、页数上限。加密（受密码保护）或损坏的 PDF
    /// 以带中文说明的 InvalidDataException 抛出；取消以 OperationCanceledException 抛出。
    /// </summary>
    public async Task<FilePreviewPdfSession> OpenPdfAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidDataException("未指定 PDF 文件路径。");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(FilePreviewClassifier.NormalizeInputPath(path));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException or IOException)
        {
            throw new InvalidDataException($"PDF 文件路径无效：{exception.Message}", exception);
        }

        long fileSize;
        try
        {
            FileInfo info = new FileInfo(fullPath);
            if (!info.Exists)
            {
                throw new InvalidDataException("找不到该 PDF 文件，它可能已被移动或删除。");
            }

            fileSize = info.Length;
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException($"无法读取 PDF 文件：{exception.Message}", exception);
        }

        string? sizeError = FilePreviewPdfRules.ValidateFileSize(fileSize);
        if (sizeError != null)
        {
            throw new InvalidDataException(sizeError);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            StorageFile file = await StorageFile.GetFileFromPathAsync(fullPath).AsTask(cancellationToken);
            PdfDocument document;
            try
            {
                document = await PdfDocument.LoadFromFileAsync(file).AsTask(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new InvalidDataException(FilePreviewPdfRules.DescribeLoadFailure(exception.HResult, exception.Message), exception);
            }

            if (document.IsPasswordProtected)
            {
                throw new InvalidDataException(FilePreviewPdfRules.PasswordProtectedMessage);
            }

            uint rawPageCount = document.PageCount;
            int pageCount = rawPageCount > int.MaxValue ? int.MaxValue : (int)rawPageCount;
            string? countError = FilePreviewPdfRules.ValidatePageCount(pageCount);
            if (countError != null)
            {
                throw new InvalidDataException(countError);
            }

            return new FilePreviewPdfSession(document, fullPath, pageCount);
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException($"无法读取 PDF 文件：{exception.Message}", exception);
        }
    }
}
