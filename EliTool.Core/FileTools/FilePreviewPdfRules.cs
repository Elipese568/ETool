#nullable enable

namespace EliTool.Core.FileTools;

/// <summary>
/// PDF 预览的纯策略：文件大小上限、页数上限、逐页渲染宽度计算，以及加载失败的中文原因归类。
/// 不依赖 Windows.Data.Pdf，可在 EliTool.Core 单元测试中直接覆盖。
/// </summary>
public static class FilePreviewPdfRules
{
    /// <summary>允许预览的 PDF 文件大小上限：100 MB。</summary>
    public const long MaxFileBytes = 100L * 1024 * 1024;

    /// <summary>允许预览的最大页数。</summary>
    public const int MaxPages = 100;

    /// <summary>单页渲染的最大像素宽度（等比缩放，不放大到超过页面宽度）。</summary>
    public const int MaxRenderWidth = 1600;

    /// <summary>页面宽度未知或无效时使用的渲染宽度。</summary>
    public const int DefaultRenderWidth = 960;

    /// <summary>页面 DIP 宽度到渲染像素的倍率（约 144 DPI，文字更清晰）。</summary>
    public const double RenderScale = 1.5;

    /// <summary>PDF 受密码保护（已加密）时的中文提示。</summary>
    public const string PasswordProtectedMessage =
        "该 PDF 已加密（受密码保护或使用了不支持的加密方式），无法预览。请先用其它工具解除加密后再试。";

    /// <summary>PDF 损坏、不是有效 PDF 或格式不受支持时的中文提示。</summary>
    public const string InvalidPdfMessage =
        "无法读取此 PDF：文件可能已损坏、不是有效的 PDF，或使用了不支持的格式。";

    /// <summary>校验文件大小；合法时返回 null，否则返回中文提示。</summary>
    public static string? ValidateFileSize(long fileSizeBytes)
    {
        if (fileSizeBytes <= 0)
        {
            return "PDF 文件为空（0 字节），没有可预览的内容。";
        }

        if (fileSizeBytes > MaxFileBytes)
        {
            return $"PDF 文件超过 {MaxFileBytes / (1024 * 1024)} MB 上限，无法预览。";
        }

        return null;
    }

    /// <summary>校验页数；合法时返回 null，否则返回中文提示。</summary>
    public static string? ValidatePageCount(int pageCount)
    {
        if (pageCount <= 0)
        {
            return "PDF 没有可显示的页面，文件可能已损坏。";
        }

        if (pageCount > MaxPages)
        {
            return $"该 PDF 共有 {pageCount} 页，超过 {MaxPages} 页的预览上限，无法打开。";
        }

        return null;
    }

    /// <summary>同时校验文件大小与页数；合法时返回 null。</summary>
    public static string? Validate(long fileSizeBytes, int pageCount)
    {
        return ValidateFileSize(fileSizeBytes) ?? ValidatePageCount(pageCount);
    }

    /// <summary>
    /// 按页面 DIP 宽度计算渲染像素宽度：宽度 × 1.5，向上取整，限制在 1–1600。
    /// 宽度不是正有限数时返回 DefaultRenderWidth（960）。
    /// </summary>
    public static int ComputeRenderWidth(double pageWidthDip)
    {
        if (double.IsNaN(pageWidthDip) || double.IsInfinity(pageWidthDip) || pageWidthDip <= 0)
        {
            return DefaultRenderWidth;
        }

        double scaled = Math.Ceiling(pageWidthDip * RenderScale);
        if (double.IsNaN(scaled) || double.IsInfinity(scaled) || scaled <= 0)
        {
            return DefaultRenderWidth;
        }

        if (scaled >= MaxRenderWidth)
        {
            return MaxRenderWidth;
        }

        return scaled < 1 ? 1 : (int)scaled;
    }

    /// <summary>
    /// 把 PdfDocument.LoadFromFileAsync 的失败归类为中文提示。
    /// 0x8007052B（ERROR_WRONG_PASSWORD）、0x8007052E、0x80048040（PDF 加密方式不受支持）
    /// 或消息含 password 视为加密；其余按损坏 / 不支持处理。
    /// </summary>
    public static string DescribeLoadFailure(int hresult, string? message)
    {
        const int wrongPassword = unchecked((int)0x8007052B);
        const int logonFailure = unchecked((int)0x8007052E);
        const int unsupportedEncryption = unchecked((int)0x80048040);
        if (hresult == wrongPassword || hresult == logonFailure || hresult == unsupportedEncryption
            || (!string.IsNullOrEmpty(message) && message.Contains("password", StringComparison.OrdinalIgnoreCase)))
        {
            return PasswordProtectedMessage;
        }

        return InvalidPdfMessage;
    }
}
