#nullable enable

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace EliTool.Core.Productivity;

/// <summary>本地历史文件的读取结果。损坏、缺失或读取失败时 Entries 为空，不抛异常。</summary>
public sealed class ClipboardStoreLoadResult
{
    /// <summary>空结果（文件不存在）。</summary>
    public static ClipboardStoreLoadResult Empty { get; } = new();

    /// <summary>本地文件是否存在。</summary>
    public bool FileExists { get; init; }

    /// <summary>文件内容不是合法的历史 JSON（已忽略，不抛异常）。</summary>
    public bool WasCorrupt { get; init; }

    /// <summary>读取/解析失败的原因（中文）；没有错误时为 null。</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>被跳过的条目数（非法、图片或重复项）。</summary>
    public int SkippedCount { get; init; }

    /// <summary>读取到的条目（图片条目不落盘，也不会出现在这里）。</summary>
    public IReadOnlyList<ClipboardEntry> Entries { get; init; } = Array.Empty<ClipboardEntry>();
}

/// <summary>
/// 剪贴板历史的本地 JSON 存储。默认路径 %LOCALAPPDATA%\ETool\clipboard\history.json。
/// 只有调用方（用户显式开启“保存到本地”）才会写入；本类不会自动保存任何内容。
/// 图片条目（Kind=Image）永远不写入文件，载入时也会跳过；文本 / HTML / 文件路径 / 置顶 / 编辑标记会保留。
/// 同进程内按完整路径共享异步锁；写入用临时文件 + 原子替换；损坏 JSON 载入时返回 WasCorrupt 而不抛异常。
/// </summary>
public sealed class ClipboardHistoryStore
{
    public const string DefaultSubfolder = "clipboard";
    public const string DefaultFileName = "history.json";

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> SharedGates =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly SemaphoreSlim _gate;

    public ClipboardHistoryStore(string? filePath = null)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? GetDefaultFilePath() : Path.GetFullPath(filePath!.Trim());
        _gate = SharedGates.GetOrAdd(FilePath, _ => new SemaphoreSlim(1, 1));
    }

    /// <summary>本存储实际读写的 JSON 文件路径（绝对路径）。</summary>
    public string FilePath { get; }

    /// <summary>本地文件当前是否存在。</summary>
    public bool Exists => File.Exists(FilePath);

    /// <summary>默认历史文件：%LOCALAPPDATA%\ETool\clipboard\history.json。</summary>
    public static string GetDefaultFilePath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "ETool", DefaultSubfolder, DefaultFileName);
    }

    /// <summary>
    /// 读取本地历史。文件缺失、空内容或 JSON 损坏时返回空条目（损坏时 WasCorrupt=true），不抛异常；
    /// 权限 / IO 错误同样不抛，放进 ErrorMessage。
    /// </summary>
    public async Task<ClipboardStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(FilePath))
            {
                return ClipboardStoreLoadResult.Empty;
            }

            string json;
            try
            {
                json = await File.ReadAllTextAsync(FilePath, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return new ClipboardStoreLoadResult
                {
                    FileExists = true,
                    ErrorMessage = exception.Message
                };
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                return new ClipboardStoreLoadResult { FileExists = true };
            }

            List<ClipboardEntry>? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<List<ClipboardEntry>>(json, SerializerOptions);
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException)
            {
                return new ClipboardStoreLoadResult
                {
                    FileExists = true,
                    WasCorrupt = true,
                    ErrorMessage = exception.Message
                };
            }

            var entries = new List<ClipboardEntry>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var skipped = 0;
            if (parsed is not null)
            {
                foreach (var entry in parsed)
                {
                    if (entry is null || entry.Kind == ClipboardEntryKind.Image || ClipboardHistory.Validate(entry) is not null)
                    {
                        skipped++;
                        continue;
                    }

                    if (!string.IsNullOrEmpty(entry.Id) && !ids.Add(entry.Id))
                    {
                        skipped++;
                        continue;
                    }

                    entries.Add(entry);
                }
            }

            return new ClipboardStoreLoadResult
            {
                FileExists = true,
                Entries = entries,
                SkippedCount = skipped
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 把文本类条目（Text / Html / Files，自动跳过图片与非法条目）写入本地 JSON 并返回写入条数。
    /// 目录不存在时自动创建；先写 .tmp 再原子替换。IO 失败会抛出，由调用方显示错误。
    /// </summary>
    public async Task<int> SaveAsync(IEnumerable<ClipboardEntry>? entries, CancellationToken cancellationToken = default)
    {
        var toSave = new List<ClipboardEntry>();
        if (entries is not null)
        {
            foreach (var entry in entries)
            {
                if (entry is null || entry.Kind == ClipboardEntryKind.Image || ClipboardHistory.Validate(entry) is not null)
                {
                    continue;
                }

                toSave.Add(entry);
            }
        }

        var json = JsonSerializer.Serialize(toSave, SerializerOptions);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = FilePath + ".tmp";
            await File.WriteAllTextAsync(tempPath, json, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, FilePath, overwrite: true);
            return toSave.Count;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>删除本地历史文件（用户关闭“保存到本地”时调用）；返回之前是否存在该文件。</summary>
    public async Task<bool> DeleteAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var existed = File.Exists(FilePath);
            if (existed)
            {
                File.Delete(FilePath);
            }

            var tempPath = FilePath + ".tmp";
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            return existed;
        }
        finally
        {
            _gate.Release();
        }
    }
}
