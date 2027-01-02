#nullable enable

using System.Text;
using System.Text.Json;

namespace EliTool.Core.Productivity;

/// <summary>
/// 待办的本地 JSON 存储。默认路径为 %LOCALAPPDATA%\ETool\todo\todo.json，
/// 也可在构造时注入任意文件路径（测试使用临时目录）。
/// 所有读写经同一个信号量串行化；写入先落同目录的 .tmp，再用 File.Move 原子替换。
/// 文件缺失、空内容或 JSON 损坏时 LoadAsync 不抛异常，而是返回一份带“收件箱”的空数据库，
/// 并把损坏文件复制到 todo.json.corrupt.bak（下一次保存不会悄悄覆盖唯一副本）。
/// 本类只在内存中修改数据，持久化由调用方显式 await SaveAsync() 完成。
/// </summary>
public sealed class TodoStore
{
    public const int SchemaVersion = 1;
    public const int MaxTasks = 5000;
    public const int MaxLists = 100;
    public const int MaxStepsPerTask = 100;
    public const int MaxTitleLength = 200;
    public const int MaxNotesLength = 20000;
    public const int MaxListNameLength = 60;
    public const int MaxTagsPerTask = 30;
    public const int MaxTagLength = 30;
    public const int MaxStepTitleLength = 200;
    public const string DefaultListName = "收件箱";
    public const string DefaultSubfolder = "todo";
    public const string DefaultFileName = "todo.json";
    public const string CorruptBackupSuffix = ".corrupt.bak";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeProvider _timeProvider;

    public TodoStore(string? filePath = null, TimeProvider? timeProvider = null)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? GetDefaultFilePath() : filePath!.Trim();
        _timeProvider = timeProvider ?? TimeProvider.System;
        Database = CreateEmptyDatabase();
    }

    /// <summary>本存储实际读写的 JSON 文件路径。</summary>
    public string FilePath { get; }

    /// <summary>损坏文件备份路径（仅当 LoadAsync 遇到损坏 JSON 时写入）。</summary>
    public string CorruptBackupPath => FilePath + CorruptBackupSuffix;

    /// <summary>当前内存中的数据库。修改请优先走本类的 Add*/Update*/Delete*/Set* 方法。</summary>
    public TodoDatabase Database { get; private set; }

    /// <summary>最近一次 LoadAsync 的提示（文件损坏、被截断、超限被修正等）；正常时为空串。</summary>
    public string LoadWarning { get; private set; } = string.Empty;

    /// <summary>默认文件：%LOCALAPPDATA%\ETool\todo\todo.json。</summary>
    public static string GetDefaultFilePath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "ETool", DefaultSubfolder, DefaultFileName);
    }

    /// <summary>生成一份只含“收件箱”清单的空数据库。</summary>
    public TodoDatabase CreateEmptyDatabase()
    {
        var now = _timeProvider.GetUtcNow();
        return new TodoDatabase
        {
            Version = SchemaVersion,
            Lists = new List<TodoList>
            {
                new() { Id = Guid.NewGuid(), Name = DefaultListName, CreatedAt = now, SortOrder = 0 }
            },
            Tasks = new List<TodoTask>()
        };
    }

    /// <summary>读取数据库；文件缺失、为空或损坏时返回空数据库（不抛异常）。取消时抛出 OperationCanceledException。</summary>
    public async Task<TodoDatabase> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            LoadWarning = string.Empty;

            if (!File.Exists(FilePath))
            {
                Database = CreateEmptyDatabase();
                return Database;
            }

            string json;
            try
            {
                json = await File.ReadAllTextAsync(FilePath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (IsExpectedIoFailure(exception))
            {
                Database = CreateEmptyDatabase();
                LoadWarning = $"读取待办数据失败：{exception.Message}。已按空清单打开，原文件未改动。";
                return Database;
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                Database = CreateEmptyDatabase();
                LoadWarning = "待办数据文件为空，已按空清单打开。";
                return Database;
            }

            TodoDatabase? loaded;
            try
            {
                loaded = JsonSerializer.Deserialize<TodoDatabase>(json, SerializerOptions);
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException)
            {
                Database = CreateEmptyDatabase();
                TryBackupCorruptFile();
                LoadWarning = "待办数据文件已损坏，无法读取。已按空清单打开，原文件已备份为 " + Path.GetFileName(CorruptBackupPath) + "。";
                return Database;
            }

            if (loaded is null)
            {
                Database = CreateEmptyDatabase();
                TryBackupCorruptFile();
                LoadWarning = "待办数据文件内容为空对象，已按空清单打开，原文件已备份为 " + Path.GetFileName(CorruptBackupPath) + "。";
                return Database;
            }

            var warnings = new List<string>();
            Database = Normalize(loaded, warnings);
            if (warnings.Count > 0)
            {
                LoadWarning = string.Join(" ", warnings);
            }

            return Database;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>把当前内存数据库写回 JSON（同目录临时文件 + 原子替换）。I/O 失败时抛出，由调用方捕获。</summary>
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(Database, SerializerOptions);
            var tempPath = FilePath + ".tmp";
            await File.WriteAllTextAsync(tempPath, json, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, FilePath, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    // ---------- 清单 ----------

    public TodoList? FindList(Guid listId) => Database.Lists.FirstOrDefault(l => l.Id == listId);

    public TodoTask? FindTask(Guid taskId) => Database.Tasks.FirstOrDefault(t => t.Id == taskId);

    public TodoStep? FindStep(Guid taskId, Guid stepId)
        => FindTask(taskId)?.Steps.FirstOrDefault(s => s.Id == stepId);

    /// <summary>新建清单。名称为空、重名（忽略大小写）或达到 100 个上限时返回 null。</summary>
    public TodoList? AddList(string? name)
    {
        var normalized = NormalizeListName(name);
        if (normalized.Length == 0 || Database.Lists.Count >= MaxLists) return null;
        if (Database.Lists.Any(l => string.Equals(l.Name, normalized, StringComparison.OrdinalIgnoreCase))) return null;

        var list = new TodoList
        {
            Id = Guid.NewGuid(),
            Name = normalized,
            CreatedAt = _timeProvider.GetUtcNow(),
            SortOrder = Database.Lists.Count == 0 ? 0 : Database.Lists.Max(l => l.SortOrder) + 1
        };
        Database.Lists.Add(list);
        return list;
    }

    /// <summary>重命名清单。名称为空、重名（忽略大小写）或清单不存在时返回 false。</summary>
    public bool RenameList(Guid listId, string? name)
    {
        var list = FindList(listId);
        var normalized = NormalizeListName(name);
        if (list is null || normalized.Length == 0) return false;
        if (Database.Lists.Any(l => l.Id != listId && string.Equals(l.Name, normalized, StringComparison.OrdinalIgnoreCase))) return false;
        list.Name = normalized;
        return true;
    }

    /// <summary>删除清单并级联删除其中任务。只剩一个清单或清单不存在时返回 false。</summary>
    public bool DeleteList(Guid listId)
    {
        if (Database.Lists.Count <= 1) return false;
        var list = FindList(listId);
        if (list is null) return false;
        Database.Lists.Remove(list);
        Database.Tasks.RemoveAll(t => t.ListId == listId);
        return true;
    }

    // ---------- 任务 ----------

    /// <summary>新增任务。标题为空、清单不存在或达到 5000 条上限时返回 null。</summary>
    public TodoTask? AddTask(
        Guid listId,
        string? title,
        DateTimeOffset? dueDate = null,
        bool hasDueTime = false,
        bool isImportant = false,
        IEnumerable<string>? tags = null,
        string? notes = null)
    {
        if (Database.Tasks.Count >= MaxTasks) return null;
        if (Database.Lists.All(l => l.Id != listId)) return null;
        var normalizedTitle = NormalizeTitle(title);
        if (normalizedTitle.Length == 0) return null;

        var now = _timeProvider.GetUtcNow();
        var task = new TodoTask
        {
            Id = Guid.NewGuid(),
            ListId = listId,
            Title = normalizedTitle,
            Notes = NormalizeNotes(notes),
            DueDate = dueDate,
            HasDueTime = dueDate.HasValue && hasDueTime,
            IsImportant = isImportant,
            IsCompleted = false,
            CompletedAt = null,
            Tags = NormalizeTags(tags),
            Steps = new List<TodoStep>(),
            CreatedAt = now,
            UpdatedAt = now
        };
        Database.Tasks.Add(task);
        return task;
    }

    /// <summary>更新任务的可编辑字段（标题、备注、到期、重要、标签）。标题为空或任务不存在时返回 false。</summary>
    public bool UpdateTask(
        Guid taskId,
        string? title,
        string? notes,
        DateTimeOffset? dueDate,
        bool hasDueTime,
        bool isImportant,
        IEnumerable<string>? tags)
    {
        var task = FindTask(taskId);
        if (task is null) return false;
        var normalizedTitle = NormalizeTitle(title);
        if (normalizedTitle.Length == 0) return false;

        task.Title = normalizedTitle;
        task.Notes = NormalizeNotes(notes);
        task.DueDate = dueDate;
        task.HasDueTime = dueDate.HasValue && hasDueTime;
        task.IsImportant = isImportant;
        task.Tags = NormalizeTags(tags);
        task.UpdatedAt = _timeProvider.GetUtcNow();
        return true;
    }

    /// <summary>勾选 / 取消完成任务；完成时记录 CompletedAt，取消时清空。任务不存在返回 false。</summary>
    public bool SetTaskCompleted(Guid taskId, bool isCompleted)
    {
        var task = FindTask(taskId);
        if (task is null) return false;
        if (task.IsCompleted == isCompleted) return true;

        var now = _timeProvider.GetUtcNow();
        task.IsCompleted = isCompleted;
        task.CompletedAt = isCompleted ? now : null;
        task.UpdatedAt = now;
        return true;
    }

    public bool SetTaskImportant(Guid taskId, bool isImportant)
    {
        var task = FindTask(taskId);
        if (task is null) return false;
        if (task.IsImportant == isImportant) return true;
        task.IsImportant = isImportant;
        task.UpdatedAt = _timeProvider.GetUtcNow();
        return true;
    }

    /// <summary>删除任务（连同子步骤）。任务不存在返回 false。</summary>
    public bool DeleteTask(Guid taskId) => Database.Tasks.RemoveAll(t => t.Id == taskId) > 0;

    // ---------- 子步骤 ----------

    /// <summary>给任务加子步骤。标题为空、任务不存在或达到 100 步上限时返回 null。</summary>
    public TodoStep? AddStep(Guid taskId, string? title)
    {
        var task = FindTask(taskId);
        var normalized = NormalizeStepTitle(title);
        if (task is null || normalized.Length == 0 || task.Steps.Count >= MaxStepsPerTask) return null;

        var now = _timeProvider.GetUtcNow();
        var step = new TodoStep
        {
            Id = Guid.NewGuid(),
            Title = normalized,
            IsCompleted = false,
            CompletedAt = null,
            CreatedAt = now
        };
        task.Steps.Add(step);
        task.UpdatedAt = now;
        return step;
    }

    public bool RenameStep(Guid taskId, Guid stepId, string? title)
    {
        var task = FindTask(taskId);
        var step = task?.Steps.FirstOrDefault(s => s.Id == stepId);
        var normalized = NormalizeStepTitle(title);
        if (task is null || step is null || normalized.Length == 0) return false;
        step.Title = normalized;
        task.UpdatedAt = _timeProvider.GetUtcNow();
        return true;
    }

    /// <summary>勾选 / 取消子步骤；完成时记录 CompletedAt，取消时清空。任务或步骤不存在返回 false。</summary>
    public bool SetStepCompleted(Guid taskId, Guid stepId, bool isCompleted)
    {
        var task = FindTask(taskId);
        var step = task?.Steps.FirstOrDefault(s => s.Id == stepId);
        if (task is null || step is null) return false;
        if (step.IsCompleted == isCompleted) return true;

        var now = _timeProvider.GetUtcNow();
        step.IsCompleted = isCompleted;
        step.CompletedAt = isCompleted ? now : null;
        task.UpdatedAt = now;
        return true;
    }

    public bool DeleteStep(Guid taskId, Guid stepId)
    {
        var task = FindTask(taskId);
        if (task is null) return false;
        var removed = task.Steps.RemoveAll(s => s.Id == stepId) > 0;
        if (removed) task.UpdatedAt = _timeProvider.GetUtcNow();
        return removed;
    }

    // ---------- 规范化 ----------

    public static string NormalizeTitle(string? title) => Clamp((title ?? string.Empty).Trim(), MaxTitleLength);

    public static string NormalizeListName(string? name) => Clamp((name ?? string.Empty).Trim(), MaxListNameLength);

    public static string NormalizeNotes(string? notes) => Clamp((notes ?? string.Empty).Trim(), MaxNotesLength);

    public static string NormalizeStepTitle(string? title) => Clamp((title ?? string.Empty).Trim(), MaxStepTitleLength);

    /// <summary>去掉首尾空白与开头的 #，去空、去重（忽略大小写），并限制数量与长度。</summary>
    public static List<string> NormalizeTags(IEnumerable<string>? tags)
    {
        var result = new List<string>();
        if (tags is null) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in tags)
        {
            if (result.Count >= MaxTagsPerTask) break;
            var tag = (raw ?? string.Empty).Trim().TrimStart('#').Trim();
            if (tag.Length == 0) continue;
            tag = Clamp(tag, MaxTagLength);
            if (seen.Add(tag)) result.Add(tag);
        }
        return result;
    }

    private static string Clamp(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];

    private static bool IsExpectedIoFailure(Exception exception)
        => exception is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException;

    private void TryBackupCorruptFile()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            File.Copy(FilePath, CorruptBackupPath, overwrite: true);
        }
        catch (Exception)
        {
            // 备份失败不影响“按空清单打开”；下一次保存仍会写回干净的 JSON。
        }
    }

    private TodoDatabase Normalize(TodoDatabase loaded, List<string> warnings)
    {
        var now = _timeProvider.GetUtcNow();
        var db = new TodoDatabase { Version = SchemaVersion };

        // 清单：补 Id、去重、限制数量，保证至少有一个清单。
        var listIds = new HashSet<Guid>();
        var lists = new List<TodoList>();
        var rawLists = loaded.Lists ?? new List<TodoList>();
        var droppedLists = 0;
        foreach (var raw in rawLists)
        {
            if (raw is null) continue;
            if (lists.Count >= MaxLists)
            {
                droppedLists++;
                continue;
            }

            var id = raw.Id == Guid.Empty || listIds.Contains(raw.Id) ? Guid.NewGuid() : raw.Id;
            listIds.Add(id);
            var name = NormalizeListName(raw.Name);
            lists.Add(new TodoList
            {
                Id = id,
                Name = name.Length == 0 ? DefaultListName : name,
                CreatedAt = raw.CreatedAt == default ? now : raw.CreatedAt,
                SortOrder = raw.SortOrder
            });
        }

        lists = lists.OrderBy(l => l.SortOrder).ThenBy(l => l.CreatedAt).ThenBy(l => l.Id).ToList();
        for (var i = 0; i < lists.Count; i++) lists[i].SortOrder = i;

        if (lists.Count == 0)
        {
            var inbox = new TodoList { Id = Guid.NewGuid(), Name = DefaultListName, CreatedAt = now, SortOrder = 0 };
            lists.Add(inbox);
            listIds.Add(inbox.Id);
        }

        db.Lists = lists;
        if (droppedLists > 0) warnings.Add($"清单数量超过上限 {MaxLists}，已忽略多余的 {droppedLists} 个。");

        // 任务：补 Id、修正孤儿清单、裁剪文本与标签/步骤，限制数量。
        var firstListId = lists[0].Id;
        var taskIds = new HashSet<Guid>();
        var tasks = new List<TodoTask>();
        var rawTasks = loaded.Tasks ?? new List<TodoTask>();
        var droppedTasks = 0;
        var orphanTasks = 0;
        foreach (var raw in rawTasks)
        {
            if (raw is null) continue;
            if (tasks.Count >= MaxTasks)
            {
                droppedTasks++;
                continue;
            }

            var id = raw.Id == Guid.Empty || taskIds.Contains(raw.Id) ? Guid.NewGuid() : raw.Id;
            taskIds.Add(id);

            var title = NormalizeTitle(raw.Title);
            if (title.Length == 0) title = "未命名任务";

            var listId = raw.ListId;
            if (!listIds.Contains(listId))
            {
                listId = firstListId;
                orphanTasks++;
            }

            var createdAt = raw.CreatedAt == default ? now : raw.CreatedAt;
            var updatedAt = raw.UpdatedAt == default ? createdAt : raw.UpdatedAt;
            DateTimeOffset? dueDate = raw.DueDate is { } rawDue && rawDue != default ? rawDue : null;
            var hasDueTime = dueDate.HasValue && raw.HasDueTime;
            DateTimeOffset? completedAt = raw.IsCompleted
                ? (raw.CompletedAt is { } rawCompleted && rawCompleted != default ? rawCompleted : updatedAt)
                : null;

            var task = new TodoTask
            {
                Id = id,
                ListId = listId,
                Title = title,
                Notes = NormalizeNotes(raw.Notes),
                DueDate = dueDate,
                HasDueTime = hasDueTime,
                IsImportant = raw.IsImportant,
                IsCompleted = raw.IsCompleted,
                CompletedAt = completedAt,
                Tags = NormalizeTags(raw.Tags),
                Steps = NormalizeSteps(raw.Steps, now),
                CreatedAt = createdAt,
                UpdatedAt = updatedAt
            };
            tasks.Add(task);
        }

        db.Tasks = tasks;
        if (droppedTasks > 0) warnings.Add($"任务数量超过上限 {MaxTasks}，已忽略多余的 {droppedTasks} 条。");
        if (orphanTasks > 0) warnings.Add($"有 {orphanTasks} 条任务引用了不存在的清单，已移入「{DefaultListName}」。");
        return db;
    }

    private static List<TodoStep> NormalizeSteps(List<TodoStep>? rawSteps, DateTimeOffset now)
    {
        var steps = new List<TodoStep>();
        if (rawSteps is null) return steps;

        var ids = new HashSet<Guid>();
        foreach (var raw in rawSteps)
        {
            if (raw is null || steps.Count >= MaxStepsPerTask) continue;
            var title = NormalizeStepTitle(raw.Title);
            if (title.Length == 0) continue;
            var id = raw.Id == Guid.Empty || ids.Contains(raw.Id) ? Guid.NewGuid() : raw.Id;
            ids.Add(id);
            var createdAt = raw.CreatedAt == default ? now : raw.CreatedAt;
            steps.Add(new TodoStep
            {
                Id = id,
                Title = title,
                IsCompleted = raw.IsCompleted,
                CompletedAt = raw.IsCompleted ? (raw.CompletedAt is { } completed && completed != default ? completed : createdAt) : null,
                CreatedAt = createdAt
            });
        }

        return steps;
    }
}
