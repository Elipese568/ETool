#nullable enable

namespace EliTool.Core.FileTools;

/// <summary>文件预览支持的内容类别。</summary>
public enum FilePreviewKind
{
    /// <summary>未识别或暂不支持预览的类型（文件信息仍可显示）。</summary>
    Unsupported = 0,

    /// <summary>纯文本与代码（按只读纯文本显示）。</summary>
    Text,

    /// <summary>Markdown（首版按只读纯文本显示，不做富文本渲染）。</summary>
    Markdown,

    /// <summary>系统 WIC 可解码的图片。</summary>
    Image,

    /// <summary>PDF 文档（Windows.Data.Pdf 逐页渲染）。</summary>
    Pdf
}

/// <summary>无法预览时的原因分类，便于界面给出不同的提示。</summary>
public enum FilePreviewUnsupportedReason
{
    None = 0,
    EmptyPath,
    InvalidPath,
    NotFound,
    NotAFile,
    ReadError,
    EmptyFile,
    TooLarge,
    UnsupportedType,
    BinaryContent
}

/// <summary>
/// 一次文件分类的结果。CanPreview 为 true 时 Kind 给出预览方式；否则 Message 给出中文原因。
/// 未知或不支持的文件仍会带文件名、大小与类型标签，供界面显示基本信息。
/// </summary>
public sealed record FilePreviewClassification
{
    /// <summary>规范化后的完整路径；空路径或非法路径时可能为空串。</summary>
    public string FilePath { get; init; } = string.Empty;

    /// <summary>文件名（不含目录）；路径为空时为空串。</summary>
    public string FileName { get; init; } = string.Empty;

    /// <summary>小写扩展名（含点）；无扩展名时为空串。</summary>
    public string Extension { get; init; } = string.Empty;

    /// <summary>文件字节数；路径无效或无法读取时可能为 0。</summary>
    public long SizeBytes { get; init; }

    public FilePreviewKind Kind { get; init; } = FilePreviewKind.Unsupported;

    public FilePreviewUnsupportedReason UnsupportedReason { get; init; } = FilePreviewUnsupportedReason.None;

    /// <summary>界面显示的类别名，如「文本 / 代码」「图片」「Office 文档」。</summary>
    public string TypeLabel { get; init; } = "未知类型";

    /// <summary>无法预览时的中文原因；可预览时为空串。</summary>
    public string Message { get; init; } = string.Empty;

    public bool CanPreview => Kind != FilePreviewKind.Unsupported;

    /// <summary>文本 / 代码或 Markdown 文件大于一次性读取上限，预览时只显示前段。</summary>
    public bool IsTextSizeLimited => CanPreview
        && (Kind == FilePreviewKind.Text || Kind == FilePreviewKind.Markdown)
        && SizeBytes > FilePreviewTextLoader.MaxBytes;
}

/// <summary>
/// 文本预览结果：已解码的文本、编码标签、读取字节数与截断状态。
/// 截断只影响显示，不会写回原文件。
/// </summary>
public sealed record FilePreviewTextResult
{
    /// <summary>用于只读显示的文本；空文件为空串。</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>识别出的编码显示名，如「UTF-8（BOM）」「UTF-16 LE（BOM）」。非法字节回退时带说明。</summary>
    public string EncodingName { get; init; } = "UTF-8";

    /// <summary>原文件字节数（未知时为已读入字节数）。</summary>
    public long FileSizeBytes { get; init; }

    /// <summary>实际读入并参与解码的字节数（不超过 MaxBytes）。</summary>
    public int BytesRead { get; init; }

    /// <summary>显示文本的逻辑行数（按 \n 计行）。</summary>
    public int LineCount { get; init; }

    /// <summary>原文件超过字节上限，只读取了前 MaxBytes 字节。</summary>
    public bool IsTruncatedByBytes { get; init; }

    /// <summary>文本超过行数上限，只显示前 MaxLines 行。</summary>
    public bool IsTruncatedByLines { get; init; }

    /// <summary>遇到无法按识别出的编码解码的字节，已用替换字符 � 显示。</summary>
    public bool HadInvalidBytes { get; init; }

    public bool IsEmpty => Text.Length == 0;

    public bool IsTruncated => IsTruncatedByBytes || IsTruncatedByLines;
}
