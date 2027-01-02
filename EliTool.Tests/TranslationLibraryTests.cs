using System.Net;
using System.Text;
using System.Text.Json;
using EliTool.Core.Translation;

namespace EliTool.Tests;

/// <summary>
/// T12（C3 + C4）行为测试：翻译历史 / 生词本 JSON 存储、CSV 与 Anki TSV 导出、
/// 英文词典的输入资格、URL 编码、JSON 解析与失败路径。词典测试全部用假 HttpMessageHandler，不联网。
/// </summary>
public class TranslationLibraryTests : IDisposable
{
    private readonly string _tempDirectory;

    public TranslationLibraryTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "ETool.Tests", "translation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    private string TempFile(string name) => Path.Combine(_tempDirectory, name);

    private static TranslationHistoryRecord Record(
        string id,
        string source,
        string translated,
        DateTimeOffset createdAt,
        string engine = "TestEngine",
        string sourceLanguage = "en",
        string targetLanguage = "zh-CN") => new()
        {
            Id = id,
            SourceText = source,
            TranslatedText = translated,
            SourceLanguage = sourceLanguage,
            TargetLanguage = targetLanguage,
            EngineName = engine,
            CreatedAt = createdAt
        };

    private static readonly DateTimeOffset BaseTime = new(2027, 1, 2, 9, 30, 0, TimeSpan.Zero);

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedTimeProvider(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
            => _handler = handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
            : this((request, _) => Task.FromResult(handler(request)))
        {
        }

        public List<Uri> RequestUris { get; } = new();

        public List<HttpMethod> RequestMethods { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUris.Add(request.RequestUri!);
            RequestMethods.Add(request.Method);
            return _handler(request, cancellationToken);
        }
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    // ==================== 翻译历史存储 ====================

    [Fact]
    public async Task History_Append_AssignsIdAndCreatedAt_AndPersistsAllFields()
    {
        var path = TempFile("history.json");
        var store = new TranslationHistoryStore(path, new FixedTimeProvider(BaseTime));

        var saved = await store.AppendAsync(new TranslationHistoryRecord
        {
            SourceText = "Hello",
            TranslatedText = "你好",
            SourceLanguage = "en",
            TargetLanguage = "zh-CN",
            EngineName = "OpenAI-compatible"
        });

        Assert.False(string.IsNullOrWhiteSpace(saved.Id));
        Assert.Equal(BaseTime, saved.CreatedAt);
        Assert.True(File.Exists(path));

        var loaded = await new TranslationHistoryStore(path).LoadAsync();
        var record = Assert.Single(loaded);
        Assert.Equal(saved.Id, record.Id);
        Assert.Equal("Hello", record.SourceText);
        Assert.Equal("你好", record.TranslatedText);
        Assert.Equal("en", record.SourceLanguage);
        Assert.Equal("zh-CN", record.TargetLanguage);
        Assert.Equal("OpenAI-compatible", record.EngineName);
        Assert.Equal(BaseTime, record.CreatedAt);

        // 文件是包含约定字段名的 JSON 文本。
        var json = await File.ReadAllTextAsync(path);
        Assert.Contains("\"Id\"", json);
        Assert.Contains("\"SourceText\"", json);
        Assert.Contains("\"TranslatedText\"", json);
        Assert.Contains("\"SourceLanguage\"", json);
        Assert.Contains("\"TargetLanguage\"", json);
        Assert.Contains("\"EngineName\"", json);
        Assert.Contains("\"CreatedAt\"", json);
        Assert.DoesNotContain("\"SourceText\":null", json);
    }

    [Fact]
    public async Task History_Append_PreservesCallerSuppliedIdAndTime()
    {
        var path = TempFile("history.json");
        var store = new TranslationHistoryStore(path, new FixedTimeProvider(BaseTime));
        var createdAt = new DateTimeOffset(2026, 12, 31, 23, 59, 58, TimeSpan.FromHours(8));

        var saved = await store.AppendAsync(Record("fixed-id", "a", "b", createdAt));

        Assert.Equal("fixed-id", saved.Id);
        Assert.Equal(createdAt, saved.CreatedAt);
        var loaded = Assert.Single(await store.LoadAsync());
        Assert.Equal("fixed-id", loaded.Id);
        Assert.Equal(createdAt, loaded.CreatedAt);
    }

    [Fact]
    public async Task History_Append_SameIdReplacesInsteadOfDuplicating()
    {
        var path = TempFile("history.json");
        var store = new TranslationHistoryStore(path);

        await store.AppendAsync(Record("same", "first source", "first target", BaseTime));
        await store.AppendAsync(Record("same", "second source", "second target", BaseTime.AddMinutes(5)));

        var only = Assert.Single(await store.LoadAsync());
        Assert.Equal("same", only.Id);
        Assert.Equal("second source", only.SourceText);
        Assert.Equal("second target", only.TranslatedText);
        Assert.Equal(BaseTime.AddMinutes(5), only.CreatedAt);
    }

    [Fact]
    public async Task History_Load_SortsNewestFirst()
    {
        var path = TempFile("history.json");
        var store = new TranslationHistoryStore(path);

        await store.AppendAsync(Record("old", "old", "旧", BaseTime));
        await store.AppendAsync(Record("newest", "newest", "最新", BaseTime.AddMinutes(10)));
        await store.AppendAsync(Record("middle", "middle", "中间", BaseTime.AddMinutes(5)));

        var loaded = await store.LoadAsync();
        Assert.Equal(new[] { "newest", "middle", "old" }, loaded.Select(record => record.Id).ToArray());
    }

    [Fact]
    public async Task History_Delete_RemovesOnlyTarget_AndReportsWhetherRemoved()
    {
        var path = TempFile("history.json");
        var store = new TranslationHistoryStore(path);
        await store.AppendAsync(Record("keep", "a", "甲", BaseTime));
        await store.AppendAsync(Record("drop", "b", "乙", BaseTime.AddMinutes(1)));

        Assert.True(await store.DeleteAsync("drop"));
        Assert.False(await store.DeleteAsync("drop"));
        Assert.False(await store.DeleteAsync(""));
        Assert.False(await store.DeleteAsync(null));

        var remaining = Assert.Single(await store.LoadAsync());
        Assert.Equal("keep", remaining.Id);
    }

    [Fact]
    public async Task History_Clear_EmptiesFile_AndIsRepeatable()
    {
        var path = TempFile("history.json");
        var store = new TranslationHistoryStore(path);
        await store.AppendAsync(Record("one", "a", "甲", BaseTime));

        await store.ClearAsync();
        Assert.Empty(await store.LoadAsync());

        await store.ClearAsync();
        Assert.Empty(await store.LoadAsync());
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task History_Load_MissingOrEmptyFile_ReturnsEmpty()
    {
        var missing = new TranslationHistoryStore(TempFile("missing.json"));
        Assert.Empty(await missing.LoadAsync());

        var emptyPath = TempFile("empty.json");
        await File.WriteAllTextAsync(emptyPath, "   ");
        Assert.Empty(await new TranslationHistoryStore(emptyPath).LoadAsync());
    }

    [Fact]
    public async Task History_Load_CorruptJson_DoesNotThrow_AndAppendRecovers()
    {
        var path = TempFile("history.json");
        await File.WriteAllTextAsync(path, "{ this is not valid json ");
        var store = new TranslationHistoryStore(path);

        Assert.Empty(await store.LoadAsync());
        Assert.Empty(await store.SearchAsync("anything"));

        var recovered = await store.AppendAsync(Record("fresh", "ok", "好", BaseTime));
        var loaded = await store.LoadAsync();
        var only = Assert.Single(loaded);
        Assert.Equal("fresh", only.Id);
        Assert.Equal(recovered.Id, only.Id);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[null, null]")]
    [InlineData("[{\"Id\":\"half\",\"SourceText\":")]
    public async Task History_Load_UnexpectedJsonShape_ReturnsEmptyWithoutThrowing(string json)
    {
        var path = TempFile("shape-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(path, json);

        var loaded = await new TranslationHistoryStore(path).LoadAsync();
        Assert.Empty(loaded);
    }

    [Fact]
    public async Task History_Search_MatchesFieldsCaseInsensitively_AndBlankReturnsAll()
    {
        var path = TempFile("history.json");
        var store = new TranslationHistoryStore(path);
        await store.AppendAsync(Record("a", "Good Morning", "早上好", BaseTime, "Ollama", "en", "zh-CN"));
        await store.AppendAsync(Record("b", "Bonjour", "你好", BaseTime.AddMinutes(1), "OpenAI-compatible", "fr", "zh-CN"));
        await store.AppendAsync(Record("c", "Night", "夜", BaseTime.AddMinutes(2), "Ollama", "en", "ja"));

        Assert.Equal(new[] { "a" }, (await store.SearchAsync("MORNING")).Select(r => r.Id).ToArray());
        Assert.Equal(new[] { "c", "a" }, (await store.SearchAsync("ollama")).Select(r => r.Id).ToArray());
        Assert.Equal(new[] { "b", "a" }, (await store.SearchAsync("zh-cn")).Select(r => r.Id).ToArray());
        Assert.Equal(new[] { "b" }, (await store.SearchAsync("你好")).Select(r => r.Id).ToArray());
        Assert.Empty(await store.SearchAsync("missing-term"));
        Assert.Equal(3, (await store.SearchAsync(null)).Count);
        Assert.Equal(3, (await store.SearchAsync("   ")).Count);
    }

    [Fact]
    public async Task History_Append_ConcurrentCalls_AllPersistedWithUniqueIds()
    {
        var path = TempFile("history.json");
        var store = new TranslationHistoryStore(path);

        var tasks = Enumerable.Range(0, 16)
            .Select(index => store.AppendAsync(Record(string.Empty, "source " + index, "target " + index, BaseTime.AddSeconds(index))))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(16, results.Select(record => record.Id).Distinct().Count());
        var loaded = await store.LoadAsync();
        Assert.Equal(16, loaded.Count);
        Assert.Equal(16, loaded.Select(record => record.Id).Distinct().Count());
    }

    [Fact]
    public async Task History_Append_NullRecord_ThrowsArgumentNullException()
    {
        var store = new TranslationHistoryStore(TempFile("history.json"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => store.AppendAsync(null!));
    }

    [Fact]
    public void History_DefaultPath_IsUnderLocalApplicationData()
    {
        var path = TranslationHistoryStore.GetDefaultFilePath();
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ETool", "translation", "history.json"),
            path);
        Assert.Equal(path, new TranslationHistoryStore().FilePath);
    }

    // ==================== 生词本存储 ====================

    [Fact]
    public async Task Vocabulary_AddLoadUpdateDelete_RoundTrip()
    {
        var path = TempFile("vocab.json");
        var store = new VocabularyStore(path, new FixedTimeProvider(BaseTime));

        var added = await store.AddAsync(new VocabularyEntry
        {
            Word = "ephemeral",
            Phonetic = "/ɪˈfemərəl/",
            Meaning = "短暂的；转瞬即逝的",
            Note = "GRE"
        });

        Assert.False(string.IsNullOrWhiteSpace(added.Id));
        Assert.Equal(BaseTime, added.CreatedAt);

        var loaded = Assert.Single(await store.LoadAsync());
        Assert.Equal(added.Id, loaded.Id);
        Assert.Equal("ephemeral", loaded.Word);
        Assert.Equal("/ɪˈfemərəl/", loaded.Phonetic);
        Assert.Equal("短暂的；转瞬即逝的", loaded.Meaning);
        Assert.Equal("GRE", loaded.Note);

        var updated = new VocabularyEntry
        {
            Id = added.Id,
            Word = "ephemeral",
            Phonetic = "/x/",
            Meaning = "新释义",
            Note = "新备注"
        };
        Assert.True(await store.UpdateAsync(updated));

        var afterUpdate = Assert.Single(await store.LoadAsync());
        Assert.Equal("/x/", afterUpdate.Phonetic);
        Assert.Equal("新释义", afterUpdate.Meaning);
        Assert.Equal("新备注", afterUpdate.Note);
        Assert.Equal(added.CreatedAt, afterUpdate.CreatedAt);
        Assert.Equal(added.Id, afterUpdate.Id);

        Assert.True(await store.DeleteAsync(added.Id));
        Assert.Empty(await store.LoadAsync());
        Assert.False(await store.DeleteAsync(added.Id));
    }

    [Fact]
    public async Task Vocabulary_Add_SameWordDifferentCase_MergesWithoutDuplicating()
    {
        var path = TempFile("vocab.json");
        var store = new VocabularyStore(path);

        var first = await store.AddAsync(new VocabularyEntry
        {
            Word = "Hello",
            Phonetic = "/həˈləʊ/",
            Meaning = "你好",
            Note = "greeting"
        });
        var second = await store.AddAsync(new VocabularyEntry
        {
            Word = "hello",
            Phonetic = "",
            Meaning = "",
            Note = "常用"
        });

        Assert.Equal(first.Id, second.Id);
        var only = Assert.Single(await store.LoadAsync());
        Assert.Equal("hello", only.Word);
        Assert.Equal("/həˈləʊ/", only.Phonetic);
        Assert.Equal("你好", only.Meaning);
        Assert.Equal("常用", only.Note);
    }

    [Fact]
    public async Task Vocabulary_Add_BlankWord_ThrowsArgumentException()
    {
        var store = new VocabularyStore(TempFile("vocab.json"));
        await Assert.ThrowsAsync<ArgumentException>(() => store.AddAsync(new VocabularyEntry { Word = "   " }));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => store.AddAsync(null!));
    }

    [Fact]
    public async Task Vocabulary_UpdateMissingId_ReturnsFalse_AndBlankWordThrows()
    {
        var store = new VocabularyStore(TempFile("vocab.json"));
        Assert.False(await store.UpdateAsync(new VocabularyEntry { Id = "missing", Word = "word" }));
        Assert.False(await store.UpdateAsync(new VocabularyEntry { Id = "", Word = "word" }));
        await Assert.ThrowsAsync<ArgumentException>(() => store.UpdateAsync(new VocabularyEntry { Id = "x", Word = " " }));
    }

    [Fact]
    public async Task Vocabulary_Clear_EmptiesFile()
    {
        var store = new VocabularyStore(TempFile("vocab.json"));
        await store.AddAsync(new VocabularyEntry { Word = "alpha", Meaning = "甲" });
        await store.ClearAsync();
        Assert.Empty(await store.LoadAsync());
    }

    [Fact]
    public async Task Vocabulary_Load_CorruptJson_DoesNotThrow_AndAddRecovers()
    {
        var path = TempFile("vocab.json");
        await File.WriteAllTextAsync(path, "not json at all");
        var store = new VocabularyStore(path);

        Assert.Empty(await store.LoadAsync());

        await store.AddAsync(new VocabularyEntry { Word = "recover", Meaning = "恢复" });
        var only = Assert.Single(await store.LoadAsync());
        Assert.Equal("recover", only.Word);
    }

    [Fact]
    public async Task Vocabulary_Search_MatchesWordPhoneticMeaningNote()
    {
        var store = new VocabularyStore(TempFile("vocab.json"));
        await store.AddAsync(new VocabularyEntry { Word = "serendipity", Phonetic = "/ˌserənˈdɪpəti/", Meaning = "意外发现", Note = "positivity" });
        await store.AddAsync(new VocabularyEntry { Word = "ephemeral", Phonetic = "/ɪˈfemərəl/", Meaning = "短暂的", Note = "GRE" });

        Assert.Equal(new[] { "serendipity" }, (await store.SearchAsync("SERENDIP")).Select(e => e.Word).ToArray());
        Assert.Equal(new[] { "ephemeral" }, (await store.SearchAsync("femər")).Select(e => e.Word).ToArray());
        Assert.Equal(new[] { "serendipity" }, (await store.SearchAsync("意外")).Select(e => e.Word).ToArray());
        Assert.Equal(new[] { "ephemeral" }, (await store.SearchAsync("gre")).Select(e => e.Word).ToArray());
        Assert.Empty(await store.SearchAsync("nothing"));
        Assert.Equal(2, (await store.SearchAsync("")).Count);
    }

    [Fact]
    public void Vocabulary_DefaultPath_IsUnderLocalApplicationData()
    {
        var path = VocabularyStore.GetDefaultFilePath();
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ETool", "translation", "vocab.json"),
            path);
        Assert.Equal(path, new VocabularyStore().FilePath);
    }

    // ==================== CSV / Anki TSV 导出 ====================

    [Fact]
    public void Export_HistoryCsv_HasHeader_Rfc4180Escaping_AndTrailingCrLf()
    {
        var record = Record("id,1", "He said \"hi\"", "line1\nline2", BaseTime, "=Engine");
        var csv = TranslationExportService.ExportHistoryCsv(new[] { record });

        Assert.StartsWith(TranslationExportService.HistoryCsvHeader + "\r\n", csv);
        Assert.EndsWith("\r\n", csv);
        Assert.Contains("\"id,1\"", csv);
        Assert.Contains("\"He said \"\"hi\"\"\"", csv);
        Assert.Contains("\"line1\nline2\"", csv);
        Assert.Contains("'=Engine", csv);
        Assert.Contains(BaseTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture), csv);
    }

    [Fact]
    public void Export_HistoryCsv_EmptyOrNull_IsHeaderOnly()
    {
        var expected = TranslationExportService.HistoryCsvHeader + "\r\n";
        Assert.Equal(expected, TranslationExportService.ExportHistoryCsv(Array.Empty<TranslationHistoryRecord>()));
        Assert.Equal(expected, TranslationExportService.ExportHistoryCsv(null));
    }

    [Fact]
    public void Export_VocabularyCsv_HasHeader_AndEscapesCommasQuotesNewlines()
    {
        var entry = new VocabularyEntry
        {
            Word = "hello",
            Phonetic = "/həˈloʊ/",
            Meaning = "问候, 招呼",
            Note = "say \"hi\"\nline2"
        };
        var csv = TranslationExportService.ExportVocabularyCsv(new[] { entry });

        Assert.StartsWith(TranslationExportService.VocabularyCsvHeader + "\r\n", csv);
        Assert.Contains("hello,/həˈloʊ/,\"问候, 招呼\",\"say \"\"hi\"\"\nline2\"", csv);
        Assert.EndsWith("\r\n", csv);
        Assert.Equal(TranslationExportService.VocabularyCsvHeader + "\r\n", TranslationExportService.ExportVocabularyCsv(null));
    }

    [Fact]
    public void Export_VocabularyAnkiTsv_FourTabSeparatedColumns_NoHeader_TabsAndNewlinesFolded()
    {
        var entries = new[]
        {
            new VocabularyEntry { Word = "hello", Phonetic = "/həˈloʊ/", Meaning = "问候\t招呼", Note = "line1\nline2" },
            new VocabularyEntry { Word = "world", Phonetic = "", Meaning = "世界", Note = "" }
        };

        var tsv = TranslationExportService.ExportVocabularyAnkiTsv(entries);
        var lines = tsv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, lines.Length);
        Assert.Equal("hello\t/həˈloʊ/\t问候 招呼\tline1 line2", lines[0]);
        Assert.Equal("world\t\t世界\t", lines[1]);
        Assert.DoesNotContain("\t\t\t", lines[0]);
        Assert.Equal(string.Empty, TranslationExportService.ExportVocabularyAnkiTsv(null));
        Assert.Equal(string.Empty, TranslationExportService.ExportVocabularyAnkiTsv(Array.Empty<VocabularyEntry>()));
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+SUM(A1)", "'+SUM(A1)")]
    [InlineData("-1+1", "'-1+1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    public void Export_FormulaInjectionPrefixesDangerousLeadingCharacters(string input, string expected)
    {
        Assert.Equal(expected, TranslationExportService.EscapeCsvField(input));
        Assert.Equal(expected, TranslationExportService.EscapeTsvField(input));
    }

    [Fact]
    public void Export_EscapeCsvField_QuotesAndFormulaPrefix_CombineCorrectly()
    {
        Assert.Equal("plain", TranslationExportService.EscapeCsvField("plain"));
        Assert.Equal(string.Empty, TranslationExportService.EscapeCsvField(null));
        Assert.Equal("\"a,b\"", TranslationExportService.EscapeCsvField("a,b"));
        Assert.Equal("\"a\"\"b\"", TranslationExportService.EscapeCsvField("a\"b"));
        Assert.Equal("\"'=a,b\"", TranslationExportService.EscapeCsvField("=a,b"));
        Assert.Equal("\"'=a\"\"b\"", TranslationExportService.EscapeCsvField("=a\"b"));
    }

    [Fact]
    public void Export_Vocabulary_FormulaInjection_AppliesToCsvAndAnkiRows()
    {
        var entries = new[]
        {
            new VocabularyEntry { Word = "=cmd", Phonetic = "+1", Meaning = "-2", Note = "@x" }
        };

        var csv = TranslationExportService.ExportVocabularyCsv(entries);
        var tsv = TranslationExportService.ExportVocabularyAnkiTsv(entries);

        Assert.Contains("'=cmd,'+1,'-2,'@x", csv);
        Assert.Equal("'=cmd\t'+1\t'-2\t'@x\r\n", tsv);
    }

    [Fact]
    public void Export_Bytes_StartWithUtf8Bom_AndDecodeToTextExport()
    {
        var records = new[] { Record("id", "源文", "译文", BaseTime) };
        var historyBytes = TranslationExportService.ExportHistoryCsvBytes(records);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, historyBytes.Take(3).ToArray());
        Assert.Equal(
            TranslationExportService.ExportHistoryCsv(records),
            Encoding.UTF8.GetString(historyBytes, 3, historyBytes.Length - 3));

        var entries = new[] { new VocabularyEntry { Word = "hello", Meaning = "你好" } };
        var csvBytes = TranslationExportService.ExportVocabularyCsvBytes(entries);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, csvBytes.Take(3).ToArray());
        Assert.Equal(
            TranslationExportService.ExportVocabularyCsv(entries),
            Encoding.UTF8.GetString(csvBytes, 3, csvBytes.Length - 3));

        var ankiBytes = TranslationExportService.ExportVocabularyAnkiTsvBytes(entries);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, ankiBytes.Take(3).ToArray());
        Assert.Equal(
            TranslationExportService.ExportVocabularyAnkiTsv(entries),
            Encoding.UTF8.GetString(ankiBytes, 3, ankiBytes.Length - 3));

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, TranslationExportService.ExportVocabularyAnkiTsvBytes(Array.Empty<VocabularyEntry>()));
    }

    [Fact]
    public void Export_EncodedBomBytes_AreNotDoubledWhenDecoded()
    {
        var bytes = TranslationExportService.EncodeUtf8WithBom("中文");
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
        Assert.Equal("中文", Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
        Assert.Equal(3 + Encoding.UTF8.GetByteCount("中文"), bytes.Length);
    }

    // ==================== 英文词典：输入资格与 URL ====================

    [Theory]
    [InlineData("go")]
    [InlineData("hello")]
    [InlineData("Hello")]
    [InlineData("well-known")]
    [InlineData("can't")]
    [InlineData("rock'n'roll")]
    [InlineData("O'Brien")]
    [InlineData("a-b")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdefghij")] // 36 个字母
    public void Dictionary_EligibleWords_AreAccepted(string word)
    {
        Assert.True(EnglishDictionaryService.IsEligibleWord(word));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdefghijk")] // 37 个字母
    [InlineData("hello world")]
    [InlineData("hello1")]
    [InlineData("héllo")]
    [InlineData("中文")]
    [InlineData("hello!")]
    [InlineData("-hello")]
    [InlineData("hello-")]
    [InlineData("hello'")]
    [InlineData("'hello")]
    [InlineData("a--b")]
    [InlineData("rock''n")]
    [InlineData("rock - roll")]
    [InlineData("hello_world")]
    [InlineData("hello.world")]
    public void Dictionary_IneligibleWords_AreRejected(string? word)
    {
        Assert.False(EnglishDictionaryService.IsEligibleWord(word));
    }

    [Fact]
    public void Dictionary_TrimsSurroundingWhitespace_ForEligibilityAndUrl()
    {
        Assert.True(EnglishDictionaryService.IsEligibleWord("  hello  "));
        Assert.Equal(EnglishDictionaryService.EndpointPrefix + "hello", EnglishDictionaryService.BuildRequestUrl("  hello  "));
    }

    [Fact]
    public void Dictionary_BuildRequestUrl_UsesEndpoint_AndPercentEncodesApostrophe()
    {
        Assert.Equal("https://api.dictionaryapi.dev/api/v2/entries/en/hello", EnglishDictionaryService.BuildRequestUrl("hello"));
        Assert.Equal("https://api.dictionaryapi.dev/api/v2/entries/en/well-known", EnglishDictionaryService.BuildRequestUrl("well-known"));
        Assert.Equal("https://api.dictionaryapi.dev/api/v2/entries/en/can%27t", EnglishDictionaryService.BuildRequestUrl("can't"));
        Assert.Equal("https://api.dictionaryapi.dev/api/v2/entries/en/O%27Brien", EnglishDictionaryService.BuildRequestUrl("O'Brien"));
        Assert.Throws<ArgumentException>(() => EnglishDictionaryService.BuildRequestUrl("bad word"));
        Assert.Throws<ArgumentException>(() => EnglishDictionaryService.BuildRequestUrl("a"));
    }

    // ==================== 英文词典：JSON 解析与假 handler ====================

    private const string SampleJson = """
    [
      {
        "word": "hello",
        "phonetic": "/həˈləʊ/",
        "phonetics": [
          { "text": "/həˈloʊ/", "audio": "https://api.dictionaryapi.dev/media/pronunciations/en/hello-us.mp3" },
          { "text": "/həˈləʊ/", "audio": "https://api.dictionaryapi.dev/media/pronunciations/en/hello-uk.mp3" },
          { "text": "/hɛˈloʊ/", "audio": "" }
        ],
        "meanings": [
          {
            "partOfSpeech": "noun",
            "definitions": [
              { "definition": "A greeting or expression of goodwill.", "example": "She said hello." },
              { "definition": "An utterance of greeting.", "example": "" }
            ]
          },
          {
            "partOfSpeech": "verb",
            "definitions": [
              { "definition": "To greet with the word hello.", "example": "He helloed his friend." }
            ]
          }
        ]
      }
    ]
    """;

    [Fact]
    public async Task Dictionary_Lookup_ParsesPhoneticsMeaningsAndExamples_FromFakeHandler()
    {
        var handler = new StubHttpMessageHandler(_ => JsonResponse(SampleJson));
        var service = new EnglishDictionaryService(handler);

        var result = await service.LookupAsync("hello");

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal("hello", result.Word);
        Assert.Equal("/həˈloʊ/", result.UsPhonetic);
        Assert.Equal("/həˈləʊ/", result.UkPhonetic);
        Assert.Equal("/həˈləʊ/", result.Phonetic);
        Assert.Contains("美", result.PhoneticDisplay);
        Assert.Contains("英", result.PhoneticDisplay);
        Assert.Equal(2, result.Meanings.Count);

        var noun = result.Meanings[0];
        Assert.Equal("noun", noun.PartOfSpeech);
        Assert.Equal(2, noun.Definitions.Count);
        Assert.Equal("A greeting or expression of goodwill.", noun.Definitions[0].Definition);
        Assert.Equal("She said hello.", noun.Definitions[0].Example);
        Assert.True(noun.Definitions[0].HasExample);
        Assert.Equal(string.Empty, noun.Definitions[1].Example);
        Assert.False(noun.Definitions[1].HasExample);

        var verb = result.Meanings[1];
        Assert.Equal("verb", verb.PartOfSpeech);
        Assert.Single(verb.Definitions);
        Assert.Equal("He helloed his friend.", verb.Definitions[0].Example);

        // 只发一次 GET，URL 正确，且请求确实来自假 handler。
        Assert.Equal(1, handler.RequestUris.Count);
        Assert.Equal(new Uri("https://api.dictionaryapi.dev/api/v2/entries/en/hello"), handler.RequestUris[0]);
        Assert.Equal(HttpMethod.Get, handler.RequestMethods[0]);

        // 加入生词本用的释义摘要：词性 + 前两条释义。
        Assert.Contains("noun: A greeting or expression of goodwill.; An utterance of greeting.", result.MeaningSummary);
        Assert.Contains("verb: To greet with the word hello.", result.MeaningSummary);
    }

    [Fact]
    public async Task Dictionary_Lookup_UsesEncodedUrl_ForApostropheWord()
    {
        var handler = new StubHttpMessageHandler(_ => JsonResponse(SampleJson.Replace("hello", "can't")));
        var service = new EnglishDictionaryService(handler);

        var result = await service.LookupAsync("can't");

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(1, handler.RequestUris.Count);
        Assert.Equal("https://api.dictionaryapi.dev/api/v2/entries/en/can%27t", handler.RequestUris[0].OriginalString);
    }

    [Fact]
    public async Task Dictionary_Lookup_InvalidWord_DoesNotInvokeHandler()
    {
        var handler = new StubHttpMessageHandler(_ => JsonResponse(SampleJson));
        var service = new EnglishDictionaryService(handler);

        foreach (var word in new[] { "", "a", "hello world", "中文", "hello1", "-hello" })
        {
            var result = await service.LookupAsync(word);
            Assert.False(result.Success);
            Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        }

        Assert.Empty(handler.RequestUris);
    }

    [Fact]
    public async Task Dictionary_Lookup_404_ReturnsFriendlyChineseMessage()
    {
        var handler = new StubHttpMessageHandler(_ => JsonResponse(
            "{\"title\":\"No Definitions Found\",\"message\":\"Sorry pal, we couldn't find definitions for the word you were looking for.\",\"resolution\":\"You can try the search again at later time or head to the web instead.\"}",
            HttpStatusCode.NotFound));
        var service = new EnglishDictionaryService(handler);

        var result = await service.LookupAsync("zzzzzz");

        Assert.False(result.Success);
        Assert.Contains("未找到", result.ErrorMessage);
        Assert.Contains("zzzzzz", result.ErrorMessage);
        Assert.Empty(result.Meanings);
    }

    [Fact]
    public async Task Dictionary_Lookup_ServerError_ReturnsStatusMessage()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var service = new EnglishDictionaryService(handler);

        var result = await service.LookupAsync("hello");

        Assert.False(result.Success);
        Assert.Contains("HTTP 500", result.ErrorMessage);
    }

    [Theory]
    [InlineData("this is not json")]
    [InlineData("[{\"word\":\"hello\",")]
    [InlineData("{\"title\":\"No Definitions Found\"}")]
    [InlineData("[]")]
    [InlineData("")]
    [InlineData("[{}]")]
    [InlineData("[{\"word\":\"hello\",\"meanings\":[]}]")]
    public async Task Dictionary_Lookup_InvalidOrUnusableJson_ReturnsFailureWithoutThrowing(string body)
    {
        var handler = new StubHttpMessageHandler(_ => JsonResponse(body));
        var service = new EnglishDictionaryService(handler);

        var result = await service.LookupAsync("hello");

        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Empty(result.Meanings);
    }

    [Fact]
    public async Task Dictionary_Lookup_NetworkFailure_ReturnsFriendlyMessage()
    {
        var handler = new StubHttpMessageHandler(_ => throw new HttpRequestException("simulated network failure"));
        var service = new EnglishDictionaryService(handler);

        var result = await service.LookupAsync("hello");

        Assert.False(result.Success);
        Assert.Contains("网络", result.ErrorMessage);
    }

    [Fact]
    public async Task Dictionary_Lookup_Timeout_ReturnsFriendlyMessage()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new TaskCanceledException("simulated timeout"));
        var service = new EnglishDictionaryService(handler);

        var result = await service.LookupAsync("hello");

        Assert.False(result.Success);
        Assert.Contains("超时", result.ErrorMessage);
    }

    [Fact]
    public async Task Dictionary_Lookup_CallerCancellation_PropagatesOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        var handler = new StubHttpMessageHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var service = new EnglishDictionaryService(handler);

        var task = service.LookupAsync("hello", cts.Token);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public void Dictionary_ParseJson_WithoutUsUkAudio_UsesGenericPhonetic()
    {
        const string json = """
        [
          {
            "word": "serendipity",
            "phonetic": "/ˌserənˈdɪpəti/",
            "phonetics": [ { "text": "/ˌserənˈdɪpəti/", "audio": "" } ],
            "meanings": [
              { "partOfSpeech": "noun", "definitions": [ { "definition": "The occurrence of events by chance in a happy way." } ] }
            ]
          }
        ]
        """;

        var result = EnglishDictionaryService.ParseJson(json, "serendipity");

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal("serendipity", result.Word);
        Assert.Equal(string.Empty, result.UsPhonetic);
        Assert.Equal(string.Empty, result.UkPhonetic);
        Assert.Equal("/ˌserənˈdɪpəti/", result.PhoneticDisplay);
        Assert.Equal("noun", Assert.Single(result.Meanings).PartOfSpeech);
        Assert.Equal(string.Empty, Assert.Single(result.Meanings).Definitions[0].Example);
    }

    [Fact]
    public void Dictionary_ParseJson_MergesSamePartOfSpeech_AndDeduplicatesDefinitions()
    {
        const string json = """
        [
          {
            "word": "run",
            "meanings": [
              {
                "partOfSpeech": "verb",
                "definitions": [
                  { "definition": "To move swiftly on foot.", "example": "They run." },
                  { "definition": "To operate.", "example": "Run the program." }
                ]
              }
            ]
          },
          {
            "word": "run",
            "meanings": [
              {
                "partOfSpeech": "verb",
                "definitions": [
                  { "definition": "To move swiftly on foot.", "example": "Duplicate should be dropped." },
                  { "definition": "To manage or control.", "example": "She runs the company." }
                ]
              },
              {
                "partOfSpeech": "noun",
                "definitions": [ { "definition": "An act of running." } ]
              }
            ]
          }
        ]
        """;

        var result = EnglishDictionaryService.ParseJson(json);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(2, result.Meanings.Count);
        var verb = result.Meanings[0];
        Assert.Equal("verb", verb.PartOfSpeech);
        Assert.Equal(3, verb.Definitions.Count);
        Assert.Equal("To move swiftly on foot.", verb.Definitions[0].Definition);
        Assert.Equal("They run.", verb.Definitions[0].Example);
        Assert.Equal("To operate.", verb.Definitions[1].Definition);
        Assert.Equal("To manage or control.", verb.Definitions[2].Definition);
        Assert.Equal("noun", result.Meanings[1].PartOfSpeech);
    }

    [Fact]
    public void Dictionary_ParseJson_FallsBackToRequestedWord_AndReportsMissingDefinition()
    {
        const string json = """
        [ { "phonetic": "/x/", "meanings": [ { "partOfSpeech": "noun", "definitions": [ { "definition": "Something." } ] } ] } ]
        """;

        var success = EnglishDictionaryService.ParseJson(json, "something");
        Assert.True(success.Success, success.ErrorMessage);
        Assert.Equal("something", success.Word);

        var missing = EnglishDictionaryService.ParseJson("[]", "hello");
        Assert.False(missing.Success);
        Assert.False(string.IsNullOrWhiteSpace(missing.ErrorMessage));

        var empty = EnglishDictionaryService.ParseJson(null, "hello");
        Assert.False(empty.Success);
    }

    [Fact]
    public void Dictionary_LookupResult_Fail_HasNoMeaningsAndMessage()
    {
        var result = DictionaryLookupResult.Fail("友好提示");
        Assert.False(result.Success);
        Assert.Equal("友好提示", result.ErrorMessage);
        Assert.Empty(result.Meanings);
        Assert.Equal(string.Empty, result.PhoneticDisplay);
        Assert.Equal(string.Empty, result.MeaningSummary);
    }
}
