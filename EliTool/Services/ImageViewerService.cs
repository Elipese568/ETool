using System.Runtime.InteropServices.WindowsRuntime;
using EliTool.Core.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace EliTool.Services;

/// <summary>
/// 图片查看器的文件侧能力：枚举所选图片所在文件夹的同级候选图片（自然排序），
/// 以及用 Windows WIC（BitmapDecoder）解码并应用 EXIF 方向、色彩转换与降采样。
/// 纯策略（扩展名、排序、上限判断、降采样计划）在 EliTool.Core.Imaging.ImageViewerLogic。
/// 本服务只读文件，不写入、不覆盖原图。
/// </summary>
public sealed class ImageViewerService
{
    /// <summary>
    /// 枚举 <paramref name="selectedPath"/> 所在文件夹（仅顶层）的候选图片，按文件名自然排序。
    /// 只返回文件（Directory.GetFiles 不含目录）；扩展名不在候选清单中的文件被排除。
    /// 目录枚举失败或所选文件不在候选清单中时，仍会把所选文件本身放进列表，
    /// 并在 <paramref name="warning"/> 给出中文警告；无法枚举目录时列表只含所选图片。
    /// </summary>
    public IReadOnlyList<string> GetSiblingImages(string selectedPath, out string? warning)
    {
        warning = null;
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            throw new ArgumentException("未指定图片文件路径。", nameof(selectedPath));
        }

        string fullPath = Path.GetFullPath(selectedPath);
        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(directory))
        {
            return ImageViewerLogic.FilterAndSortImagePaths(new[] { fullPath });
        }

        try
        {
            // GetFiles 只返回文件，不会把同名子目录当作图片；仅扫描当前文件夹，不递归。
            string[] candidates = Directory.GetFiles(directory, "*", SearchOption.TopDirectoryOnly);
            List<string> images = ImageViewerLogic.FilterAndSortImagePaths(candidates);
            if (!ContainsPath(images, fullPath))
            {
                // 所选文件扩展名不在候选清单（或枚举时不可见）时，也把当前文件纳入列表，最终能否显示以解码为准。
                images.Add(fullPath);
                images = ImageViewerLogic.FilterAndSortImagePaths(images);
                if (!ContainsPath(images, fullPath))
                {
                    images.Add(fullPath);
                    images.Sort((left, right) => NaturalStringComparer.Instance.Compare(
                        Path.GetFileName(left), Path.GetFileName(right)));
                }
            }

            return images;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException or ArgumentException)
        {
            warning = $"无法读取所在文件夹的其它图片（{exception.Message}）。当前仅能浏览所选图片。";
            return new[] { fullPath };
        }
    }

    private static bool ContainsPath(IReadOnlyList<string> paths, string path)
    {
        for (int index = 0; index < paths.Count; index++)
        {
            if (string.Equals(paths[index], path, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 只读打开并解码图片。解码前校验文件大小与源图像素：
    /// 文件 ≤ 128 MB；源图单边 ≤ 16384 且总像素 ≤ 50 MP；否则抛出带中文说明的 InvalidDataException。
    /// 超过显示上限（单边 8192 / 16 MP）时按 ImageViewerLogic.PlanDecode 等比降采样后再解码。
    /// 统一得到 Bgra8、预乘 Alpha、已应用 EXIF 方向并转换到 sRGB 的 SoftwareBitmap。
    /// 动图或多帧图只取首帧（调用方可通过 FrameCount 如实提示）。
    /// 解码失败时抛出带中文说明的 InvalidDataException（内部异常保留为 InnerException）。
    /// </summary>
    public async Task<ImageViewerDecodedImage> DecodeAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidDataException("未指定图片文件路径。");
        }

        long fileLength;
        try
        {
            FileInfo info = new FileInfo(path);
            if (!info.Exists)
            {
                throw new InvalidDataException("找不到图片文件，可能已被移动或删除。");
            }

            fileLength = info.Length;
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException($"无法读取图片文件：{exception.Message}", exception);
        }

        // 先按文件大小做上限预检（复用 Core 的中文错误文案）。
        ImageDecodePlan sizePlan = ImageViewerLogic.PlanDecode(fileLength, 1, 1);
        if (!sizePlan.IsAllowed)
        {
            throw new InvalidDataException(sizePlan.ErrorMessage);
        }

        try
        {
            // 只读共享读取：不写入、不移动、不覆盖原文件。AsRandomAccessStream 包装 FileStream，不整文件复制到内存。
            using FileStream fileStream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using IRandomAccessStream randomAccess = fileStream.AsRandomAccessStream();

            BitmapDecoder decoder;
            try
            {
                decoder = await BitmapDecoder.CreateAsync(randomAccess);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new InvalidDataException(
                    "无法解码此图片：文件可能已损坏，或系统缺少该格式的解码器（HEIC、AVIF、RAW 等需要安装对应的系统扩展）。", exception);
            }

            uint rawWidth = decoder.PixelWidth;
            uint rawHeight = decoder.PixelHeight;
            uint orientedWidth = decoder.OrientedPixelWidth;
            uint orientedHeight = decoder.OrientedPixelHeight;
            uint sourceWidth = orientedWidth > 0 ? orientedWidth : rawWidth;
            uint sourceHeight = orientedHeight > 0 ? orientedHeight : rawHeight;

            // 源图尺寸越界 → 拒绝；在上限内但超过显示上限 → 得到等比降采样计划。
            ImageDecodePlan plan = ImageViewerLogic.PlanDecode(fileLength, rawWidth, rawHeight);
            if (!plan.IsAllowed)
            {
                throw new InvalidDataException(plan.ErrorMessage);
            }

            BitmapTransform transform = new BitmapTransform
            {
                ScaledWidth = (uint)plan.ScaledWidth,
                ScaledHeight = (uint)plan.ScaledHeight,
                InterpolationMode = BitmapInterpolationMode.Fant,
            };

            SoftwareBitmap bitmap;
            try
            {
                // 统一解码为 Bgra8 预乘 alpha、按 EXIF 方向旋转/翻转、色彩管理到 sRGB，并按计划尺寸解码。
                bitmap = await decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,
                    transform,
                    ExifOrientationMode.RespectExifOrientation,
                    ColorManagementMode.ColorManageToSRgb);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new InvalidDataException(
                    "解码失败：图片数据可能已损坏，或系统解码器无法处理该文件。", exception);
            }

            uint frameCount = decoder.FrameCount;
            return new ImageViewerDecodedImage(bitmap, sourceWidth, sourceHeight, plan.IsDownsampled, fileLength, frameCount);
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException or ArgumentException)
        {
            throw new InvalidDataException($"无法读取图片文件：{exception.Message}", exception);
        }
    }
}

/// <summary>
/// 解码结果：已应用 EXIF 方向与色彩转换的显示用 SoftwareBitmap（Bgra8 / Premultiplied），
/// 外加源图方向化后的尺寸、是否降采样、文件大小与帧数。调用方用完后必须 Dispose。
/// </summary>
public sealed class ImageViewerDecodedImage : IDisposable
{
    public ImageViewerDecodedImage(SoftwareBitmap bitmap, uint sourceWidth, uint sourceHeight, bool isDownsampled, long fileLength, uint frameCount)
    {
        Bitmap = bitmap;
        SourceWidth = sourceWidth;
        SourceHeight = sourceHeight;
        IsDownsampled = isDownsampled;
        FileLength = fileLength;
        FrameCount = frameCount;
    }

    /// <summary>解码后的显示位图。宽度/高度为本对象实际解码（降采样、方向化后）的尺寸。</summary>
    public SoftwareBitmap Bitmap { get; }

    /// <summary>源图按 EXIF 方向校正后的宽（像素），用于界面显示原始分辨率。</summary>
    public uint SourceWidth { get; }

    /// <summary>源图按 EXIF 方向校正后的高（像素）。</summary>
    public uint SourceHeight { get; }

    /// <summary>是否因显示上限（单边 8192 / 总像素 16 MP）而降采样解码。</summary>
    public bool IsDownsampled { get; }

    /// <summary>原文件字节数。</summary>
    public long FileLength { get; }

    /// <summary>解码器报告的帧数；大于 1 表示动图或多帧图，本查看器只显示首帧。</summary>
    public uint FrameCount { get; }

    public void Dispose()
    {
        Bitmap.Dispose();
    }
}
