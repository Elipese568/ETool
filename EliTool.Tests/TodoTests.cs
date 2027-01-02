using EliTool.Core.Productivity;
using Xunit;

namespace EliTool.Tests;

public sealed class TodoTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "etool-todo-tests", Guid.NewGuid().ToString("N"));
    private readonly DateTimeOffset _now = new(2027, 1, 2, 10, 0, 0, TimeSpan.FromHours(8)); // Saturday

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void QuickAdd_ParsesChineseDate_Time_Tag_AndImportance()
    {
        var r = TodoQuickAddParser.Parse("明天下午3点开会 #工作 !重要", _now);
        Assert.Equal("开会", r.Title);
        Assert.Equal(new DateTimeOffset(2027, 1, 3, 15, 0, 0, TimeSpan.FromHours(8)), r.DueDate);
        Assert.True(r.HasDueTime);
        Assert.True(r.IsImportant);
        Assert.Equal(new[] { "工作" }, r.Tags);
        Assert.Contains("明天", r.Chips);
        Assert.Contains("15:00", r.Chips);
        Assert.Contains("重要", r.Chips);
        Assert.Contains("#工作", r.Chips);
    }

    [Fact]
    public void QuickAdd_ParsesEnglishWeekday_AndColonTime()
    {
        var r = TodoQuickAddParser.Parse("buy milk tomorrow 09:30", _now);
        Assert.Equal("buy milk", r.Title);
        Assert.Equal(new DateTimeOffset(2027, 1, 3, 9, 30, 0, TimeSpan.FromHours(8)), r.DueDate);
        Assert.True(r.HasDueTime);
        Assert.Equal("buy milk", r.Title);
    }

    [Fact]
    public void QuickAdd_ExplicitIsoDate_AndTime()
    {
        var r = TodoQuickAddParser.Parse("2027-01-05 18:00 发布", _now);
        Assert.Equal("发布", r.Title);
        Assert.Equal(new DateTimeOffset(2027, 1, 5, 18, 0, 0, TimeSpan.FromHours(8)), r.DueDate);
        Assert.Equal(1, r.Chips.Count(c => c == "2027-01-05"));
    }

    [Fact]
    public void QuickAdd_ChineseMonthDay_RollsToNextYearWhenPast()
    {
        var r = TodoQuickAddParser.Parse("1月8日 提交报告", _now);
        Assert.Equal("提交报告", r.Title);
        Assert.Equal(new DateTimeOffset(2027, 1, 8, 0, 0, 0, TimeSpan.FromHours(8)), r.DueDate);
        Assert.False(r.HasDueTime);
    }

    [Fact]
    public void QuickAdd_TodayOnly_LeavesEmptyTitle()
    {
        var r = TodoQuickAddParser.Parse("今天", _now);
        Assert.True(r.IsEmpty);
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 0, 0, 0, TimeSpan.FromHours(8)), r.DueDate);
    }

    [Fact]
    public void QuickAdd_NextChineseWeekday_FromSaturday_IsNextMonday()
    {
        var r = TodoQuickAddParser.Parse("下周一 10:00 周会", _now);
        Assert.Equal("周会", r.Title);
        Assert.Equal(new DateTimeOffset(2027, 1, 4, 10, 0, 0, TimeSpan.FromHours(8)), r.DueDate);
    }

    [Fact]
    public void QuickAdd_BareChineseWeekday_IsNearestUpcoming()
    {
        var r = TodoQuickAddParser.Parse("周五 18:00 交稿", _now);
        Assert.Equal(new DateTimeOffset(2027, 1, 8, 18, 0, 0, TimeSpan.FromHours(8)), r.DueDate);
    }

    [Fact]
    public void QuickAdd_NextEnglishWeekday_AndTime()
    {
        var r = TodoQuickAddParser.Parse("next monday 9:00 standup", _now);
        Assert.Equal("standup", r.Title);
        Assert.Equal(new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(8)), r.DueDate);
    }

    [Fact]
    public void QuickAdd_TonightWithHour_UsesEvening()
    {
        var r = TodoQuickAddParser.Parse("今晚8点 看电影", _now);
        Assert.Equal("看电影", r.Title);
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 20, 0, 0, TimeSpan.FromHours(8)), r.DueDate);
    }

    [Fact]
    public void QuickAdd_ChineseHour_Half()
    {
        var r = TodoQuickAddParser.Parse("下午三点半 开会", _now);
        Assert.Equal("开会", r.Title);
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 15, 30, 0, TimeSpan.FromHours(8)), r.DueDate);
    }

    [Fact]
    public void QuickAdd_DoesNotTurnIdiomIntoTime()
    {
        var r = TodoQuickAddParser.Parse("快一点 完成", _now);
        Assert.Equal("快一点 完成", r.Title);
        Assert.Null(r.DueDate);
    }

    [Fact]
    public void QuickAdd_InvalidDate_WarnsAndDoesNotGuess()
    {
        var r = TodoQuickAddParser.Parse("2027-02-30 开会", _now);
        Assert.Null(r.DueDate);
        Assert.NotEmpty(r.Warnings);
        Assert.Contains("2027-02-30", r.Title);
    }

    [Fact]
    public void QuickAdd_TagsOnly_IsEmptyButTagsRecognized()
    {
        var r = TodoQuickAddParser.Parse("#工作 #紧急", _now);
        Assert.True(r.IsEmpty);
        Assert.Equal(new[] { "工作", "紧急" }, r.Tags);
    }

    [Fact]
    public void QuickAdd_BangMarksImportant()
    {
        var r = TodoQuickAddParser.Parse("! 续费域名", _now);
        Assert.True(r.IsImportant);
        Assert.Equal("续费域名", r.Title);
    }

    [Fact]
    public void QuickAdd_Empty_IsEmpty()
    {
        var r = TodoQuickAddParser.Parse("   ", _now);
        Assert.True(r.IsEmpty);
        Assert.Null(r.DueDate);
    }

    [Fact]
    public void TryParseDueInput_AcceptsDateOnlyAndRejectsText()
    {
        Assert.True(TodoQuickAddParser.TryParseDueInput("明天 09:00", _now, out var due, out var hasTime, out _));
        Assert.Equal(new DateTimeOffset(2027, 1, 3, 9, 0, 0, TimeSpan.FromHours(8)), due);
        Assert.True(hasTime);
        Assert.False(TodoQuickAddParser.TryParseDueInput("明天 开会", _now, out _, out _, out var error));
        Assert.Contains("无法识别", error);
        Assert.True(TodoQuickAddParser.TryParseDueInput("", _now, out var none, out _, out _));
        Assert.Null(none);
    }

    [Fact]
    public async Task Store_RoundTripsListsTasksAndSteps()
    {
        var path = Path.Combine(_dir, "todo.json");
        var store = new TodoStore(path);
        await store.LoadAsync();
        var inbox = store.Database.Lists[0];
        var work = store.AddList("工作");
        Assert.NotNull(work);
        var task = store.AddTask(work.Id, "写报告", _now, true, true, new[] { "#工作" });
        Assert.NotNull(task);
        Assert.Equal("写报告", task.Title);
        Assert.Equal(new[] { "工作" }, task.Tags);
        var step = store.AddStep(task.Id, "列提纲");
        Assert.NotNull(step);
        Assert.True(store.SetStepCompleted(task.Id, step.Id, true));
        Assert.True(store.SetTaskImportant(task.Id, true));
        await store.SaveAsync();

        var again = new TodoStore(path);
        await again.LoadAsync();
        Assert.Equal(2, again.Database.Lists.Count);
        var loaded = Assert.Single(again.Database.Tasks);
        Assert.Equal("写报告", loaded.Title);
        Assert.True(loaded.IsImportant);
        Assert.Single(loaded.Tags);
        Assert.Equal("工作", loaded.Tags[0]);
        Assert.Single(loaded.Steps);
        Assert.True(loaded.Steps[0].IsCompleted);
        Assert.True(again.SetTaskCompleted(loaded.Id, true));
        Assert.True(again.FindTask(loaded.Id).IsCompleted);
        Assert.True(again.DeleteTask(loaded.Id));
        Assert.Empty(again.Database.Tasks);
        Assert.True(again.Database.Lists.Any(l => l.Id == inbox.Id));
    }

    [Fact]
    public async Task Store_CorruptJson_LoadsEmptyWithWarningAndBackup()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "todo.json");
        await File.WriteAllTextAsync(path, "{ not valid json");
        var store = new TodoStore(path);
        await store.LoadAsync();
        Assert.NotEmpty(store.LoadWarning);
        Assert.Single(store.Database.Lists);
        Assert.True(File.Exists(store.CorruptBackupPath));
    }

    [Fact]
    public void Query_TodayImportantCompleted_FiltersAndOrders()
    {
        var store = new TodoStore(Path.Combine(_dir, "query.json"));
        var list = store.Database.Lists[0];
        var today = store.AddTask(list.Id, "今天到期", new DateTimeOffset(2027, 1, 2, 18, 0, 0, TimeSpan.FromHours(8)), true);
        var overdue = store.AddTask(list.Id, "逾期", _now.AddDays(-1), false);
        var important = store.AddTask(list.Id, "重要", null, false, true);
        var done = store.AddTask(list.Id, "完成", null);
        store.SetTaskCompleted(done.Id, true);
        Assert.Equal(new[] { "逾期", "今天到期" }, TodoQuery.Select(store.Database.Tasks, TodoSmartView.Today, _now).Select(t => t.Title).ToArray());
        Assert.Contains(TodoQuery.Select(store.Database.Tasks, TodoSmartView.Important, _now), t => t.Id == important.Id);
        Assert.Equal(done.Id, Assert.Single(TodoQuery.Select(store.Database.Tasks, TodoSmartView.Completed, _now)).Id);
        Assert.Equal(4, TodoQuery.Select(store.Database.Tasks, TodoSmartView.All, _now).Count);
        Assert.True(TodoQuery.IsOverdue(overdue, _now));
    }
}
