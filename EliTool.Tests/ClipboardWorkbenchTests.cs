using System.Globalization;
using System.Text;
using System.Text.Json;
using EliTool.Core.Productivity;

namespace EliTool.Tests;

public class ClipboardWorkbenchTests
{
    private static readonly DateTimeOffset BaseTime = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

    private sealed class FixedTimeProvider : TimeProvider
    {
        private DateTimeOffset _now;

        public FixedTimeProvider(DateTimeOffset start) => _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now += delta;
    }

    // ---------- 合并 ----------

    [Fact]
    public void Merge_JoinsInOrder_WithDefaultNewline()
    {
        var result = ClipboardMergeService.Merge(new[] { "第一行", "第二行", "第三行" });

        Assert.True(result.Succeeded);
        Assert.Equal("第一行\n第二行\n第三行", result.Text);
        Assert.Equal(3, result.IncludedCount);
        Assert.Equal(0, result.SkippedCount);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void Merge_SkipsEmptyAndWhitespaceItems_WithoutDuplicateSeparators()
    {
        var result = ClipboardMergeService.Merge(new string?[] { "a", null, "", "   ", "b", "\t\r\n", "c" }, "|");

        Assert.True(result.Succeeded);
        Assert.Equal("a|b|c", result.Text);
        Assert.Equal(3, result.IncludedCount);
        Assert.Equal(4, result.SkippedCount);
    }

    [Fact]
    public void Merge_UsesCustomSeparator_AndSupportsEmptySeparator()
    {
        Assert.Equal("a--b", ClipboardMergeService.Merge(new[] { "a", "b" }, "--").Text);
        Assert.Equal("ab", ClipboardMergeService.Merge(new[] { "a", "b" }, string.Empty).Text);
        Assert.Equal("a\nb", ClipboardMergeService.Merge(new[] { "a", "b" }, null).Text);
        Assert.Equal("a\n\nb", ClipboardMergeService.Merge(new[] { "a", "b" }, "\n\n").Text);
    }

    [Fact]
    public void Merge_EmptyInput_ReturnsEmptySuccess()
    {
        var empty = ClipboardMergeService.Merge(Array.Empty<string?>());
        Assert.True(empty.Succeeded);
        Assert.Equal(string.Empty, empty.Text);
        Assert.Equal(0, empty.IncludedCount);

        var nullInput = ClipboardMergeService.Merge(null);
        Assert.True(nullInput.Succeeded);
        Assert.Equal(string.Empty, nullInput.Text);

        var allEmpty = ClipboardMergeService.Merge(new string?[] { null, "", " " });
        Assert.True(allEmpty.Succeeded);
        Assert.Equal(string.Empty, allEmpty.Text);
        Assert.Equal(3, allEmpty.SkippedCount);
    }

    [Fact]
    public void Merge_AtByteLimit_Succeeds_AndOverLimit_FailsWithoutTruncation()
    {
        var half = new string('a', ClipboardLimits.MaxMergedBytes / 2);
        var atLimit = ClipboardMergeService.Merge(new[] { half, half }, string.Empty);
        Assert.True(atLimit.Succeeded);
        Assert.Equal(ClipboardLimits.MaxMergedBytes, atLimit.Text.Length);

        var over = ClipboardMergeService.Merge(new[] { half, half, "c" }, string.Empty);
        Assert.False(over.Succeeded);
        Assert.Equal(string.Empty, over.Text);
        Assert.False(string.IsNullOrWhiteSpace(over.ErrorMessage));
        Assert.Equal(2, over.IncludedCount);
    }

    [Fact]
    public void Merge_CountsSeparatorBytesTowardsLimit()
    {
        var half = new string('x', ClipboardLimits.MaxMergedBytes / 2);
        var withSeparator = ClipboardMergeService.Merge(new[] { half, half }, "!");

        Assert.False(withSeparator.Succeeded);
        Assert.Equal(string.Empty, withSeparator.Text);
    }

    [Fact]
    public void Merge_UsesUtf8ByteCount_ForMultibyteText()
    {
        var maxChinese = new string('汉', ClipboardLimits.MaxMergedBytes / 3);
        Assert.True(ClipboardMergeService.Merge(new[] { maxChinese }).Succeeded);

        var tooMany = new string('汉', ClipboardLimits.MaxMergedBytes / 3 + 1);
        var result = ClipboardMergeService.Merge(new[] { tooMany });
        Assert.False(result.Succeeded);
        Assert.Equal(string.Empty, result.Text);
    }

    [Fact]
    public void MergeEntries_UsesTextAndHtmlFallback_SkipsNonText()
    {
        var entries = new List<ClipboardEntry?>
        {
            ClipboardEntry.CreateText("一"),
            null,
            ClipboardEntry.CreateImage(new byte[] { 1, 2, 3 }),
            ClipboardEntry.CreateFiles(new[] { @"C:\a.txt" }),
            ClipboardEntry.CreateHtml("<b>二</b>", "二"),
            ClipboardEntry.CreateHtml("<i>no text fallback</i>"),
            ClipboardEntry.CreateText("三")
        };

        var result = ClipboardMergeService.MergeEntries(entries, "|");

        Assert.True(result.Succeeded);
        Assert.Equal("一|二|三", result.Text);
        Assert.Equal(3, result.IncludedCount);
        Assert.Equal(4, result.SkippedCount);
    }

    // ---------- 历史：加入 / 排序 / 上限 ----------

    [Fact]
    public void Add_AssignsIdAndCreatedAt_AndRejectsInvalidContent()
    {
        var time = new FixedTimeProvider(BaseTime);
        var history = new ClipboardHistory(10, time);

        var stored = history.Add(ClipboardEntry.CreateText("你好"));
        Assert.NotNull(stored);
        Assert.False(string.IsNullOrEmpty(stored!.Id));
        Assert.Equal(BaseTime, stored.CreatedAt);
        Assert.Equal(1, history.Count);
        Assert.Same(stored, history.Find(stored.Id));

        Assert.Null(history.Add(null));
        Assert.Null(history.AddText("   "));
        Assert.Null(history.AddText(null));
        Assert.Null(history.AddHtml("  "));
        Assert.Null(history.AddImage(null));
        Assert.Null(history.AddImage(Array.Empty<byte>()));
        Assert.Null(history.AddFiles(Array.Empty<string>()));
        Assert.Equal(1, history.Count);
    }

    [Fact]
    public void Entries_AreOrderedPinnedFirst_ThenNewestFirst()
    {
        var time = new FixedTimeProvider(BaseTime);
        var history = new ClipboardHistory(10, time);
        var a = history.AddText("a")!;
        time.Advance(TimeSpan.FromSeconds(1));
        var b = history.AddText("b")!;
        time.Advance(TimeSpan.FromSeconds(1));
        var c = history.AddText("c")!;

        Assert.Equal(new[] { "c", "b", "a" }, history.Entries.Select(e => e.Text).ToArray());

        Assert.True(history.SetPinned(a.Id, true));
        Assert.Equal(new[] { "a", "c", "b" }, history.Entries.Select(e => e.Text).ToArray());
        Assert.Equal(1, history.PinnedCount);

        Assert.True(history.TogglePin(a.Id));
        Assert.False(a.IsPinned);
        Assert.Equal(new[] { "c", "b", "a" }, history.Entries.Select(e => e.Text).ToArray());
        Assert.False(history.TogglePin("missing"));
        Assert.False(history.SetPinned("missing", true));
    }

    [Fact]
    public void Add_OverCap_EvictsOldestUnpinnedEntry()
    {
        var time = new FixedTimeProvider(BaseTime);
        var history = new ClipboardHistory(3, time);
        var a = history.AddText("a")!;
        time.Advance(TimeSpan.FromSeconds(1));
        var b = history.AddText("b")!;
        time.Advance(TimeSpan.FromSeconds(1));
        var c = history.AddText("c")!;
        time.Advance(TimeSpan.FromSeconds(1));
        var d = history.AddText("d")!;

        Assert.Equal(3, history.Count);
        Assert.Null(history.Find(a.Id));
        Assert.NotNull(history.Find(b.Id));
        Assert.NotNull(history.Find(c.Id));
        Assert.NotNull(history.Find(d.Id));
        Assert.Equal(new[] { "d", "c", "b" }, history.Entries.Select(e => e.Text).ToArray());
    }

    [Fact]
    public void Add_OverCap_NeverEvictsPinnedEntries()
    {
        var time = new FixedTimeProvider(BaseTime);
        var history = new ClipboardHistory(3, time);
        var a = history.AddText("a")!;
        time.Advance(TimeSpan.FromSeconds(1));
        var b = history.AddText("b")!;
        time.Advance(TimeSpan.FromSeconds(1));
        var c = history.AddText("c")!;
        history.SetPinned(a.Id, true);
        time.Advance(TimeSpan.FromSeconds(1));
        var d = history.AddText("d")!;

        Assert.Equal(3, history.Count);
        Assert.NotNull(history.Find(a.Id));
        Assert.Null(history.Find(b.Id));
        Assert.NotNull(history.Find(c.Id));
        Assert.NotNull(history.Find(d.Id));
        Assert.Equal(new[] { "a", "d", "c" }, history.Entries.Select(e => e.Text).ToArray());
    }

    [Fact]
    public void Add_WhenAllEntriesPinned_IsRejected_AndPinnedAreKept()
    {
        var time = new FixedTimeProvider(BaseTime);
        var history = new ClipboardHistory(2, time);
        var a = history.AddText("a")!;
        time.Advance(TimeSpan.FromSeconds(1));
        var b = history.AddText("b")!;
        history.SetPinned(a.Id, true);
        history.SetPinned(b.Id, true);
        time.Advance(TimeSpan.FromSeconds(1));

        var c = history.AddText("c");

        Assert.Null(c);
        Assert.Equal(2, history.Count);
        Assert.NotNull(history.Find(a.Id));
        Assert.NotNull(history.Find(b.Id));
        Assert.Equal(2, history.PinnedCount);
    }

    [Fact]
    public void DefaultCap_IsTwoHundred()
    {
        var time = new FixedTimeProvider(BaseTime);
        var history = new ClipboardHistory();
        for (var i = 0; i < ClipboardLimits.MaxEntries + 5; i++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            Assert.NotNull(history.AddText("item-" + i));
        }

        Assert.Equal(200, history.Count);
        Assert.Equal(ClipboardLimits.MaxEntries, history.MaxEntries);
        Assert.Null(history.Find(history.Entries[^1].Id + "x"));
        Assert.DoesNotContain(history.Entries, e => e.Text == "item-0");
        Assert.Contains(history.Entries, e => e.Text == "item-204");
    }

    // ---------- 历史：搜索 / 筛选 ----------

    [Fact]
    public void Search_MatchesTextHtmlAndFilePaths_CaseInsensitively()
    {
        var time = new FixedTimeProvider(BaseTime);
        var history = new ClipboardHistory(10, time);
        history.AddText("Hello World");
        history.AddHtml("<p>你好，世界</p>", "你好，世界");
        history.AddFiles(new[] { @"C:\Reports\Q1-Summary.pdf", @"D:\notes.txt" });
        history.AddImage(new byte[] { 1, 2, 3 }, 10, 20);

        Assert.Equal(4, history.Count);
        Assert.Equal(4, history.Search(null).Count);
        Assert.Equal(4, history.Search("   ").Count);
        Assert.Equal(1, history.Search("hello").Count);
        Assert.Equal(1, history.Search("WORLD").Count);
        Assert.Equal(1, history.Search("summary").Count);
        Assert.Equal(1, history.Search("世界").Count);
        Assert.Equal(1, history.Search("<p>").Count);
        Assert.Empty(history.Search("不存在的关键词"));
    }

    [Fact]
    public void Search_FiltersByKind_AndCombinesWithQuery()
    {
        var time = new FixedTimeProvider(BaseTime);
        var history = new ClipboardHistory(10, time);
        history.AddText("Hello World");
        history.AddHtml("<p>Hello HTML</p>", "Hello HTML");
        history.AddFiles(new[] { @"C:\Hello.txt" });
        history.AddImage(new byte[] { 1, 2, 3 }, 10, 20);

        Assert.Single(history.Search(null, ClipboardKindFilter.Text));
        Assert.Single(history.Search(null, ClipboardKindFilter.Html));
        Assert.Single(history.Search(null, ClipboardKindFilter.Files));
        Assert.Single(history.Search(null, ClipboardKindFilter.Image));
        Assert.Equal(4, history.Search(null, ClipboardKindFilter.All).Count);

        Assert.Empty(history.Search("Hello", ClipboardKindFilter.Image));
        Assert.Single(history.Search("Hello", ClipboardKindFilter.Html));
        Assert.Single(history.Search("Hello", ClipboardKindFilter.Text));
        Assert.Single(history.Search("Hello", ClipboardKindFilter.Files));
    }

    // ---------- 历史：编辑 / 删除 / 清空 / 载入 ----------

    [Fact]
    public void UpdateText_EditsTextEntry_AndMarksEdited()
    {
        var history = new ClipboardHistory(10, new FixedTimeProvider(BaseTime));
        var entry = history.AddText("原始")!;

        Assert.True(history.UpdateText(entry.Id, "修改后"));
        Assert.Equal("修改后", entry.Text);
        Assert.True(entry.IsEdited);

        Assert.False(history.UpdateText(entry.Id, "   "));
        Assert.Equal("修改后", entry.Text);
        Assert.False(history.UpdateText(entry.Id, null));
        Assert.False(history.UpdateText(entry.Id, new string('x', ClipboardLimits.MaxTextBytes + 1)));
        Assert.Equal("修改后", entry.Text);
        Assert.False(history.UpdateText("missing", "x"));
    }

    [Fact]
    public void UpdateText_OnHtmlEntry_ChangesOnlyPlainTextFallback()
    {
        var history = new ClipboardHistory(10, new FixedTimeProvider(BaseTime));
        var html = history.AddHtml("<b>hi</b>", "hi")!;

        Assert.True(history.UpdateText(html.Id, "edited"));
        Assert.Equal("edited", html.Text);
        Assert.Equal("<b>hi</b>", html.Html);
        Assert.True(html.IsEdited);
    }

    [Fact]
    public void UpdateText_RejectsImageAndFilesEntries()
    {
        var history = new ClipboardHistory(10, new FixedTimeProvider(BaseTime));
        var image = history.AddImage(new byte[] { 1, 2, 3 }, 10, 20)!;
        var files = history.AddFiles(new[] { @"C:\a.txt" })!;

        Assert.False(history.UpdateText(image.Id, "x"));
        Assert.False(history.UpdateText(files.Id, "x"));
    }

    [Fact]
    public void Delete_AndClear_Work()
    {
        var time = new FixedTimeProvider(BaseTime);
        var history = new ClipboardHistory(10, time);
        var a = history.AddText("a")!;
        time.Advance(TimeSpan.FromSeconds(1));
        var b = history.AddText("b")!;

        Assert.True(history.Delete(a.Id));
        Assert.False(history.Delete(a.Id));
        Assert.False(history.Delete(null));
        Assert.Equal(1, history.Count);
        Assert.NotNull(history.Find(b.Id));

        history.Clear();
        Assert.Equal(0, history.Count);
        Assert.Empty(history.Entries);
        Assert.Null(history.Find(b.Id));
    }

    [Fact]
    public void Load_ReplacesEntries_SkipsImagesAndInvalid_AndTrimsToCap()
    {
        var source = new List<ClipboardEntry>();
        for (var i = 0; i < 5; i++)
        {
            source.Add(new ClipboardEntry
            {
                Id = "id" + i,
                Kind = ClipboardEntryKind.Text,
                Text = "t" + i,
                CreatedAt = BaseTime.AddSeconds(i)
            });
        }

        source.Add(ClipboardEntry.CreateImage(new byte[] { 1, 2 }, 1, 1));
        source.Add(new ClipboardEntry { Id = "empty", Kind = ClipboardEntryKind.Text, Text = "   " });
        source.Add(new ClipboardEntry { Id = "id4", Kind = ClipboardEntryKind.Text, Text = "duplicate", CreatedAt = BaseTime });

        var history = new ClipboardHistory(3, new FixedTimeProvider(BaseTime));
        var loaded = history.Load(source);

        Assert.Equal(3, loaded);
        Assert.Equal(3, history.Count);
        Assert.Null(history.Find("id0"));
        Assert.Null(history.Find("id1"));
        Assert.NotNull(history.Find("id2"));
        Assert.NotNull(history.Find("id3"));
        Assert.Equal("t4", history.Find("id4")!.Text);
        Assert.DoesNotContain(history.Entries, e => e.Kind == ClipboardEntryKind.Image);
        Assert.Null(history.Find("empty"));
    }

    [Fact]
    public void Load_NullOrEmpty_ClearsHistory()
    {
        var history = new ClipboardHistory(10, new FixedTimeProvider(BaseTime));
        history.AddText("a");
        Assert.Equal(0, history.Load(null));
        Assert.Equal(0, history.Count);
    }

    // ---------- 模型与校验 ----------

    [Fact]
    public void Validate_ChecksKindSpecificFieldsAndLimits()
    {
        Assert.NotNull(ClipboardHistory.Validate(null));
        Assert.NotNull(ClipboardHistory.Validate(ClipboardEntry.CreateText(string.Empty)));
        Assert.Null(ClipboardHistory.Validate(ClipboardEntry.CreateText("ok")));
        Assert.NotNull(ClipboardHistory.Validate(ClipboardEntry.CreateText(new string('a', ClipboardLimits.MaxTextBytes + 1))));
        Assert.NotNull(ClipboardHistory.Validate(ClipboardEntry.CreateHtml("  ")));
        Assert.Null(ClipboardHistory.Validate(ClipboardEntry.CreateHtml("<b>x</b>", string.Empty)));
        Assert.NotNull(ClipboardHistory.Validate(ClipboardEntry.CreateImage(null)));
        Assert.NotNull(ClipboardHistory.Validate(ClipboardEntry.CreateImage(Array.Empty<byte>())));
        Assert.NotNull(ClipboardHistory.Validate(ClipboardEntry.CreateImage(new byte[ClipboardLimits.MaxImageBytes + 1])));
        Assert.NotNull(ClipboardHistory.Validate(ClipboardEntry.CreateFiles(Array.Empty<string>())));
        Assert.Null(ClipboardHistory.Validate(ClipboardEntry.CreateFiles(new[] { @"C:\a.txt" })));
        Assert.NotNull(ClipboardHistory.Validate(new ClipboardEntry { Kind = ClipboardEntryKind.Files, FilePaths = new List<string> { "" } }));
        Assert.NotNull(ClipboardHistory.Validate(new ClipboardEntry { Kind = (ClipboardEntryKind)99 }));
    }

    [Fact]
    public void CreateFiles_DeduplicatesCaseInsensitively_AndDropsEmptyPaths()
    {
        var entry = ClipboardEntry.CreateFiles(new[] { @"C:\a.txt", @"c:\A.TXT", "", "   ", @"D:\b.txt" });

        Assert.Equal(ClipboardEntryKind.Files, entry.Kind);
        Assert.Equal(new[] { @"C:\a.txt", @"D:\b.txt" }, entry.FilePaths);
        Assert.Equal(string.Empty, entry.Text);
        Assert.Equal(string.Empty, entry.Html);
    }

    [Fact]
    public void HtmlAndFilesModels_KeepTheirFields()
    {
        var html = ClipboardEntry.CreateHtml("<b>富文本</b>", "富文本");
        Assert.Equal(ClipboardEntryKind.Html, html.Kind);
        Assert.Equal("<b>富文本</b>", html.Html);
        Assert.Equal("富文本", html.Text);

        var image = ClipboardEntry.CreateImage(new byte[] { 9, 8, 7 }, 640, 480);
        Assert.Equal(ClipboardEntryKind.Image, image.Kind);
        Assert.Equal(new byte[] { 9, 8, 7 }, image.ImageBytes);
        Assert.Equal(640, image.ImageWidth);
        Assert.Equal(480, image.ImageHeight);

        var files = ClipboardEntry.CreateFiles(new[] { @"C:\a.txt" });
        Assert.Equal(ClipboardEntryKind.Files, files.Kind);
        Assert.Equal(new[] { @"C:\a.txt" }, files.FilePaths);
    }

    [Fact]
    public void DisplayHelpers_FormatKindBytesAndPreview()
    {
        Assert.Equal("文本", ClipboardEntryDisplay.GetKindLabel(ClipboardEntryKind.Text));
        Assert.Equal("HTML", ClipboardEntryDisplay.GetKindLabel(ClipboardEntryKind.Html));
        Assert.Equal("图片", ClipboardEntryDisplay.GetKindLabel(ClipboardEntryKind.Image));
        Assert.Equal("文件", ClipboardEntryDisplay.GetKindLabel(ClipboardEntryKind.Files));

        Assert.Equal("512 B", ClipboardEntryDisplay.FormatBytes(512));
        Assert.Equal("1 KiB", ClipboardEntryDisplay.FormatBytes(1024));
        Assert.Equal("1.5 MiB", ClipboardEntryDisplay.FormatBytes(1024 * 1024 + 512 * 1024));

        var text = ClipboardEntry.CreateText("  第一行\n\t第二行  ");
        Assert.Equal("第一行 第二行", ClipboardEntryDisplay.GetPreview(text));
        Assert.Equal("3 B", ClipboardEntryDisplay.GetSizeText(ClipboardEntry.CreateText("abc")));

        var longText = ClipboardEntry.CreateText(new string('x', 250));
        var preview = ClipboardEntryDisplay.GetPreview(longText, 100);
        Assert.Equal(101, preview.Length);
        Assert.EndsWith("…", preview);

        var emoji = new string('a', 9) + "😀" + "b";
        Assert.Equal(new string('a', 9) + "…", ClipboardEntryDisplay.GetPreview(ClipboardEntry.CreateText(emoji), 10));

        var files = ClipboardEntry.CreateFiles(new[] { @"C:\a.txt", @"D:\b.txt" });
        Assert.Contains("等 2 个文件", ClipboardEntryDisplay.GetPreview(files));
        Assert.Equal("图片 10 × 20", ClipboardEntryDisplay.GetPreview(ClipboardEntry.CreateImage(new byte[] { 1 }, 10, 20)));

        var time = new DateTimeOffset(2027, 1, 2, 10, 30, 0, TimeSpan.Zero);
        Assert.Equal(time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), ClipboardEntryDisplay.FormatCreatedAt(time));
    }

    [Fact]
    public void ImageBytes_AreNeverSerialized()
    {
        var entry = ClipboardEntry.CreateImage(new byte[] { 1, 2, 3, 4 }, 2, 2);
        var json = JsonSerializer.Serialize(entry);

        Assert.DoesNotContain("ImageBytes", json);
        Assert.DoesNotContain(Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }), json);
        Assert.Contains("\"Kind\":2", json);
    }

    // ---------- CF_HTML 解析 ----------

    private static string BuildCfHtml(string document, int fragmentStart, int fragmentEnd)
    {
        const string template = "Version:0.9\r\nStartHTML:{0:0000000000}\r\nEndHTML:{1:0000000000}\r\nStartFragment:{2:0000000000}\r\nEndFragment:{3:0000000000}\r\n";
        var placeholder = string.Format(CultureInfo.InvariantCulture, template, 0, 0, 0, 0);
        var headerBytes = Encoding.UTF8.GetByteCount(placeholder);
        var startFragmentBytes = headerBytes + Encoding.UTF8.GetByteCount(document.Substring(0, fragmentStart));
        var endFragmentBytes = headerBytes + Encoding.UTF8.GetByteCount(document.Substring(0, fragmentEnd));
        var endHtmlBytes = headerBytes + Encoding.UTF8.GetByteCount(document);
        var header = string.Format(CultureInfo.InvariantCulture, template, headerBytes, endHtmlBytes, startFragmentBytes, endFragmentBytes);
        return header + document;
    }

    [Fact]
    public void HtmlParser_ExtractsFragment_UsingByteOffsets()
    {
        const string fragment = "<p>你好，<b>世界</b> 🌍</p>";
        const string startComment = "<!--StartFragment-->";
        const string endComment = "<!--EndFragment-->";
        var document = "<html><body>" + startComment + fragment + endComment + "</body></html>";
        var fragmentStart = document.IndexOf(startComment, StringComparison.Ordinal) + startComment.Length;
        var fragmentEnd = document.IndexOf(endComment, StringComparison.Ordinal);
        var raw = BuildCfHtml(document, fragmentStart, fragmentEnd);

        Assert.Equal(fragment, ClipboardHtmlParser.ExtractFragment(raw));
    }

    [Fact]
    public void HtmlParser_PlainHtmlWithoutHeader_IsReturnedTrimmed()
    {
        Assert.Equal("<b>hello</b>", ClipboardHtmlParser.ExtractFragment("  <b>hello</b>  "));
        Assert.Equal("<b>x</b>", ClipboardHtmlParser.ExtractFragment("<b>x</b>\0"));
        Assert.Equal(string.Empty, ClipboardHtmlParser.ExtractFragment(null));
        Assert.Equal(string.Empty, ClipboardHtmlParser.ExtractFragment("   "));
    }

    [Fact]
    public void HtmlParser_FallsBackToFragmentComments_WhenOffsetsAreInvalid()
    {
        var raw = "Version:0.9\r\nStartFragment:999999999\r\nEndFragment:999999999\r\n<html><!--StartFragment--><i>片段</i><!--EndFragment--></html>";
        Assert.Equal("<i>片段</i>", ClipboardHtmlParser.ExtractFragment(raw));
    }

    // ---------- 本地 JSON 持久化 ----------

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "etool-clipboard-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task Store_MissingFile_ReturnsEmpty_AndDoesNotCreateIt()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "clipboard", "history.json");
            var store = new ClipboardHistoryStore(path);

            Assert.False(store.Exists);
            var result = await store.LoadAsync();
            Assert.False(result.FileExists);
            Assert.False(result.WasCorrupt);
            Assert.Empty(result.Entries);
            Assert.False(File.Exists(path));
        }
        finally
        {
            TryDeleteDirectory(directory);
        }
    }

    [Fact]
    public async Task Store_RoundTripsTextHtmlAndFiles_ButNeverImages()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "nested", "history.json");
            var store = new ClipboardHistoryStore(path);
            var time = new FixedTimeProvider(BaseTime);
            var history = new ClipboardHistory(10, time);

            var text = history.AddText("你好")!;
            text.IsPinned = true;
            time.Advance(TimeSpan.FromSeconds(1));
            var html = history.AddHtml("<b>富文本</b>", "富文本")!;
            Assert.True(history.UpdateText(html.Id, "改过的后备"));
            time.Advance(TimeSpan.FromSeconds(1));
            var files = history.AddFiles(new[] { @"C:\Reports\a.pdf", @"D:\b.txt" })!;
            time.Advance(TimeSpan.FromSeconds(1));
            var image = history.AddImage(new byte[] { 1, 2, 3, 4 }, 10, 20)!;

            var saved = await store.SaveAsync(history.Entries);
            Assert.Equal(3, saved);
            Assert.True(store.Exists);
            var json = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("ImageBytes", json);
            Assert.DoesNotContain(Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }), json);

            var loaded = await store.LoadAsync();
            Assert.True(loaded.FileExists);
            Assert.False(loaded.WasCorrupt);
            Assert.Equal(3, loaded.Entries.Count);
            Assert.DoesNotContain(loaded.Entries, e => e.Kind == ClipboardEntryKind.Image);
            Assert.DoesNotContain(loaded.Entries, e => e.Id == image.Id);

            var loadedText = loaded.Entries.Single(e => e.Id == text.Id);
            Assert.Equal("你好", loadedText.Text);
            Assert.True(loadedText.IsPinned);
            Assert.Equal(BaseTime, loadedText.CreatedAt);

            var loadedHtml = loaded.Entries.Single(e => e.Id == html.Id);
            Assert.Equal("<b>富文本</b>", loadedHtml.Html);
            Assert.Equal("改过的后备", loadedHtml.Text);
            Assert.True(loadedHtml.IsEdited);

            var loadedFiles = loaded.Entries.Single(e => e.Id == files.Id);
            Assert.Equal(files.FilePaths, loadedFiles.FilePaths);
            Assert.Null(loadedFiles.ImageBytes);

            // 重新载入内存历史：置顶优先，其次从新到旧。
            var restored = new ClipboardHistory(10, time);
            Assert.Equal(3, restored.Load(loaded.Entries));
            Assert.Equal(text.Id, restored.Entries[0].Id);
            Assert.Equal(files.Id, restored.Entries[1].Id);
            Assert.Equal(html.Id, restored.Entries[2].Id);

            // 另一个 Store 实例读取同一文件。
            var secondStore = new ClipboardHistoryStore(path);
            Assert.Equal(3, (await secondStore.LoadAsync()).Entries.Count);
        }
        finally
        {
            TryDeleteDirectory(directory);
        }
    }

    [Fact]
    public async Task Store_SaveEmptyList_CreatesValidEmptyFile()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "history.json");
            var store = new ClipboardHistoryStore(path);

            Assert.Equal(0, await store.SaveAsync(Array.Empty<ClipboardEntry>()));
            Assert.True(File.Exists(path));

            var loaded = await store.LoadAsync();
            Assert.True(loaded.FileExists);
            Assert.False(loaded.WasCorrupt);
            Assert.Empty(loaded.Entries);
        }
        finally
        {
            TryDeleteDirectory(directory);
        }
    }

    [Fact]
    public async Task Store_CorruptJson_IsTolerated_WithoutThrowing()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "history.json");
            await File.WriteAllTextAsync(path, "{ this is not valid json");
            var store = new ClipboardHistoryStore(path);

            var loaded = await store.LoadAsync();
            Assert.True(loaded.FileExists);
            Assert.True(loaded.WasCorrupt);
            Assert.Empty(loaded.Entries);
            Assert.False(string.IsNullOrWhiteSpace(loaded.ErrorMessage));

            await File.WriteAllTextAsync(path, "{\"entries\": 1}");
            var wrongShape = await store.LoadAsync();
            Assert.True(wrongShape.WasCorrupt);
            Assert.Empty(wrongShape.Entries);
        }
        finally
        {
            TryDeleteDirectory(directory);
        }
    }

    [Fact]
    public async Task Store_WhitespaceOnlyFile_ReturnsEmpty_WithoutCorruptFlag()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "history.json");
            await File.WriteAllTextAsync(path, "   \r\n  ");
            var store = new ClipboardHistoryStore(path);

            var loaded = await store.LoadAsync();
            Assert.True(loaded.FileExists);
            Assert.False(loaded.WasCorrupt);
            Assert.Empty(loaded.Entries);
        }
        finally
        {
            TryDeleteDirectory(directory);
        }
    }

    [Fact]
    public async Task Store_SkipsInvalidImageAndDuplicateEntries_WhenLoading()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "history.json");
            var entries = new List<ClipboardEntry?>
            {
                new() { Id = "a", Kind = ClipboardEntryKind.Text, Text = "ok" },
                new() { Id = "b", Kind = ClipboardEntryKind.Text, Text = "   " },
                new() { Id = "c", Kind = ClipboardEntryKind.Image, ImageBytes = new byte[] { 1, 2 } },
                new() { Id = "a", Kind = ClipboardEntryKind.Text, Text = "duplicate" },
                null
            };
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(entries));
            var store = new ClipboardHistoryStore(path);

            var loaded = await store.LoadAsync();

            Assert.True(loaded.FileExists);
            Assert.False(loaded.WasCorrupt);
            Assert.Single(loaded.Entries);
            Assert.Equal("ok", loaded.Entries[0].Text);
            Assert.Equal(4, loaded.SkippedCount);
        }
        finally
        {
            TryDeleteDirectory(directory);
        }
    }

    [Fact]
    public async Task Store_Delete_RemovesFile_AndIsIdempotent()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "history.json");
            var store = new ClipboardHistoryStore(path);
            await store.SaveAsync(new[] { ClipboardEntry.CreateText("a") });
            Assert.True(store.Exists);

            Assert.True(await store.DeleteAsync());
            Assert.False(store.Exists);
            Assert.False(await store.DeleteAsync());
        }
        finally
        {
            TryDeleteDirectory(directory);
        }
    }
}
