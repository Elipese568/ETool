using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using EliTool.Core.Imaging;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI;
using Windows.Foundation;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace EliTool.Services;

/// <summary>解码后的图片：预乘 alpha 的 BGRA8 像素（逐行、无行填充）与像素尺寸。</summary>
public sealed class AnnotationDecodedImage
{
    public byte[] Pixels { get; init; } = Array.Empty<byte>();

    public int Width { get; init; }

    public int Height { get; init; }
}

/// <summary>一次绘制中叠加在文档之上的临时内容（草稿、被橡皮擦选中的项、待确认裁剪框等）。</summary>
public sealed class AnnotationRenderOptions
{
    /// <summary>马赛克/模糊贴片：键是标注项 Id，值是与该项矩形同尺寸的位图。</summary>
    public IReadOnlyDictionary<Guid, CanvasBitmap>? Patches { get; init; }

    /// <summary>正在拖动、尚未提交的草稿标注。</summary>
    public AnnotationItem? Draft { get; init; }

    /// <summary>橡皮擦本次拖动将删除的标注 Id（绘制时暂时隐藏）。</summary>
    public IReadOnlySet<Guid>? SuppressedIds { get; init; }

    /// <summary>已拖出、等待用户确认的裁剪框（当前文档像素坐标）。</summary>
    public AnnotationCropRect? PendingCrop { get; init; }

    /// <summary>橡皮擦光标位置（源图像素）。</summary>
    public AnnotationPoint? EraserPoint { get; init; }

    public double EraserRadius { get; init; }

    /// <summary>光标圆环的视觉线宽（源图像素），页面按当前缩放传入 1.5 / scale 之类的值。</summary>
    public double EraserOutlineWidth { get; init; } = 1.5d;
}

/// <summary>
/// T14 图片标注的 Win2D 渲染服务：解码（EXIF 方向、sRGB、预乘 BGRA8、内存上限）、
/// 在 CanvasDrawingSession 上按文档坐标绘制（实时预览与导出共用同一套绘制代码），
/// 生成马赛克/模糊贴片，以及按原始像素尺寸导出 PNG。
/// 不访问网络，不写文件（文件由页面选择与写入）。
/// </summary>
public static class ImageAnnotationRenderer
{
    /// <summary>允许导入的最长边（像素）。超过时不自动降采样，直接给出友好错误。</summary>
    public const int MaxImageEdge = 4096;

    /// <summary>允许导入的总像素上限（16 MP）。</summary>
    public const long MaxImagePixels = 16_777_216L;

    /// <summary>编码图片的字节数上限（64 MB），超过时不解码。</summary>
    public const int MaxEncodedImageBytes = 64 * 1024 * 1024;

    public const float DefaultDpi = 96f;

    public const string DefaultFontFamily = "Segoe UI";

    private static readonly CanvasStrokeStyle RoundStrokeStyle = new()
    {
        StartCap = CanvasCapStyle.Round,
        EndCap = CanvasCapStyle.Round,
        LineJoin = CanvasLineJoin.Round
    };

    private static readonly CanvasStrokeStyle DashedStrokeStyle = new()
    {
        DashStyle = CanvasDashStyle.Dash,
        StartCap = CanvasCapStyle.Flat,
        EndCap = CanvasCapStyle.Flat
    };

    /// <summary>把 Windows.UI.Color 转为 Canvas 绘制用的颜色。</summary>
    public static Color ToColor(AnnotationColor color) => Color.FromArgb(color.A, color.R, color.G, color.B);

    /// <summary>
    /// 把编码图片解码为预乘 BGRA8 像素：应用 EXIF 方向并转换到 sRGB。
    /// 编码数据 &gt; 64 MB、像素 &gt; 16 MP、任一边 &gt; 4096 或解码失败时抛 <see cref="InvalidDataException"/>（中文消息）。
    /// </summary>
    public static async Task<AnnotationDecodedImage> DecodeAsync(byte[] encodedBytes)
    {
        if (encodedBytes is null || encodedBytes.Length == 0)
        {
            throw new InvalidDataException("图片数据为空，请重新选择或粘贴图片。");
        }

        if (encodedBytes.Length > MaxEncodedImageBytes)
        {
            throw new InvalidDataException(
                $"图片数据超过 {MaxEncodedImageBytes / (1024 * 1024)} MB 上限，请先缩小或压缩图片。");
        }

        try
        {
            using IRandomAccessStream randomAccess = new MemoryStream(encodedBytes, writable: false).AsRandomAccessStream();
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(randomAccess);
            uint orientedWidth = decoder.OrientedPixelWidth;
            uint orientedHeight = decoder.OrientedPixelHeight;
            if (orientedWidth == 0 || orientedHeight == 0 || orientedWidth > int.MaxValue || orientedHeight > int.MaxValue)
            {
                throw new InvalidDataException("图片的像素尺寸无效，无法加载。");
            }

            if (orientedWidth > MaxImageEdge
                || orientedHeight > MaxImageEdge
                || (ulong)orientedWidth * orientedHeight > (ulong)MaxImagePixels)
            {
                throw new InvalidDataException(
                    $"图片过大（{orientedWidth} × {orientedHeight} 像素）。宽高不得超过 {MaxImageEdge} 像素、总像素不得超过 16 MP；请先缩小图片后再试（本页不会自动降采样）。");
            }

            PixelDataProvider provider = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                new BitmapTransform(),
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.ColorManageToSRgb);
            byte[] pixels = provider.DetachPixelData();
            int width = checked((int)orientedWidth);
            int height = checked((int)orientedHeight);
            if ((ulong)pixels.Length != (ulong)width * (ulong)height * 4UL)
            {
                throw new InvalidDataException("解码得到的像素数据长度与图片尺寸不一致，无法安全加载。");
            }

            return new AnnotationDecodedImage { Pixels = pixels, Width = width, Height = height };
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException($"无法解码图片：格式不受支持、文件已损坏或缺少系统解码器（{exception.Message}）", exception);
        }
    }

    /// <summary>从解码后的像素创建位图（96 DPI，预乘 alpha）。传入 CanvasControl 或已有位图的 Device，保证与绘制设备一致。</summary>
    public static CanvasBitmap CreateBitmap(ICanvasResourceCreator resourceCreator, AnnotationDecodedImage image)
    {
        if (resourceCreator is null)
        {
            throw new ArgumentNullException(nameof(resourceCreator));
        }

        if (image is null)
        {
            throw new ArgumentNullException(nameof(image));
        }

        return CanvasBitmap.CreateFromBytes(
            resourceCreator,
            image.Pixels,
            image.Width,
            image.Height,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            DefaultDpi,
            CanvasAlphaMode.Premultiplied);
    }

    /// <summary>按当前文档像素尺寸在指定设备上创建渲染目标（96 DPI，导出时不缩放）。</summary>
    public static CanvasRenderTarget CreateRenderTarget(CanvasDevice device, AnnotationDocument document) =>
        new(device, (float)document.Width, (float)document.Height, DefaultDpi);

    /// <summary>
    /// 在给定 drawing session 上绘制整张图：先画当前可见区域的原图，再按顺序画标注（裁剪到文档范围）。
    /// 调用方可以预先设置 ds.Transform 来做实时预览缩放；导出时不设置变换，坐标即原始像素。
    /// </summary>
    public static void DrawDocument(
        CanvasDrawingSession drawingSession,
        CanvasBitmap bitmap,
        AnnotationDocument document,
        AnnotationRenderOptions? options = null)
    {
        if (drawingSession is null)
        {
            throw new ArgumentNullException(nameof(drawingSession));
        }

        if (bitmap is null)
        {
            throw new ArgumentNullException(nameof(bitmap));
        }

        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        if (!document.HasImage)
        {
            return;
        }

        var documentBounds = new Rect(0, 0, document.Width, document.Height);
        AnnotationRect sourceRect = document.SourceRect;
        drawingSession.DrawImage(
            bitmap,
            documentBounds,
            new Rect(sourceRect.X, sourceRect.Y, sourceRect.Width, sourceRect.Height));

        IReadOnlyDictionary<Guid, CanvasBitmap>? patches = options?.Patches;
        IReadOnlySet<Guid>? suppressed = options?.SuppressedIds;
        using (drawingSession.CreateLayer(1f, documentBounds))
        {
            foreach (AnnotationItem item in document.Items)
            {
                if (suppressed is not null && suppressed.Contains(item.Id))
                {
                    continue;
                }

                if (item.Kind == AnnotationKind.Mosaic || item.Kind == AnnotationKind.Blur)
                {
                    if (patches is not null && patches.TryGetValue(item.Id, out CanvasBitmap? patch) && patch is not null)
                    {
                        AnnotationRect bounds = item.Bounds;
                        drawingSession.DrawImage(
                            patch,
                            new Rect(bounds.X, bounds.Y, patch.SizeInPixels.Width, patch.SizeInPixels.Height));
                    }

                    continue;
                }

                DrawItem(drawingSession, item);
            }

            if (options?.Draft is { } draft)
            {
                DrawDraft(drawingSession, draft);
            }
        }

        if (options?.PendingCrop is { } pendingCrop)
        {
            DrawCropOverlay(drawingSession, pendingCrop, document);
        }

        if (options?.EraserPoint is { } eraserPoint)
        {
            DrawEraserCursor(drawingSession, eraserPoint, options.EraserRadius, options.EraserOutlineWidth);
        }
    }

    /// <summary>绘制单条已提交的标注（源图像素坐标；矩形/文字/序号/画笔/高亮等）。马赛克/模糊由调用方用贴片绘制。</summary>
    public static void DrawItem(CanvasDrawingSession drawingSession, AnnotationItem item)
    {
        if (drawingSession is null || item is null || item.Points.Count == 0)
        {
            return;
        }

        Color color = ToColor(item.Color);
        float strokeWidth = (float)Math.Max(0.5d, item.StrokeWidth);
        switch (item.Kind)
        {
            case AnnotationKind.Rectangle:
                if (ImageAnnotationGeometry.TryGetRect(item, out AnnotationRect rect))
                {
                    drawingSession.DrawRectangle(ToRect(rect), color, strokeWidth, RoundStrokeStyle);
                }

                break;
            case AnnotationKind.Ellipse:
                if (ImageAnnotationGeometry.TryGetRect(item, out AnnotationRect ellipseRect))
                {
                    drawingSession.DrawEllipse(
                        new Vector2((float)ellipseRect.CenterX, (float)ellipseRect.CenterY),
                        (float)(ellipseRect.Width / 2d),
                        (float)(ellipseRect.Height / 2d),
                        color,
                        strokeWidth,
                        RoundStrokeStyle);
                }

                break;
            case AnnotationKind.Line:
                if (item.Points.Count >= 2)
                {
                    drawingSession.DrawLine(
                        ToVector(item.Points[0]),
                        ToVector(item.Points[item.Points.Count - 1]),
                        color,
                        strokeWidth,
                        RoundStrokeStyle);
                }

                break;
            case AnnotationKind.Arrow:
                if (item.Points.Count >= 2)
                {
                    AnnotationPoint start = item.Points[0];
                    AnnotationPoint end = item.Points[item.Points.Count - 1];
                    drawingSession.DrawLine(ToVector(start), ToVector(end), color, strokeWidth, RoundStrokeStyle);
                    ImageAnnotationGeometry.GetArrowHead(start, end, item.StrokeWidth, out AnnotationPoint left, out AnnotationPoint right);
                    drawingSession.DrawLine(ToVector(end), ToVector(left), color, strokeWidth, RoundStrokeStyle);
                    drawingSession.DrawLine(ToVector(end), ToVector(right), color, strokeWidth, RoundStrokeStyle);
                }

                break;
            case AnnotationKind.Pen:
                DrawPolyline(drawingSession, item.Points, color, strokeWidth, RoundStrokeStyle);
                break;
            case AnnotationKind.Highlight:
                DrawPolyline(
                    drawingSession,
                    item.Points,
                    Color.FromArgb((byte)Math.Clamp(Math.Round(item.Color.A * 0.42d), 24d, 255d), item.Color.R, item.Color.G, item.Color.B),
                    (float)Math.Max(0.5d, ImageAnnotationGeometry.GetHighlightWidth(item)),
                    RoundStrokeStyle);
                break;
            case AnnotationKind.Text:
                DrawTextItem(drawingSession, item);
                break;
            case AnnotationKind.Number:
                DrawNumberItem(drawingSession, item);
                break;
        }
    }

    /// <summary>
    /// 为马赛克/模糊标注生成贴片：从原图像素缓冲区按 <paramref name="sourceRect"/>（当前可见区域在原图中的位置）
    /// 定位标注矩形，调用 Core 的像素算法后创建同尺寸位图。不是马赛克/模糊或区域越界时返回 null。
    /// </summary>
    public static CanvasBitmap? CreateEffectPatch(
        CanvasDevice device,
        AnnotationDecodedImage image,
        AnnotationItem item,
        AnnotationRect sourceRect)
    {
        if (device is null || image is null || item is null)
        {
            return null;
        }

        if (item.Kind != AnnotationKind.Mosaic && item.Kind != AnnotationKind.Blur)
        {
            return null;
        }

        AnnotationRect bounds = item.Bounds;
        if (bounds.IsEmpty)
        {
            return null;
        }

        // 标注创建时已夹取到当时的文档范围；裁剪后文档坐标与 SourceRect 的偏移相加仍是同一块原图区域。
        var requested = new AnnotationRect(bounds.X + sourceRect.X, bounds.Y + sourceRect.Y, bounds.Width, bounds.Height);
        AnnotationCropRect region = ImageAnnotationGeometry.ClampCrop(requested, image.Width, image.Height);
        if (region.IsEmpty)
        {
            return null;
        }

        if (Math.Abs(region.Width - bounds.Width) > 0.01d || Math.Abs(region.Height - bounds.Height) > 0.01d)
        {
            return null;
        }

        byte[] patchPixels = item.Kind == AnnotationKind.Mosaic
            ? ImageAnnotationRaster.CreateMosaicPatch(
                image.Pixels, image.Width, image.Height, region, ImageAnnotationGeometry.GetMosaicBlockSize(item.StrokeWidth))
            : ImageAnnotationRaster.CreateBlurPatch(
                image.Pixels, image.Width, image.Height, region, ImageAnnotationGeometry.GetBlurRadius(item.StrokeWidth));
        return CanvasBitmap.CreateFromBytes(
            device,
            patchPixels,
            region.Width,
            region.Height,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            DefaultDpi,
            CanvasAlphaMode.Premultiplied);
    }

    /// <summary>按当前文档像素尺寸把整张图（原图可见区域 + 全部标注）渲染为 PNG 内存流，流位置已回到 0。</summary>
    public static async Task<InMemoryRandomAccessStream> RenderPngAsync(
        CanvasBitmap bitmap,
        AnnotationDocument document,
        IReadOnlyDictionary<Guid, CanvasBitmap>? patches = null)
    {
        if (bitmap is null)
        {
            throw new ArgumentNullException(nameof(bitmap));
        }

        if (document is null || !document.HasImage)
        {
            throw new InvalidOperationException("尚未导入图片，无法导出。");
        }

        using CanvasRenderTarget target = CreateRenderTarget(bitmap.Device, document);
        using (CanvasDrawingSession drawingSession = target.CreateDrawingSession())
        {
            drawingSession.Clear(Colors.Transparent);
            DrawDocument(drawingSession, bitmap, document, new AnnotationRenderOptions { Patches = patches });
        }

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

    private static void DrawDraft(CanvasDrawingSession drawingSession, AnnotationItem draft)
    {
        if (draft.Kind == AnnotationKind.Mosaic || draft.Kind == AnnotationKind.Blur)
        {
            if (ImageAnnotationGeometry.TryGetRect(draft, out AnnotationRect rect))
            {
                Color accent = ToColor(draft.Color);
                drawingSession.FillRectangle(ToRect(rect), Color.FromArgb(36, accent.R, accent.G, accent.B));
                drawingSession.DrawRectangle(ToRect(rect), accent, 1.5f, DashedStrokeStyle);
            }

            return;
        }

        DrawItem(drawingSession, draft);
    }

    private static void DrawCropOverlay(CanvasDrawingSession drawingSession, AnnotationCropRect crop, AnnotationDocument document)
    {
        if (crop.IsEmpty)
        {
            return;
        }

        var shade = Color.FromArgb(128, 0, 0, 0);
        var cropRect = new Rect(crop.X, crop.Y, crop.Width, crop.Height);
        if (crop.Y > 0)
        {
            drawingSession.FillRectangle(new Rect(0, 0, document.Width, crop.Y), shade);
        }

        if (crop.Y + crop.Height < document.Height)
        {
            drawingSession.FillRectangle(
                new Rect(0, crop.Y + crop.Height, document.Width, document.Height - crop.Y - crop.Height), shade);
        }

        if (crop.X > 0)
        {
            drawingSession.FillRectangle(new Rect(0, crop.Y, crop.X, crop.Height), shade);
        }

        if (crop.X + crop.Width < document.Width)
        {
            drawingSession.FillRectangle(
                new Rect(crop.X + crop.Width, crop.Y, document.Width - crop.X - crop.Width, crop.Height), shade);
        }

        drawingSession.DrawRectangle(cropRect, Color.FromArgb(255, 255, 255, 255), 2f, DashedStrokeStyle);
        drawingSession.DrawRectangle(cropRect, Color.FromArgb(255, 0, 0, 0), 0.75f);
    }

    private static void DrawEraserCursor(CanvasDrawingSession drawingSession, AnnotationPoint point, double radius, double outlineWidth)
    {
        if (radius <= 0d || !point.IsFinite)
        {
            return;
        }

        var center = new Vector2((float)point.X, (float)point.Y);
        float r = (float)radius;
        drawingSession.DrawCircle(center, r, Color.FromArgb(220, 0, 0, 0), (float)Math.Max(0.5d, outlineWidth * 2.4d));
        drawingSession.DrawCircle(center, r, Color.FromArgb(235, 255, 255, 255), (float)Math.Max(0.5d, outlineWidth));
    }

    private static void DrawTextItem(CanvasDrawingSession drawingSession, AnnotationItem item)
    {
        if (string.IsNullOrEmpty(item.Text) || item.FontSize <= 0d)
        {
            return;
        }

        using var format = new CanvasTextFormat
        {
            FontFamily = DefaultFontFamily,
            FontSize = (float)item.FontSize,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = CanvasHorizontalAlignment.Left,
            VerticalAlignment = CanvasVerticalAlignment.Top,
            WordWrapping = CanvasWordWrapping.NoWrap,
        };
        drawingSession.DrawText(item.Text, ToVector(item.Points[0]), ToColor(item.Color), format);
    }

    private static void DrawNumberItem(CanvasDrawingSession drawingSession, AnnotationItem item)
    {
        if (item.FontSize <= 0d)
        {
            return;
        }

        AnnotationPoint center = item.Points[0];
        double radius = ImageAnnotationGeometry.GetNumberRadius(item);
        Color fill = ToColor(item.Color);
        var centerVector = new Vector2((float)center.X, (float)center.Y);
        drawingSession.FillCircle(centerVector, (float)radius, fill);
        drawingSession.DrawCircle(centerVector, (float)radius, Color.FromArgb(90, 0, 0, 0), 1f);

        Color textColor = ((0.299d * item.Color.R) + (0.587d * item.Color.G) + (0.114d * item.Color.B)) > 165d
            ? Color.FromArgb(255, 17, 17, 17)
            : Color.FromArgb(255, 255, 255, 255);
        using var format = new CanvasTextFormat
        {
            FontFamily = DefaultFontFamily,
            FontSize = (float)(item.FontSize * 0.86d),
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            HorizontalAlignment = CanvasHorizontalAlignment.Center,
            VerticalAlignment = CanvasVerticalAlignment.Center,
            WordWrapping = CanvasWordWrapping.NoWrap,
        };
        var textBounds = new Rect(center.X - radius, center.Y - radius, radius * 2d, radius * 2d);
        drawingSession.DrawText(item.Number.ToString(), textBounds, textColor, format);
    }

    private static void DrawPolyline(
        CanvasDrawingSession drawingSession,
        IReadOnlyList<AnnotationPoint> points,
        Color color,
        float strokeWidth,
        CanvasStrokeStyle strokeStyle)
    {
        if (points.Count < 2)
        {
            return;
        }

        using var builder = new CanvasPathBuilder(drawingSession);
        builder.BeginFigure(ToVector(points[0]));
        for (int i = 1; i < points.Count; i++)
        {
            builder.AddLine(ToVector(points[i]));
        }

        builder.EndFigure(CanvasFigureLoop.Open);
        using CanvasGeometry geometry = CanvasGeometry.CreatePath(builder);
        drawingSession.DrawGeometry(geometry, color, strokeWidth, strokeStyle);
    }

    private static Vector2 ToVector(AnnotationPoint point) => new((float)point.X, (float)point.Y);

    private static Rect ToRect(AnnotationRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);
}
