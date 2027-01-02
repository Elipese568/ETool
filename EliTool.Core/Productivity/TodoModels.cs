#nullable enable

namespace EliTool.Core.Productivity;

/// <summary>待办页的四个内置智能视图。自定义清单另由 <see cref="TodoList"/> 表示。</summary>
public enum TodoSmartView
{
    /// <summary>未完成且到期日不晚于今天（含逾期）。</summary>
    Today = 0,

    /// <summary>未完成且标记为重要。</summary>
    Important = 1,

    /// <summary>已完成，最近完成的在前。</summary>
    Completed = 2,

    /// <summary>当前清单内的全部任务（未完成在前）。</summary>
    All = 3
}

/// <summary>用户自定义清单。每个任务恰好属于一个清单。</summary>
public sealed class TodoList
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>侧栏中的显示顺序，值小的在前。</summary>
    public int SortOrder { get; set; }
}

/// <summary>任务的子步骤。只做勾选，不单独设到期日。</summary>
public sealed class TodoStep
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title { get; set; } = string.Empty;

    public bool IsCompleted { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>一条待办任务。DueDate 为空表示未设到期日；HasDueTime 区分“仅日期”与“日期 + 时刻”。</summary>
public sealed class TodoTask
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ListId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    /// <summary>到期时刻。仅日期时取当地当天 00:00（HasDueTime=false），仅用于比较日期。</summary>
    public DateTimeOffset? DueDate { get; set; }

    /// <summary>是否由用户指定了具体时刻；false 表示只有日期。</summary>
    public bool HasDueTime { get; set; }

    public bool IsImportant { get; set; }

    public bool IsCompleted { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public List<string> Tags { get; set; } = new();

    public List<TodoStep> Steps { get; set; } = new();

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>待办 JSON 文件的根对象。Version 预留给以后迁移，目前恒为 1。</summary>
public sealed class TodoDatabase
{
    public int Version { get; set; } = TodoStore.SchemaVersion;

    public List<TodoList> Lists { get; set; } = new();

    public List<TodoTask> Tasks { get; set; } = new();
}

/// <summary>
/// 智能视图的筛选与排序规则（纯函数，不依赖 UI，也不依赖系统时钟）。
/// Today：未完成且到期日 ≤ 今天（含逾期），按到期时刻升序；
/// Important：未完成且重要，按到期时刻升序（无到期日排后）；
/// Completed：已完成，按完成时刻降序；
/// All：未完成在前 → 重要在前 → 有到期日在前 → 到期时刻升序 → 创建时间降序。
/// 传入 listId 时先限定到该自定义清单（VM 对自定义清单使用 All 规则）。
/// </summary>
public static class TodoQuery
{
    public static string GetDisplayName(TodoSmartView view) => view switch
    {
        TodoSmartView.Today => "今日",
        TodoSmartView.Important => "重要",
        TodoSmartView.Completed => "已完成",
        _ => "全部"
    };

    /// <summary>把到期时刻换算到 now 所在偏移后的本地日历日。</summary>
    public static DateOnly GetLocalDate(DateTimeOffset value, DateTimeOffset now)
        => DateOnly.FromDateTime(value.ToOffset(now.Offset).DateTime);

    public static DateOnly GetToday(DateTimeOffset now) => DateOnly.FromDateTime(now.DateTime);

    /// <summary>到期日不晚于今天（含逾期）；没有到期日返回 false。</summary>
    public static bool IsDueTodayOrOverdue(TodoTask task, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(task);
        return task.DueDate.HasValue && GetLocalDate(task.DueDate.Value, now) <= GetToday(now);
    }

    public static bool IsOverdue(TodoTask task, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(task);
        return !task.IsCompleted && task.DueDate.HasValue && GetLocalDate(task.DueDate.Value, now) < GetToday(now);
    }

    public static bool IsDueToday(TodoTask task, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(task);
        return task.DueDate.HasValue && GetLocalDate(task.DueDate.Value, now) == GetToday(now);
    }

    public static bool Matches(TodoTask task, TodoSmartView view, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(task);
        return view switch
        {
            TodoSmartView.Today => !task.IsCompleted && IsDueTodayOrOverdue(task, now),
            TodoSmartView.Important => !task.IsCompleted && task.IsImportant,
            TodoSmartView.Completed => task.IsCompleted,
            _ => true
        };
    }

    public static IReadOnlyList<TodoTask> Select(
        IEnumerable<TodoTask> tasks,
        TodoSmartView view,
        DateTimeOffset now,
        Guid? listId = null)
    {
        ArgumentNullException.ThrowIfNull(tasks);

        var source = tasks.Where(t => t is not null && (listId is null || t.ListId == listId.Value));
        switch (view)
        {
            case TodoSmartView.Today:
                return source
                    .Where(t => !t.IsCompleted && IsDueTodayOrOverdue(t, now))
                    .OrderBy(t => t.DueDate)
                    .ThenByDescending(t => t.IsImportant)
                    .ThenByDescending(t => t.CreatedAt)
                    .ThenBy(t => t.Id)
                    .ToList();

            case TodoSmartView.Important:
                return source
                    .Where(t => !t.IsCompleted && t.IsImportant)
                    .OrderBy(t => t.DueDate.HasValue ? 0 : 1)
                    .ThenBy(t => t.DueDate)
                    .ThenByDescending(t => t.CreatedAt)
                    .ThenBy(t => t.Id)
                    .ToList();

            case TodoSmartView.Completed:
                return source
                    .Where(t => t.IsCompleted)
                    .OrderByDescending(t => t.CompletedAt ?? DateTimeOffset.MinValue)
                    .ThenByDescending(t => t.UpdatedAt)
                    .ThenBy(t => t.Id)
                    .ToList();

            default:
                return source
                    .OrderBy(t => t.IsCompleted ? 1 : 0)
                    .ThenByDescending(t => t.IsImportant)
                    .ThenBy(t => t.DueDate.HasValue ? 0 : 1)
                    .ThenBy(t => t.DueDate)
                    .ThenByDescending(t => t.CreatedAt)
                    .ThenBy(t => t.Id)
                    .ToList();
        }
    }

    public static int Count(IEnumerable<TodoTask> tasks, TodoSmartView view, DateTimeOffset now, Guid? listId = null)
        => Select(tasks, view, now, listId).Count;
}
