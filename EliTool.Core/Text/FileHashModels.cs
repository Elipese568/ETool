#nullable enable

namespace EliTool.Core.Text;

/// <summary>单个文件的哈希计算错误种类；None 表示计算成功。</summary>
public enum FileHashErrorKind
{
    None,
    EmptyPath,
    InvalidPath,
    NotFound,
    NotRegularFile,
    TooLarge,
    Unreadable
}

/// <summary>一批路径的处理状态。</summary>
public enum FileHashBatchStatus
{
    /// <summary>没有可处理的非空路径。</summary>
    Empty,

    /// <summary>已逐文件执行完毕（个别文件可以失败）。</summary>
    Completed,

    /// <summary>非空路径数量超过上限，未开始计算。</summary>
    TooManyFiles
}

/// <summary>
/// 一个文件的计算结果。成功时 Sha256Hex / Md5Hex 为小写十六进制，SizeBytes 为实际读入的字节数；
/// 失败时错误字段有值、哈希为空串，SizeBytes 可能已知（例如超限或不可读时）。
/// </summary>
public sealed record FileHashResult
{
    /// <summary>经首尾空白与成对双引号规范化后的路径。</summary>
    public string FilePath { get; init; } = string.Empty;

    /// <summary>仅文件名（或根路径的最后一个名称段）。</summary>
    public string FileName { get; init; } = string.Empty;

    public long? SizeBytes { get; init; }

    public string Sha256Hex { get; init; } = string.Empty;

    public string Md5Hex { get; init; } = string.Empty;

    public FileHashErrorKind ErrorKind { get; init; } = FileHashErrorKind.None;

    public string ErrorMessage { get; init; } = string.Empty;

    public bool Succeeded => ErrorKind == FileHashErrorKind.None;
}

/// <summary>一次多文件哈希的结果：状态、消息与逐文件结果（保持输入顺序）。</summary>
public sealed record FileHashBatchResult
{
    public FileHashBatchStatus Status { get; init; } = FileHashBatchStatus.Empty;

    public IReadOnlyList<FileHashResult> Files { get; init; } = Array.Empty<FileHashResult>();

    public string Message { get; init; } = string.Empty;

    public int SucceededCount => Files.Count(file => file.Succeeded);

    public int FailedCount => Files.Count(file => !file.Succeeded);

    public bool IsCompleted => Status == FileHashBatchStatus.Completed;
}
