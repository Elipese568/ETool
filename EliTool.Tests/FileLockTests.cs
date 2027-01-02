using EliTool.Core.FileTools;

namespace EliTool.Tests;

/// <summary>
/// T20 文件占用检测（J1 只读首版）的 Core 纯逻辑测试：风险分类、路径校验与结果模型。
/// Restart Manager 的 P/Invoke 位于 WinUI 应用工程，不在只引用 Core 的测试工程范围内；
/// 使用临时文件 + Restart Manager 的只读集成冒烟在 .meta 的临时工程中执行（见交付说明）。
/// </summary>
public sealed class FileLockTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly string _tempFile;

    public FileLockTests()
    {
        _tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "EliTool.FileLockTests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
        _tempFile = Path.Combine(_tempDirectory, "locked target.txt");
        File.WriteAllText(_tempFile, "x");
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
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    // ---------- 风险分类 ----------

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void Classify_PidsZeroAndFour_AreCriticalRegardlessOfName(int processId)
    {
        Assert.Equal(FileLockRiskLevel.Critical, FileLockRiskClassifier.Classify(processId, "notepad.exe"));
        Assert.Equal(FileLockRiskLevel.Critical, FileLockRiskClassifier.Classify(processId, null));
    }

    [Theory]
    [InlineData("System")]
    [InlineData("System.exe")]
    [InlineData("system")]
    [InlineData("Registry")]
    [InlineData("Memory Compression")]
    [InlineData("Secure System")]
    [InlineData("csrss.exe")]
    [InlineData("CSRSS")]
    [InlineData("wininit.exe")]
    [InlineData("services.exe")]
    [InlineData("lsass.exe")]
    [InlineData("winlogon.exe")]
    [InlineData("smss.exe")]
    [InlineData("win32kfull.sys")]
    [InlineData("Win32kBase")]
    public void Classify_KnownCoreProcessNames_AreCritical(string applicationName)
    {
        Assert.Equal(FileLockRiskLevel.Critical, FileLockRiskClassifier.Classify(1234, applicationName));
    }

    [Theory]
    [InlineData("explorer.exe")]
    [InlineData("Explorer")]
    [InlineData("EXPLORER.EXE")]
    [InlineData(" explorer.exe ")]
    public void Classify_Explorer_IsExplorer(string applicationName)
    {
        Assert.Equal(FileLockRiskLevel.Explorer, FileLockRiskClassifier.Classify(1234, applicationName));
    }

    [Fact]
    public void Classify_ExplorerFromExecutablePath_WhenApplicationNameIsEmpty()
    {
        Assert.Equal(
            FileLockRiskLevel.Explorer,
            FileLockRiskClassifier.Classify(1234, null, @"C:\Windows\explorer.exe"));
    }

    [Fact]
    public void Classify_CriticalFromExecutablePath_WhenApplicationNameIsEmpty()
    {
        Assert.Equal(
            FileLockRiskLevel.Critical,
            FileLockRiskClassifier.Classify(1234, "", @"C:\Windows\System32\lsass.exe"));
    }

    [Fact]
    public void Classify_NormalFromExecutablePathOnly()
    {
        Assert.Equal(
            FileLockRiskLevel.Normal,
            FileLockRiskClassifier.Classify(1234, null, @"C:\Program Files\Example\reader.exe"));
    }

    [Fact]
    public void Classify_NoNameAndNoPath_IsUnknown()
    {
        Assert.Equal(FileLockRiskLevel.Unknown, FileLockRiskClassifier.Classify(1234, null));
        Assert.Equal(FileLockRiskLevel.Unknown, FileLockRiskClassifier.Classify(1234, "   "));
    }

    [Fact]
    public void Classify_NegativePid_IsUnknown()
    {
        Assert.Equal(FileLockRiskLevel.Unknown, FileLockRiskClassifier.Classify(-1, "lsass.exe"));
    }

    [Theory]
    [InlineData("SystemSettings.exe")]
    [InlineData("myservices.exe")]
    [InlineData("explorerhelper.exe")]
    [InlineData("lsassistant.exe")]
    [InlineData("notepad.exe")]
    [InlineData("Code.exe")]
    public void Classify_LookalikeOrOrdinaryNames_AreNormal(string applicationName)
    {
        Assert.Equal(FileLockRiskLevel.Normal, FileLockRiskClassifier.Classify(1234, applicationName));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData(" notepad.exe ", "notepad")]
    [InlineData("\"explorer.exe\"", "explorer")]
    [InlineData(@"C:\Windows\System32\csrss.exe", "csrss")]
    [InlineData("Memory Compression", "Memory Compression")]
    public void NormalizeProcessName_StripsDirectoryExtensionQuotesAndWhitespace(string? input, string expected)
    {
        Assert.Equal(expected, FileLockRiskClassifier.NormalizeProcessName(input));
    }

    [Theory]
    [InlineData("lsass.exe", true)]
    [InlineData("explorer.exe", false)]
    [InlineData("notepad.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsCriticalProcessName_MatchesOnlyCoreNames(string? name, bool expected)
    {
        Assert.Equal(expected, FileLockRiskClassifier.IsCriticalProcessName(name));
    }

    [Fact]
    public void RiskDisplayText_IsNonEmptyAndReadOnlyForEveryLevel()
    {
        var levels = new[]
        {
            FileLockRiskLevel.Unknown,
            FileLockRiskLevel.Normal,
            FileLockRiskLevel.Explorer,
            FileLockRiskLevel.Critical
        };
        var labels = new HashSet<string>(StringComparer.Ordinal);

        foreach (var level in levels)
        {
            var label = FileLockRiskClassifier.GetDisplayName(level);
            var description = FileLockRiskClassifier.Describe(level);
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.False(string.IsNullOrWhiteSpace(description));
            Assert.Contains("不会结束进程", description);
            Assert.True(labels.Add(label));
        }
    }

    // ---------- 路径校验 ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    public void Validate_EmptyInput_IsEmptyPath(string? rawPath)
    {
        var result = FileLockPathValidator.Validate(rawPath);

        Assert.Equal(FileLockPathStatus.EmptyPath, result.Status);
        Assert.False(result.IsValid);
        Assert.Equal(string.Empty, result.NormalizedPath);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }

    [Fact]
    public void Validate_ExistingFile_IsValidWithFullPath()
    {
        var result = FileLockPathValidator.Validate(_tempFile);

        Assert.True(result.IsValid);
        Assert.Equal(FileLockPathStatus.Valid, result.Status);
        Assert.Equal(Path.GetFullPath(_tempFile), result.NormalizedPath);
        Assert.Equal(string.Empty, result.Message);
    }

    [Fact]
    public void Validate_QuotedAndWhitespacePaddedPath_IsTrimmedAndValid()
    {
        var result = FileLockPathValidator.Validate("  \"" + _tempFile + "\"  ");

        Assert.True(result.IsValid);
        Assert.Equal(Path.GetFullPath(_tempFile), result.NormalizedPath);
    }

    [Fact]
    public void Validate_Directory_IsReportedAsDirectory()
    {
        var result = FileLockPathValidator.Validate(_tempDirectory);

        Assert.Equal(FileLockPathStatus.Directory, result.Status);
        Assert.False(result.IsValid);
        Assert.Equal(Path.GetFullPath(_tempDirectory), result.NormalizedPath);
        Assert.Contains("目录", result.Message);
    }

    [Fact]
    public void Validate_MissingFile_IsNotFound()
    {
        var missing = Path.Combine(_tempDirectory, "does-not-exist.txt");

        var result = FileLockPathValidator.Validate(missing);

        Assert.Equal(FileLockPathStatus.NotFound, result.Status);
        Assert.False(result.IsValid);
        Assert.Equal(Path.GetFullPath(missing), result.NormalizedPath);
        Assert.Contains(missing, result.Message);
    }

    [Theory]
    [InlineData("*?")]
    [InlineData("report|draft.txt")]
    [InlineData("report<draft>.txt")]
    [InlineData("report\"draft.txt")]
    public void Validate_InvalidCharactersOrWildcards_AreRejected(string fileName)
    {
        var rawPath = Path.Combine(_tempDirectory, fileName);

        var result = FileLockPathValidator.Validate(rawPath);

        Assert.Equal(FileLockPathStatus.InvalidPath, result.Status);
        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }

    [Fact]
    public void Validate_EmbeddedNullCharacter_IsRejected()
    {
        var result = FileLockPathValidator.Validate(_tempFile + "\0" + "suffix");

        Assert.Equal(FileLockPathStatus.InvalidPath, result.Status);
        Assert.Contains("空字符", result.Message);
    }

    [Fact]
    public void Validate_EmbeddedControlCharacter_IsRejected()
    {
        var result = FileLockPathValidator.Validate(Path.Combine(_tempDirectory, "bad\nname.txt"));

        Assert.Equal(FileLockPathStatus.InvalidPath, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }

    [Fact]
    public void Validate_PathOverMaximumLength_IsRejectedWithoutThrowing()
    {
        var rawPath = Path.Combine(_tempDirectory, new string('a', FileLockPathValidator.MaxPathLength + 10));

        var result = FileLockPathValidator.Validate(rawPath);

        Assert.Equal(FileLockPathStatus.InvalidPath, result.Status);
        Assert.Contains("过长", result.Message);
    }

    [Fact]
    public void Validate_OnlyQuotesOrWhitespaceInsideQuotes_IsEmptyPath()
    {
        var result = FileLockPathValidator.Validate("\"   \"");

        Assert.Equal(FileLockPathStatus.EmptyPath, result.Status);
    }

    // ---------- 结果模型 ----------

    [Fact]
    public void ScanResult_Defaults_AreNotSuccessful()
    {
        var result = new FileLockScanResult();

        Assert.False(result.Succeeded);
        Assert.False(result.IsEmpty);
        Assert.Empty(result.Processes);
        Assert.Equal(0, result.UnreadableExecutablePathCount);
        Assert.False(result.HasUnreadableExecutablePaths);
    }

    [Fact]
    public void ScanResult_CompletedWithNoProcesses_IsEmptyAndSuccessful()
    {
        var result = new FileLockScanResult
        {
            Status = FileLockScanStatus.Completed,
            Message = FileLockMessages.NoLocksFound,
            NormalizedPath = _tempFile
        };

        Assert.True(result.Succeeded);
        Assert.True(result.IsEmpty);
        Assert.Equal(FileLockMessages.NoLocksFound, result.Message);
    }

    [Fact]
    public void ScanResult_CompletedWithProcesses_CountsUnreadableExecutablePaths()
    {
        var result = new FileLockScanResult
        {
            Status = FileLockScanStatus.Completed,
            Processes = new[]
            {
                new FileLockProcessInfo
                {
                    ProcessId = 10,
                    ApplicationName = "reader.exe",
                    ExecutablePath = @"C:\Apps\reader.exe",
                    ExecutablePathStatus = FileLockExecutablePathStatus.Available,
                    RiskLevel = FileLockRiskLevel.Normal
                },
                new FileLockProcessInfo
                {
                    ProcessId = 20,
                    ApplicationName = "protected.exe",
                    ExecutablePathStatus = FileLockExecutablePathStatus.AccessDenied,
                    RiskLevel = FileLockRiskLevel.Normal
                },
                new FileLockProcessInfo
                {
                    ProcessId = 30,
                    ApplicationName = "gone.exe",
                    ExecutablePathStatus = FileLockExecutablePathStatus.ProcessExited,
                    RiskLevel = FileLockRiskLevel.Unknown
                }
            }
        };

        Assert.True(result.Succeeded);
        Assert.False(result.IsEmpty);
        Assert.Equal(3, result.Processes.Count);
        Assert.Equal(2, result.UnreadableExecutablePathCount);
        Assert.True(result.HasUnreadableExecutablePaths);
        Assert.True(result.Processes[0].HasExecutablePath);
        Assert.False(result.Processes[1].HasExecutablePath);
        Assert.False(result.Processes[2].HasExecutablePath);
    }

    [Fact]
    public void ProcessInfo_HasExecutablePath_RequiresAvailableStatusAndNonEmptyPath()
    {
        var available = new FileLockProcessInfo
        {
            ExecutablePath = @"C:\Apps\reader.exe",
            ExecutablePathStatus = FileLockExecutablePathStatus.Available
        };
        var emptyPath = new FileLockProcessInfo
        {
            ExecutablePath = string.Empty,
            ExecutablePathStatus = FileLockExecutablePathStatus.Available
        };
        var deniedWithPath = new FileLockProcessInfo
        {
            ExecutablePath = @"C:\Apps\reader.exe",
            ExecutablePathStatus = FileLockExecutablePathStatus.AccessDenied
        };

        Assert.True(available.HasExecutablePath);
        Assert.False(emptyPath.HasExecutablePath);
        Assert.False(deniedWithPath.HasExecutablePath);
        Assert.True(new FileLockProcessInfo { RiskLevel = FileLockRiskLevel.Critical }.IsCritical);
    }

    [Fact]
    public void Messages_DescribeReadOnlyScopeAndEmptyResultExplicitly()
    {
        Assert.Contains("未发现占用", FileLockMessages.NoLocksFound);
        Assert.Contains("Restart Manager", FileLockMessages.NoLocksFound);
        Assert.Contains("不会结束进程", FileLockMessages.ReadOnlyNotice);
        Assert.Contains("Restart Manager", FileLockMessages.ScopeNotice);
        Assert.Contains("单个文件", FileLockMessages.FileOnlyNotice);

        var found = FileLockMessages.FoundLocks(3);
        Assert.Contains("3", found);
        Assert.Contains("Restart Manager", found);
    }
}
