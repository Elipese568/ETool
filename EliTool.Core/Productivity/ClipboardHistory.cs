#nullable enable

namespace EliTool.Core.Productivity;

/// <summary>
/// 剪贴板历史的纯内存逻辑：加入、去重上限淘汰、搜索、类型筛选、置顶、编辑、删除、清空、载入。
/// 不读取系统剪贴板、不落盘、不依赖 WinUI；时间来自可注入的 <see cref="TimeProvider"/>。
/// 排序约定：置顶优先，其次按读取时间从新到旧；时间相同时后加入的在前。
/// 数量上限：超过时淘汰最旧的未置顶条目；置顶条目永不自动淘汰。
/// </summary>
public sealed class ClipboardHistory
{
    private readonly List<ClipboardEntry> _entries = new();
    private readonly TimeProvider _timeProvider;

    public ClipboardHistory(int maxEntries = ClipboardLimits.MaxEntries, TimeProvider? timeProvider = null)
    {
        if (maxEntries < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEntries));
        }

        MaxEntries = maxEntries;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>数量上限（置顶条目计入上限，但不会被自动淘汰）。</summary>
    public int MaxEntries { get; }

    /// <summary>当前条目总数。</summary>
    public int Count => _entries.Count;

    /// <summary>当前置顶条目数。</summary>
    public int PinnedCount
    {
        get
        {
            var count = 0;
            foreach (var entry in _entries)
            {
                if (entry.IsPinned)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>按展示顺序返回的条目快照（置顶优先，其次从新到旧）。</summary>
    public IReadOnlyList<ClipboardEntry> Entries => OrderEntries();

    /// <summary>检查条目内容是否合法（类型字段齐全、未超过大小上限）；合法返回 null，否则返回中文原因。</summary>
    public static string? Validate(ClipboardEntry? entry)
    {
        if (entry is null)
        {
            return "条目为空。";
        }

        switch (entry.Kind)
        {
            case ClipboardEntryKind.Text:
                if (string.IsNullOrWhiteSpace(entry.Text))
                {
                    return "文本条目不能为空。";
                }

                if (ClipboardLimits.Utf8ByteCount(entry.Text) > ClipboardLimits.MaxTextBytes)
                {
                    return "文本超过 2 MiB 上限。";
                }

                break;
            case ClipboardEntryKind.Html:
                if (string.IsNullOrWhiteSpace(entry.Html))
                {
                    return "HTML 条目缺少 HTML 内容。";
                }

                if (ClipboardLimits.Utf8ByteCount(entry.Html) > ClipboardLimits.MaxHtmlBytes)
                {
                    return "HTML 超过 2 MiB 上限。";
                }

                if (ClipboardLimits.Utf8ByteCount(entry.Text) > ClipboardLimits.MaxTextBytes)
                {
                    return "HTML 条目的纯文本后备超过 2 MiB 上限。";
                }

                break;
            case ClipboardEntryKind.Image:
                if (entry.ImageBytes is null || entry.ImageBytes.Length == 0)
                {
                    return "图片条目缺少图片数据。";
                }

                if (entry.ImageBytes.Length > ClipboardLimits.MaxImageBytes)
                {
                    return "图片超过 16 MiB 上限。";
                }

                break;
            case ClipboardEntryKind.Files:
                if (entry.FilePaths is null || entry.FilePaths.Count == 0)
                {
                    return "文件条目缺少路径。";
                }

                if (entry.FilePaths.Count > ClipboardLimits.MaxFilePaths)
                {
                    return "文件条目超过 200 个路径上限。";
                }

                foreach (var path in entry.FilePaths)
                {
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        return "文件条目包含空路径。";
                    }
                }

                break;
            default:
                return "未知的条目类型。";
        }

        return null;
    }

    /// <summary>
    /// 加入一个条目并返回实际存入的条目；条目为空、内容非法、或历史已满且全部置顶时返回 null。
    /// 未填写的 Id / CreatedAt 会在此补齐；超过上限时淘汰最旧的未置顶条目（新条目本身也可能被淘汰）。
    /// </summary>
    public ClipboardEntry? Add(ClipboardEntry? entry)
    {
        if (entry is null || Validate(entry) is not null)
        {
            return null;
        }

        Normalize(entry);
        _entries.Add(entry);
        TrimToCap();
        return _entries.Contains(entry) ? entry : null;
    }

    /// <summary>加入一条文本，失败返回 null。</summary>
    public ClipboardEntry? AddText(string? text) => Add(ClipboardEntry.CreateText(text));

    /// <summary>加入一条 HTML（可带纯文本后备），失败返回 null。</summary>
    public ClipboardEntry? AddHtml(string? html, string? plainText = null) => Add(ClipboardEntry.CreateHtml(html, plainText));

    /// <summary>加入一条图片，失败返回 null。</summary>
    public ClipboardEntry? AddImage(byte[]? imageBytes, int width = 0, int height = 0) =>
        Add(ClipboardEntry.CreateImage(imageBytes, width, height));

    /// <summary>加入一条文件列表，失败返回 null。</summary>
    public ClipboardEntry? AddFiles(IEnumerable<string>? filePaths) => Add(ClipboardEntry.CreateFiles(filePaths));

    /// <summary>按 Id 查找条目（找不到返回 null）。</summary>
    public ClipboardEntry? Find(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        foreach (var entry in _entries)
        {
            if (string.Equals(entry.Id, id, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>设置置顶状态；找不到条目时返回 false。</summary>
    public bool SetPinned(string? id, bool isPinned)
    {
        var entry = Find(id);
        if (entry is null)
        {
            return false;
        }

        entry.IsPinned = isPinned;
        return true;
    }

    /// <summary>切换置顶状态；找不到条目时返回 false。</summary>
    public bool TogglePin(string? id)
    {
        var entry = Find(id);
        if (entry is null)
        {
            return false;
        }

        entry.IsPinned = !entry.IsPinned;
        return true;
    }

    /// <summary>
    /// 修改条目的文本（仅 Text / Html 条目；Html 条目改的是纯文本后备，Html 源码保持不变）。
    /// 空文本、超过 2 MiB 或类型不可编辑时返回 false，不改动原条目。
    /// </summary>
    public bool UpdateText(string? id, string? text)
    {
        var entry = Find(id);
        if (entry is null)
        {
            return false;
        }

        if (entry.Kind != ClipboardEntryKind.Text && entry.Kind != ClipboardEntryKind.Html)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (ClipboardLimits.Utf8ByteCount(text) > ClipboardLimits.MaxTextBytes)
        {
            return false;
        }

        entry.Text = text!;
        entry.IsEdited = true;
        return true;
    }

    /// <summary>删除一个条目；找不到时返回 false。</summary>
    public bool Delete(string? id)
    {
        var entry = Find(id);
        return entry is not null && _entries.Remove(entry);
    }

    /// <summary>清空全部历史。</summary>
    public void Clear() => _entries.Clear();

    /// <summary>
    /// 用给定条目替换当前内存历史（用于从本地文件恢复）：跳过非法条目与图片条目、跳过重复 Id，
    /// 补齐 Id / CreatedAt，并按数量上限淘汰最旧的未置顶条目。返回载入后的条目数。
    /// </summary>
    public int Load(IEnumerable<ClipboardEntry>? entries)
    {
        _entries.Clear();
        if (entries is null)
        {
            return 0;
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry is null || entry.Kind == ClipboardEntryKind.Image || Validate(entry) is not null)
            {
                continue;
            }

            Normalize(entry);
            if (!ids.Add(entry.Id))
            {
                continue;
            }

            _entries.Add(entry);
        }

        TrimToCap();
        return _entries.Count;
    }

    /// <summary>
    /// 搜索 + 类型筛选，按展示顺序返回。query 为空/空白表示不限制关键词；
    /// 关键词不区分大小写，匹配 Text、Html 与文件路径。
    /// </summary>
    public IReadOnlyList<ClipboardEntry> Search(string? query, ClipboardKindFilter filter = ClipboardKindFilter.All)
    {
        var term = (query ?? string.Empty).Trim();
        var matches = new List<ClipboardEntry>();
        foreach (var entry in OrderEntries())
        {
            if (!MatchesFilter(entry, filter))
            {
                continue;
            }

            if (term.Length > 0 && !MatchesQuery(entry, term))
            {
                continue;
            }

            matches.Add(entry);
        }

        return matches;
    }

    /// <summary>类型筛选判断。</summary>
    public static bool MatchesFilter(ClipboardEntry entry, ClipboardKindFilter filter) => filter switch
    {
        ClipboardKindFilter.Text => entry.Kind == ClipboardEntryKind.Text,
        ClipboardKindFilter.Html => entry.Kind == ClipboardEntryKind.Html,
        ClipboardKindFilter.Image => entry.Kind == ClipboardEntryKind.Image,
        ClipboardKindFilter.Files => entry.Kind == ClipboardEntryKind.Files,
        _ => true
    };

    /// <summary>关键词判断（不区分大小写；空白关键词恒为 true）。</summary>
    public static bool MatchesQuery(ClipboardEntry entry, string? query)
    {
        var term = (query ?? string.Empty).Trim();
        if (term.Length == 0)
        {
            return true;
        }

        if (!string.IsNullOrEmpty(entry.Text) && entry.Text.Contains(term, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(entry.Html) && entry.Html.Contains(term, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (entry.FilePaths is not null)
        {
            foreach (var path in entry.FilePaths)
            {
                if (!string.IsNullOrEmpty(path) && path.Contains(term, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void Normalize(ClipboardEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Id))
        {
            entry.Id = Guid.NewGuid().ToString("N");
        }

        if (entry.CreatedAt == default)
        {
            entry.CreatedAt = _timeProvider.GetUtcNow();
        }

        entry.Text ??= string.Empty;
        entry.Html ??= string.Empty;
        entry.FilePaths ??= new List<string>();
    }

    private List<ClipboardEntry> OrderEntries()
    {
        var indexed = new List<(ClipboardEntry Entry, int Index)>(_entries.Count);
        for (var i = 0; i < _entries.Count; i++)
        {
            indexed.Add((_entries[i], i));
        }

        indexed.Sort(static (a, b) =>
        {
            var compare = b.Entry.IsPinned.CompareTo(a.Entry.IsPinned);
            if (compare != 0)
            {
                return compare;
            }

            compare = b.Entry.CreatedAt.CompareTo(a.Entry.CreatedAt);
            if (compare != 0)
            {
                return compare;
            }

            return b.Index.CompareTo(a.Index);
        });

        var ordered = new List<ClipboardEntry>(indexed.Count);
        foreach (var pair in indexed)
        {
            ordered.Add(pair.Entry);
        }

        return ordered;
    }

    private void TrimToCap()
    {
        while (_entries.Count > MaxEntries)
        {
            var oldest = FindOldestUnpinnedIndex();
            if (oldest < 0)
            {
                break;
            }

            _entries.RemoveAt(oldest);
        }
    }

    private int FindOldestUnpinnedIndex()
    {
        var found = -1;
        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].IsPinned)
            {
                continue;
            }

            if (found < 0 || _entries[i].CreatedAt < _entries[found].CreatedAt)
            {
                found = i;
            }
        }

        return found;
    }
}
