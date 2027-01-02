using System.Globalization;

namespace EliTool.Core.Imaging;

/// <summary>
/// 拼图布局引擎（纯计算，无 UI、无文件 IO）。
/// 输入每张图片的原始像素尺寸与顺时针旋转角度，输出画布像素尺寸和每张图片的 Cell / DrawRect。
///
/// 规则：
/// 1) Vertical：统一列宽 W（各图旋转后最大宽度，按需缩小），每张图按旋转后宽高比换算高度并填满该列；
/// 2) Horizontal：统一行高 H（各图旋转后最大高度，按需缩小），每张图按旋转后宽高比换算宽度并填满该行；
/// 3) Grid2/Grid3/Grid4：最多 2/3/4 列的方格单元，列数 = min(固定列数, 图片张数)，行数 = ceil(n / 列数)；
///    每张图在方格内等比 contain（不裁剪、不拉伸），水平垂直居中；
/// 4) 所有模式都从“自然尺寸”（最大参考边）出发，若画布超过最长边 8000 像素或总像素 3200 万，
///    则对参考边做二分查找取满足上限的最大整数尺寸；gap / padding 始终按用户设定保留；
/// 5) 矩形全部为整数像素；图片按旋转后宽高比缩放（四舍五入，最小 1 像素），保证不重叠、不越界。
/// </summary>
public static class CollageLayoutEngine
{
    /// <summary>首版最多支持的图片张数。</summary>
    public const int MaxImages = 9;

    /// <summary>画布最长边上限（像素）。</summary>
    public const int MaxCanvasEdge = 8000;

    /// <summary>画布总像素上限（3200 万）。</summary>
    public const long MaxCanvasPixels = 32_000_000L;

    /// <summary>单张源图片的像素数上限（1600 万）。</summary>
    public const long MaxImagePixels = 16_000_000L;

    /// <summary>所有源图片的像素数合计上限（9 × 1600 万）。</summary>
    public const long MaxTotalSourcePixels = 144_000_000L;

    /// <summary>单张源图片的单边上限（像素）。</summary>
    public const int MaxSourceEdge = 16384;

    /// <summary>间距允许的最大值（像素）；UI 只提供 <see cref="GapPresets"/>。</summary>
    public const int MaxGap = 256;

    /// <summary>内边距允许的最大值（像素）；UI 只提供 <see cref="PaddingPresets"/>。</summary>
    public const int MaxPadding = 512;

    /// <summary>圆角允许的最大值（像素）；UI 只提供 <see cref="CornerRadiusPresets"/>。</summary>
    public const int MaxCornerRadius = 512;

    /// <summary>界面提供的间距档位（像素）。</summary>
    public static IReadOnlyList<int> GapPresets { get; } = new[] { 0, 8, 12, 20, 32 };

    /// <summary>界面提供的内边距档位（像素）。</summary>
    public static IReadOnlyList<int> PaddingPresets { get; } = new[] { 0, 12, 20, 36, 48 };

    /// <summary>界面提供的圆角档位（像素）。</summary>
    public static IReadOnlyList<int> CornerRadiusPresets { get; } = new[] { 0, 8, 12, 20 };

    /// <summary>全部布局模式（固定顺序，UI 下拉框与测试共用）。</summary>
    public static IReadOnlyList<CollageLayoutMode> AllLayouts { get; } = new[]
    {
        CollageLayoutMode.Vertical,
        CollageLayoutMode.Horizontal,
        CollageLayoutMode.Grid2,
        CollageLayoutMode.Grid3,
        CollageLayoutMode.Grid4
    };

    /// <summary>全部背景类型（固定顺序，UI 下拉框与测试共用）。</summary>
    public static IReadOnlyList<CollageBackgroundKind> AllBackgrounds { get; } = new[]
    {
        CollageBackgroundKind.White,
        CollageBackgroundKind.Dark,
        CollageBackgroundKind.Transparent,
        CollageBackgroundKind.GradientSky,
        CollageBackgroundKind.GradientSunset,
        CollageBackgroundKind.GradientEmerald
    };

    /// <summary>布局模式的中文显示名。</summary>
    public static string GetLayoutDisplayName(CollageLayoutMode layout) => layout switch
    {
        CollageLayoutMode.Vertical => "垂直排列",
        CollageLayoutMode.Horizontal => "水平排列",
        CollageLayoutMode.Grid2 => "2 列网格",
        CollageLayoutMode.Grid3 => "3 列网格",
        CollageLayoutMode.Grid4 => "4 列网格",
        _ => layout.ToString()
    };

    /// <summary>背景类型的中文显示名。</summary>
    public static string GetBackgroundDisplayName(CollageBackgroundKind background) => background switch
    {
        CollageBackgroundKind.White => "白色",
        CollageBackgroundKind.Dark => "深色",
        CollageBackgroundKind.Transparent => "透明",
        CollageBackgroundKind.GradientSky => "天空渐变",
        CollageBackgroundKind.GradientSunset => "日落渐变",
        CollageBackgroundKind.GradientEmerald => "翡翠渐变",
        _ => background.ToString()
    };

    /// <summary>
    /// 返回某布局在给定图片张数下的列数/行数（用于 UI 摘要与测试）。
    /// 网格列数 = min(固定列数, 张数)，行数 = ceil(张数 / 列数)；张数 ≤ 0 时返回 (0, 0)。
    /// </summary>
    public static (int Columns, int Rows) GetGridShape(CollageLayoutMode layout, int imageCount)
    {
        if (imageCount <= 0)
        {
            return (0, 0);
        }

        return layout switch
        {
            CollageLayoutMode.Vertical => (1, imageCount),
            CollageLayoutMode.Horizontal => (imageCount, 1),
            CollageLayoutMode.Grid2 => GridShape(2, imageCount),
            CollageLayoutMode.Grid3 => GridShape(3, imageCount),
            CollageLayoutMode.Grid4 => GridShape(4, imageCount),
            _ => (0, 0)
        };

        static (int Columns, int Rows) GridShape(int maxColumns, int count)
        {
            int columns = Math.Min(maxColumns, count);
            return (columns, (count + columns - 1) / columns);
        }
    }

    /// <summary>校验单张源图片的尺寸、旋转与像素数（不含张数合计）。</summary>
    public static bool TryValidateImageSpec(CollageImageSpec image, out string error)
    {
        error = string.Empty;
        if (image.Width <= 0 || image.Height <= 0)
        {
            error = string.Create(
                CultureInfo.InvariantCulture,
                $"图片尺寸无效（{image.Width} × {image.Height} 像素）；宽和高都必须大于 0。");
            return false;
        }

        if (image.RotationDegrees is not (0 or 90 or 180 or 270))
        {
            error = string.Create(
                CultureInfo.InvariantCulture,
                $"旋转角度只能是 0°、90°、180° 或 270°（当前 {image.RotationDegrees}°）。");
            return false;
        }

        if (image.Width > MaxSourceEdge || image.Height > MaxSourceEdge)
        {
            error = string.Create(
                CultureInfo.InvariantCulture,
                $"图片单边超过 {MaxSourceEdge} 像素上限（{image.Width} × {image.Height} 像素）。");
            return false;
        }

        long pixels = (long)image.Width * image.Height;
        if (pixels > MaxImagePixels)
        {
            error = string.Create(
                CultureInfo.InvariantCulture,
                $"图片像素数超过单张 {FormatMegapixels(MaxImagePixels)} 上限（{image.Width} × {image.Height} = {FormatMegapixels(pixels)}）。");
            return false;
        }

        return true;
    }

    /// <summary>
    /// 尝试计算布局；失败时返回 false，<paramref name="error"/> 为可直接显示给用户的中文说明，
    /// <paramref name="layout"/> 为 null。不会抛出异常。
    /// </summary>
    public static bool TryComputeLayout(
        IReadOnlyList<CollageImageSpec> images,
        CollageOptions options,
        out CollageLayoutResult layout,
        out string error)
    {
        return TryComputeLayout(images, options, out layout, out error, out _);
    }

    /// <summary>同 <see cref="TryComputeLayout(IReadOnlyList{CollageImageSpec}, CollageOptions, out CollageLayoutResult, out string)"/>，并返回错误分类。</summary>
    public static bool TryComputeLayout(
        IReadOnlyList<CollageImageSpec> images,
        CollageOptions options,
        out CollageLayoutResult layout,
        out string error,
        out CollageErrorCode errorCode)
    {
        layout = null!;
        error = string.Empty;
        errorCode = CollageErrorCode.None;

        if (options is null)
        {
            return Fail(CollageErrorCode.InvalidOptions, "拼图选项不能为空。", out error, out errorCode);
        }

        if (images is null || images.Count == 0)
        {
            return Fail(CollageErrorCode.NoImages, "请先添加至少 1 张图片。", out error, out errorCode);
        }

        if (images.Count > MaxImages)
        {
            return Fail(
                CollageErrorCode.TooManyImages,
                string.Create(CultureInfo.InvariantCulture, $"最多支持 {MaxImages} 张图片，当前为 {images.Count} 张；请移除多余的图片后再试。"),
                out error,
                out errorCode);
        }

        if (!Enum.IsDefined(typeof(CollageLayoutMode), options.Layout))
        {
            return Fail(CollageErrorCode.InvalidOptions, "布局模式无效。", out error, out errorCode);
        }

        if (!Enum.IsDefined(typeof(CollageBackgroundKind), options.Background))
        {
            return Fail(CollageErrorCode.InvalidOptions, "背景类型无效。", out error, out errorCode);
        }

        if (options.Gap < 0 || options.Gap > MaxGap)
        {
            return Fail(
                CollageErrorCode.InvalidOptions,
                string.Create(CultureInfo.InvariantCulture, $"间距必须在 0–{MaxGap} 像素之间（当前 {options.Gap}）。"),
                out error,
                out errorCode);
        }

        if (options.Padding < 0 || options.Padding > MaxPadding)
        {
            return Fail(
                CollageErrorCode.InvalidOptions,
                string.Create(CultureInfo.InvariantCulture, $"内边距必须在 0–{MaxPadding} 像素之间（当前 {options.Padding}）。"),
                out error,
                out errorCode);
        }

        if (options.CornerRadius < 0 || options.CornerRadius > MaxCornerRadius)
        {
            return Fail(
                CollageErrorCode.InvalidOptions,
                string.Create(CultureInfo.InvariantCulture, $"圆角必须在 0–{MaxCornerRadius} 像素之间（当前 {options.CornerRadius}）。"),
                out error,
                out errorCode);
        }

        long totalSourcePixels = 0;
        for (int i = 0; i < images.Count; i++)
        {
            CollageImageSpec image = images[i];
            if (image.Width <= 0 || image.Height <= 0)
            {
                return Fail(
                    CollageErrorCode.InvalidImageSize,
                    string.Create(CultureInfo.InvariantCulture, $"第 {i + 1} 张图片的尺寸无效（{image.Width} × {image.Height} 像素）。"),
                    out error,
                    out errorCode);
            }

            if (image.RotationDegrees is not (0 or 90 or 180 or 270))
            {
                return Fail(
                    CollageErrorCode.InvalidRotation,
                    string.Create(CultureInfo.InvariantCulture, $"第 {i + 1} 张图片的旋转角度无效（{image.RotationDegrees}°）；只支持 0°、90°、180°、270°。"),
                    out error,
                    out errorCode);
            }

            long pixels = (long)image.Width * image.Height;
            if (image.Width > MaxSourceEdge || image.Height > MaxSourceEdge || pixels > MaxImagePixels)
            {
                return Fail(
                    CollageErrorCode.SourceImageTooLarge,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"第 {i + 1} 张图片过大（{image.Width} × {image.Height} 像素）；单张上限为 {MaxImagePixels / 1_000_000} MP、单边 {MaxSourceEdge} 像素。"),
                    out error,
                    out errorCode);
            }

            totalSourcePixels += pixels;
        }

        if (totalSourcePixels > MaxTotalSourcePixels)
        {
            return Fail(
                CollageErrorCode.TotalSourcePixelsTooLarge,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"全部图片的像素数合计 {FormatMegapixels(totalSourcePixels)} 超过 {FormatMegapixels(MaxTotalSourcePixels)} 上限；请移除部分图片或先缩小图片。"),
                out error,
                out errorCode);
        }

        if (options.Layout == CollageLayoutMode.Vertical)
        {
            return BuildLinear(images, options, vertical: true, out layout, out error, out errorCode);
        }

        if (options.Layout == CollageLayoutMode.Horizontal)
        {
            return BuildLinear(images, options, vertical: false, out layout, out error, out errorCode);
        }

        return BuildGrid(images, options, out layout, out error, out errorCode);
    }

    /// <summary>
    /// 计算布局；失败时抛出带中文说明的 <see cref="CollageLayoutException"/>。
    /// 已知输入合法且想直接拿结果时使用；UI 路径建议用 TryComputeLayout。
    /// </summary>
    public static CollageLayoutResult ComputeLayout(IReadOnlyList<CollageImageSpec> images, CollageOptions options)
    {
        if (TryComputeLayout(images, options, out CollageLayoutResult layout, out string error, out CollageErrorCode errorCode))
        {
            return layout;
        }

        throw new CollageLayoutException(errorCode, error);
    }

    private static bool BuildLinear(
        IReadOnlyList<CollageImageSpec> images,
        CollageOptions options,
        bool vertical,
        out CollageLayoutResult layout,
        out string error,
        out CollageErrorCode errorCode)
    {
        layout = null!;
        error = string.Empty;
        errorCode = CollageErrorCode.None;

        int count = images.Count;
        int gap = options.Gap;
        int padding = options.Padding;

        int natural = 0;
        for (int i = 0; i < count; i++)
        {
            CollageImageSpec image = images[i];
            natural = Math.Max(natural, vertical ? image.EffectiveWidth : image.EffectiveHeight);
        }

        int maxReference = MaxCanvasEdge - (2 * padding);
        if (maxReference < 1)
        {
            return Fail(CollageErrorCode.CanvasTooLarge, CanvasTooLargeMessage(options), out error, out errorCode);
        }

        int upper = Math.Min(natural, maxReference);
        int best = FindLargestFitting(upper, Fits);
        if (best <= 0)
        {
            return Fail(CollageErrorCode.CanvasTooLarge, CanvasTooLargeMessage(options), out error, out errorCode);
        }

        var slots = new List<CollageSlot>(count);
        int cursor = padding;
        int totalAlong = 0;
        for (int i = 0; i < count; i++)
        {
            CollageImageSpec image = images[i];
            if (vertical)
            {
                int height = ScaleDimension(best, image.EffectiveHeight, image.EffectiveWidth);
                var cell = new CollageRect(padding, cursor, best, height);
                slots.Add(new CollageSlot(i, cell, cell, image.RotationDegrees, image.Width, image.Height));
                cursor += height + gap;
                totalAlong += height;
            }
            else
            {
                int width = ScaleDimension(best, image.EffectiveWidth, image.EffectiveHeight);
                var cell = new CollageRect(cursor, padding, width, best);
                slots.Add(new CollageSlot(i, cell, cell, image.RotationDegrees, image.Width, image.Height));
                cursor += width + gap;
                totalAlong += width;
            }
        }

        int along = 2 * padding + totalAlong + gap * (count - 1);
        int across = 2 * padding + best;
        layout = new CollageLayoutResult(
            options,
            vertical ? across : along,
            vertical ? along : across,
            slots);
        return true;

        bool Fits(int reference)
        {
            long length = 2L * padding + (long)gap * (count - 1);
            for (int i = 0; i < count; i++)
            {
                CollageImageSpec image = images[i];
                length += vertical
                    ? ScaleDimension(reference, image.EffectiveHeight, image.EffectiveWidth)
                    : ScaleDimension(reference, image.EffectiveWidth, image.EffectiveHeight);
                if (length > MaxCanvasEdge)
                {
                    return false;
                }
            }

            long breadth = 2L * padding + reference;
            return breadth <= MaxCanvasEdge
                && length <= MaxCanvasEdge
                && breadth * length <= MaxCanvasPixels;
        }
    }

    private static bool BuildGrid(
        IReadOnlyList<CollageImageSpec> images,
        CollageOptions options,
        out CollageLayoutResult layout,
        out string error,
        out CollageErrorCode errorCode)
    {
        layout = null!;
        error = string.Empty;
        errorCode = CollageErrorCode.None;

        int count = images.Count;
        int gap = options.Gap;
        int padding = options.Padding;
        int requestedColumns = options.Layout switch
        {
            CollageLayoutMode.Grid2 => 2,
            CollageLayoutMode.Grid3 => 3,
            CollageLayoutMode.Grid4 => 4,
            _ => 1
        };

        int columns = Math.Min(requestedColumns, count);
        int rows = (count + columns - 1) / columns;

        int natural = 0;
        for (int i = 0; i < count; i++)
        {
            CollageImageSpec image = images[i];
            natural = Math.Max(natural, Math.Max(image.EffectiveWidth, image.EffectiveHeight));
        }

        long maxByWidth = (MaxCanvasEdge - 2L * padding - (long)gap * (columns - 1)) / columns;
        long maxByHeight = (MaxCanvasEdge - 2L * padding - (long)gap * (rows - 1)) / rows;
        long maxCell = Math.Min(maxByWidth, maxByHeight);
        if (maxCell < 1)
        {
            return Fail(CollageErrorCode.CanvasTooLarge, CanvasTooLargeMessage(options), out error, out errorCode);
        }

        int upper = (int)Math.Min(natural, maxCell);
        int best = FindLargestFitting(upper, Fits);
        if (best <= 0)
        {
            return Fail(CollageErrorCode.CanvasTooLarge, CanvasTooLargeMessage(options), out error, out errorCode);
        }

        var slots = new List<CollageSlot>(count);
        for (int i = 0; i < count; i++)
        {
            int row = i / columns;
            int column = i % columns;
            var cell = new CollageRect(
                padding + column * (best + gap),
                padding + row * (best + gap),
                best,
                best);

            CollageImageSpec image = images[i];
            int width;
            int height;
            if (image.EffectiveWidth >= image.EffectiveHeight)
            {
                width = best;
                height = ScaleDimension(best, image.EffectiveHeight, image.EffectiveWidth);
            }
            else
            {
                height = best;
                width = ScaleDimension(best, image.EffectiveWidth, image.EffectiveHeight);
            }

            width = Math.Min(width, best);
            height = Math.Min(height, best);
            var drawRect = new CollageRect(
                cell.X + ((best - width) / 2),
                cell.Y + ((best - height) / 2),
                width,
                height);
            slots.Add(new CollageSlot(i, cell, drawRect, image.RotationDegrees, image.Width, image.Height));
        }

        int canvasWidth = 2 * padding + columns * best + gap * (columns - 1);
        int canvasHeight = 2 * padding + rows * best + gap * (rows - 1);
        layout = new CollageLayoutResult(options, canvasWidth, canvasHeight, slots);
        return true;

        bool Fits(int cell)
        {
            long width = 2L * padding + (long)columns * cell + (long)gap * (columns - 1);
            long height = 2L * padding + (long)rows * cell + (long)gap * (rows - 1);
            return width <= MaxCanvasEdge
                && height <= MaxCanvasEdge
                && width * height <= MaxCanvasPixels;
        }
    }

    /// <summary>
    /// 按旋转后的宽高比，把参考边换算为另一条边：round(reference × numerator / denominator)，最小 1。
    /// 使用整数四舍五入（0.5 向上），对 reference 单调不减。
    /// </summary>
    private static int ScaleDimension(int reference, int numerator, int denominator)
    {
        long scaled = (long)reference * numerator;
        long rounded = (2 * scaled + denominator) / (2L * denominator);
        if (rounded < 1)
        {
            rounded = 1;
        }

        return rounded > int.MaxValue ? int.MaxValue : (int)rounded;
    }

    /// <summary>在 [1, upper] 中二分查找使 fits 为 true 的最大整数；fits 必须随参数增大单调不增。</summary>
    private static int FindLargestFitting(int upper, Func<int, bool> fits)
    {
        int low = 1;
        int high = upper;
        int best = 0;
        while (low <= high)
        {
            int middle = low + ((high - low) / 2);
            if (fits(middle))
            {
                best = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return best;
    }

    private static string CanvasTooLargeMessage(CollageOptions options) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"在 {options.Gap} px 间距、{options.Padding} px 内边距下，无法把画布控制在最长边 {MaxCanvasEdge} 像素、总像素 {FormatMegapixels(MaxCanvasPixels)} 以内；请减小间距或内边距，或移除部分图片。");

    private static string FormatMegapixels(long pixels) =>
        (pixels / 1_000_000.0).ToString("0.0", CultureInfo.InvariantCulture) + " MP";

    private static bool Fail(
        CollageErrorCode code,
        string message,
        out string error,
        out CollageErrorCode errorCode)
    {
        error = message;
        errorCode = code;
        return false;
    }
}
