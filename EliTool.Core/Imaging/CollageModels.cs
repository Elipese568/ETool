namespace EliTool.Core.Imaging;

/// <summary>拼图布局模式。</summary>
public enum CollageLayoutMode
{
    /// <summary>垂直排列：所有图片使用统一列宽，自上而下堆叠。</summary>
    Vertical,

    /// <summary>水平排列：所有图片使用统一行高，自左向右排列。</summary>
    Horizontal,

    /// <summary>最多 2 列的网格；图片少于 2 张时按实际张数取列数。</summary>
    Grid2,

    /// <summary>最多 3 列的网格；图片少于 3 张时按实际张数取列数。</summary>
    Grid3,

    /// <summary>最多 4 列的网格；图片少于 4 张时按实际张数取列数。</summary>
    Grid4
}

/// <summary>拼图背景类型。渐变背景由 <see cref="CollagePalette"/> 给出起止颜色。</summary>
public enum CollageBackgroundKind
{
    White,
    Dark,
    Transparent,
    GradientSky,
    GradientSunset,
    GradientEmerald
}

/// <summary>拼图参数校验或布局计算失败的原因。</summary>
public enum CollageErrorCode
{
    None,
    NoImages,
    TooManyImages,
    InvalidImageSize,
    InvalidRotation,
    SourceImageTooLarge,
    TotalSourcePixelsTooLarge,
    InvalidOptions,
    CanvasTooLarge
}

/// <summary>
/// 一张源图片的元数据：原始像素尺寸（已按 EXIF 方向归一化）与用户选择的顺时针旋转角度。
/// 布局只关心尺寸，不持有任何像素或文件句柄。
/// </summary>
public readonly record struct CollageImageSpec(int Width, int Height, int RotationDegrees = 0)
{
    /// <summary>是否为 90°/270° 的直角旋转（旋转后宽高互换）。</summary>
    public bool IsQuarterTurn => RotationDegrees == 90 || RotationDegrees == 270;

    /// <summary>应用旋转后的宽（90°/270° 时为原始高度）。</summary>
    public int EffectiveWidth => IsQuarterTurn ? Height : Width;

    /// <summary>应用旋转后的高（90°/270° 时为原始宽度）。</summary>
    public int EffectiveHeight => IsQuarterTurn ? Width : Height;
}

/// <summary>
/// 拼图选项。默认值：2 列网格、白色背景、间距 12、内边距 20、圆角 12、无阴影。
/// Gap / Padding / CornerRadius 均为画布像素；UI 只提供预设档位，引擎允许 0–上限之间的任意整数以便测试与后续扩展。
/// </summary>
public sealed record CollageOptions
{
    /// <summary>默认选项（不可变实例，可安全共享）。</summary>
    public static CollageOptions Default { get; } = new();

    public CollageLayoutMode Layout { get; init; } = CollageLayoutMode.Grid2;

    public CollageBackgroundKind Background { get; init; } = CollageBackgroundKind.White;

    /// <summary>图片之间的间距（画布像素）。</summary>
    public int Gap { get; init; } = 12;

    /// <summary>画布四边的内边距（画布像素）。</summary>
    public int Padding { get; init; } = 20;

    /// <summary>每张图片的圆角半径（画布像素）；渲染时不超过图片短边的一半。</summary>
    public int CornerRadius { get; init; } = 12;

    /// <summary>是否为每张图片绘制柔和投影。</summary>
    public bool DropShadow { get; init; }
}

/// <summary>整数像素矩形（左上角为原点，Y 轴向下）。</summary>
public readonly record struct CollageRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    /// <summary>两个矩形是否有面积大于 0 的重叠（仅接触边不算重叠）。</summary>
    public bool IntersectsWith(CollageRect other) =>
        X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;

    /// <summary>本矩形是否完整包含 <paramref name="other"/>（含边界接触）。</summary>
    public bool Contains(CollageRect other) =>
        X <= other.X && Y <= other.Y && other.Right <= Right && other.Bottom <= Bottom;
}

/// <summary>
/// 单张图片的布局结果。
/// <see cref="Cell"/> 是布局分配给它的格子（网格模式下为正方形格，垂直/水平模式下就是整张图片的占位）；
/// <see cref="DrawRect"/> 是旋转后图片实际覆盖的矩形，始终位于 Cell 内且保持（旋转后的）宽高比（四舍五入到整数像素）。
/// </summary>
public sealed record CollageSlot(
    int Index,
    CollageRect Cell,
    CollageRect DrawRect,
    int RotationDegrees,
    int SourceWidth,
    int SourceHeight)
{
    /// <summary>旋转后的有效宽（与 DrawRect 的宽高比一致）。</summary>
    public int EffectiveWidth => RotationDegrees is 90 or 270 ? SourceHeight : SourceWidth;

    /// <summary>旋转后的有效高。</summary>
    public int EffectiveHeight => RotationDegrees is 90 or 270 ? SourceWidth : SourceHeight;
}

/// <summary>布局引擎的输出：画布尺寸、每张图片的放置矩形，以及生成它所用的选项。</summary>
public sealed record CollageLayoutResult(
    CollageOptions Options,
    int CanvasWidth,
    int CanvasHeight,
    IReadOnlyList<CollageSlot> Slots)
{
    /// <summary>画布总像素数（宽 × 高）。</summary>
    public long PixelCount => (long)CanvasWidth * CanvasHeight;

    /// <summary>图片张数。</summary>
    public int ImageCount => Slots.Count;
}

/// <summary>拼图布局失败时由 <see cref="CollageLayoutEngine.ComputeLayout"/> 抛出的异常。</summary>
public sealed class CollageLayoutException : Exception
{
    public CollageLayoutException(CollageErrorCode errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>失败原因分类。</summary>
    public CollageErrorCode ErrorCode { get; }
}

/// <summary>背景配色：纯色或渐变起止色。渲染层按此绘制，不参与布局计算。</summary>
public static class CollagePalette
{
    public static bool IsGradient(CollageBackgroundKind background) =>
        background is CollageBackgroundKind.GradientSky or CollageBackgroundKind.GradientSunset or CollageBackgroundKind.GradientEmerald;

    /// <summary>返回背景的起始色（纯色时与结束色相同）与结束色，ARGB。</summary>
    public static (uint StartArgb, uint EndArgb) GetColors(CollageBackgroundKind background) => background switch
    {
        CollageBackgroundKind.White => (0xFFFFFFFF, 0xFFFFFFFF),
        CollageBackgroundKind.Dark => (0xFF1C1C1E, 0xFF1C1C1E),
        CollageBackgroundKind.Transparent => (0x00000000, 0x00000000),
        CollageBackgroundKind.GradientSky => (0xFFB8DCFF, 0xFFF1F9FF),
        CollageBackgroundKind.GradientSunset => (0xFFFFD7A8, 0xFFF5A3B8),
        CollageBackgroundKind.GradientEmerald => (0xFFD8F3DC, 0xFF74C69D),
        _ => (0xFFFFFFFF, 0xFFFFFFFF)
    };
}
