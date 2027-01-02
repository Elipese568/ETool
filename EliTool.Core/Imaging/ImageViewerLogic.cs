using System.Globalization;
using System.IO;

namespace EliTool.Core.Imaging;

/// <summary>
/// 图片查看器的纯逻辑：候选扩展名、同级文件筛选与自然排序、环绕导航、缩放与适配窗口、
/// 解码前的文件大小/像素上限校验与降采样计划，以及文件大小、缩放百分比的格式化。
/// 本类型不访问文件系统、不依赖 UI，可直接单元测试。最终能否显示仍以实际解码是否成功为准。
/// </summary>
public static class ImageViewerLogic
{
    /// <summary>缩放下限：25%。</summary>
    public const double MinZoom = 0.25;

    /// <summary>缩放上限：800%。</summary>
    public const double MaxZoom = 8.0;

    /// <summary>按钮与滚轮每档的缩放倍率。</summary>
    public const double ZoomStepFactor = 1.25;

    /// <summary>允许打开的最大文件大小：128 MB（编码字节，不是解码后的内存）。</summary>
    public const long MaxFileBytes = 128L * 1024 * 1024;

    /// <summary>允许解码的源图单边最大像素。</summary>
    public const int MaxSourceEdge = 16384;

    /// <summary>允许解码的源图最大总像素（约 50 MP）。</summary>
    public const long MaxSourcePixels = 50_000_000;

    /// <summary>降采样后用于显示的单边最大像素。</summary>
    public const int MaxDecodedEdge = 8192;

    /// <summary>降采样后用于显示的最大总像素（约 16 MP，Bgra8 约 64 MB）。</summary>
    public const long MaxDecodedPixels = 16_000_000;

    // 按 Windows WIC 能力列出的候选扩展名，全部小写、带点。最终是否可显示由解码结果决定；
    // SVG、QOI、PNM 等不在候选中。HEIC/AVIF/RAW 等依赖系统已安装的解码器扩展。
    private static readonly string[] CandidateExtensions =
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif",
        ".bmp", ".dib", ".gif", ".ico",
        ".tif", ".tiff", ".webp",
        ".heic", ".heif", ".avif",
        ".jxr", ".wdp", ".hdp",
        ".dng", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".rw2"
    };

    /// <summary>候选扩展名（小写、带点）。文件选择器、目录扫描与界面说明共用这一份清单。</summary>
    public static IReadOnlyList<string> SupportedExtensions { get; } = Array.AsReadOnly(CandidateExtensions);

    /// <summary>仅按扩展名判断候选支持，不访问磁盘；SVG 和未知扩展名返回 false。</summary>
    public static bool IsSupportedImagePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string extension;
        try
        {
            extension = Path.GetExtension(path);
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (string.IsNullOrEmpty(extension))
        {
            return false;
        }

        string lower = extension.ToLowerInvariant();
        for (int i = 0; i < CandidateExtensions.Length; i++)
        {
            if (string.Equals(CandidateExtensions[i], lower, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 过滤出候选图片路径并按文件名自然排序（忽略大小写；纯数字段按数值比较，2 排在 10 前）。
    /// 排序键仅取文件名，同名时以完整路径的序号比较保证确定性；不检查文件是否存在或是目录。
    /// </summary>
    public static List<string> FilterAndSortImagePaths(IEnumerable<string> paths)
    {
        var result = new List<string>();
        if (paths is null)
        {
            return result;
        }

        foreach (string path in paths)
        {
            if (IsSupportedImagePath(path))
            {
                result.Add(path);
            }
        }

        result.Sort(ComparePaths);
        return result;
    }

    private static int ComparePaths(string left, string right)
    {
        string leftName = Path.GetFileName(left);
        string rightName = Path.GetFileName(right);
        int compared = NaturalStringComparer.Instance.Compare(leftName, rightName);
        return compared != 0 ? compared : string.CompareOrdinal(left, right);
    }

    /// <summary>把字节数格式化为 B / KB / MB / GB / TB（最多两位小数，InvariantCulture）。负数返回「—」。</summary>
    public static string FormatFileSize(long bytes)
    {
        if (bytes < 0)
        {
            return "—";
        }

        if (bytes < 1024)
        {
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        string[] units = { "KB", "MB", "GB", "TB" };
        double value = bytes;
        int unitIndex = -1;
        do
        {
            value /= 1024.0;
            unitIndex++;
        }
        while (value >= 1024.0 && unitIndex < units.Length - 1);

        return value.ToString("0.##", CultureInfo.InvariantCulture) + " " + units[unitIndex];
    }

    /// <summary>把缩放系数格式化为整数百分比文本（如 1 → "100%"、0.25 → "25%"）；先 clamp 到 25%–800%。</summary>
    public static string FormatZoomPercent(double zoom)
    {
        double percent = ClampZoom(zoom) * 100.0;
        double rounded = Math.Round(percent, MidpointRounding.AwayFromZero);
        return rounded.ToString("0", CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>把任意缩放系数限制在 25%–800%；NaN 视为 100%，正无穷取上限、负无穷取下限。</summary>
    public static double ClampZoom(double zoom)
    {
        if (double.IsNaN(zoom))
        {
            return 1.0;
        }

        if (double.IsPositiveInfinity(zoom))
        {
            return MaxZoom;
        }

        if (double.IsNegativeInfinity(zoom))
        {
            return MinZoom;
        }

        return Math.Clamp(zoom, MinZoom, MaxZoom);
    }

    /// <summary>在当前缩放上放大一档（×1.25），结果限制在 25%–800%。</summary>
    public static double ZoomIn(double currentZoom)
    {
        return ClampZoom(ClampZoom(currentZoom) * ZoomStepFactor);
    }

    /// <summary>在当前缩放上缩小一档（÷1.25），结果限制在 25%–800%。</summary>
    public static double ZoomOut(double currentZoom)
    {
        return ClampZoom(ClampZoom(currentZoom) / ZoomStepFactor);
    }

    /// <summary>
    /// 「适配窗口」缩放：取视口与图片的较小比例（允许放大到上限），再限制在 25%–800%。
    /// 图片或视口尺寸不是正有限数时返回 100%。
    /// </summary>
    public static double ComputeFitZoom(double pixelWidth, double pixelHeight, double viewportWidth, double viewportHeight)
    {
        if (!IsPositiveFinite(pixelWidth) || !IsPositiveFinite(pixelHeight)
            || !IsPositiveFinite(viewportWidth) || !IsPositiveFinite(viewportHeight))
        {
            return 1.0;
        }

        double scale = Math.Min(viewportWidth / pixelWidth, viewportHeight / pixelHeight);
        return ClampZoom(scale);
    }

    /// <summary>下一张的索引：到末尾后环绕回第 0 张；count ≤ 0 或当前索引越界时返回 -1。</summary>
    public static int NextIndex(int currentIndex, int count)
    {
        if (count <= 0 || currentIndex < 0 || currentIndex >= count)
        {
            return -1;
        }

        return (currentIndex + 1) % count;
    }

    /// <summary>上一张的索引：到第 0 张后再往前环绕到末张；count ≤ 0 或当前索引越界时返回 -1。</summary>
    public static int PreviousIndex(int currentIndex, int count)
    {
        if (count <= 0 || currentIndex < 0 || currentIndex >= count)
        {
            return -1;
        }

        return (currentIndex - 1 + count) % count;
    }

    /// <summary>
    /// 解码前的校验与降采样计划。文件大小、源图单边/总像素超限时拒绝并给出中文原因；
    /// 源图在上限内但超过显示上限时，按等比缩小到单边 ≤ 8192 且总像素 ≤ 16 MP（向下取整）。
    /// </summary>
    public static ImageDecodePlan PlanDecode(long fileBytes, uint sourceWidth, uint sourceHeight)
    {
        if (fileBytes <= 0)
        {
            return ImageDecodePlan.Fail("图片文件为空（0 字节），无法解码。");
        }

        if (fileBytes > MaxFileBytes)
        {
            return ImageDecodePlan.Fail(
                $"文件大小 {FormatFileSize(fileBytes)} 超过 {FormatFileSize(MaxFileBytes)} 上限，未打开，以免占用过多内存。");
        }

        if (sourceWidth == 0 || sourceHeight == 0)
        {
            return ImageDecodePlan.Fail("图片的像素尺寸无效（宽或高为 0），无法解码。");
        }

        if (sourceWidth > MaxSourceEdge || sourceHeight > MaxSourceEdge
            || (ulong)sourceWidth * sourceHeight > (ulong)MaxSourcePixels)
        {
            return ImageDecodePlan.Fail(
                $"图片分辨率 {sourceWidth} × {sourceHeight} 像素超出解码上限（单边 ≤ {MaxSourceEdge} 像素、总像素 ≤ {MaxSourcePixels / 1_000_000} MP），请先缩小图片后再查看。");
        }

        double width = sourceWidth;
        double height = sourceHeight;
        double pixelCount = width * height;
        double scale = 1.0;
        if (width > MaxDecodedEdge)
        {
            scale = Math.Min(scale, MaxDecodedEdge / width);
        }

        if (height > MaxDecodedEdge)
        {
            scale = Math.Min(scale, MaxDecodedEdge / height);
        }

        if (pixelCount > MaxDecodedPixels)
        {
            scale = Math.Min(scale, Math.Sqrt(MaxDecodedPixels / pixelCount));
        }

        if (scale >= 1.0)
        {
            return new ImageDecodePlan(true, (int)sourceWidth, (int)sourceHeight, false, null);
        }

        int scaledWidth = Math.Max(1, (int)Math.Floor(width * scale));
        int scaledHeight = Math.Max(1, (int)Math.Floor(height * scale));
        // 浮点取整后兜底：确保计划尺寸严格落在两个显示上限内。
        while ((long)scaledWidth * scaledHeight > MaxDecodedPixels || scaledWidth > MaxDecodedEdge || scaledHeight > MaxDecodedEdge)
        {
            if (scaledWidth >= scaledHeight && scaledWidth > 1)
            {
                scaledWidth--;
            }
            else if (scaledHeight > 1)
            {
                scaledHeight--;
            }
            else
            {
                break;
            }
        }

        return new ImageDecodePlan(true, scaledWidth, scaledHeight, true, null);
    }

    private static bool IsPositiveFinite(double value)
    {
        return value > 0 && !double.IsNaN(value) && !double.IsInfinity(value);
    }
}

/// <summary>
/// 自然排序比较器：忽略大小写的逐字符比较，连续 ASCII 数字段按数值大小比较（去掉前导零后先比位数再比字典序，
/// 不受整数溢出影响）。数值相同（如 2 与 02）时继续比较后续内容，最终按原始字符串的序号排序，保证顺序确定。
/// </summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    /// <summary>共享实例。</summary>
    public static NaturalStringComparer Instance { get; } = new NaturalStringComparer();

    /// <summary>比较两个字符串；null 排在所有非 null 字符串之前；null 与 null 相等。</summary>
    public int Compare(string x, string y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        int i = 0;
        int j = 0;
        while (i < x.Length && j < y.Length)
        {
            char cx = x[i];
            char cy = y[j];
            bool leftDigit = IsAsciiDigit(cx);
            bool rightDigit = IsAsciiDigit(cy);
            if (leftDigit && rightDigit)
            {
                int leftStart = i;
                while (i < x.Length && IsAsciiDigit(x[i]))
                {
                    i++;
                }

                int rightStart = j;
                while (j < y.Length && IsAsciiDigit(y[j]))
                {
                    j++;
                }

                int leftSignificant = leftStart;
                while (leftSignificant < i - 1 && x[leftSignificant] == '0')
                {
                    leftSignificant++;
                }

                int rightSignificant = rightStart;
                while (rightSignificant < j - 1 && y[rightSignificant] == '0')
                {
                    rightSignificant++;
                }

                int leftLength = i - leftSignificant;
                int rightLength = j - rightSignificant;
                if (leftLength != rightLength)
                {
                    return leftLength < rightLength ? -1 : 1;
                }

                for (int k = 0; k < leftLength; k++)
                {
                    char lx = x[leftSignificant + k];
                    char ly = y[rightSignificant + k];
                    if (lx != ly)
                    {
                        return lx < ly ? -1 : 1;
                    }
                }

                // 数值相同（例如 2 与 02），继续比较后面的内容。
                continue;
            }

            char ux = char.ToUpperInvariant(cx);
            char uy = char.ToUpperInvariant(cy);
            if (ux != uy)
            {
                return ux < uy ? -1 : 1;
            }

            i++;
            j++;
        }

        if (i < x.Length)
        {
            return 1;
        }

        if (j < y.Length)
        {
            return -1;
        }

        // 自然比较完全相等时，用区分大小写/前导零的原始序号作为确定性兜底。
        int ordinal = string.CompareOrdinal(x, y);
        return ordinal < 0 ? -1 : ordinal > 0 ? 1 : 0;
    }

    private static bool IsAsciiDigit(char value)
    {
        return value >= '0' && value <= '9';
    }
}

/// <summary>解码计划：是否允许解码、计划得到的解码尺寸、是否降采样，以及不允许时的中文原因。</summary>
public sealed class ImageDecodePlan
{
    public ImageDecodePlan(bool isAllowed, int scaledWidth, int scaledHeight, bool isDownsampled, string errorMessage)
    {
        IsAllowed = isAllowed;
        ScaledWidth = scaledWidth;
        ScaledHeight = scaledHeight;
        IsDownsampled = isDownsampled;
        ErrorMessage = errorMessage;
    }

    public bool IsAllowed { get; }

    public int ScaledWidth { get; }

    public int ScaledHeight { get; }

    public bool IsDownsampled { get; }

    /// <summary>不允许时的中文原因；允许时为 null。</summary>
    public string ErrorMessage { get; }

    public static ImageDecodePlan Fail(string message)
    {
        return new ImageDecodePlan(false, 0, 0, false, message);
    }
}
