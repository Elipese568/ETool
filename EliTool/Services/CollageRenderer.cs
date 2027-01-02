using System.IO;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using EliTool.Core.Imaging;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI;

namespace EliTool.Services;

/// <summary>
/// 添加图片时解码得到的预览数据：原始像素尺寸（已按 EXIF 方向归一化）、
/// 最长边不超过 <see cref="CollageRenderer.PreviewMaxEdge"/> 的预览位图，以及列表用缩略图。
/// 导出时才按需重新解码原图，因此这里不保留全尺寸位图。
/// </summary>
public sealed record CollagePreviewImage(int PixelWidth, int PixelHeight, CanvasBitmap Bitmap, BitmapImage Thumbnail);

/// <summary>
/// 拼图渲染层（Win2D）：解码预览、实时绘制、按 DrawRect 重新解码并合成 PNG。
/// 所有绘制都按布局引擎给出的整数矩形等比缩放；预览与导出共用同一套绘制代码，保证所见即所得。
/// 不联网、不写原图；导出目标由调用方用文件选择器指定。
/// </summary>
public static class CollageRenderer
{
    /// <summary>预览位图的最长边上限（像素）；预览画布约 1000 DIP 宽，1280 足够清晰且内存可控。</summary>
    public const int PreviewMaxEdge = 1280;

    /// <summary>列表缩略图的解码宽度（像素）。</summary>
    public const int ThumbnailDecodeWidth = 160;

    /// <summary>单张图片编码数据的大小上限（32 MB）。</summary>
    public const int MaxEncodedBytes = 32 * 1024 * 1024;

    // ------------------------------------------------------------ 解码与预览

    /// <summary>
    /// 读取一个本地图片文件：先按 32 MB 编码上限与 16 MP 像素上限检查，再按 EXIF 方向归一化解码；
    /// 成功后返回预览位图（最长边 ≤ 1280）、缩略图与原始尺寸。失败抛出带中文说明的 InvalidDataException。
    /// 必须在 UI 线程调用（会创建 BitmapImage）。
    /// </summary>
    public static async Task<CollagePreviewImage> LoadPreviewAsync(StorageFile file, CanvasDevice device)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(device);

        byte[] encoded = await ReadEncodedBytesAsync(file);
        using IRandomAccessStream randomAccess = new MemoryStream(encoded, writable: false).AsRandomAccessStream();
        BitmapDecoder decoder = await CreateDecoderAsync(randomAccess);
        (int width, int height) = ReadOrientedSize(decoder);
        if (!CollageLayoutEngine.TryValidateImageSpec(new CollageImageSpec(width, height), out string error))
        {
            throw new InvalidDataException(error);
        }

        CanvasBitmap preview = await DecodeAndScaleAsync(decoder, device, width, height);
        try
        {
            BitmapImage thumbnail = new() { DecodePixelWidth = ThumbnailDecodeWidth };
            using IRandomAccessStream thumbnailStream = new MemoryStream(encoded, writable: false).AsRandomAccessStream();
            await thumbnail.SetSourceAsync(thumbnailStream);
            return new CollagePreviewImage(width, height, preview, thumbnail);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            preview.Dispose();
            throw new InvalidDataException("无法生成缩略图：图片格式可能不受支持。", exception);
        }
    }

    /// <summary>完整解码（EXIF 方向归一化、BGRA8 预乘、sRGB），再在 GPU 上缩到预览尺寸；不保留全尺寸位图。</summary>
    private static async Task<CanvasBitmap> DecodeAndScaleAsync(BitmapDecoder decoder, CanvasDevice device, int width, int height)
    {
        CanvasBitmap full = await DecodeFullAsync(decoder, device, width, height);
        double scale = Math.Min(1.0, (double)PreviewMaxEdge / Math.Max(width, height));
        int previewWidth = Math.Max(1, (int)Math.Round(width * scale));
        int previewHeight = Math.Max(1, (int)Math.Round(height * scale));
        if (previewWidth >= width && previewHeight >= height)
        {
            return full;
        }

        CanvasRenderTarget preview = new(device, previewWidth, previewHeight, 96f);
        try
        {
            using (CanvasDrawingSession session = preview.CreateDrawingSession())
            {
                session.Clear(Color.FromArgb(0, 0, 0, 0));
                session.DrawImage(
                    full,
                    new Rect(0, 0, previewWidth, previewHeight),
                    full.Bounds,
                    1f,
                    CanvasImageInterpolation.HighQualityCubic);
            }

            return preview;
        }
        catch
        {
            preview.Dispose();
            throw;
        }
        finally
        {
            full.Dispose();
        }
    }

    private static async Task<CanvasBitmap> DecodeFullAsync(BitmapDecoder decoder, CanvasDevice device, int width, int height)
    {
        try
        {
            using SoftwareBitmap software = await decoder.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                new BitmapTransform(),
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.ColorManageToSRgb);
            if (software.PixelWidth <= 0 || software.PixelHeight <= 0)
            {
                throw new InvalidDataException("图片的像素尺寸为 0，无法解码。");
            }

            return CanvasBitmap.CreateFromSoftwareBitmap(device, software);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not InvalidDataException)
        {
            throw new InvalidDataException("无法解码图片：格式不受支持、文件已损坏或缺少解码器。", exception);
        }
    }

    private static async Task<BitmapDecoder> CreateDecoderAsync(IRandomAccessStream stream)
    {
        try
        {
            return await BitmapDecoder.CreateAsync(stream);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new InvalidDataException("无法识别图片格式：文件可能已损坏，或系统缺少对应的解码器。", exception);
        }
    }

    private static (int Width, int Height) ReadOrientedSize(BitmapDecoder decoder)
    {
        uint width = decoder.OrientedPixelWidth;
        uint height = decoder.OrientedPixelHeight;
        if (width == 0 || height == 0)
        {
            throw new InvalidDataException("图片的像素尺寸为 0，无法添加。");
        }

        if (width > int.MaxValue || height > int.MaxValue)
        {
            throw new InvalidDataException("图片尺寸超出支持范围。");
        }

        return ((int)width, (int)height);
    }

    /// <summary>逐块读取编码数据并检查 32 MB 上限；不会把超限内容整体读入内存。</summary>
    private static async Task<byte[]> ReadEncodedBytesAsync(StorageFile file)
    {
        using IRandomAccessStreamWithContentType stream = await file.OpenReadAsync();
        using Stream netStream = stream.AsStreamForRead();
        using var memory = new MemoryStream();
        byte[] buffer = new byte[81920];
        while (true)
        {
            int read = await netStream.ReadAsync(buffer.AsMemory(0, buffer.Length));
            if (read <= 0)
            {
                break;
            }

            if (memory.Length + read > MaxEncodedBytes)
            {
                throw new InvalidDataException(
                    $"图片文件超过 {MaxEncodedBytes / (1024 * 1024)} MB 上限，请先缩小或压缩图片后再添加。");
            }

            memory.Write(buffer, 0, read);
        }

        if (memory.Length == 0)
        {
            throw new InvalidDataException("图片文件为空。");
        }

        return memory.ToArray();
    }

    // ------------------------------------------------------------ 实时预览（CanvasControl）

    /// <summary>
    /// 在 <paramref name="destination"/> 内等比居中绘制整张拼图（透明背景在预览时显示棋盘格）。
    /// 布局矩形按同一比例缩放到 destination；预览与导出使用相同的背景、圆角、阴影与旋转绘制代码。
    /// 只读取 bitmaps，不修改或释放它们；调用方负责异常处理。
    /// </summary>
    public static void Draw(
        CanvasDrawingSession session,
        Rect destination,
        CollageLayoutResult layout,
        IReadOnlyList<CanvasBitmap> bitmaps,
        bool isPreview)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(bitmaps);
        if (layout.CanvasWidth <= 0 || layout.CanvasHeight <= 0 || destination.Width <= 0 || destination.Height <= 0)
        {
            return;
        }

        double fit = Math.Min(destination.Width / layout.CanvasWidth, destination.Height / layout.CanvasHeight);
        if (fit <= 0 || double.IsNaN(fit) || double.IsInfinity(fit))
        {
            return;
        }

        float scale = (float)fit;
        double width = layout.CanvasWidth * fit;
        double height = layout.CanvasHeight * fit;
        double left = destination.X + ((destination.Width - width) / 2.0);
        double top = destination.Y + ((destination.Height - height) / 2.0);
        var canvasRect = new Rect(left, top, width, height);
        CollageOptions options = layout.Options;

        // 画布以外的阴影/模糊不允许溢出，预览与导出（渲染目标天然裁剪）保持一致。
        using (session.CreateLayer(1f, canvasRect))
        {
            DrawBackground(session, canvasRect, options.Background, isPreview, scale);

            int count = Math.Min(layout.Slots.Count, bitmaps.Count);
            for (int i = 0; i < count; i++)
            {
                CanvasBitmap? bitmap = bitmaps[i];
                if (bitmap is null)
                {
                    continue;
                }

                CollageSlot slot = layout.Slots[i];
                var rect = new Rect(
                    left + (slot.DrawRect.X * fit),
                    top + (slot.DrawRect.Y * fit),
                    slot.DrawRect.Width * fit,
                    slot.DrawRect.Height * fit);
                DrawSlot(session, rect, slot.RotationDegrees, bitmap, options.CornerRadius * scale, options.DropShadow, scale);
            }
        }
    }

    private static void DrawBackground(CanvasDrawingSession session, Rect rect, CollageBackgroundKind background, bool isPreview, float scale)
    {
        switch (background)
        {
            case CollageBackgroundKind.White:
                session.FillRectangle(rect, Color.FromArgb(255, 255, 255, 255));
                break;
            case CollageBackgroundKind.Dark:
                session.FillRectangle(rect, Color.FromArgb(255, 28, 28, 30));
                break;
            case CollageBackgroundKind.Transparent:
                if (isPreview)
                {
                    DrawTransparencyChecker(session, rect, scale);
                }

                break;
            default:
                (uint startArgb, uint endArgb) = CollagePalette.GetColors(background);
                using (var brush = new CanvasLinearGradientBrush(session, ToColor(startArgb), ToColor(endArgb))
                {
                    StartPoint = new Vector2((float)rect.Left, (float)rect.Top),
                    EndPoint = new Vector2((float)rect.Left, (float)rect.Bottom)
                })
                {
                    session.FillRectangle(rect, brush);
                }

                break;
        }
    }

    /// <summary>透明背景的预览棋盘格；导出时透明区域保持 alpha = 0，不绘制棋盘格。</summary>
    private static void DrawTransparencyChecker(CanvasDrawingSession session, Rect rect, float scale)
    {
        const double minimumCell = 8.0;
        double cell = Math.Max(minimumCell, 12.0 * scale);
        Color light = Color.FromArgb(255, 246, 246, 246);
        Color dark = Color.FromArgb(255, 220, 220, 220);
        session.FillRectangle(rect, light);
        int columns = (int)Math.Ceiling(rect.Width / cell);
        int rows = (int)Math.Ceiling(rect.Height / cell);
        for (int row = 0; row < rows; row++)
        {
            for (int column = row % 2; column < columns; column += 2)
            {
                double x = rect.X + (column * cell);
                double y = rect.Y + (row * cell);
                double width = Math.Min(cell, rect.Right - x);
                double height = Math.Min(cell, rect.Bottom - y);
                if (width > 0 && height > 0)
                {
                    session.FillRectangle((float)x, (float)y, (float)width, (float)height, dark);
                }
            }
        }
    }

    private static void DrawSlot(
        CanvasDrawingSession session,
        Rect rect,
        int rotationDegrees,
        CanvasBitmap bitmap,
        float cornerRadius,
        bool dropShadow,
        float scale)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        float radius = (float)Math.Min(Math.Max(cornerRadius, 0f), Math.Min(rect.Width, rect.Height) / 2.0);
        var center = new Vector2((float)(rect.X + (rect.Width / 2.0)), (float)(rect.Y + (rect.Height / 2.0)));
        bool quarterTurn = rotationDegrees is 90 or 270;

        // 90°/270°：先把目标矩形按中心旋转还原为未旋转的宽高，再绕中心旋转回来，最终正好覆盖 rect。
        Rect unrotatedRect = quarterTurn
            ? new Rect(center.X - (rect.Height / 2.0), center.Y - (rect.Width / 2.0), rect.Height, rect.Width)
            : rect;

        Matrix3x2 baseTransform = session.Transform;
        if (dropShadow)
        {
            DrawDropShadow(session, rect, radius, scale);
        }

        session.Transform = Matrix3x2.CreateRotation((float)(rotationDegrees * Math.PI / 180.0), center) * baseTransform;
        if (radius > 0.25f)
        {
            using CanvasGeometry geometry = CanvasGeometry.CreateRoundedRectangle(session, unrotatedRect, radius, radius);
            using (session.CreateLayer(1f, geometry))
            {
                session.DrawImage(bitmap, unrotatedRect, bitmap.Bounds, 1f, CanvasImageInterpolation.HighQualityCubic);
            }
        }
        else
        {
            session.DrawImage(bitmap, unrotatedRect, bitmap.Bounds, 1f, CanvasImageInterpolation.HighQualityCubic);
        }

        session.Transform = baseTransform;
    }

    /// <summary>用圆角矩形剪影 + ShadowEffect 绘制柔和投影；阴影超出画布的部分由图层/渲染目标裁剪。</summary>
    private static void DrawDropShadow(CanvasDrawingSession session, Rect rect, float radius, float scale)
    {
        float blur = Math.Max(1.5f, 9f * scale);
        float offsetY = Math.Max(1f, 5f * scale);
        using var silhouette = new CanvasCommandList(session.Device);
        using (CanvasDrawingSession listSession = silhouette.CreateDrawingSession())
        {
            listSession.FillRoundedRectangle(new Rect(0, 0, rect.Width, rect.Height), radius, radius, Color.FromArgb(255, 0, 0, 0));
        }

        using var shadow = new ShadowEffect
        {
            Source = silhouette,
            BlurAmount = blur,
            ShadowColor = Color.FromArgb(110, 0, 0, 0)
        };

        Matrix3x2 baseTransform = session.Transform;
        session.Transform = Matrix3x2.CreateTranslation((float)rect.X, (float)(rect.Y + offsetY)) * baseTransform;
        session.DrawImage(shadow);
        session.Transform = baseTransform;
    }

    private static Color ToColor(uint argb) => Color.FromArgb(
        (byte)(argb >> 24),
        (byte)(argb >> 16),
        (byte)(argb >> 8),
        (byte)argb);

    // ------------------------------------------------------------ 导出

    /// <summary>
    /// 按布局合成整张拼图并返回渲染目标（调用方负责 Dispose）。
    /// 导出前重新校验画布上限；每张图片都在导出时从原文件重新解码（按 EXIF 归一化），
    /// 不依赖预览位图；某张源文件在添加后发生变化（尺寸不同）会抛出带中文说明的 InvalidDataException。
    /// 逐张绘制、逐张释放：峰值内存 ≈ 目标画布 + 单张源图。
    /// </summary>
    public static async Task<CanvasRenderTarget> RenderToTargetAsync(
        CanvasDevice device,
        CollageLayoutResult layout,
        IReadOnlyList<StorageFile> sourceFiles,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(sourceFiles);
        if (sourceFiles.Count != layout.Slots.Count)
        {
            throw new ArgumentException("图片文件数量与布局槽位数量不一致。", nameof(sourceFiles));
        }

        if (layout.CanvasWidth <= 0
            || layout.CanvasHeight <= 0
            || layout.CanvasWidth > CollageLayoutEngine.MaxCanvasEdge
            || layout.CanvasHeight > CollageLayoutEngine.MaxCanvasEdge
            || layout.PixelCount > CollageLayoutEngine.MaxCanvasPixels)
        {
            throw new InvalidDataException(
                $"画布 {layout.CanvasWidth} × {layout.CanvasHeight} 像素超出上限（最长边 {CollageLayoutEngine.MaxCanvasEdge} 像素、总像素 3200 万），已拒绝导出。");
        }

        CollageOptions options = layout.Options;
        var target = new CanvasRenderTarget(device, layout.CanvasWidth, layout.CanvasHeight, 96f);
        try
        {
            var fullRect = new Rect(0, 0, layout.CanvasWidth, layout.CanvasHeight);

            // 第一段会话：清空为透明并绘制背景。渲染目标的后续绘制会话不会自动清空内容。
            using (CanvasDrawingSession session = target.CreateDrawingSession())
            {
                session.Clear(Color.FromArgb(0, 0, 0, 0));
                using (session.CreateLayer(1f, fullRect))
                {
                    DrawBackground(session, fullRect, options.Background, isPreview: false, scale: 1f);
                }
            }

            // 逐张解码 + 单独会话绘制，确保在释放源位图前这一批绘制命令已经提交。
            for (int i = 0; i < layout.Slots.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                CollageSlot slot = layout.Slots[i];
                StorageFile file = sourceFiles[i];
                using CanvasBitmap bitmap = await DecodeForExportAsync(file, slot, device);
                cancellationToken.ThrowIfCancellationRequested();
                using (CanvasDrawingSession session = target.CreateDrawingSession())
                {
                    var rect = new Rect(slot.DrawRect.X, slot.DrawRect.Y, slot.DrawRect.Width, slot.DrawRect.Height);
                    DrawSlot(session, rect, slot.RotationDegrees, bitmap, options.CornerRadius, options.DropShadow, 1f);
                }
            }

            return target;
        }
        catch
        {
            target.Dispose();
            throw;
        }
    }

    /// <summary>导出时按原文件重新解码一张图片；尺寸必须与添加时一致，否则说明源文件已被修改。</summary>
    private static async Task<CanvasBitmap> DecodeForExportAsync(StorageFile file, CollageSlot slot, CanvasDevice device)
    {
        try
        {
            using IRandomAccessStream stream = await file.OpenReadAsync();
            BitmapDecoder decoder = await CreateDecoderAsync(stream);
            (int width, int height) = ReadOrientedSize(decoder);
            // 与添加时的原始（未旋转）尺寸比较；slot.Effective* 是用户旋转后的尺寸，不能用来判断源文件是否变化。
            if (width != slot.SourceWidth || height != slot.SourceHeight)
            {
                throw new InvalidDataException(
                    $"“{file.Name}”在添加后发生了变化（当前 {width} × {height}，添加时 {slot.SourceWidth} × {slot.SourceHeight}）；请移除后重新添加。");
            }

            return await DecodeFullAsync(decoder, device, width, height);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"无法读取“{file.Name}”：文件可能已被移动、删除或无权访问。", exception);
        }
    }

    /// <summary>把渲染目标编码为 PNG 写入内存流（位置归零），供剪贴板使用；调用方负责释放返回的流。</summary>
    public static async Task<InMemoryRandomAccessStream> EncodePngAsync(CanvasRenderTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var stream = new InMemoryRandomAccessStream();
        try
        {
            await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
            stream.Seek(0);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>把渲染目标以 PNG 写入用户选定的文件（截断后重写，不触碰任何原图）。</summary>
    public static async Task SavePngAsync(CanvasRenderTarget target, StorageFile file)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(file);
        using IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.ReadWrite);
        stream.Size = 0;
        await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
        await stream.FlushAsync();
    }
}
