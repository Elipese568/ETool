#nullable enable

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace EliTool.Core.Translation;

/// <summary>
/// 生词本的本地 JSON 存储（Word / Phonetic / Meaning / Note）。默认路径为
/// %LOCALAPPDATA%\ETool\translation\vocab.json，也可在构造时注入文件路径。
/// 与 <see cref="TranslationHistoryStore"/> 一样使用按路径共享的异步锁与原子替换写入；
/// 文件缺失或 JSON 损坏时 Load 返回空列表，不抛异常。
/// </summary>
public sealed class VocabularyStore
{
    public const string DefaultSubfolder = "translation";
    public const string DefaultFileName = "vocab.json";

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> SharedGates =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly SemaphoreSlim _gate;
    private readonly TimeProvider _timeProvider;

    public VocabularyStore(string? filePath = null, TimeProvider? timeProvider = null)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? GetDefaultFilePath() : filePath!.Trim();
        _gate = SharedGates.GetOrAdd(Path.GetFullPath(FilePath), _ => new SemaphoreSlim(1, 1));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>本存储实际读写的 JSON 文件路径。</summary>
    public string FilePath { get; }

    /// <summary>默认生词本文件：%LOCALAPPDATA%\ETool\translation\vocab.json。</summary>
    public static string GetDefaultFilePath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "ETool", DefaultSubfolder, DefaultFileName);
    }

    /// <summary>读取全部生词（按 CreatedAt 倒序，最新在前）。文件损坏时返回空列表。</summary>
    public async Task<IReadOnlyList<VocabularyEntry>> LoadAsync(CancellationToken cancellationToken = default)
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

    /// <summary>按关键词搜索（不区分大小写，匹配单词/音标/释义/备注）；空白关键词返回全部。</summary>
    public async Task<IReadOnlyList<VocabularyEntry>> SearchAsync(string? query, CancellationToken cancellationToken = default)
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

            var matches = new List<VocabularyEntry>();
            foreach (var entry in all)
            {
                if (Matches(entry, term))
                {
                    matches.Add(entry);
                }
            }

            return matches;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>条目是否与关键词匹配（不区分大小写）；关键词为空时恒为 true。</summary>
    public static bool Matches(VocabularyEntry entry, string? query)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var term = (query ?? string.Empty).Trim();
        if (term.Length == 0)
        {
            return true;
        }

        return Contains(entry.Word, term)
            || Contains(entry.Phonetic, term)
            || Contains(entry.Meaning, term)
            || Contains(entry.Note, term);
    }

    private static bool Contains(string? value, string term) =>
        value is not null && value.Contains(term, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 添加生词。Word 为空会抛出 <see cref="ArgumentException"/>（界面应先校验）。
    /// 已存在同名单词（不区分大小写）时不新增重复项：保留原 Id/CreatedAt，用非空的传入值更新音标/释义/备注。
    /// 否则使用传入的非空 Id（为空则生成 GUID）与 CreatedAt（为默认值则用当前 UTC 时间）。
    /// </summary>
    public async Task<VocabularyEntry> AddAsync(VocabularyEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var word = (entry.Word ?? string.Empty).Trim();
        if (word.Length == 0)
        {
            throw new ArgumentException("生词不能为空。", nameof(entry));
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var all = new List<VocabularyEntry>(await ReadAllUnlockedAsync(cancellationToken).ConfigureAwait(false));
            var phonetic = (entry.Phonetic ?? string.Empty).Trim();
            var meaning = (entry.Meaning ?? string.Empty).Trim();
            var note = (entry.Note ?? string.Empty).Trim();

            var byWord = all.FindIndex(item => string.Equals(item.Word, word, StringComparison.OrdinalIgnoreCase));
            if (byWord >= 0)
            {
                var current = all[byWord];
                current.Word = word;
                if (phonetic.Length > 0)
                {
                    current.Phonetic = phonetic;
                }

                if (meaning.Length > 0)
                {
                    current.Meaning = meaning;
                }

                if (note.Length > 0)
                {
                    current.Note = note;
                }

                await WriteAllUnlockedAsync(all, cancellationToken).ConfigureAwait(false);
                return current;
            }

            var normalized = new VocabularyEntry
            {
                Id = (entry.Id ?? string.Empty).Trim(),
                Word = word,
                Phonetic = phonetic,
                Meaning = meaning,
                Note = note,
                CreatedAt = entry.CreatedAt
            };

            if (normalized.Id.Length == 0)
            {
                normalized.Id = Guid.NewGuid().ToString("N");
            }

            if (normalized.CreatedAt == default)
            {
                normalized.CreatedAt = _timeProvider.GetUtcNow();
            }

            // 调用方显式指定了已存在的 Id：按 Id 更新，避免出现两条相同 Id。
            var byId = all.FindIndex(item => string.Equals(item.Id, normalized.Id, StringComparison.Ordinal));
            if (byId >= 0)
            {
                normalized.CreatedAt = all[byId].CreatedAt == default ? normalized.CreatedAt : all[byId].CreatedAt;
                all[byId] = normalized;
            }
            else
            {
                all.Add(normalized);
            }

            SortNewestFirst(all);
            await WriteAllUnlockedAsync(all, cancellationToken).ConfigureAwait(false);
            return normalized;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>按 Id 更新一条生词（保留原 Id 与 CreatedAt）。Word 为空抛 ArgumentException；Id 不存在返回 false。</summary>
    public async Task<bool> UpdateAsync(VocabularyEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var word = (entry.Word ?? string.Empty).Trim();
        if (word.Length == 0)
        {
            throw new ArgumentException("生词不能为空。", nameof(entry));
        }

        var id = (entry.Id ?? string.Empty).Trim();
        if (id.Length == 0)
        {
            return false;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var all = new List<VocabularyEntry>(await ReadAllUnlockedAsync(cancellationToken).ConfigureAwait(false));
            var index = all.FindIndex(item => string.Equals(item.Id, id, StringComparison.Ordinal));
            if (index < 0)
            {
                return false;
            }

            var existing = all[index];
            all[index] = new VocabularyEntry
            {
                Id = existing.Id,
                Word = word,
                Phonetic = (entry.Phonetic ?? string.Empty).Trim(),
                Meaning = (entry.Meaning ?? string.Empty).Trim(),
                Note = (entry.Note ?? string.Empty).Trim(),
                CreatedAt = existing.CreatedAt
            };

            await WriteAllUnlockedAsync(all, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>按 Id 删除一条生词；返回是否确实删除了记录。</summary>
    public async Task<bool> DeleteAsync(string? id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var all = new List<VocabularyEntry>(await ReadAllUnlockedAsync(cancellationToken).ConfigureAwait(false));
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

    /// <summary>清空全部生词（写入空数组；文件不存在时也会创建）。</summary>
    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WriteAllUnlockedAsync(new List<VocabularyEntry>(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static VocabularyEntry Normalize(VocabularyEntry entry) => new()
    {
        Id = (entry.Id ?? string.Empty).Trim(),
        Word = (entry.Word ?? string.Empty).Trim(),
        Phonetic = (entry.Phonetic ?? string.Empty).Trim(),
        Meaning = (entry.Meaning ?? string.Empty).Trim(),
        Note = (entry.Note ?? string.Empty).Trim(),
        CreatedAt = entry.CreatedAt
    };

    private static void SortNewestFirst(List<VocabularyEntry> entries)
    {
        // OrderByDescending 是稳定排序：CreatedAt 相同的条目保持写入顺序。
        var sorted = entries.OrderByDescending(entry => entry.CreatedAt).ToList();
        entries.Clear();
        entries.AddRange(sorted);
    }

    private async Task<List<VocabularyEntry>> ReadAllUnlockedAsync(CancellationToken cancellationToken)
    {
        var result = new List<VocabularyEntry>();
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

            var entries = JsonSerializer.Deserialize<List<VocabularyEntry>>(json, SerializerOptions);
            if (entries is null)
            {
                return result;
            }

            foreach (var entry in entries)
            {
                if (entry is not null)
                {
                    result.Add(Normalize(entry));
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
            // 损坏的 JSON、被截断的文件或临时 I/O 错误都按“没有可读生词”处理，
            // 不让页面在加载时崩溃；下一次 Add/Clear 会写回一份干净的 JSON。
            return new List<VocabularyEntry>();
        }
    }

    private async Task WriteAllUnlockedAsync(List<VocabularyEntry> entries, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(entries, SerializerOptions);
        var tempPath = FilePath + ".tmp";
        await File.WriteAllTextAsync(tempPath, json, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, FilePath, overwrite: true);
    }
}
