#nullable enable

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace EliTool.Core.Translation;

/// <summary>
/// 翻译历史的本地 JSON 存储。默认路径为 %LOCALAPPDATA%\ETool\translation\history.json，
/// 也可在构造时注入任意文件路径（测试使用临时目录）。
/// 所有读写经“按完整路径共享”的异步锁串行化，同进程内的多个 Store 实例不会互相覆盖；
/// 文件缺失、空内容或 JSON 损坏时 Load 返回空列表而不抛异常。
/// 历史默认不自动记录：只有调用方显式 Append 才会写入。
/// </summary>
public sealed class TranslationHistoryStore
{
    public const int MaxRecords = 500;
    public const string DefaultSubfolder = "translation";
    public const string DefaultFileName = "history.json";

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> SharedGates =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly SemaphoreSlim _gate;
    private readonly TimeProvider _timeProvider;

    public TranslationHistoryStore(string? filePath = null, TimeProvider? timeProvider = null)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? GetDefaultFilePath() : filePath!.Trim();
        _gate = SharedGates.GetOrAdd(Path.GetFullPath(FilePath), _ => new SemaphoreSlim(1, 1));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>本存储实际读写的 JSON 文件路径。</summary>
    public string FilePath { get; }

    /// <summary>默认历史文件：%LOCALAPPDATA%\ETool\translation\history.json。</summary>
    public static string GetDefaultFilePath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "ETool", DefaultSubfolder, DefaultFileName);
    }

    /// <summary>读取全部历史（按 CreatedAt 倒序，最新在前）。文件损坏时返回空列表。</summary>
    public async Task<IReadOnlyList<TranslationHistoryRecord>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadAllUnlockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>按关键词搜索（不区分大小写，匹配原文/译文/源语言/目标语言/引擎名）；空白关键词返回全部。</summary>
    public async Task<IReadOnlyList<TranslationHistoryRecord>> SearchAsync(string? query, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var all = await ReadAllUnlockedAsync(cancellationToken).ConfigureAwait(false);
            var term = (query ?? string.Empty).Trim();
            if (term.Length == 0)
            {
                return all;
            }

            var matches = new List<TranslationHistoryRecord>();
            foreach (var record in all)
            {
                if (Matches(record, term))
                {
                    matches.Add(record);
                }
            }

            return matches;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>记录是否与关键词匹配（不区分大小写）；关键词为空时恒为 true。</summary>
    public static bool Matches(TranslationHistoryRecord record, string? query)
    {
        ArgumentNullException.ThrowIfNull(record);
        var term = (query ?? string.Empty).Trim();
        if (term.Length == 0)
        {
            return true;
        }

        return Contains(record.SourceText, term)
            || Contains(record.TranslatedText, term)
            || Contains(record.SourceLanguage, term)
            || Contains(record.TargetLanguage, term)
            || Contains(record.EngineName, term);
    }

    private static bool Contains(string? value, string term) =>
        value is not null && value.Contains(term, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 追加一条记录并返回补齐后的记录。Id 为空时生成 GUID；CreatedAt 为默认值时使用当前 UTC 时间。
    /// 同 Id 已存在则覆盖原记录；写入后按时间倒序并只保留最新 <see cref="MaxRecords"/> 条。
    /// </summary>
    public async Task<TranslationHistoryRecord> AppendAsync(TranslationHistoryRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var all = new List<TranslationHistoryRecord>(await ReadAllUnlockedAsync(cancellationToken).ConfigureAwait(false));
            var normalized = Normalize(record);
            if (normalized.Id.Length == 0)
            {
                normalized.Id = Guid.NewGuid().ToString("N");
            }

            if (normalized.CreatedAt == default)
            {
                normalized.CreatedAt = _timeProvider.GetUtcNow();
            }

            var existingIndex = all.FindIndex(item => string.Equals(item.Id, normalized.Id, StringComparison.Ordinal));
            if (existingIndex >= 0)
            {
                all[existingIndex] = normalized;
            }
            else
            {
                all.Add(normalized);
            }

            SortNewestFirst(all);
            if (all.Count > MaxRecords)
            {
                all.RemoveRange(MaxRecords, all.Count - MaxRecords);
            }

            await WriteAllUnlockedAsync(all, cancellationToken).ConfigureAwait(false);
            return normalized;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>按 Id 删除一条历史；返回是否确实删除了记录。</summary>
    public async Task<bool> DeleteAsync(string? id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var all = new List<TranslationHistoryRecord>(await ReadAllUnlockedAsync(cancellationToken).ConfigureAwait(false));
            var removed = all.RemoveAll(item => string.Equals(item.Id, id, StringComparison.Ordinal)) > 0;
            if (removed)
            {
                await WriteAllUnlockedAsync(all, cancellationToken).ConfigureAwait(false);
            }

            return removed;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>清空全部历史（写入空数组；文件不存在时也会创建）。</summary>
    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WriteAllUnlockedAsync(new List<TranslationHistoryRecord>(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static TranslationHistoryRecord Normalize(TranslationHistoryRecord record) => new()
    {
        Id = (record.Id ?? string.Empty).Trim(),
        SourceText = record.SourceText ?? string.Empty,
        TranslatedText = record.TranslatedText ?? string.Empty,
        SourceLanguage = record.SourceLanguage ?? string.Empty,
        TargetLanguage = record.TargetLanguage ?? string.Empty,
        EngineName = record.EngineName ?? string.Empty,
        CreatedAt = record.CreatedAt
    };

    private static void SortNewestFirst(List<TranslationHistoryRecord> records)
    {
        // OrderByDescending 是稳定排序：CreatedAt 相同的记录保持写入顺序。
        var sorted = records.OrderByDescending(record => record.CreatedAt).ToList();
        records.Clear();
        records.AddRange(sorted);
    }

    private async Task<List<TranslationHistoryRecord>> ReadAllUnlockedAsync(CancellationToken cancellationToken)
    {
        var result = new List<TranslationHistoryRecord>();
        try
        {
            if (!File.Exists(FilePath))
            {
                return result;
            }

            var json = await File.ReadAllTextAsync(FilePath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                return result;
            }

            var records = JsonSerializer.Deserialize<List<TranslationHistoryRecord>>(json, SerializerOptions);
            if (records is null)
            {
                return result;
            }

            foreach (var record in records)
            {
                if (record is not null)
                {
                    result.Add(Normalize(record));
                }
            }

            SortNewestFirst(result);
            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            // 损坏的 JSON、被截断的文件或临时 I/O 错误都按“没有可读历史”处理，
            // 不让页面在加载时崩溃；下一次 Append/Clear 会写回一份干净的 JSON。
            return new List<TranslationHistoryRecord>();
        }
    }

    private async Task WriteAllUnlockedAsync(List<TranslationHistoryRecord> records, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(records, SerializerOptions);
        var tempPath = FilePath + ".tmp";
        await File.WriteAllTextAsync(tempPath, json, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, FilePath, overwrite: true);
    }
}
