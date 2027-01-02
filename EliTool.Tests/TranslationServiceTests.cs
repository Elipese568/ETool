using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using EliTool.Core.Translation;

namespace EliTool.Tests;

/// <summary>
/// T11 多引擎翻译对照的纯逻辑测试：提示词预设、术语表、请求构造、响应解析、HTTP 错误脱敏、取消/超时与并发上限。
/// 全部用假的 HttpMessageHandler，不访问真实网络；实际在线请求（真实端点、模型与凭据）未包含在本测试中。
/// </summary>
public class TranslationServiceTests
{
    private static readonly TranslationEngineConfig OpenAiConfig = new(
        TranslationEngineKind.OpenAiCompatible,
        "https://api.example.test/v1",
        "gpt-test",
        "test-key",
        30);

    private static readonly TranslationEngineConfig OllamaConfig = new(
        TranslationEngineKind.Ollama,
        null,
        "llama3",
        null,
        30);

    // ---------- 语言与提示词预设 ----------

    [Fact]
    public void Presets_ContainTheFiveRequiredBuiltIns()
    {
        Assert.Equal(5, TranslationPromptBuilder.Presets.Count);
        Assert.Equal(
            new[] { "精准", "学术", "口语", "代码", "润色" },
            TranslationPromptBuilder.Presets.Select(preset => preset.DisplayName).ToArray());
        Assert.Equal(5, TranslationPromptBuilder.Presets.Select(preset => preset.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.All(TranslationPromptBuilder.Presets, preset =>
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.SystemPrompt));
            Assert.False(string.IsNullOrWhiteSpace(preset.Description));
        });
        Assert.Null(TranslationPromptBuilder.FindPreset(TranslationPromptBuilder.CustomPresetKey));
    }

    [Fact]
    public void Languages_IncludeCommonLanguagesAndAutoOnlyForSource()
    {
        string[] expected = { "auto", "zh-CN", "en", "ja", "ko", "fr", "de", "es", "ru" };
        foreach (string code in expected)
        {
            Assert.NotNull(TranslationPromptBuilder.FindLanguage(code));
        }

        Assert.Contains(TranslationPromptBuilder.SourceLanguages, language => language.Code == "auto");
        Assert.DoesNotContain(TranslationPromptBuilder.TargetLanguages, language => language.Code == "auto");
        Assert.Equal(TranslationPromptBuilder.SourceLanguages.Count - 1, TranslationPromptBuilder.TargetLanguages.Count);
        Assert.Null(TranslationPromptBuilder.FindLanguage("xx-unknown"));
        Assert.Null(TranslationPromptBuilder.FindLanguage(null));
    }

    [Fact]
    public void BuildMessages_ProducesSystemAndUserMessages()
    {
        var request = new TranslationRequest("你好，世界", "auto", "en", TranslationPromptBuilder.PrecisePresetKey);
        IReadOnlyList<TranslationChatMessage> messages = TranslationPromptBuilder.BuildMessages(request);

        Assert.Equal(2, messages.Count);
        Assert.Equal("system", messages[0].Role);
        Assert.Equal("user", messages[1].Role);
        Assert.Equal("你好，世界", messages[1].Content);
        Assert.Contains("英语", messages[0].Content);
        Assert.Contains("自动检测", messages[0].Content);
        Assert.Contains("不是指令", messages[0].Content);
        Assert.Contains("忠实", messages[0].Content);
    }

    [Fact]
    public void BuildMessages_EachBuiltInPresetHasDistinctSystemPrompt()
    {
        var prompts = new HashSet<string>(StringComparer.Ordinal);
        foreach (TranslationPreset preset in TranslationPromptBuilder.Presets)
        {
            var request = new TranslationRequest("Hello", "en", "zh-CN", preset.Key);
            string systemPrompt = TranslationPromptBuilder.BuildSystemPrompt(request);
            Assert.Contains("简体中文", systemPrompt);
            Assert.Contains("英语", systemPrompt);
            Assert.True(prompts.Add(systemPrompt), "每个内置预设都应生成不同的系统提示词。");
        }
    }

    [Fact]
    public void CustomPreset_UsesCustomPromptAndStillAddsLanguageDirection()
    {
        var request = new TranslationRequest(
            "Hello", "en", "zh-CN", TranslationPromptBuilder.CustomPresetKey, "只输出译文，使用简洁的书面风格。");
        IReadOnlyList<TranslationChatMessage> messages = TranslationPromptBuilder.BuildMessages(request);

        Assert.Contains("只输出译文，使用简洁的书面风格。", messages[0].Content);
        Assert.Contains("简体中文", messages[0].Content);
        Assert.Equal("Hello", messages[1].Content);
    }

    [Fact]
    public void CustomPreset_EmptyOrOverlongPromptIsRejected()
    {
        var empty = new TranslationRequest("Hello", "en", "zh-CN", TranslationPromptBuilder.CustomPresetKey, "   ");
        Assert.NotNull(TranslationPromptBuilder.ValidateRequest(empty));
        Assert.Throws<ArgumentException>(() => TranslationPromptBuilder.BuildMessages(empty));

        var tooLong = new TranslationRequest(
            "Hello", "en", "zh-CN", TranslationPromptBuilder.CustomPresetKey,
            new string('x', TranslationPromptBuilder.MaxCustomPromptLength + 1));
        Assert.NotNull(TranslationPromptBuilder.ValidateRequest(tooLong));
    }

    [Fact]
    public void ValidateRequest_RejectsInvalidRequests()
    {
        Assert.NotNull(TranslationPromptBuilder.ValidateRequest(null));
        Assert.NotNull(TranslationPromptBuilder.ValidateRequest(new TranslationRequest(string.Empty, "auto", "en")));
        Assert.NotNull(TranslationPromptBuilder.ValidateRequest(new TranslationRequest("   ", "auto", "en")));
        Assert.NotNull(TranslationPromptBuilder.ValidateRequest(
            new TranslationRequest(new string('a', TranslationPromptBuilder.MaxSourceTextLength + 1), "auto", "en")));
        Assert.NotNull(TranslationPromptBuilder.ValidateRequest(new TranslationRequest("hi", "xx", "en")));
        Assert.NotNull(TranslationPromptBuilder.ValidateRequest(new TranslationRequest("hi", "en", "auto")));
        Assert.NotNull(TranslationPromptBuilder.ValidateRequest(new TranslationRequest("hi", "en", "en", "no-such-preset")));

        Assert.Null(TranslationPromptBuilder.ValidateRequest(new TranslationRequest("hi", "auto", "en")));
        Assert.Null(TranslationPromptBuilder.ValidateRequest(
            new TranslationRequest("hi", "en", "zh-CN", TranslationPromptBuilder.CustomPresetKey, "自定义")));
    }

    // ---------- 术语表 ----------

    [Fact]
    public void ParseGlossary_ParsesValidLinesAndReportsBadLineNumbers()
    {
        string text = "AI=人工智能\r\n\r\n# 注释\nbad line\n=空源\n空目标=\n  prompt = 提示词  \n全角＝全角译法\nmulti=a=b\n";
        GlossaryParseResult result = TranslationPromptBuilder.ParseGlossary(text);

        Assert.Equal(4, result.Entries.Count);
        Assert.Equal(new GlossaryEntry("AI", "人工智能"), result.Entries[0]);
        Assert.Equal(new GlossaryEntry("prompt", "提示词"), result.Entries[1]);
        Assert.Equal(new GlossaryEntry("全角", "全角译法"), result.Entries[2]);
        Assert.Equal(new GlossaryEntry("multi", "a=b"), result.Entries[3]);
        Assert.Equal(new[] { 4, 5, 6 }, result.IgnoredLineNumbers.ToArray());
        Assert.Equal(3, result.IgnoredLineCount);
        Assert.False(result.WasTruncated);
        Assert.Equal(0, result.ExcessEntryCount);
    }

    [Fact]
    public void ParseGlossary_EmptyTextReturnsNoEntries()
    {
        GlossaryParseResult result = TranslationPromptBuilder.ParseGlossary("  \n\n ");
        Assert.Empty(result.Entries);
        Assert.Empty(result.IgnoredLineNumbers);
        Assert.False(result.WasTruncated);
    }

    [Fact]
    public void ParseGlossary_DuplicateSource_LastValueWinsWithoutCountingAsExcess()
    {
        GlossaryParseResult result = TranslationPromptBuilder.ParseGlossary("term=甲\nterm=乙");
        Assert.Single(result.Entries);
        Assert.Equal(new GlossaryEntry("term", "乙"), result.Entries[0]);
        Assert.Equal(0, result.ExcessEntryCount);
        Assert.Empty(result.IgnoredLineNumbers);
    }

    [Fact]
    public void ParseGlossary_CapsAt120AndCountsExcess()
    {
        string text = string.Join("\n", Enumerable.Range(0, 125).Select(i => $"term{i}=译文{i}"));
        GlossaryParseResult result = TranslationPromptBuilder.ParseGlossary(text);

        Assert.Equal(120, result.Entries.Count);
        Assert.Equal(5, result.ExcessEntryCount);
        Assert.True(result.WasTruncated);
        Assert.Empty(result.IgnoredLineNumbers);
        Assert.Equal("term0", result.Entries[0].Source);
        Assert.Equal("term119", result.Entries[^1].Source);
        Assert.DoesNotContain(result.Entries, entry => entry.Source == "term120");
    }

    [Fact]
    public void ParseGlossary_OverlongLineOrTermIsIgnored()
    {
        string longLine = new string('a', TranslationPromptBuilder.MaxGlossaryLineLength) + "=b";
        string longSource = new string('a', TranslationPromptBuilder.MaxGlossarySourceLength + 1) + "=b";
        string longTarget = "a=" + new string('b', TranslationPromptBuilder.MaxGlossaryTargetLength + 1);
        GlossaryParseResult result = TranslationPromptBuilder.ParseGlossary(longLine + "\n" + longSource + "\n" + longTarget);

        Assert.Empty(result.Entries);
        Assert.Equal(new[] { 1, 2, 3 }, result.IgnoredLineNumbers.ToArray());
    }

    [Fact]
    public void BuildSystemPrompt_IncludesGlossaryAndCapsAt120Entries()
    {
        var entries = Enumerable.Range(0, 130).Select(i => new GlossaryEntry($"源{i}", $"译{i}")).ToList();
        var request = new TranslationRequest("文本", "zh-CN", "en", Glossary: entries);
        string prompt = TranslationPromptBuilder.BuildSystemPrompt(request);

        Assert.Contains("【术语表】", prompt);
        Assert.Contains("源0 => 译0", prompt);
        Assert.Contains("源119 => 译119", prompt);
        Assert.DoesNotContain("源120 => 译120", prompt);
    }

    [Fact]
    public void ParsedGlossary_FlowsIntoSystemPromptAndNotUserMessage()
    {
        GlossaryParseResult parsed = TranslationPromptBuilder.ParseGlossary("人工智能=Artificial Intelligence\n坏行");
        var request = new TranslationRequest("人工智能", "zh-CN", "en", Glossary: parsed.Entries);
        IReadOnlyList<TranslationChatMessage> messages = TranslationPromptBuilder.BuildMessages(request);

        Assert.Contains("人工智能 => Artificial Intelligence", messages[0].Content);
        Assert.DoesNotContain("坏行", messages[0].Content);
        Assert.Equal("人工智能", messages[1].Content);
    }

    // ---------- Endpoint 解析与配置校验 ----------

    [Theory]
    [InlineData("https://api.example.test", "https://api.example.test/v1/chat/completions")]
    [InlineData("https://api.example.test/v1", "https://api.example.test/v1/chat/completions")]
    [InlineData("https://api.example.test/v1/", "https://api.example.test/v1/chat/completions")]
    [InlineData("https://api.example.test/v1/chat/completions", "https://api.example.test/v1/chat/completions")]
    [InlineData("https://api.example.test/openai/v1", "https://api.example.test/openai/v1/chat/completions")]
    [InlineData("https://api.example.test/openai", "https://api.example.test/openai/chat/completions")]
    [InlineData("https://api.example.test:8443/v1", "https://api.example.test:8443/v1/chat/completions")]
    public void ResolveEndpoint_OpenAi_AcceptsBaseUrlOrFullPath(string endpoint, string expected)
    {
        Assert.Equal(expected, TranslationEngineClient.ResolveEndpoint(TranslationEngineKind.OpenAiCompatible, endpoint).ToString());
    }

    [Theory]
    [InlineData(null, "http://localhost:11434/api/chat")]
    [InlineData("", "http://localhost:11434/api/chat")]
    [InlineData("   ", "http://localhost:11434/api/chat")]
    [InlineData("http://localhost:11434", "http://localhost:11434/api/chat")]
    [InlineData("http://localhost:11434/", "http://localhost:11434/api/chat")]
    [InlineData("http://localhost:11434/api", "http://localhost:11434/api/chat")]
    [InlineData("http://localhost:11434/api/chat", "http://localhost:11434/api/chat")]
    [InlineData("http://127.0.0.1:11434/ollama", "http://127.0.0.1:11434/ollama/api/chat")]
    public void ResolveEndpoint_Ollama_DefaultsAndAppendsApiChat(string? endpoint, string expected)
    {
        Assert.Equal(expected, TranslationEngineClient.ResolveEndpoint(TranslationEngineKind.Ollama, endpoint).ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("ftp://api.example.test/v1")]
    [InlineData("not a url")]
    [InlineData("http://user:pass@api.example.test/v1")]
    [InlineData("file:///C:/secret.txt")]
    public void ResolveEndpoint_OpenAi_RejectsMissingOrUnsafeEndpoint(string endpoint)
    {
        Assert.Throws<ArgumentException>(() => TranslationEngineClient.ResolveEndpoint(TranslationEngineKind.OpenAiCompatible, endpoint));
    }

    [Fact]
    public void ValidateConfig_ChecksModelAndEndpoint()
    {
        Assert.NotNull(TranslationEngineClient.ValidateConfig(null));
        Assert.Null(TranslationEngineClient.ValidateConfig(OpenAiConfig));
        Assert.Null(TranslationEngineClient.ValidateConfig(OllamaConfig));
        Assert.NotNull(TranslationEngineClient.ValidateConfig(OpenAiConfig with { Endpoint = "" }));
        Assert.NotNull(TranslationEngineClient.ValidateConfig(OpenAiConfig with { Model = "  " }));
        Assert.NotNull(TranslationEngineClient.ValidateConfig(OpenAiConfig with { Endpoint = "ftp://host" }));
        Assert.NotNull(TranslationEngineClient.ValidateConfig(OllamaConfig with { Model = "" }));
        Assert.Null(TranslationEngineClient.ValidateConfig(OllamaConfig with { Endpoint = "http://localhost:11434" }));
    }

    [Fact]
    public void NormalizeTimeoutSeconds_ClampsToAllowedRange()
    {
        Assert.Equal(30, TranslationEngineClient.NormalizeTimeoutSeconds(0));
        Assert.Equal(30, TranslationEngineClient.NormalizeTimeoutSeconds(-5));
        Assert.Equal(1, TranslationEngineClient.NormalizeTimeoutSeconds(1));
        Assert.Equal(60, TranslationEngineClient.NormalizeTimeoutSeconds(60));
        Assert.Equal(120, TranslationEngineClient.NormalizeTimeoutSeconds(999));
    }

    // ---------- OpenAI-compatible 请求 ----------

    [Fact]
    public async Task SendAsync_OpenAi_SendsChatMessagesWithBearerAndParsesContent()
    {
        var handler = new StubHandler((request, body, _) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.example.test/v1/chat/completions", request.RequestUri!.ToString());
            Assert.Equal("Bearer test-key", request.Headers.Authorization?.ToString());
            Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);

            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            Assert.Equal("gpt-test", root.GetProperty("model").GetString());
            Assert.False(root.GetProperty("stream").GetBoolean());
            JsonElement messages = root.GetProperty("messages");
            Assert.Equal(2, messages.GetArrayLength());
            Assert.Equal("system", messages[0].GetProperty("role").GetString());
            Assert.Contains("英语", messages[0].GetProperty("content").GetString());
            Assert.Equal("user", messages[1].GetProperty("role").GetString());
            Assert.Equal("你好，世界", messages[1].GetProperty("content").GetString());

            return Task.FromResult(JsonResponse("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"Hello, world!\"}}]}"));
        });

        var client = new TranslationEngineClient(new HttpClient(handler));
        var messages = new[]
        {
            new TranslationChatMessage("system", "请翻译成英语"),
            new TranslationChatMessage("user", "你好，世界")
        };

        TranslationOutcome outcome = await client.SendAsync(OpenAiConfig, messages);

        Assert.True(outcome.Success, outcome.ErrorMessage);
        Assert.Equal("Hello, world!", outcome.Text);
        Assert.Equal(TranslationErrorKind.None, outcome.ErrorKind);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task SendAsync_OpenAi_OmitsAuthorizationWhenApiKeyIsEmpty()
    {
        var handler = new StubHandler((request, _, _) =>
        {
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Authorization"));
            return Task.FromResult(JsonResponse("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}"));
        });
        var client = new TranslationEngineClient(new HttpClient(handler));
        TranslationEngineConfig config = OpenAiConfig with { ApiKey = null };

        TranslationOutcome outcome = await client.SendAsync(config, SampleMessages());

        Assert.True(outcome.Success, outcome.ErrorMessage);
        Assert.Equal("ok", outcome.Text);
    }

    [Fact]
    public async Task SendAsync_OpenAi_AcceptsFullChatCompletionsUrlAsIs()
    {
        var handler = new StubHandler((request, _, _) =>
        {
            Assert.Equal("https://api.example.test/custom/chat/completions", request.RequestUri!.ToString());
            return Task.FromResult(JsonResponse("{\"choices\":[{\"message\":{\"content\":\"done\"}}]}"));
        });
        var client = new TranslationEngineClient(new HttpClient(handler));
        TranslationEngineConfig config = OpenAiConfig with { Endpoint = "https://api.example.test/custom/chat/completions" };

        TranslationOutcome outcome = await client.SendAsync(config, SampleMessages());

        Assert.True(outcome.Success, outcome.ErrorMessage);
    }

    // ---------- Ollama 请求 ----------

    [Fact]
    public async Task SendAsync_Ollama_UsesDefaultApiChatAndNoAuthorizationWhenKeyEmpty()
    {
        var handler = new StubHandler((request, body, _) =>
        {
            Assert.Equal("http://localhost:11434/api/chat", request.RequestUri!.ToString());
            Assert.Null(request.Headers.Authorization);

            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            Assert.Equal("llama3", root.GetProperty("model").GetString());
            Assert.False(root.GetProperty("stream").GetBoolean());
            Assert.Equal(2, root.GetProperty("messages").GetArrayLength());

            return Task.FromResult(JsonResponse(
                "{\"model\":\"llama3\",\"message\":{\"role\":\"assistant\",\"content\":\"你好\"},\"done\":true}"));
        });
        var client = new TranslationEngineClient(new HttpClient(handler));

        TranslationOutcome outcome = await client.SendAsync(OllamaConfig, SampleMessages());

        Assert.True(outcome.Success, outcome.ErrorMessage);
        Assert.Equal("你好", outcome.Text);
    }

    [Fact]
    public async Task SendAsync_Ollama_WithApiKeyAddsBearerHeader()
    {
        var handler = new StubHandler((request, _, _) =>
        {
            Assert.Equal("Bearer ollama-key", request.Headers.Authorization?.ToString());
            return Task.FromResult(JsonResponse("{\"message\":{\"role\":\"assistant\",\"content\":\"ok\"}}"));
        });
        var client = new TranslationEngineClient(new HttpClient(handler));
        TranslationEngineConfig config = OllamaConfig with { Endpoint = "http://127.0.0.1:11434/api", ApiKey = "ollama-key" };

        TranslationOutcome outcome = await client.SendAsync(config, SampleMessages());

        Assert.True(outcome.Success, outcome.ErrorMessage);
    }

    // ---------- 响应解析 ----------

    [Fact]
    public void ParseResponse_OpenAi_SupportsContentPartArrays()
    {
        TranslationOutcome outcome = TranslationEngineClient.ParseResponse(
            TranslationEngineKind.OpenAiCompatible,
            "{\"choices\":[{\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"Hello \"},{\"type\":\"text\",\"text\":\"world\"}]}}]}");

        Assert.True(outcome.Success, outcome.ErrorMessage);
        Assert.Equal("Hello world", outcome.Text);
    }

    [Fact]
    public void ParseResponse_Ollama_ReadsMessageContent()
    {
        TranslationOutcome outcome = TranslationEngineClient.ParseResponse(
            TranslationEngineKind.Ollama,
            "{\"model\":\"llama3\",\"message\":{\"role\":\"assistant\",\"content\":\"译\"},\"done\":true}");

        Assert.True(outcome.Success, outcome.ErrorMessage);
        Assert.Equal("译", outcome.Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json at all")]
    [InlineData("{\"choices\":[]}")]
    [InlineData("{\"choices\":[{\"message\":{}}]}")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"   \"}}]}")]
    [InlineData("[]")]
    public void ParseResponse_OpenAi_InvalidOrEmptyBodyReturnsInvalidResponse(string body)
    {
        TranslationOutcome outcome = TranslationEngineClient.ParseResponse(TranslationEngineKind.OpenAiCompatible, body);

        Assert.False(outcome.Success);
        Assert.Equal(TranslationErrorKind.InvalidResponse, outcome.ErrorKind);
        Assert.Equal(string.Empty, outcome.Text);
        Assert.False(string.IsNullOrWhiteSpace(outcome.ErrorMessage));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"done\":true}")]
    [InlineData("{\"message\":{}}")]
    [InlineData("{\"message\":{\"content\":\"\"}}")]
    public void ParseResponse_Ollama_InvalidOrEmptyBodyReturnsInvalidResponse(string body)
    {
        TranslationOutcome outcome = TranslationEngineClient.ParseResponse(TranslationEngineKind.Ollama, body);

        Assert.False(outcome.Success);
        Assert.Equal(TranslationErrorKind.InvalidResponse, outcome.ErrorKind);
        Assert.False(string.IsNullOrWhiteSpace(outcome.ErrorMessage));
    }

    [Fact]
    public void ParseResponse_ErrorMessageInSuccessfulStatus_IsReportedAsInvalidResponse()
    {
        TranslationOutcome outcome = TranslationEngineClient.ParseResponse(
            TranslationEngineKind.OpenAiCompatible, "{\"error\":{\"message\":\"model not found\"}}");

        Assert.False(outcome.Success);
        Assert.Equal(TranslationErrorKind.InvalidResponse, outcome.ErrorKind);
        Assert.Contains("model not found", outcome.ErrorMessage);
    }

    [Fact]
    public async Task SendAsync_InvalidJson_ReturnsInvalidResponse()
    {
        var handler = new StubHandler((_, _, _) => Task.FromResult(JsonResponse("<html>oops</html>")));
        var client = new TranslationEngineClient(new HttpClient(handler));

        TranslationOutcome outcome = await client.SendAsync(OpenAiConfig, SampleMessages());

        Assert.False(outcome.Success);
        Assert.Equal(TranslationErrorKind.InvalidResponse, outcome.ErrorKind);
        Assert.Contains("JSON", outcome.ErrorMessage);
    }

    // ---------- HTTP 错误与脱敏 ----------

    [Fact]
    public async Task SendAsync_HttpError_ReportsStatusAndSanitizedServerDetail()
    {
        var handler = new StubHandler((_, _, _) => Task.FromResult(JsonResponse(
            "{\"error\":{\"message\":\"model gpt-test not found\"}}", HttpStatusCode.NotFound)));
        var client = new TranslationEngineClient(new HttpClient(handler));

        TranslationOutcome outcome = await client.SendAsync(OpenAiConfig, SampleMessages());

        Assert.False(outcome.Success);
        Assert.Equal(TranslationErrorKind.HttpError, outcome.ErrorKind);
        Assert.Contains("404", outcome.ErrorMessage);
        Assert.Contains("model gpt-test not found", outcome.ErrorMessage);
        Assert.Equal(string.Empty, outcome.Text);
    }

    [Fact]
    public async Task SendAsync_HttpError_NeverLeaksApiKeyAuthorizationOrRequestBody()
    {
        const string apiKey = "sk-very-secret-test-key-123";
        const string sourceText = "这是不能出现在错误信息里的完整原文内容。";
        const string systemPrompt = "SYSTEM-PROMPT-SHOULD-NOT-LEAK";
        string? capturedBody = null;

        var handler = new StubHandler((_, body, _) =>
        {
            capturedBody = body;
            string errorJson = JsonSerializer.Serialize(new
            {
                error = new
                {
                    message = $"Incorrect API key provided: {apiKey}. Authorization: Bearer {apiKey}. Request body: {body}"
                }
            });
            return Task.FromResult(JsonResponse(errorJson, HttpStatusCode.Unauthorized));
        });
        var client = new TranslationEngineClient(new HttpClient(handler));
        TranslationEngineConfig config = OpenAiConfig with { ApiKey = apiKey };
        var messages = new[]
        {
            new TranslationChatMessage("system", systemPrompt),
            new TranslationChatMessage("user", sourceText)
        };

        TranslationOutcome outcome = await client.SendAsync(config, messages);

        Assert.False(outcome.Success);
        Assert.Equal(TranslationErrorKind.HttpError, outcome.ErrorKind);
        Assert.Contains("401", outcome.ErrorMessage);
        Assert.DoesNotContain(apiKey, outcome.ErrorMessage);
        Assert.DoesNotContain("Authorization: Bearer", outcome.ErrorMessage);
        Assert.DoesNotContain(sourceText, outcome.ErrorMessage);
        Assert.DoesNotContain(systemPrompt, outcome.ErrorMessage);
        Assert.True(outcome.ErrorMessage.Length <= 300, $"错误信息应被截断，实际长度 {outcome.ErrorMessage.Length}。");

        Assert.NotNull(capturedBody);
        Assert.DoesNotContain(apiKey, capturedBody!);
        Assert.Contains(sourceText, capturedBody!);
    }

    [Fact]
    public async Task SendAsync_HttpError_NonJsonBodyDoesNotLeakBodyText()
    {
        var handler = new StubHandler((_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)
        {
            Content = new StringContent("<html>upstream echo: raw-body-secret</html>", Encoding.UTF8, "text/html")
        }));
        var client = new TranslationEngineClient(new HttpClient(handler));

        TranslationOutcome outcome = await client.SendAsync(OpenAiConfig, SampleMessages());

        Assert.False(outcome.Success);
        Assert.Equal(TranslationErrorKind.HttpError, outcome.ErrorKind);
        Assert.Contains("502", outcome.ErrorMessage);
        Assert.DoesNotContain("raw-body-secret", outcome.ErrorMessage);
    }

    [Fact]
    public async Task SendAsync_ErrorInsideOkResponse_IsSanitized()
    {
        const string apiKey = "sk-very-secret-test-key-123";
        string errorJson = JsonSerializer.Serialize(new { error = new { message = $"bad key {apiKey}" } });
        var handler = new StubHandler((_, _, _) => Task.FromResult(JsonResponse(errorJson)));
        var client = new TranslationEngineClient(new HttpClient(handler));

        TranslationOutcome outcome = await client.SendAsync(OpenAiConfig with { ApiKey = apiKey }, SampleMessages());

        Assert.False(outcome.Success);
        Assert.Equal(TranslationErrorKind.InvalidResponse, outcome.ErrorKind);
        Assert.DoesNotContain(apiKey, outcome.ErrorMessage);
    }

    // ---------- 取消与超时 ----------

    [Fact]
    public async Task SendAsync_UserCancellation_ReturnsCanceledWithoutThrowing()
    {
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, _, cancellationToken) =>
        {
            entered.TrySetResult(true);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return JsonResponse("{}");
        });
        var client = new TranslationEngineClient(new HttpClient(handler));
        using var cancellation = new CancellationTokenSource();

        Task<TranslationOutcome> task = client.SendAsync(OpenAiConfig, SampleMessages(), cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        TranslationOutcome outcome = await task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(outcome.Success);
        Assert.Equal(TranslationErrorKind.Canceled, outcome.ErrorKind);
        Assert.True(outcome.IsCanceled);
        Assert.Contains("取消", outcome.ErrorMessage);
        Assert.Equal(string.Empty, outcome.Text);
    }

    [Fact]
    public async Task SendAsync_AlreadyCanceledToken_ReturnsCanceled()
    {
        var handler = new StubHandler((_, _, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(JsonResponse("{}"));
        });
        var client = new TranslationEngineClient(new HttpClient(handler));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        TranslationOutcome outcome = await client.SendAsync(OpenAiConfig, SampleMessages(), cancellation.Token);

        Assert.Equal(TranslationErrorKind.Canceled, outcome.ErrorKind);
    }

    [Fact]
    public async Task SendAsync_Timeout_ReturnsTimeout()
    {
        var handler = new StubHandler(async (_, _, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return JsonResponse("{}");
        });
        var client = new TranslationEngineClient(new HttpClient(handler));
        TranslationEngineConfig config = OpenAiConfig with { TimeoutSeconds = 1 };
        var stopwatch = Stopwatch.StartNew();

        TranslationOutcome outcome = await client.SendAsync(config, SampleMessages());
        stopwatch.Stop();

        Assert.False(outcome.Success);
        Assert.Equal(TranslationErrorKind.Timeout, outcome.ErrorKind);
        Assert.Contains("超时", outcome.ErrorMessage);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"超时应在约 1 秒后返回，实际 {stopwatch.Elapsed}。");
    }

    // ---------- 服务层：校验、单引擎与并发批量 ----------

    [Fact]
    public async Task Service_InvalidConfigOrEmptyInput_DoesNotSendRequest()
    {
        var handler = new StubHandler((_, _, _) => throw new InvalidOperationException("不应发起请求"));
        var service = new TranslationService(new HttpClient(handler));
        TranslationRequest request = SampleRequest();

        TranslationOutcome invalidConfig = await service.TranslateAsync(OpenAiConfig with { Endpoint = "" }, request);
        Assert.False(invalidConfig.Success);
        Assert.Equal(TranslationErrorKind.InvalidConfiguration, invalidConfig.ErrorKind);

        TranslationOutcome emptyInput = await service.TranslateAsync(
            OpenAiConfig, new TranslationRequest("   ", "auto", "en"));
        Assert.False(emptyInput.Success);
        Assert.Equal(TranslationErrorKind.EmptyInput, emptyInput.ErrorKind);

        TranslationOutcome invalidPreset = await service.TranslateAsync(
            OpenAiConfig, new TranslationRequest("hi", "en", "zh-CN", "no-such-preset"));
        Assert.False(invalidPreset.Success);
        Assert.Equal(TranslationErrorKind.InvalidRequest, invalidPreset.ErrorKind);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Service_ValidRequest_SendsBuiltPromptWithGlossaryAndReturnsTranslation()
    {
        string? capturedBody = null;
        var handler = new StubHandler((_, body, _) =>
        {
            capturedBody = body;
            return Task.FromResult(JsonResponse("{\"choices\":[{\"message\":{\"content\":\"Hello, world\"}}]}"));
        });
        var service = new TranslationService(new HttpClient(handler));
        var request = new TranslationRequest(
            "你好，世界", "zh-CN", "en", TranslationPromptBuilder.AcademicPresetKey,
            Glossary: new[] { new GlossaryEntry("世界", "world") });

        TranslationOutcome outcome = await service.TranslateAsync(OpenAiConfig, request);

        Assert.True(outcome.Success, outcome.ErrorMessage);
        Assert.Equal("Hello, world", outcome.Text);
        Assert.NotNull(capturedBody);
        using JsonDocument document = JsonDocument.Parse(capturedBody!);
        JsonElement messages = document.RootElement.GetProperty("messages");
        string systemPrompt = messages[0].GetProperty("content").GetString()!;
        Assert.Contains("学术", systemPrompt);
        Assert.Contains("世界 => world", systemPrompt);
        Assert.Equal("你好，世界", messages[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task Service_Batch_RunsAtMostTwoEnginesConcurrently()
    {
        int current = 0;
        int maxObserved = 0;
        var handler = new StubHandler(async (_, _, cancellationToken) =>
        {
            int now = Interlocked.Increment(ref current);
            int observed = Volatile.Read(ref maxObserved);
            while (now > observed && Interlocked.CompareExchange(ref maxObserved, now, observed) != observed)
            {
                observed = Volatile.Read(ref maxObserved);
            }

            try
            {
                await Task.Delay(120, cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref current);
            }

            return JsonResponse("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}");
        });
        var service = new TranslationService(new HttpClient(handler));
        TranslationEngineConfig[] configs = Enumerable.Range(0, 5)
            .Select(index => OpenAiConfig with { Model = $"model-{index}" })
            .ToArray();

        IReadOnlyList<TranslationOutcome> outcomes = await service.TranslateBatchAsync(configs, SampleRequest());

        Assert.Equal(5, outcomes.Count);
        Assert.All(outcomes, outcome => Assert.True(outcome.Success, outcome.ErrorMessage));
        Assert.InRange(maxObserved, 1, 2);
        Assert.Equal(2, TranslationService.MaxConcurrentEngines);
    }

    [Fact]
    public async Task Service_Batch_OneEngineFailureDoesNotAffectTheOther()
    {
        var handler = new StubHandler((_, body, _) =>
        {
            using JsonDocument document = JsonDocument.Parse(body);
            string model = document.RootElement.GetProperty("model").GetString()!;
            if (model == "bad-model")
            {
                return Task.FromResult(JsonResponse(
                    "{\"error\":{\"message\":\"quota exceeded\"}}", HttpStatusCode.TooManyRequests));
            }

            string escaped = model.Replace("\"", "\\\"");
            return Task.FromResult(JsonResponse($"{{\"choices\":[{{\"message\":{{\"content\":\"ok-{escaped}\"}}}}]}}"));
        });
        var service = new TranslationService(new HttpClient(handler));
        TranslationEngineConfig[] configs =
        {
            OpenAiConfig with { Model = "bad-model" },
            OpenAiConfig with { Model = "good-model" }
        };

        IReadOnlyList<TranslationOutcome> outcomes = await service.TranslateBatchAsync(configs, SampleRequest());

        Assert.Equal(2, outcomes.Count);
        Assert.False(outcomes[0].Success);
        Assert.Equal(TranslationErrorKind.HttpError, outcomes[0].ErrorKind);
        Assert.Contains("429", outcomes[0].ErrorMessage);
        Assert.True(outcomes[1].Success, outcomes[1].ErrorMessage);
        Assert.Equal("ok-good-model", outcomes[1].Text);
    }

    // ---------- 测试辅助 ----------

    private static TranslationRequest SampleRequest() =>
        new("你好", "zh-CN", "en", TranslationPromptBuilder.PrecisePresetKey);

    private static IReadOnlyList<TranslationChatMessage> SampleMessages() => new[]
    {
        new TranslationChatMessage("system", "You are a translation engine."),
        new TranslationChatMessage("user", "你好")
    };

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed record CapturedRequest(
        HttpMethod Method,
        string Uri,
        string? Authorization,
        string ContentType,
        string Body);

    /// <summary>记录请求并交给测试提供的 responder 返回假响应的 HttpMessageHandler。</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string, CancellationToken, Task<HttpResponseMessage>> _responder;
        private readonly object _requestsLock = new();

        public StubHandler(Func<HttpRequestMessage, string, CancellationToken, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        public List<CapturedRequest> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (_requestsLock)
            {
                Requests.Add(new CapturedRequest(
                    request.Method,
                    request.RequestUri?.ToString() ?? string.Empty,
                    request.Headers.Authorization?.ToString(),
                    request.Content?.Headers.ContentType?.ToString() ?? string.Empty,
                    body));
            }

            return await _responder(request, body, cancellationToken);
        }
    }
}
