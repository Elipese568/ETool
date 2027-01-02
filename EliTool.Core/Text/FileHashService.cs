#nullable enable

using System.Globalization;
using System.Security.Cryptography;

namespace EliTool.Core.Text;

/// <summary>
/// 本地文件哈希：一次顺序读取同时计算 SHA-256 与 MD5。
/// 使用 IncrementalHash 与 64 KiB 缓冲区分块读取，不把整个文件读入内存；
/// 单文件上限 256 MiB、一批最多 32 个路径，单个文件失败只记录在该文件的结果中。
/// MD5 仅用于完整性校验 / 兼容旧校验值，不能用于密码、签名等安全用途。
/// 符号链接（重解析点）按目标文件内容计算，大小限制同样作用于目标；指向文件夹的链接返回 NotRegularFile。
/// </summary>
public static class FileHashService
{
    /// <summary>一次最多处理的文件数。</summary>
    public const int MaxFileCount = 32;

    /// <summary>单个文件允许的最大字节数：256 MiB。</summary>
    public const long MaxFileBytes = 256L * 1024 * 1024;

    /// <summary>流式读取使用的缓冲区大小：64 KiB。</summary>
    public const int BufferSize = 64 * 1024;

    private const int StreamBufferSize = 4096;

    /// <summary>
    /// 计算一个文件的 SHA-256 与 MD5。取消令牌触发时抛出 OperationCanceledException；
    /// 其余失败（路径为空/无效、不存在、不是普通文件、超过大小上限、不可读）都转成结果中的错误，不抛出。
    /// </summary>
    /// <param name="path">文件路径；首尾空白与成对双引号按 <see cref="FilePathTextParser.NormalizeLine"/> 处理。</param>
    /// <param name="cancellationToken">取消令牌；在打开前后与每次读取前检查，并传给 ReadAsync。</param>
    /// <param name="maxFileBytes">单文件字节上限，默认 <see cref="MaxFileBytes"/>；测试可传更小的阈值。</param>
    public static async Task<FileHashResult> ComputeFileAsync(
        string? path,
        CancellationToken cancellationToken = default,
        long maxFileBytes = MaxFileBytes)
    {
        if (maxFileBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFileBytes));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var normalized = FilePathTextParser.NormalizeLine(path);
        if (normalized is null)
        {
            return CreateFailure(string.Empty, string.Empty, null, FileHashErrorKind.EmptyPath, "路径为空。");
        }

        var fileName = FilePathTextParser.GetFileName(normalized);

        if (Directory.Exists(normalized))
        {
            return CreateFailure(normalized, fileName, null, FileHashErrorKind.NotRegularFile, "路径是文件夹，不是文件。");
        }

        FileStream stream;
        try
        {
            stream = new FileStream(
                normalized,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                StreamBufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return CreateFailure(normalized, fileName, null, FileHashErrorKind.NotFound, "文件不存在。");
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return CreateFailure(normalized, fileName, null, FileHashErrorKind.InvalidPath, "路径无效：" + exception.Message);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return CreateFailure(normalized, fileName, null, FileHashErrorKind.Unreadable, "文件不可读：" + exception.Message);
        }

        using (stream)
        {
            long knownSize;
            try
            {
                knownSize = stream.Length;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return CreateFailure(normalized, fileName, null, FileHashErrorKind.Unreadable, "文件不可读：" + exception.Message);
            }

            if (knownSize > maxFileBytes)
            {
                return CreateFailure(
                    normalized,
                    fileName,
                    knownSize,
                    FileHashErrorKind.TooLarge,
                    BuildTooLargeMessage(knownSize, maxFileBytes));
            }

            using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            var buffer = new byte[BufferSize];
            long totalRead = 0;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int read;
                try
                {
                    read = await stream
                        .ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    return CreateFailure(
                        normalized,
                        fileName,
                        totalRead,
                        FileHashErrorKind.Unreadable,
                        "文件不可读：" + exception.Message);
                }

                if (read == 0)
                {
                    break;
                }

                totalRead += read;
                if (totalRead > maxFileBytes)
                {
                    // 打开后文件仍可能增长：以实际读入字节数为准再次限制。
                    return CreateFailure(
                        normalized,
                        fileName,
                        totalRead,
                        FileHashErrorKind.TooLarge,
                        BuildTooLargeMessage(totalRead, maxFileBytes));
                }

                sha256.AppendData(buffer, 0, read);
                md5.AppendData(buffer, 0, read);
            }

            var sha256Hex = Convert.ToHexString(sha256.GetHashAndReset()).ToLowerInvariant();
            var md5Hex = Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant();

            return new FileHashResult
            {
                FilePath = normalized,
                FileName = fileName,
                SizeBytes = totalRead,
                Sha256Hex = sha256Hex,
                Md5Hex = md5Hex,
                ErrorKind = FileHashErrorKind.None,
                ErrorMessage = string.Empty
            };
        }
    }

    /// <summary>
    /// 依次计算多个路径。空/仅空白项被忽略；没有可处理项返回 Empty；
    /// 非空项超过 <paramref name="maxFileCount"/> 返回 TooManyFiles 且不开始读取；
    /// 否则逐文件调用 <see cref="ComputeFileAsync"/>，一个文件的错误不影响后续文件。
    /// 取消令牌触发时抛出 OperationCanceledException（已经完成的文件不会包含在返回值中，调用方如需保留进度请逐文件调用）。
    /// </summary>
    public static async Task<FileHashBatchResult> ComputeManyAsync(
        IEnumerable<string?>? paths,
        CancellationToken cancellationToken = default,
        long maxFileBytes = MaxFileBytes,
        int maxFileCount = MaxFileCount)
    {
        if (maxFileBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFileBytes));
        }

        if (maxFileCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFileCount));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var rawPaths = new List<string>();
        if (paths is not null)
        {
            foreach (var raw in paths)
            {
                if (raw is null || FilePathTextParser.NormalizeLine(raw) is null)
                {
                    continue;
                }

                rawPaths.Add(raw);
            }
        }

        if (rawPaths.Count == 0)
        {
            return new FileHashBatchResult
            {
                Status = FileHashBatchStatus.Empty,
                Files = Array.Empty<FileHashResult>(),
                Message = "没有可计算的文件路径。请先选择文件或输入路径。"
            };
        }

        if (rawPaths.Count > maxFileCount)
        {
            return new FileHashBatchResult
            {
                Status = FileHashBatchStatus.TooManyFiles,
                Files = Array.Empty<FileHashResult>(),
                Message = BuildTooManyFilesMessage(rawPaths.Count, maxFileCount)
            };
        }

        var results = new List<FileHashResult>(rawPaths.Count);
        foreach (var raw in rawPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await ComputeFileAsync(raw, cancellationToken, maxFileBytes).ConfigureAwait(false));
        }

        var failed = 0;
        foreach (var result in results)
        {
            if (!result.Succeeded)
            {
                failed++;
            }
        }

        return new FileHashBatchResult
        {
            Status = FileHashBatchStatus.Completed,
            Files = results,
            Message = string.Format(
                CultureInfo.InvariantCulture,
                "已完成 {0} 个文件：成功 {1} 个，失败 {2} 个。",
                results.Count,
                results.Count - failed,
                failed)
        };
    }

    /// <summary>超过文件数上限时的中文消息；界面与批处理共用。</summary>
    public static string BuildTooManyFilesMessage(int pathCount, int maxFileCount = MaxFileCount) => string.Format(
        CultureInfo.InvariantCulture,
        "一次最多计算 {0} 个文件，当前 {1} 个，请减少后重试。",
        maxFileCount,
        pathCount);

    /// <summary>
    /// 把结果格式化到剪贴板：每个成功的哈希占两行，沿用“哈希␠␠文件名”的排布，
    /// 其中 MD5 行标注“非安全用途”；失败文件输出一行“错误␠␠文件名␠␠原因”。
    /// </summary>
    public static string FormatForClipboard(IEnumerable<FileHashResult>? results)
    {
        if (results is null)
        {
            return string.Empty;
        }

        var lines = new List<string>();
        foreach (var result in results)
        {
            var name = result.FileName.Length > 0
                ? result.FileName
                : result.FilePath.Length > 0 ? result.FilePath : "（空路径）";

            if (result.Succeeded)
            {
                lines.Add("SHA-256  " + result.Sha256Hex + "  " + name);
                lines.Add("MD5（非安全用途）  " + result.Md5Hex + "  " + name);
            }
            else
            {
                var message = result.ErrorMessage.Length > 0 ? result.ErrorMessage : "未知错误。";
                lines.Add("错误  " + name + "  " + message);
            }
        }

        return string.Join("\n", lines);
    }

    private static FileHashResult CreateFailure(
        string filePath,
        string fileName,
        long? sizeBytes,
        FileHashErrorKind errorKind,
        string errorMessage) =>
        new()
        {
            FilePath = filePath,
            FileName = fileName,
            SizeBytes = sizeBytes,
            Sha256Hex = string.Empty,
            Md5Hex = string.Empty,
            ErrorKind = errorKind,
            ErrorMessage = errorMessage
        };

    private static string BuildTooLargeMessage(long fileSize, long limit) => string.Format(
        CultureInfo.InvariantCulture,
        "文件大小 {0:N0} 字节，超过单文件上限 {1:N0} 字节，未计算哈希。",
        fileSize,
        limit);
}
