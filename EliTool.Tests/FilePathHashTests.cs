using System.Security.Cryptography;
using System.Text;
using EliTool.Core.Text;

namespace EliTool.Tests;

/// <summary>
/// T7 路径文本解析（A11）与流式文件哈希（A12）的行为测试。
/// 哈希测试全部使用本地临时文件与公开的已知向量，不联网；大小上限用较小的 maxFileBytes 阈值验证，
/// 不创建真实的 256 MiB 文件。
/// </summary>
public sealed class FilePathHashTests : IDisposable
{
    private const string AbcSha256 = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
    private const string AbcMd5 = "900150983cd24fb0d6963f7d28e17f72";
    private const string EmptySha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
    private const string EmptyMd5 = "d41d8cd98f00b204e9800998ecf8427e";

    // 150,000 字节，data[i] = (i * 37 + 11) & 0xFF，跨越两个以上的 64 KiB 缓冲区。
    private const string PatternSha256 = "6bfb631a0ede49d22f2da9c34b1db493e636bac4e829fc59dc58e536320a7317";
    private const string PatternMd5 = "15176faa73cd63d5b03206ab9dcf54c1";

    private readonly string _tempDirectory;

    public FilePathHashTests()
    {
        _tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "EliTool.FilePathHashTests",
            Guid.NewGuid().ToString("N"));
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
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    // ---------- A11：路径 / 文件名提取 ----------

    [Fact]
    public void Parse_FullPaths_TrimsUnquotesSplitsLinesAndSkipsBlankLines()
    {
        var input = "  \"C:\\Alpha\\one.txt\"  \r\n\tC:\\Beta\\two words.txt\t\n\"\"\n\nC:\\Gamma\\three.txt\r";

        var result = FilePathTextParser.Parse(input);

        Assert.Equal(FilePathParseStatus.Success, result.Status);
        Assert.Equal(FilePathOutputKind.FullPath, result.OutputKind);
        Assert.True(result.Succeeded);
        Assert.Equal(
            new[] { "C:\\Alpha\\one.txt", "C:\\Beta\\two words.txt", "C:\\Gamma\\three.txt" },
            result.Items);
        Assert.Equal(2, result.IgnoredBlankLineCount);
        Assert.Equal(string.Join("\n", result.Items), result.OutputText);
        Assert.Contains("3", result.Message);
    }

    [Fact]
    public void Parse_FileNames_HandlesUncTrailingSeparatorsRelativeAndQuotedNames()
    {
        var input = string.Join("\n", new[]
        {
            "\\\\server\\share\\folder\\report.txt",
            "\\\\server\\share\\folder\\",
            "\\\\server\\share\\",
            "C:\\Alpha\\beta\\",
            "C:/Alpha/beta/",
            "relative\\file.txt",
            "\"C:\\Alpha\\quoted name.log\""
        });

        var result = FilePathTextParser.Parse(input, FilePathOutputKind.FileName);

        Assert.True(result.Succeeded);
        Assert.Equal(FilePathOutputKind.FileName, result.OutputKind);
        Assert.Equal(
            new[] { "report.txt", "folder", "share", "beta", "beta", "file.txt", "quoted name.log" },
            result.Items);
        Assert.Equal(0, result.IgnoredBlankLineCount);
        Assert.Equal(string.Join("\n", result.Items), result.OutputText);
    }

    [Theory]
    [InlineData("C:\\", "C:")]
    [InlineData("C:/", "C:")]
    [InlineData("\\\\server\\share", "share")]
    [InlineData("\\\\server\\share\\", "share")]
    [InlineData("\\\\server", "server")]
    [InlineData("\\", "\\")]
    [InlineData("/", "/")]
    [InlineData("  \"C:\\dir\\file.txt\"  ", "file.txt")]
    [InlineData("file.txt", "file.txt")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void GetFileName_HandlesRootsTrailingSeparatorsAndQuotes(string? path, string expected)
    {
        Assert.Equal(expected, FilePathTextParser.GetFileName(path));
    }

    [Fact]
    public void Parse_EmptyOrBlankInput_ReturnsActionableStatuses()
    {
        foreach (var text in new[] { null, "", "  \r\n\t " })
        {
            var empty = FilePathTextParser.Parse(text);
            Assert.Equal(FilePathParseStatus.Empty, empty.Status);
            Assert.Empty(empty.Items);
            Assert.Empty(empty.OutputText);
            Assert.False(empty.Succeeded);
            Assert.NotEmpty(empty.Message);
        }

        var noPaths = FilePathTextParser.Parse("\"\"\r\n   \n\"  \"\n");
        Assert.Equal(FilePathParseStatus.NoPaths, noPaths.Status);
        Assert.Empty(noPaths.Items);
        Assert.Empty(noPaths.OutputText);
        Assert.Equal(3, noPaths.IgnoredBlankLineCount);
        Assert.False(noPaths.Succeeded);
        Assert.NotEmpty(noPaths.Message);
    }

    [Fact]
    public void Parse_TooLongInput_IsRejectedAtTheBoundary()
    {
        var atLimit = new string('b', FilePathTextParser.MaxInputLength);
        var accepted = FilePathTextParser.Parse(atLimit);
        Assert.Equal(FilePathParseStatus.Success, accepted.Status);
        Assert.Single(accepted.Items);
        Assert.Equal(FilePathTextParser.MaxInputLength, accepted.Items[0].Length);

        var tooLong = new string('a', FilePathTextParser.MaxInputLength + 1);
        var rejected = FilePathTextParser.Parse(tooLong);
        Assert.Equal(FilePathParseStatus.InputTooLong, rejected.Status);
        Assert.Empty(rejected.Items);
        Assert.Empty(rejected.OutputText);
        Assert.False(rejected.Succeeded);
        Assert.Contains("过长", rejected.Message);
        Assert.Empty(FilePathTextParser.ExtractPaths(tooLong));
        Assert.Empty(FilePathTextParser.ExtractFileNames(tooLong));
    }

    [Fact]
    public void Parse_UnpairedQuotes_AreNotStrippedAndInnerQuotesArePreserved()
    {
        var result = FilePathTextParser.Parse("\"abc\nabc\"\nabc\"def");

        Assert.Equal(FilePathParseStatus.Success, result.Status);
        Assert.Equal(new[] { "\"abc", "abc\"", "abc\"def" }, result.Items);
        Assert.Equal("\"abc", FilePathTextParser.NormalizeLine("  \"abc  "));
        Assert.Equal("abc\"def", FilePathTextParser.NormalizeLine("\"abc\"def\""));
        Assert.Null(FilePathTextParser.NormalizeLine(null));
        Assert.Null(FilePathTextParser.NormalizeLine("   \"\"   "));
    }

    [Fact]
    public void Parse_PreservesOrderDuplicatesRelativeAndNonexistentPaths()
    {
        var input = "Z:\\missing\\file.txt\n.\\relative\\file.txt\nZ:\\missing\\file.txt\n../../up/one.txt";

        var paths = FilePathTextParser.Parse(input);
        Assert.Equal(
            new[] { "Z:\\missing\\file.txt", ".\\relative\\file.txt", "Z:\\missing\\file.txt", "../../up/one.txt" },
            paths.Items);

        var names = FilePathTextParser.Parse(input, FilePathOutputKind.FileName);
        Assert.Equal(new[] { "file.txt", "file.txt", "file.txt", "one.txt" }, names.Items);
        Assert.Empty(FilePathTextParser.ExtractPaths(""));
        Assert.Empty(FilePathTextParser.ExtractFileNames("  "));
    }

    [Fact]
    public void Parse_PaddedInsideQuotes_IsTrimmedAfterUnquoting()
    {
        var result = FilePathTextParser.Parse("  \"  C:\\Padded File.txt  \"  ");

        Assert.Equal(FilePathParseStatus.Success, result.Status);
        Assert.Equal("C:\\Padded File.txt", Assert.Single(result.Items));
    }

    // ---------- A12：流式文件哈希 ----------

    [Fact]
    public void Limits_MatchTheSpecifiedValues()
    {
        Assert.Equal(32, FileHashService.MaxFileCount);
        Assert.Equal(256L * 1024 * 1024, FileHashService.MaxFileBytes);
        Assert.Equal(64 * 1024, FileHashService.BufferSize);
    }

    [Fact]
    public async Task ComputeFileAsync_KnownContent_ReturnsLowercaseSha256AndMd5()
    {
        var path = WriteFile("abc.txt", Encoding.UTF8.GetBytes("abc"));

        var result = await FileHashService.ComputeFileAsync(path);

        Assert.True(result.Succeeded);
        Assert.Equal(FileHashErrorKind.None, result.ErrorKind);
        Assert.Equal(AbcSha256, result.Sha256Hex);
        Assert.Equal(AbcMd5, result.Md5Hex);
        Assert.Equal(AbcSha256.ToLowerInvariant(), result.Sha256Hex);
        Assert.Equal(AbcMd5.ToLowerInvariant(), result.Md5Hex);
        Assert.Equal(3L, result.SizeBytes ?? -1);
        Assert.Equal("abc.txt", result.FileName);
        Assert.Equal(path, result.FilePath);
        Assert.Equal(string.Empty, result.ErrorMessage);
    }

    [Fact]
    public async Task ComputeFileAsync_EmptyFile_ReturnsEmptyInputDigests()
    {
        var path = WriteFile("empty.bin", Array.Empty<byte>());

        var result = await FileHashService.ComputeFileAsync(path);

        Assert.True(result.Succeeded);
        Assert.Equal(EmptySha256, result.Sha256Hex);
        Assert.Equal(EmptyMd5, result.Md5Hex);
        Assert.Equal(0L, result.SizeBytes ?? -1);
    }

    [Fact]
    public async Task ComputeFileAsync_DataSpanningMoreThanOneBuffer_MatchesKnownDigests()
    {
        var data = new byte[150_000];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)((i * 37 + 11) & 0xFF);
        }

        Assert.True(data.Length > FileHashService.BufferSize * 2);

        var path = WriteFile("pattern.bin", data);
        var result = await FileHashService.ComputeFileAsync(path);

        Assert.True(result.Succeeded);
        Assert.Equal(PatternSha256, result.Sha256Hex);
        Assert.Equal(PatternMd5, result.Md5Hex);
        Assert.Equal((long)data.Length, result.SizeBytes ?? -1);
    }

    [Fact]
    public async Task ComputeFileAsync_SizeLimit_AllowsExactLimitAndRejectsOneByteMore()
    {
        const long threshold = 64;
        var exactPath = WriteFile("exact.bin", Enumerable.Range(0, (int)threshold).Select(i => (byte)i).ToArray());
        var overPath = WriteFile("over.bin", Enumerable.Range(0, (int)threshold + 1).Select(i => (byte)i).ToArray());

        var exact = await FileHashService.ComputeFileAsync(exactPath, maxFileBytes: threshold);
        Assert.True(exact.Succeeded);
        Assert.Equal(threshold, exact.SizeBytes ?? -1);

        var over = await FileHashService.ComputeFileAsync(overPath, maxFileBytes: threshold);
        Assert.False(over.Succeeded);
        Assert.Equal(FileHashErrorKind.TooLarge, over.ErrorKind);
        Assert.Equal(threshold + 1, over.SizeBytes ?? -1);
        Assert.Equal(string.Empty, over.Sha256Hex);
        Assert.Equal(string.Empty, over.Md5Hex);
        Assert.Equal("over.bin", over.FileName);
        Assert.Contains("上限", over.ErrorMessage);
    }

    [Fact]
    public async Task ComputeFileAsync_ZeroByteThreshold_AllowsEmptyFileAndRejectsNonEmpty()
    {
        var emptyPath = WriteFile("zero.bin", Array.Empty<byte>());
        var onePath = WriteFile("one.bin", new byte[] { 1 });

        var empty = await FileHashService.ComputeFileAsync(emptyPath, maxFileBytes: 0);
        Assert.True(empty.Succeeded);
        Assert.Equal(EmptySha256, empty.Sha256Hex);

        var one = await FileHashService.ComputeFileAsync(onePath, maxFileBytes: 0);
        Assert.Equal(FileHashErrorKind.TooLarge, one.ErrorKind);
        Assert.Equal(1L, one.SizeBytes ?? -1);
    }

    [Fact]
    public async Task ComputeFileAsync_MissingFile_ReturnsNotFoundAndKeepsFileName()
    {
        var path = Path.Combine(_tempDirectory, "missing.txt");

        var result = await FileHashService.ComputeFileAsync(path);

        Assert.False(result.Succeeded);
        Assert.Equal(FileHashErrorKind.NotFound, result.ErrorKind);
        Assert.Equal("missing.txt", result.FileName);
        Assert.Equal(path, result.FilePath);
        Assert.Null(result.SizeBytes);
        Assert.Equal(string.Empty, result.Sha256Hex);
        Assert.Equal(string.Empty, result.Md5Hex);
        Assert.NotEmpty(result.ErrorMessage);
    }

    [Fact]
    public async Task ComputeFileAsync_InvalidPath_ReturnsInvalidPathInsteadOfThrowing()
    {
        var result = await FileHashService.ComputeFileAsync("C:\\bad\0name.txt");

        Assert.False(result.Succeeded);
        Assert.Equal(FileHashErrorKind.InvalidPath, result.ErrorKind);
        Assert.Empty(result.Sha256Hex);
        Assert.Empty(result.Md5Hex);
        Assert.NotEmpty(result.ErrorMessage);
    }

    [Fact]
    public async Task ComputeFileAsync_Directory_ReturnsNotRegularFile()
    {
        var result = await FileHashService.ComputeFileAsync(_tempDirectory);

        Assert.False(result.Succeeded);
        Assert.Equal(FileHashErrorKind.NotRegularFile, result.ErrorKind);
        Assert.Equal(Path.GetFileName(_tempDirectory), result.FileName);
        Assert.NotEmpty(result.ErrorMessage);
    }

    [Fact]
    public async Task ComputeFileAsync_LockedFile_ReturnsUnreadableAndDoesNotThrow()
    {
        var path = WriteFile("locked.bin", new byte[] { 1, 2, 3 });

        FileHashResult result;
        using (var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = await FileHashService.ComputeFileAsync(path);
        }

        Assert.False(result.Succeeded);
        Assert.Equal(FileHashErrorKind.Unreadable, result.ErrorKind);
        Assert.Equal("locked.bin", result.FileName);
        Assert.Null(result.SizeBytes);
        Assert.Equal(string.Empty, result.Sha256Hex);
        Assert.Equal(string.Empty, result.Md5Hex);
        Assert.NotEmpty(result.ErrorMessage);

        // 释放独占句柄后可正常计算，说明失败不会污染后续调用。
        var retry = await FileHashService.ComputeFileAsync(path);
        Assert.True(retry.Succeeded);
    }

    [Fact]
    public async Task ComputeFileAsync_QuotedAndPaddedPath_IsNormalizedOnce()
    {
        var path = WriteFile("quoted.txt", Encoding.UTF8.GetBytes("abc"));

        var result = await FileHashService.ComputeFileAsync("  \"" + path + "\"  ");

        Assert.True(result.Succeeded);
        Assert.Equal(path, result.FilePath);
        Assert.Equal(AbcSha256, result.Sha256Hex);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    public async Task ComputeFileAsync_EmptyPath_ReturnsEmptyPath(string? path)
    {
        var result = await FileHashService.ComputeFileAsync(path);

        Assert.Equal(FileHashErrorKind.EmptyPath, result.ErrorKind);
        Assert.Empty(result.FilePath);
        Assert.Null(result.SizeBytes);
        Assert.NotEmpty(result.ErrorMessage);
    }

    [Fact]
    public async Task ComputeManyAsync_MixedFiles_ReportsEveryFileInInputOrderAndContinuesAfterErrors()
    {
        var ok1 = WriteFile("a.txt", Encoding.UTF8.GetBytes("abc"));
        var missing = Path.Combine(_tempDirectory, "missing.txt");
        var tooBig = WriteFile("big.bin", new byte[100]);
        var ok2 = WriteFile("b.txt", Array.Empty<byte>());

        var batch = await FileHashService.ComputeManyAsync(
            new[] { ok1, "", missing, tooBig, "   ", ok2, "\"" + ok1 + "\"" },
            maxFileBytes: 50);

        Assert.Equal(FileHashBatchStatus.Completed, batch.Status);
        Assert.True(batch.IsCompleted);
        Assert.Equal(5, batch.Files.Count);

        Assert.Equal(ok1, batch.Files[0].FilePath);
        Assert.Equal(AbcSha256, batch.Files[0].Sha256Hex);
        Assert.Equal(AbcMd5, batch.Files[0].Md5Hex);

        Assert.Equal(FileHashErrorKind.NotFound, batch.Files[1].ErrorKind);

        Assert.Equal(FileHashErrorKind.TooLarge, batch.Files[2].ErrorKind);
        Assert.Equal(100L, batch.Files[2].SizeBytes ?? -1);

        Assert.Equal(ok2, batch.Files[3].FilePath);
        Assert.True(batch.Files[3].Succeeded);
        Assert.Equal(EmptySha256, batch.Files[3].Sha256Hex);

        // 前面的不存在与超限没有中断后续文件，且引号路径按一次规范化处理。
        Assert.True(batch.Files[4].Succeeded);
        Assert.Equal(ok1, batch.Files[4].FilePath);
        Assert.Equal(3, batch.SucceededCount);
        Assert.Equal(2, batch.FailedCount);
        Assert.Contains("5", batch.Message);
        Assert.Contains("失败", batch.Message);
    }

    [Fact]
    public async Task ComputeManyAsync_MoreThanMaxCount_IsRejectedBeforeAnyFileIsRead()
    {
        var paths = Enumerable.Range(0, FileHashService.MaxFileCount + 1)
            .Select(i => Path.Combine(_tempDirectory, $"missing-{i}.txt"))
            .ToArray();

        var batch = await FileHashService.ComputeManyAsync(paths);

        Assert.Equal(FileHashBatchStatus.TooManyFiles, batch.Status);
        Assert.False(batch.IsCompleted);
        Assert.Empty(batch.Files);
        Assert.Contains(FileHashService.MaxFileCount.ToString(), batch.Message);
    }

    [Fact]
    public async Task ComputeManyAsync_ExactlyMaxCount_IsAccepted()
    {
        var missing = Path.Combine(_tempDirectory, "missing.txt");
        var paths = Enumerable.Repeat(missing, FileHashService.MaxFileCount).ToArray();

        var batch = await FileHashService.ComputeManyAsync(paths);

        Assert.Equal(FileHashBatchStatus.Completed, batch.Status);
        Assert.Equal(FileHashService.MaxFileCount, batch.Files.Count);
        Assert.All(batch.Files, file => Assert.Equal(FileHashErrorKind.NotFound, file.ErrorKind));
    }

    [Fact]
    public async Task ComputeManyAsync_EmptyOrBlankInputs_ReturnEmptyBatch()
    {
        var batches = new[]
        {
            await FileHashService.ComputeManyAsync(null),
            await FileHashService.ComputeManyAsync(Array.Empty<string?>()),
            await FileHashService.ComputeManyAsync(new string?[] { null, "", "   ", "\"\"" })
        };

        foreach (var batch in batches)
        {
            Assert.Equal(FileHashBatchStatus.Empty, batch.Status);
            Assert.False(batch.IsCompleted);
            Assert.Empty(batch.Files);
            Assert.NotEmpty(batch.Message);
        }
    }

    [Fact]
    public async Task HashApis_ObserveCancellation()
    {
        var path = WriteFile("cancel.txt", Encoding.UTF8.GetBytes("abc"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => FileHashService.ComputeFileAsync(path, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => FileHashService.ComputeManyAsync(new[] { path }, cancellation.Token));
    }

    [Fact]
    public async Task ComputeFileAsync_NegativeSizeLimit_IsRejectedAsAnArgumentError()
    {
        var path = WriteFile("abc.txt", Encoding.UTF8.GetBytes("abc"));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => FileHashService.ComputeFileAsync(path, maxFileBytes: -1));
    }

    [Fact]
    public async Task FormatForClipboard_UsesHashThenFilenameAndMarksMd5AsNonSecurityUse()
    {
        var ok = WriteFile("a.txt", Encoding.UTF8.GetBytes("abc"));
        var missing = Path.Combine(_tempDirectory, "missing.txt");
        var batch = await FileHashService.ComputeManyAsync(new[] { ok, missing });

        var lines = FileHashService.FormatForClipboard(batch.Files).Split('\n');

        Assert.Equal(3, lines.Length);
        Assert.Equal("SHA-256  " + AbcSha256 + "  a.txt", lines[0]);
        Assert.Equal("MD5（非安全用途）  " + AbcMd5 + "  a.txt", lines[1]);
        Assert.StartsWith("错误  missing.txt  ", lines[2]);
        Assert.Contains("不存在", lines[2]);
        Assert.Equal(string.Empty, FileHashService.FormatForClipboard(null));
    }

    private string WriteFile(string name, byte[] content)
    {
        var path = Path.Combine(_tempDirectory, name);
        File.WriteAllBytes(path, content);
        return path;
    }
}
