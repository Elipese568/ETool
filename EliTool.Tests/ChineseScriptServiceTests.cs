using EliTool.Core.Text;

namespace EliTool.Tests;

/// <summary>
/// 简繁转换服务的测试。常用字用例走本机 Windows LCMapStringEx（断言的是该 API 的实际字形映射，
/// 不是 OpenCC 或地区用词）；自动判断的多数方向、平局与失败传播用可替换的映射器验证。
/// </summary>
public class ChineseScriptServiceTests
{
    // ---------- 显式方向：常用简 → 繁 / 繁 → 简 ----------

    [Fact]
    public void Convert_SimplifiedToTraditional_MapsCommonCharacters()
    {
        var result = ChineseScriptService.Convert("汉字", ChineseScriptMode.SimplifiedToTraditional);

        Assert.Equal(ChineseScriptStatus.Success, result.Status);
        Assert.True(result.IsSuccess);
        Assert.Equal("漢字", result.Text);
        Assert.True(result.Changed);
        Assert.Equal(ChineseScriptMode.SimplifiedToTraditional, result.RequestedMode);
        Assert.Equal(ChineseScriptMode.SimplifiedToTraditional, result.EffectiveMode);
        Assert.Null(result.SimplifiedCharacterCount);
        Assert.Null(result.TraditionalCharacterCount);
        Assert.Null(result.ErrorMessage);

        Assert.Equal("簡體中文測試", ChineseScriptService.Convert("简体中文测试", ChineseScriptMode.SimplifiedToTraditional).Text);
        Assert.Equal("電腦軟件", ChineseScriptService.Convert("电脑软件", ChineseScriptMode.SimplifiedToTraditional).Text);
    }

    [Fact]
    public void Convert_TraditionalToSimplified_MapsCommonCharacters()
    {
        var result = ChineseScriptService.Convert("漢字", ChineseScriptMode.TraditionalToSimplified);

        Assert.Equal(ChineseScriptStatus.Success, result.Status);
        Assert.Equal("汉字", result.Text);
        Assert.True(result.Changed);
        Assert.Equal(ChineseScriptMode.TraditionalToSimplified, result.EffectiveMode);
        Assert.Null(result.SimplifiedCharacterCount);
        Assert.Null(result.TraditionalCharacterCount);

        Assert.Equal("繁体中文测试", ChineseScriptService.Convert("繁體中文測試", ChineseScriptMode.TraditionalToSimplified).Text);
        Assert.Equal("电脑软体", ChineseScriptService.Convert("電腦軟體", ChineseScriptMode.TraditionalToSimplified).Text);
    }

    [Fact]
    public void Convert_MixedText_ExplicitDirectionConvertsEveryRecognizedCharacter()
    {
        const string mixed = "混合简体与繁體";

        var toTraditional = ChineseScriptService.Convert(mixed, ChineseScriptMode.SimplifiedToTraditional);
        var toSimplified = ChineseScriptService.Convert(mixed, ChineseScriptMode.TraditionalToSimplified);

        Assert.Equal("混合簡體與繁體", toTraditional.Text);
        Assert.Equal("混合简体与繁体", toSimplified.Text);
        Assert.Equal(mixed.Length, toTraditional.Text.Length);
        Assert.Equal(mixed.Length, toSimplified.Text.Length);
    }

    [Fact]
    public void Convert_ExplicitDirection_AlreadyTargetScript_IsUnchanged()
    {
        var toTraditional = ChineseScriptService.Convert("漢字", ChineseScriptMode.SimplifiedToTraditional);
        var toSimplified = ChineseScriptService.Convert("汉字", ChineseScriptMode.TraditionalToSimplified);

        Assert.Equal(ChineseScriptStatus.Success, toTraditional.Status);
        Assert.Equal("漢字", toTraditional.Text);
        Assert.False(toTraditional.Changed);
        Assert.Equal(ChineseScriptMode.SimplifiedToTraditional, toTraditional.EffectiveMode);

        Assert.Equal(ChineseScriptStatus.Success, toSimplified.Status);
        Assert.Equal("汉字", toSimplified.Text);
        Assert.False(toSimplified.Changed);
        Assert.Equal(ChineseScriptMode.TraditionalToSimplified, toSimplified.EffectiveMode);
    }

    // ---------- 非汉字内容、换行、代理对、内嵌 NUL ----------

    [Fact]
    public void Convert_PreservesNonChineseCharactersWhitespacePunctuationAndEmoji()
    {
        const string input = "Hello 世界！，。？「」\r\n汉字\t123 😀";

        var result = ChineseScriptService.Convert(input, ChineseScriptMode.SimplifiedToTraditional);

        Assert.Equal(ChineseScriptStatus.Success, result.Status);
        Assert.Equal("Hello 世界！，。？「」\r\n漢字\t123 😀", result.Text);
        Assert.Equal(input.Length, result.Text.Length);
        Assert.True(result.Changed);
    }

    [Fact]
    public void Convert_PreservesEmbeddedNulAndLoneSurrogate()
    {
        var input = "汉\0字" + "\uD800" + "漢";

        var result = ChineseScriptService.Convert(input, ChineseScriptMode.SimplifiedToTraditional);

        Assert.Equal(ChineseScriptStatus.Success, result.Status);
        Assert.Equal("漢\0字" + "\uD800" + "漢", result.Text);
        Assert.Equal(input.Length, result.Text.Length);
    }

    // ---------- 自动模式：真实系统映射下的方向判断 ----------

    [Fact]
    public void Convert_Auto_SimplifiedText_ChoosesSimplifiedToTraditional()
    {
        var result = ChineseScriptService.Convert("简体中文测试", ChineseScriptMode.Auto);

        Assert.Equal(ChineseScriptStatus.Success, result.Status);
        Assert.Equal("簡體中文測試", result.Text);
        Assert.Equal(ChineseScriptMode.SimplifiedToTraditional, result.EffectiveMode);
        Assert.Equal<int?>(4, result.SimplifiedCharacterCount);
        Assert.Equal<int?>(0, result.TraditionalCharacterCount);
        Assert.True(result.Changed);
        Assert.Equal(ChineseScriptMode.Auto, result.RequestedMode);
    }

    [Fact]
    public void Convert_Auto_TraditionalText_ChoosesTraditionalToSimplified()
    {
        var result = ChineseScriptService.Convert("繁體中文測試", ChineseScriptMode.Auto);

        Assert.Equal(ChineseScriptStatus.Success, result.Status);
        Assert.Equal("繁体中文测试", result.Text);
        Assert.Equal(ChineseScriptMode.TraditionalToSimplified, result.EffectiveMode);
        Assert.Equal<int?>(0, result.SimplifiedCharacterCount);
        // 「繁」简繁同形不计数；體、測、試 3 字转简体。
        Assert.Equal<int?>(3, result.TraditionalCharacterCount);
        Assert.True(result.Changed);
    }

    [Fact]
    public void Convert_Auto_MixedText_SimplifiedMajority_ChoosesSimplifiedToTraditional()
    {
        // 简体特征：简、体、与（转繁体会改变 3 字）；繁体特征：體（转简体会改变 1 字）。
        var result = ChineseScriptService.Convert("混合简体与繁體", ChineseScriptMode.Auto);

        Assert.Equal(ChineseScriptStatus.Success, result.Status);
        Assert.Equal("混合簡體與繁體", result.Text);
        Assert.Equal(ChineseScriptMode.SimplifiedToTraditional, result.EffectiveMode);
        Assert.Equal<int?>(3, result.SimplifiedCharacterCount);
        Assert.Equal<int?>(1, result.TraditionalCharacterCount);
    }

    [Fact]
    public void Convert_Auto_MixedText_TraditionalMajority_ChoosesTraditionalToSimplified()
    {
        // 简体特征：简、体（2 字）；繁体特征：測、試、測、試（4 字，繁简同形的「繁」不计数）。
        var result = ChineseScriptService.Convert("測試測試简体", ChineseScriptMode.Auto);

        Assert.Equal(ChineseScriptStatus.Success, result.Status);
        Assert.Equal("测试测试简体", result.Text);
        Assert.Equal(ChineseScriptMode.TraditionalToSimplified, result.EffectiveMode);
        Assert.Equal<int?>(2, result.SimplifiedCharacterCount);
        Assert.Equal<int?>(4, result.TraditionalCharacterCount);
    }

    [Fact]
    public void Convert_Auto_Tie_DefaultsToSimplifiedToTraditional()
    {
        // 「台」转繁体为「臺」（简体特征 1 字），「臺」转简体为「台」（繁体特征 1 字）：数量相等。
        var result = ChineseScriptService.Convert("台臺", ChineseScriptMode.Auto);

        Assert.Equal(ChineseScriptStatus.Success, result.Status);
        Assert.Equal("臺臺", result.Text);
        Assert.Equal(ChineseScriptMode.SimplifiedToTraditional, result.EffectiveMode);
        Assert.Equal<int?>(1, result.SimplifiedCharacterCount);
        Assert.Equal<int?>(1, result.TraditionalCharacterCount);
    }

    [Fact]
    public void Convert_Auto_NoDifferences_DefaultsToSimplifiedToTraditionalAndIsUnchanged()
    {
        var result = ChineseScriptService.Convert("中文 abc 123", ChineseScriptMode.Auto);

        Assert.Equal(ChineseScriptStatus.Success, result.Status);
        Assert.Equal("中文 abc 123", result.Text);
        Assert.Equal(ChineseScriptMode.SimplifiedToTraditional, result.EffectiveMode);
        Assert.Equal<int?>(0, result.SimplifiedCharacterCount);
        Assert.Equal<int?>(0, result.TraditionalCharacterCount);
        Assert.False(result.Changed);
    }

    [Fact]
    public void Convert_WhitespaceOnly_IsSuccessWithUnchangedText()
    {
        var result = ChineseScriptService.Convert(" \t\r\n ", ChineseScriptMode.Auto);

        Assert.Equal(ChineseScriptStatus.Success, result.Status);
        Assert.Equal(" \t\r\n ", result.Text);
        Assert.False(result.Changed);
        Assert.Equal<int?>(0, result.SimplifiedCharacterCount);
        Assert.Equal<int?>(0, result.TraditionalCharacterCount);
    }

    // ---------- 空 / 非法 / 超长 / 边界 ----------

    [Fact]
    public void Convert_NullOrEmpty_ReturnsEmptyInputWithoutCallingMapper()
    {
        using var scope = ChineseScriptMapperProvider.Use(new ThrowingMapper());

        foreach (var input in new string?[] { null, string.Empty })
        {
            foreach (var mode in new[] { ChineseScriptMode.Auto, ChineseScriptMode.SimplifiedToTraditional, ChineseScriptMode.TraditionalToSimplified })
            {
                var result = ChineseScriptService.Convert(input, mode);

                Assert.Equal(ChineseScriptStatus.EmptyInput, result.Status);
                Assert.False(result.IsSuccess);
                Assert.Equal(string.Empty, result.Text);
                Assert.False(result.Changed);
                Assert.Equal(mode, result.RequestedMode);
                Assert.Null(result.EffectiveMode);
                Assert.Null(result.SimplifiedCharacterCount);
                Assert.Null(result.TraditionalCharacterCount);
                Assert.Null(result.ErrorMessage);
            }
        }
    }

    [Fact]
    public void Convert_TooLong_ReturnsInputTooLongWithoutCallingMapper()
    {
        var mapper = new DelegateMapper((_, _) => throw new InvalidOperationException("超长输入不应调用系统映射。"));
        using var scope = ChineseScriptMapperProvider.Use(mapper);
        var input = new string('汉', ChineseScriptService.MaxInputLength + 1);

        var result = ChineseScriptService.Convert(input, ChineseScriptMode.Auto);

        Assert.Equal(ChineseScriptStatus.InputTooLong, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(0, mapper.CallCount);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("过长", result.ErrorMessage);
        Assert.Contains("2,097,152", result.ErrorMessage);
    }

    [Fact]
    public void Convert_MaxLengthInput_IsAccepted()
    {
        var input = new string('汉', ChineseScriptService.MaxInputLength);

        var result = ChineseScriptService.Convert(input, ChineseScriptMode.SimplifiedToTraditional);

        Assert.Equal(ChineseScriptStatus.Success, result.Status);
        Assert.Equal(input.Length, result.Text.Length);
        Assert.Equal('漢', result.Text[0]);
        Assert.Equal('漢', result.Text[^1]);
        Assert.Equal(input, ChineseScriptService.Convert(input, ChineseScriptMode.TraditionalToSimplified).Text);
    }

    [Fact]
    public void Convert_InvalidMode_ReturnsInvalidModeWithoutCallingMapper()
    {
        using var scope = ChineseScriptMapperProvider.Use(new ThrowingMapper());

        var result = ChineseScriptService.Convert("汉字", (ChineseScriptMode)99);

        Assert.Equal(ChineseScriptStatus.InvalidMode, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(string.Empty, result.Text);
        Assert.Null(result.EffectiveMode);
        Assert.Equal("不支持的转换模式。", result.ErrorMessage);
    }

    [Fact]
    public void TryConvert_Success_ReturnsTrueWithOutput()
    {
        var ok = ChineseScriptService.TryConvert("汉字", ChineseScriptMode.SimplifiedToTraditional, out var output, out var error);

        Assert.True(ok);
        Assert.Equal("漢字", output);
        Assert.Null(error);
    }

    [Fact]
    public void TryConvert_EmptyInput_ReturnsFalseWithFriendlyMessage()
    {
        using var scope = ChineseScriptMapperProvider.Use(new ThrowingMapper());

        var ok = ChineseScriptService.TryConvert("", ChineseScriptMode.Auto, out var output, out var error);

        Assert.False(ok);
        Assert.Equal(string.Empty, output);
        Assert.Equal("请先输入要转换的文本。", error);
    }

    [Fact]
    public void TryConvert_InvalidMode_ReturnsFalseWithFriendlyMessage()
    {
        var ok = ChineseScriptService.TryConvert("汉字", (ChineseScriptMode)99, out var output, out var error);

        Assert.False(ok);
        Assert.Equal(string.Empty, output);
        Assert.Equal("不支持的转换模式。", error);
    }

    // ---------- 自动判断的多数规则与失败传播（可替换映射器） ----------

    [Fact]
    public void Convert_Auto_FakeMapper_ChoosesMajorityDirectionAndNeverPassesAutoToMapper()
    {
        // 假映射：简体特征字 s 转繁体为 S；繁体特征字 t 转简体为 T。
        var mapper = new DelegateMapper((text, direction) => direction switch
        {
            ChineseScriptMode.SimplifiedToTraditional => ChineseScriptMapResult.Success(text.Replace('s', 'S')),
            ChineseScriptMode.TraditionalToSimplified => ChineseScriptMapResult.Success(text.Replace('t', 'T')),
            _ => throw new InvalidOperationException("Auto 不应直接传给映射器。")
        });
        using var scope = ChineseScriptMapperProvider.Use(mapper);

        var simplifiedMajority = ChineseScriptService.Convert("ssst", ChineseScriptMode.Auto);
        Assert.Equal("SSSt", simplifiedMajority.Text);
        Assert.Equal(ChineseScriptMode.SimplifiedToTraditional, simplifiedMajority.EffectiveMode);
        Assert.Equal<int?>(3, simplifiedMajority.SimplifiedCharacterCount);
        Assert.Equal<int?>(1, simplifiedMajority.TraditionalCharacterCount);

        var traditionalMajority = ChineseScriptService.Convert("sttt", ChineseScriptMode.Auto);
        Assert.Equal("sTTT", traditionalMajority.Text);
        Assert.Equal(ChineseScriptMode.TraditionalToSimplified, traditionalMajority.EffectiveMode);
        Assert.Equal<int?>(1, traditionalMajority.SimplifiedCharacterCount);
        Assert.Equal<int?>(3, traditionalMajority.TraditionalCharacterCount);

        var tie = ChineseScriptService.Convert("st", ChineseScriptMode.Auto);
        Assert.Equal("St", tie.Text);
        Assert.Equal(ChineseScriptMode.SimplifiedToTraditional, tie.EffectiveMode);
        Assert.Equal<int?>(1, tie.SimplifiedCharacterCount);
        Assert.Equal<int?>(1, tie.TraditionalCharacterCount);

        var none = ChineseScriptService.Convert("xy", ChineseScriptMode.Auto);
        Assert.Equal("xy", none.Text);
        Assert.Equal(ChineseScriptMode.SimplifiedToTraditional, none.EffectiveMode);
        Assert.Equal<int?>(0, none.SimplifiedCharacterCount);
        Assert.Equal<int?>(0, none.TraditionalCharacterCount);
        Assert.False(none.Changed);

        Assert.Equal(8, mapper.CallCount);
        Assert.All(mapper.Directions, direction => Assert.NotEqual(ChineseScriptMode.Auto, direction));
    }

    [Fact]
    public void Convert_Auto_FirstMappingFailure_IsReportedAndStops()
    {
        const string message = "Windows 系统简繁转换失败（Win32 错误码 87）。请确认系统已安装中文语言支持后重试。";
        var mapper = new DelegateMapper((_, direction) => direction == ChineseScriptMode.TraditionalToSimplified
            ? ChineseScriptMapResult.Failure(ChineseScriptStatus.ConversionFailed, message)
            : throw new InvalidOperationException("第一次映射失败后不应继续。"));
        using var scope = ChineseScriptMapperProvider.Use(mapper);

        var result = ChineseScriptService.Convert("汉字", ChineseScriptMode.Auto);

        Assert.Equal(ChineseScriptStatus.ConversionFailed, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(message, result.ErrorMessage);
        Assert.Equal(ChineseScriptMode.Auto, result.RequestedMode);
        Assert.Null(result.EffectiveMode);
        Assert.False(result.Changed);
        Assert.Equal(1, mapper.CallCount);
    }

    [Fact]
    public void Convert_Auto_SecondMappingFailure_IsReported()
    {
        const string message = "模拟：转繁体失败";
        var mapper = new DelegateMapper((text, direction) => direction == ChineseScriptMode.SimplifiedToTraditional
            ? ChineseScriptMapResult.Failure(ChineseScriptStatus.ConversionFailed, message)
            : ChineseScriptMapResult.Success(text));
        using var scope = ChineseScriptMapperProvider.Use(mapper);

        var result = ChineseScriptService.Convert("汉字", ChineseScriptMode.Auto);

        Assert.Equal(ChineseScriptStatus.ConversionFailed, result.Status);
        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(message, result.ErrorMessage);
        Assert.Null(result.EffectiveMode);
        Assert.Equal(2, mapper.CallCount);
    }

    [Fact]
    public void Convert_Explicit_UnsupportedPlatform_IsReported()
    {
        const string message = "当前系统不支持 Windows 简繁转换（需要 LCMapStringEx）。请在 Windows 上使用本功能。";
        var mapper = new DelegateMapper((_, _) => ChineseScriptMapResult.Failure(ChineseScriptStatus.UnsupportedPlatform, message));
        using var scope = ChineseScriptMapperProvider.Use(mapper);

        var result = ChineseScriptService.Convert("汉字", ChineseScriptMode.SimplifiedToTraditional);

        Assert.Equal(ChineseScriptStatus.UnsupportedPlatform, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(message, result.ErrorMessage);
        Assert.Equal(ChineseScriptMode.SimplifiedToTraditional, result.RequestedMode);
        Assert.Null(result.EffectiveMode);
        Assert.Equal(1, mapper.CallCount);

        Assert.False(ChineseScriptService.TryConvert("汉字", ChineseScriptMode.SimplifiedToTraditional, out var output, out var error));
        Assert.Equal(string.Empty, output);
        Assert.Equal(message, error);
    }

    // ---------- 测试用映射器 ----------

    private sealed class DelegateMapper : IChineseScriptMapper
    {
        private readonly Func<string, ChineseScriptMode, ChineseScriptMapResult> _map;

        public DelegateMapper(Func<string, ChineseScriptMode, ChineseScriptMapResult> map)
        {
            _map = map;
        }

        public int CallCount { get; private set; }

        public List<ChineseScriptMode> Directions { get; } = new();

        public ChineseScriptMapResult Map(string text, ChineseScriptMode direction)
        {
            CallCount++;
            Directions.Add(direction);
            return _map(text, direction);
        }
    }

    private sealed class ThrowingMapper : IChineseScriptMapper
    {
        public ChineseScriptMapResult Map(string text, ChineseScriptMode direction) =>
            throw new InvalidOperationException("此输入不应调用系统映射。");
    }
}
