using System.Text;
using EliTool.Core.FileTools;
using EliTool.Core.Imaging;

namespace EliTool.Tests;

public class FilePreviewClassifierTests
{
    private static readonly byte[] PlainSample = Encoding.UTF8.GetBytes("hello world");

    [Theory]
    [InlineData("note.txt")]
    [InlineData("program.cs")]
    [InlineData("data.json")]
    [InlineData("config.yaml")]
    [InlineData("page.html")]
    [InlineData("style.css")]
    [InlineData("script.py")]
    [InlineData("query.sql")]
    [InlineData("build.log")]
    [InlineData("vector.svg")]
    [InlineData("module.ts")]
    [InlineData("project.csproj")]
    public void Classify_KnownTextExtensions_AreText(string fileName)
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify(fileName, 100, PlainSample);

        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.True(result.CanPreview);
        Assert.Equal("文本 / 代码", result.TypeLabel);
        Assert.Equal(string.Empty, result.Message);
        Assert.Equal(FilePreviewUnsupportedReason.None, result.UnsupportedReason);
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("guide.markdown")]
    [InlineData("doc.MDX")]
    [InlineData("notes.mdown")]
    public void Classify_MarkdownExtensions_AreMarkdown(string fileName)
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify(fileName, 100, PlainSample);

        Assert.Equal(FilePreviewKind.Markdown, result.Kind);
        Assert.True(result.CanPreview);
        Assert.Equal("Markdown", result.TypeLabel);
    }

    [Theory]
    [InlineData("photo.png")]
    [InlineData("photo.JPG")]
    [InlineData("photo.jpeg")]
    [InlineData("animation.gif")]
    [InlineData("picture.webp")]
    [InlineData("bitmap.bmp")]
    [InlineData("scan.tif")]
    [InlineData("photo.heic")]
    public void Classify_ImageExtensions_AreImage(string fileName)
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify(fileName, 100, ReadOnlySpan<byte>.Empty);

        Assert.Equal(FilePreviewKind.Image, result.Kind);
        Assert.True(result.CanPreview);
        Assert.Equal("图片", result.TypeLabel);
    }

    [Fact]
    public void Classify_Pdf_IsPdf()
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify("report.PDF", 100, ReadOnlySpan<byte>.Empty);

        Assert.Equal(FilePreviewKind.Pdf, result.Kind);
        Assert.True(result.CanPreview);
        Assert.Equal("PDF 文档", result.TypeLabel);
        Assert.Equal(".pdf", result.Extension);
    }

    [Theory]
    [InlineData("Dockerfile")]
    [InlineData("Makefile")]
    [InlineData("LICENSE")]
    [InlineData("README")]
    [InlineData(".gitignore")]
    [InlineData(".env")]
    [InlineData(".env.local")]
    public void Classify_KnownExtensionlessOrDotFileNames_AreText(string fileName)
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify(fileName, 50, ReadOnlySpan<byte>.Empty);

        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.True(result.CanPreview);
    }

    [Fact]
    public void Classify_UnknownExtension_WithTextSample_IsSniffedAsText()
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify("notes.weird", 11, PlainSample);

        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.True(result.CanPreview);
        Assert.Equal("文本（按内容识别）", result.TypeLabel);
    }

    [Fact]
    public void Classify_UnknownExtension_WithUtf8ChineseSample_IsText()
    {
        byte[] sample = Encoding.UTF8.GetBytes("第一行\n第二行");
        FilePreviewClassification result = FilePreviewClassifier.Classify("data.unknown", sample.Length, sample);

        Assert.Equal(FilePreviewKind.Text, result.Kind);
    }

    [Fact]
    public void Classify_UnknownExtension_WithUtf16BomSample_IsText()
    {
        byte[] sample = { 0xFF, 0xFE, 0x41, 0x00, 0x42, 0x00 };
        FilePreviewClassification result = FilePreviewClassifier.Classify("data.unknown", sample.Length, sample);

        Assert.Equal(FilePreviewKind.Text, result.Kind);
    }

    [Fact]
    public void Classify_UnknownExtension_WithNulByte_IsUnsupportedBinary()
    {
        byte[] sample = { 0x50, 0x4B, 0x03, 0x04, 0x00, 0x01 };
        FilePreviewClassification result = FilePreviewClassifier.Classify("blob.xyz", sample.Length, sample);

        Assert.Equal(FilePreviewKind.Unsupported, result.Kind);
        Assert.False(result.CanPreview);
        Assert.Equal(FilePreviewUnsupportedReason.BinaryContent, result.UnsupportedReason);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.Equal("blob.xyz", result.FileName);
        Assert.Equal(sample.Length, result.SizeBytes);
    }

    [Fact]
    public void Classify_UnknownExtension_WithManyControlCharacters_IsUnsupportedBinary()
    {
        byte[] sample = new byte[100];
        Array.Fill(sample, (byte)0x01);
        FilePreviewClassification result = FilePreviewClassifier.Classify("blob.xyz", sample.Length, sample);

        Assert.Equal(FilePreviewKind.Unsupported, result.Kind);
        Assert.Equal(FilePreviewUnsupportedReason.BinaryContent, result.UnsupportedReason);
    }

    [Fact]
    public void Classify_UnknownExtension_EmptyFile_IsUnsupportedEmptyFile()
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify("empty.xyz", 0, ReadOnlySpan<byte>.Empty);

        Assert.Equal(FilePreviewKind.Unsupported, result.Kind);
        Assert.Equal(FilePreviewUnsupportedReason.EmptyFile, result.UnsupportedReason);
        Assert.Contains("为空", result.Message);
    }

    [Fact]
    public void Classify_UnknownExtension_NoSampleWithSize_IsUnsupported()
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify("unknown.xyz", 100, ReadOnlySpan<byte>.Empty);

        Assert.Equal(FilePreviewKind.Unsupported, result.Kind);
        Assert.Equal(FilePreviewUnsupportedReason.BinaryContent, result.UnsupportedReason);
    }

    [Fact]
    public void Classify_EmptyPath_IsUnsupportedEmptyPath()
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify("  ", 0, ReadOnlySpan<byte>.Empty);

        Assert.Equal(FilePreviewKind.Unsupported, result.Kind);
        Assert.Equal(FilePreviewUnsupportedReason.EmptyPath, result.UnsupportedReason);
        Assert.False(result.CanPreview);
        Assert.NotEmpty(result.Message);
    }

    [Theory]
    [InlineData("a.docx", "Office 文档")]
    [InlineData("a.xlsx", "Office 文档")]
    [InlineData("a.pptx", "Office 文档")]
    [InlineData("a.rtf", "文档")]
    [InlineData("a.epub", "文档")]
    [InlineData("a.mp3", "音频 / 视频")]
    [InlineData("a.mp4", "音频 / 视频")]
    [InlineData("a.ttf", "字体")]
    [InlineData("a.woff2", "字体")]
    [InlineData("a.zip", "压缩包 / 镜像")]
    [InlineData("a.7z", "压缩包 / 镜像")]
    [InlineData("a.dwg", "CAD / 3D 模型")]
    [InlineData("a.stl", "CAD / 3D 模型")]
    [InlineData("a.exe", "二进制文件")]
    [InlineData("a.dll", "二进制文件")]
    public void Classify_KnownUnsupportedTypes_AreRejectedWithLabel(string fileName, string expectedLabel)
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify(fileName, 100, PlainSample);

        Assert.Equal(FilePreviewKind.Unsupported, result.Kind);
        Assert.False(result.CanPreview);
        Assert.Equal(FilePreviewUnsupportedReason.UnsupportedType, result.UnsupportedReason);
        Assert.Equal(expectedLabel, result.TypeLabel);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }

    [Fact]
    public void Classify_OfficeMessage_MentionsNoOfficeCom()
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify("a.docx", 100, PlainSample);

        Assert.Contains("Office", result.Message);
        Assert.Contains("COM", result.Message);
    }

    [Fact]
    public void Classify_KnownTextExtension_WithBinarySample_StillText()
    {
        byte[] sample = { 0x00, 0x01, 0x02, 0x03 };
        FilePreviewClassification result = FilePreviewClassifier.Classify("notes.txt", sample.Length, sample);

        Assert.Equal(FilePreviewKind.Text, result.Kind);
    }

    [Fact]
    public void Classify_Image_AtLimit_IsAllowed_OverLimit_IsTooLarge()
    {
        FilePreviewClassification atLimit = FilePreviewClassifier.Classify("a.png", ImageViewerLogic.MaxFileBytes, ReadOnlySpan<byte>.Empty);
        FilePreviewClassification overLimit = FilePreviewClassifier.Classify("a.png", ImageViewerLogic.MaxFileBytes + 1, ReadOnlySpan<byte>.Empty);

        Assert.Equal(FilePreviewKind.Image, atLimit.Kind);
        Assert.Equal(FilePreviewKind.Unsupported, overLimit.Kind);
        Assert.Equal(FilePreviewUnsupportedReason.TooLarge, overLimit.UnsupportedReason);
        Assert.Contains("128 MB", overLimit.Message);
    }

    [Fact]
    public void Classify_Pdf_AtLimit_IsAllowed_OverLimit_IsTooLarge()
    {
        FilePreviewClassification atLimit = FilePreviewClassifier.Classify("a.pdf", FilePreviewPdfRules.MaxFileBytes, ReadOnlySpan<byte>.Empty);
        FilePreviewClassification overLimit = FilePreviewClassifier.Classify("a.pdf", FilePreviewPdfRules.MaxFileBytes + 1, ReadOnlySpan<byte>.Empty);

        Assert.Equal(FilePreviewKind.Pdf, atLimit.Kind);
        Assert.Equal(FilePreviewKind.Unsupported, overLimit.Kind);
        Assert.Equal(FilePreviewUnsupportedReason.TooLarge, overLimit.UnsupportedReason);
        Assert.Contains("100 MB", overLimit.Message);
    }

    [Theory]
    [InlineData("a.png")]
    [InlineData("a.pdf")]
    public void Classify_ZeroByteImageOrPdf_IsUnsupportedEmptyFile(string fileName)
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify(fileName, 0, ReadOnlySpan<byte>.Empty);

        Assert.Equal(FilePreviewKind.Unsupported, result.Kind);
        Assert.Equal(FilePreviewUnsupportedReason.EmptyFile, result.UnsupportedReason);
    }

    [Fact]
    public void Classify_EmptyTextFile_IsStillPreviewableText()
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify("empty.txt", 0, ReadOnlySpan<byte>.Empty);

        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.True(result.CanPreview);
        Assert.Equal(0, result.SizeBytes);
    }

    [Fact]
    public void Classify_TextOverReadLimit_RemainsTextAndReportsSizeLimited()
    {
        long size = FilePreviewTextLoader.MaxBytes + 1L;
        FilePreviewClassification text = FilePreviewClassifier.Classify("big.txt", size, ReadOnlySpan<byte>.Empty);
        FilePreviewClassification markdown = FilePreviewClassifier.Classify("big.md", size, ReadOnlySpan<byte>.Empty);
        FilePreviewClassification exactlyAtLimit = FilePreviewClassifier.Classify("ok.txt", FilePreviewTextLoader.MaxBytes, ReadOnlySpan<byte>.Empty);

        Assert.Equal(FilePreviewKind.Text, text.Kind);
        Assert.True(text.IsTextSizeLimited);
        Assert.Equal(FilePreviewKind.Markdown, markdown.Kind);
        Assert.True(markdown.IsTextSizeLimited);
        Assert.False(exactlyAtLimit.IsTextSizeLimited);
        Assert.Equal(string.Empty, text.Message);
    }

    [Fact]
    public void Classify_QuotedPath_IsNormalized()
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify("\"C:\\notes\\readme.md\"", 10, PlainSample);

        Assert.Equal(FilePreviewKind.Markdown, result.Kind);
        Assert.Equal("readme.md", result.FileName);
        Assert.Equal(".md", result.Extension);
    }

    [Fact]
    public void Classify_NegativeSize_IsTreatedAsZero()
    {
        FilePreviewClassification result = FilePreviewClassifier.Classify("a.txt", -5, PlainSample);

        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.Equal(0, result.SizeBytes);
    }

    [Fact]
    public void LooksLikeText_DetectsTextBinaryAndBom()
    {
        Assert.False(FilePreviewClassifier.LooksLikeText(ReadOnlySpan<byte>.Empty));
        Assert.True(FilePreviewClassifier.LooksLikeText(Encoding.UTF8.GetBytes("plain text\twith tab\r\n")));
        Assert.False(FilePreviewClassifier.LooksLikeText(new byte[] { 0x41, 0x00, 0x42 }));
        Assert.True(FilePreviewClassifier.LooksLikeText(new byte[] { 0xFF, 0xFE, 0x41, 0x00 }));
        Assert.True(FilePreviewClassifier.LooksLikeText(new byte[] { 0xEF, 0xBB, 0xBF, 0x41 }));
        Assert.True(FilePreviewClassifier.LooksLikeText(new byte[] { 0x00, 0x00, 0xFE, 0xFF, 0x41 }));
    }

    [Fact]
    public void LooksLikeText_ControlCharacterRatio_IsThresholded()
    {
        byte[] twoPercent = new byte[100];
        Array.Fill(twoPercent, (byte)'a');
        twoPercent[0] = 0x01;
        twoPercent[1] = 0x02;
        byte[] threePercent = (byte[])twoPercent.Clone();
        threePercent[2] = 0x03;

        Assert.True(FilePreviewClassifier.LooksLikeText(twoPercent));
        Assert.False(FilePreviewClassifier.LooksLikeText(threePercent));
    }

    [Theory]
    [InlineData("\"C:\\a b\\c.txt\"", "C:\\a b\\c.txt")]
    [InlineData("  C:\\a\\b.md  ", "C:\\a\\b.md")]
    [InlineData("\"\"", "")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void NormalizeInputPath_TrimsWhitespaceAndPairedQuotes(string? input, string expected)
    {
        Assert.Equal(expected, FilePreviewClassifier.NormalizeInputPath(input));
    }
}

public class FilePreviewClassifierFileTests : IDisposable
{
    private readonly string _directory;

    public FilePreviewClassifierFileTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "etool-t21-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private string WriteFile(string name, byte[] content)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    [Fact]
    public void ClassifyFile_ExistingTextFile_ReturnsTextAndSize()
    {
        byte[] content = Encoding.UTF8.GetBytes("你好\nworld");
        string path = WriteFile("hello.txt", content);

        FilePreviewClassification result = FilePreviewClassifier.ClassifyFile(path);

        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.True(result.CanPreview);
        Assert.Equal("hello.txt", result.FileName);
        Assert.Equal(".txt", result.Extension);
        Assert.Equal(content.Length, result.SizeBytes);
        Assert.Equal(path, result.FilePath);
    }

    [Fact]
    public void ClassifyFile_UnknownExtension_WithTextContent_IsSniffedAsText()
    {
        string path = WriteFile("notes.xyz", Encoding.UTF8.GetBytes("first line\nsecond line"));

        FilePreviewClassification result = FilePreviewClassifier.ClassifyFile(path);

        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.Equal("文本（按内容识别）", result.TypeLabel);
    }

    [Fact]
    public void ClassifyFile_UnknownExtension_WithBinaryContent_IsUnsupported()
    {
        string path = WriteFile("blob.xyz", new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 });

        FilePreviewClassification result = FilePreviewClassifier.ClassifyFile(path);

        Assert.Equal(FilePreviewKind.Unsupported, result.Kind);
        Assert.Equal(FilePreviewUnsupportedReason.BinaryContent, result.UnsupportedReason);
        Assert.Equal("blob.xyz", result.FileName);
        Assert.Equal(5, result.SizeBytes);
    }

    [Fact]
    public void ClassifyFile_KnownBinaryExtension_WithTextContent_IsStillUnsupported()
    {
        string path = WriteFile("tool.exe", Encoding.UTF8.GetBytes("this looks like text but is an exe"));

        FilePreviewClassification result = FilePreviewClassifier.ClassifyFile(path);

        Assert.Equal(FilePreviewKind.Unsupported, result.Kind);
        Assert.Equal(FilePreviewUnsupportedReason.UnsupportedType, result.UnsupportedReason);
    }

    [Fact]
    public void ClassifyFile_EmptyTextFile_IsPreviewable()
    {
        string path = WriteFile("empty.txt", Array.Empty<byte>());

        FilePreviewClassification result = FilePreviewClassifier.ClassifyFile(path);

        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.True(result.CanPreview);
        Assert.Equal(0, result.SizeBytes);
    }

    [Fact]
    public void ClassifyFile_Directory_IsNotAFile()
    {
        string path = Path.Combine(_directory, "subfolder");
        Directory.CreateDirectory(path);

        FilePreviewClassification result = FilePreviewClassifier.ClassifyFile(path);

        Assert.Equal(FilePreviewKind.Unsupported, result.Kind);
        Assert.Equal(FilePreviewUnsupportedReason.NotAFile, result.UnsupportedReason);
        Assert.Contains("文件夹", result.Message);
    }

    [Fact]
    public void ClassifyFile_MissingFile_IsNotFound()
    {
        string path = Path.Combine(_directory, "missing.txt");

        FilePreviewClassification result = FilePreviewClassifier.ClassifyFile(path);

        Assert.Equal(FilePreviewKind.Unsupported, result.Kind);
        Assert.Equal(FilePreviewUnsupportedReason.NotFound, result.UnsupportedReason);
        Assert.Contains("找不到", result.Message);
    }

    [Fact]
    public void ClassifyFile_EmptyOrWhitespacePath_IsEmptyPath()
    {
        Assert.Equal(FilePreviewUnsupportedReason.EmptyPath, FilePreviewClassifier.ClassifyFile(null).UnsupportedReason);
        Assert.Equal(FilePreviewUnsupportedReason.EmptyPath, FilePreviewClassifier.ClassifyFile("   ").UnsupportedReason);
    }

    [Fact]
    public void ClassifyFile_QuotedPathWithSpaces_Works()
    {
        string path = WriteFile("my notes.txt", Encoding.UTF8.GetBytes("some notes"));

        FilePreviewClassification result = FilePreviewClassifier.ClassifyFile("\"" + path + "\"");

        Assert.Equal(FilePreviewKind.Text, result.Kind);
        Assert.Equal("my notes.txt", result.FileName);
    }

    [Fact]
    public void ClassifyFile_DoesNotModifyFile()
    {
        byte[] content = Encoding.UTF8.GetBytes("read only content");
        string path = WriteFile("readonly.txt", content);
        DateTime before = File.GetLastWriteTimeUtc(path);

        _ = FilePreviewClassifier.ClassifyFile(path);

        Assert.Equal(content, File.ReadAllBytes(path));
        Assert.Equal(before, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void ClassifyFile_PathWithNulCharacter_DoesNotThrow()
    {
        FilePreviewClassification result = FilePreviewClassifier.ClassifyFile("bad\0path.txt");

        Assert.False(result.CanPreview);
        Assert.NotEqual(FilePreviewKind.Text, result.Kind);
    }
}

public class FilePreviewTextLoaderTests : IDisposable
{
    private readonly string _directory;

    public FilePreviewTextLoaderTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "etool-t21-text-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private string WriteFile(string name, byte[] content)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static byte[] WithBom(Encoding encoding, string text)
    {
        byte[] preamble = encoding.GetPreamble();
        byte[] body = encoding.GetBytes(text);
        byte[] result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    [Fact]
    public void Decode_Utf8WithoutBom_UsesUtf8()
    {
        byte[] data = Encoding.UTF8.GetBytes("你好，ETool\n第二行");

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(data);

        Assert.Equal("你好，ETool\n第二行", result.Text);
        Assert.Equal("UTF-8", result.EncodingName);
        Assert.False(result.HadInvalidBytes);
        Assert.Equal(2, result.LineCount);
        Assert.Equal(data.Length, result.BytesRead);
        Assert.Equal(data.Length, result.FileSizeBytes);
        Assert.False(result.IsTruncated);
    }

    [Fact]
    public void Decode_Utf8WithBom_StripsBomAndReportsEncoding()
    {
        byte[] data = WithBom(new UTF8Encoding(true), "BOM 文本");

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(data);

        Assert.Equal("BOM 文本", result.Text);
        Assert.Contains("UTF-8（BOM）", result.EncodingName);
        Assert.False(result.HadInvalidBytes);
        Assert.Equal(-1, result.Text.IndexOf('\uFEFF', StringComparison.Ordinal));
    }

    [Fact]
    public void Decode_Utf16LeWithBom_Decodes()
    {
        byte[] data = WithBom(Encoding.Unicode, "中文 ABC\n第二行");

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(data);

        Assert.Equal("中文 ABC\n第二行", result.Text);
        Assert.Contains("UTF-16 LE（BOM）", result.EncodingName);
        Assert.False(result.HadInvalidBytes);
        Assert.Equal(2, result.LineCount);
    }

    [Fact]
    public void Decode_Utf16BeWithBom_Decodes()
    {
        byte[] data = WithBom(Encoding.BigEndianUnicode, "中文 ABC");

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(data);

        Assert.Equal("中文 ABC", result.Text);
        Assert.Contains("UTF-16 BE（BOM）", result.EncodingName);
    }

    [Fact]
    public void Decode_Utf32LeWithBom_Decodes()
    {
        byte[] data = WithBom(new UTF32Encoding(false, true), "UTF32 文本 😀");

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(data);

        Assert.Equal("UTF32 文本 😀", result.Text);
        Assert.Contains("UTF-32 LE（BOM）", result.EncodingName);
        Assert.False(result.HadInvalidBytes);
    }

    [Fact]
    public void Decode_Utf32BeWithBom_Decodes()
    {
        byte[] data = WithBom(new UTF32Encoding(true, true), "UTF32 BE");

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(data);

        Assert.Equal("UTF32 BE", result.Text);
        Assert.Contains("UTF-32 BE（BOM）", result.EncodingName);
    }

    [Fact]
    public void Decode_Empty_ReturnsEmptyUtf8Result()
    {
        FilePreviewTextResult result = FilePreviewTextLoader.Decode(ReadOnlySpan<byte>.Empty);

        Assert.Equal(string.Empty, result.Text);
        Assert.True(result.IsEmpty);
        Assert.Equal(0, result.LineCount);
        Assert.Equal(0, result.BytesRead);
        Assert.Equal("UTF-8", result.EncodingName);
        Assert.False(result.IsTruncated);
        Assert.False(result.HadInvalidBytes);
    }

    [Fact]
    public void Decode_BomOnly_IsEmptyButKeepsEncodingLabel()
    {
        FilePreviewTextResult result = FilePreviewTextLoader.Decode(new byte[] { 0xEF, 0xBB, 0xBF });

        Assert.True(result.IsEmpty);
        Assert.Contains("UTF-8（BOM）", result.EncodingName);
        Assert.False(result.HadInvalidBytes);
    }

    [Fact]
    public void Decode_InvalidUtf8Bytes_FallBackWithReplacementCharacter()
    {
        byte[] data = { (byte)'A', 0xFF, 0xFE, (byte)'B' };

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(data);

        Assert.True(result.HadInvalidBytes);
        Assert.Contains("�", result.Text);
        Assert.StartsWith("A", result.Text);
        Assert.EndsWith("B", result.Text);
        Assert.Contains("UTF-8", result.EncodingName);
        Assert.Contains("替换", result.EncodingName);
    }

    [Fact]
    public void Decode_TruncatedUtf8Sequence_IsTrimmedWithoutReplacement()
    {
        byte[] full = Encoding.UTF8.GetBytes("abc中");
        byte[] cut = full.AsSpan(0, full.Length - 1).ToArray();

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(cut, full.Length, truncatedAtRead: true);

        Assert.Equal("abc", result.Text);
        Assert.False(result.HadInvalidBytes);
        Assert.True(result.IsTruncatedByBytes);
        Assert.Equal(full.Length, result.FileSizeBytes);
    }

    [Fact]
    public void Decode_TruncatedUtf8LeadOnly_IsTrimmedWithoutReplacement()
    {
        byte[] full = Encoding.UTF8.GetBytes("abc中");
        byte[] cut = full.AsSpan(0, full.Length - 2).ToArray();

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(cut, full.Length, truncatedAtRead: true);

        Assert.Equal("abc", result.Text);
        Assert.False(result.HadInvalidBytes);
    }

    [Fact]
    public void Decode_TruncatedUtf16OddByte_IsTrimmedWithoutReplacement()
    {
        byte[] data = WithBom(Encoding.Unicode, "AB中");
        byte[] cut = data.AsSpan(0, 2 + 5).ToArray();

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(cut, data.Length, truncatedAtRead: true);

        Assert.Equal("AB", result.Text);
        Assert.False(result.HadInvalidBytes);
        Assert.Contains("UTF-16 LE（BOM）", result.EncodingName);
        Assert.True(result.IsTruncatedByBytes);
    }

    [Fact]
    public void Decode_TruncatedUtf16HighSurrogate_IsTrimmedWithoutReplacement()
    {
        byte[] body = Encoding.Unicode.GetBytes("A");
        byte[] data = new byte[2 + body.Length + 2];
        data[0] = 0xFF;
        data[1] = 0xFE;
        Buffer.BlockCopy(body, 0, data, 2, body.Length);
        data[data.Length - 2] = 0x3D;
        data[data.Length - 1] = 0xD8;

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(data, data.Length + 2, truncatedAtRead: true);

        Assert.Equal("A", result.Text);
        Assert.False(result.HadInvalidBytes);
    }

    [Fact]
    public void Decode_TruncatedUtf32PartialCodeUnit_IsTrimmed()
    {
        byte[] data = WithBom(new UTF32Encoding(false, true), "A中");
        byte[] cut = data.AsSpan(0, 4 + 6).ToArray();

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(cut, data.Length, truncatedAtRead: true);

        Assert.Equal("A", result.Text);
        Assert.False(result.HadInvalidBytes);
    }

    [Fact]
    public void Decode_LineLimit_TruncatesToMaxLines()
    {
        string text = string.Concat(Enumerable.Repeat("line\n", FilePreviewTextLoader.MaxLines + 5));
        byte[] data = Encoding.UTF8.GetBytes(text);

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(data);

        Assert.True(result.IsTruncatedByLines);
        Assert.False(result.IsTruncatedByBytes);
        Assert.Equal(FilePreviewTextLoader.MaxLines, result.LineCount);
        Assert.Equal("line\n".Length * FilePreviewTextLoader.MaxLines, result.Text.Length);
        Assert.True(result.IsTruncated);
    }

    [Fact]
    public void Decode_ExactlyMaxLines_IsNotTruncated()
    {
        string text = string.Concat(Enumerable.Repeat("line\n", FilePreviewTextLoader.MaxLines));

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(Encoding.UTF8.GetBytes(text));

        Assert.False(result.IsTruncatedByLines);
        Assert.Equal(FilePreviewTextLoader.MaxLines, result.LineCount);
    }

    [Fact]
    public void Decode_LineLimitWithoutTrailingNewline_KeepsFirstMaxLines()
    {
        string[] allLines = Enumerable.Range(0, FilePreviewTextLoader.MaxLines + 1).Select(i => "L" + i).ToArray();
        string text = string.Join("\n", allLines);

        FilePreviewTextResult result = FilePreviewTextLoader.Decode(Encoding.UTF8.GetBytes(text));

        Assert.True(result.IsTruncatedByLines);
        Assert.Equal(FilePreviewTextLoader.MaxLines, result.LineCount);
        Assert.Equal(string.Join("\n", allLines.Take(FilePreviewTextLoader.MaxLines)) + "\n", result.Text);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("a", 1)]
    [InlineData("a\n", 1)]
    [InlineData("a\nb", 2)]
    [InlineData("\n", 1)]
    [InlineData("\n\n", 2)]
    [InlineData("a\r\nb\r\n", 2)]
    public void CountLines_CountsNewlinesAndFinalLine(string text, int expected)
    {
        Assert.Equal(expected, FilePreviewTextLoader.CountLines(text));
    }

    [Fact]
    public async Task LoadAsync_ReadsUtf8File()
    {
        byte[] data = Encoding.UTF8.GetBytes("第一行\n第二行\n");
        string path = WriteFile("sample.txt", data);

        FilePreviewTextResult result = await FilePreviewTextLoader.LoadAsync(path);

        Assert.Equal("第一行\n第二行\n", result.Text);
        Assert.Equal("UTF-8", result.EncodingName);
        Assert.Equal(data.Length, result.BytesRead);
        Assert.Equal(data.Length, result.FileSizeBytes);
        Assert.Equal(2, result.LineCount);
        Assert.False(result.IsTruncated);
    }

    [Fact]
    public async Task LoadAsync_ReadsUtf8BomFile()
    {
        string path = WriteFile("bom.txt", WithBom(new UTF8Encoding(true), "BOM"));

        FilePreviewTextResult result = await FilePreviewTextLoader.LoadAsync(path);

        Assert.Equal("BOM", result.Text);
        Assert.Contains("UTF-8（BOM）", result.EncodingName);
    }

    [Fact]
    public async Task LoadAsync_EmptyFile_ReturnsEmptyResult()
    {
        string path = WriteFile("empty.txt", Array.Empty<byte>());

        FilePreviewTextResult result = await FilePreviewTextLoader.LoadAsync(path);

        Assert.True(result.IsEmpty);
        Assert.Equal(0, result.BytesRead);
        Assert.Equal(0, result.FileSizeBytes);
        Assert.Equal(0, result.LineCount);
        Assert.False(result.IsTruncated);
    }

    [Fact]
    public async Task LoadAsync_FileOverByteLimit_ReadsOnlyFirstMaxBytes()
    {
        byte[] data = new byte[FilePreviewTextLoader.MaxBytes + 100];
        Array.Fill(data, (byte)'a');
        string path = WriteFile("big.txt", data);

        FilePreviewTextResult result = await FilePreviewTextLoader.LoadAsync(path);

        Assert.True(result.IsTruncatedByBytes);
        Assert.Equal(FilePreviewTextLoader.MaxBytes, result.BytesRead);
        Assert.Equal(FilePreviewTextLoader.MaxBytes, result.Text.Length);
        Assert.Equal(data.Length, result.FileSizeBytes);
        Assert.False(result.HadInvalidBytes);
        Assert.True(result.IsTruncated);
    }

    [Fact]
    public async Task LoadAsync_CutsMultibyteCharacterAtLimit_WithoutReplacement()
    {
        byte[] prefix = new byte[FilePreviewTextLoader.MaxBytes - 1];
        Array.Fill(prefix, (byte)'a');
        byte[] suffix = Encoding.UTF8.GetBytes("中");
        byte[] data = prefix.Concat(suffix).ToArray();
        string path = WriteFile("cut.txt", data);

        FilePreviewTextResult result = await FilePreviewTextLoader.LoadAsync(path);

        Assert.True(result.IsTruncatedByBytes);
        Assert.False(result.HadInvalidBytes);
        Assert.Equal(FilePreviewTextLoader.MaxBytes - 1, result.Text.Length);
        Assert.Equal(FilePreviewTextLoader.MaxBytes, result.BytesRead);
        Assert.Equal(data.Length, result.FileSizeBytes);
    }

    [Fact]
    public async Task LoadAsync_InvalidUtf8File_FallsBackWithReplacement()
    {
        string path = WriteFile("invalid.txt", new byte[] { (byte)'A', 0xFF, 0xFE, (byte)'B' });

        FilePreviewTextResult result = await FilePreviewTextLoader.LoadAsync(path);

        Assert.True(result.HadInvalidBytes);
        Assert.Contains("�", result.Text);
    }

    [Fact]
    public async Task LoadAsync_HonorsCanceledToken()
    {
        string path = WriteFile("cancel.txt", Encoding.UTF8.GetBytes("text"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FilePreviewTextLoader.LoadAsync(path, new CancellationToken(true)));
    }

    [Fact]
    public async Task LoadAsync_MissingFile_ThrowsFileNotFoundException()
    {
        string path = Path.Combine(_directory, "missing.txt");

        await Assert.ThrowsAsync<FileNotFoundException>(() => FilePreviewTextLoader.LoadAsync(path));
    }
}

public class FilePreviewPdfRulesTests
{
    [Fact]
    public void ValidateFileSize_AcceptsUpToLimit_RejectsOverLimitAndEmpty()
    {
        Assert.Null(FilePreviewPdfRules.ValidateFileSize(FilePreviewPdfRules.MaxFileBytes));
        Assert.Null(FilePreviewPdfRules.ValidateFileSize(1024));
        Assert.Contains("100 MB", FilePreviewPdfRules.ValidateFileSize(FilePreviewPdfRules.MaxFileBytes + 1));
        Assert.Contains("为空", FilePreviewPdfRules.ValidateFileSize(0));
        Assert.NotNull(FilePreviewPdfRules.ValidateFileSize(-1));
    }

    [Fact]
    public void ValidatePageCount_AcceptsUpToLimit_RejectsOverLimitAndZero()
    {
        Assert.Null(FilePreviewPdfRules.ValidatePageCount(1));
        Assert.Null(FilePreviewPdfRules.ValidatePageCount(FilePreviewPdfRules.MaxPages));
        string? over = FilePreviewPdfRules.ValidatePageCount(FilePreviewPdfRules.MaxPages + 1);
        Assert.NotNull(over);
        Assert.Contains((FilePreviewPdfRules.MaxPages + 1).ToString(), over);
        Assert.Contains(FilePreviewPdfRules.MaxPages.ToString(), over);
        Assert.NotNull(FilePreviewPdfRules.ValidatePageCount(0));
        Assert.NotNull(FilePreviewPdfRules.ValidatePageCount(-3));
    }

    [Fact]
    public void Validate_ChecksSizeThenPageCount()
    {
        Assert.Null(FilePreviewPdfRules.Validate(1024, 3));
        Assert.Contains("100 MB", FilePreviewPdfRules.Validate(FilePreviewPdfRules.MaxFileBytes + 1, 3));
        Assert.NotNull(FilePreviewPdfRules.Validate(1024, FilePreviewPdfRules.MaxPages + 1));
    }

    [Fact]
    public void Constants_MatchDocumentedLimits()
    {
        Assert.Equal(100L * 1024 * 1024, FilePreviewPdfRules.MaxFileBytes);
        Assert.Equal(100, FilePreviewPdfRules.MaxPages);
        Assert.Equal(1600, FilePreviewPdfRules.MaxRenderWidth);
        Assert.Equal(960, FilePreviewPdfRules.DefaultRenderWidth);
    }

    [Theory]
    [InlineData(612, 918)]
    [InlineData(100, 150)]
    [InlineData(1000, 1500)]
    [InlineData(1067, 1600)]
    [InlineData(5000, 1600)]
    [InlineData(0.1, 1)]
    public void ComputeRenderWidth_ScalesAndCaps(double pageWidthDip, int expected)
    {
        Assert.Equal(expected, FilePreviewPdfRules.ComputeRenderWidth(pageWidthDip));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ComputeRenderWidth_InvalidWidth_FallsBackToDefault(double pageWidthDip)
    {
        Assert.Equal(FilePreviewPdfRules.DefaultRenderWidth, FilePreviewPdfRules.ComputeRenderWidth(pageWidthDip));
    }

    [Fact]
    public void DescribeLoadFailure_WrongPasswordHResult_IsEncryptedMessage()
    {
        int wrongPassword = unchecked((int)0x8007052B);

        Assert.Equal(FilePreviewPdfRules.PasswordProtectedMessage, FilePreviewPdfRules.DescribeLoadFailure(wrongPassword, null));
        Assert.Contains("加密", FilePreviewPdfRules.PasswordProtectedMessage);
    }

    [Fact]
    public void DescribeLoadFailure_PasswordInMessage_IsEncryptedMessage()
    {
        Assert.Equal(FilePreviewPdfRules.PasswordProtectedMessage, FilePreviewPdfRules.DescribeLoadFailure(0, "The password is invalid"));
        Assert.Equal(FilePreviewPdfRules.PasswordProtectedMessage, FilePreviewPdfRules.DescribeLoadFailure(0, "PASSWORD required"));
    }

    [Fact]
    public void DescribeLoadFailure_UnsupportedEncryptionHResult_IsEncryptedMessage()
    {
        // Windows.Data.Pdf 对 AES-256 等加密方式抛 0x80048040（实测），应提示为加密而不是损坏。
        Assert.Equal(FilePreviewPdfRules.PasswordProtectedMessage, FilePreviewPdfRules.DescribeLoadFailure(unchecked((int)0x80048040), "0x80048040"));
    }

    [Fact]
    public void DescribeLoadFailure_OtherFailure_IsInvalidPdfMessage()
    {
        Assert.Equal(FilePreviewPdfRules.InvalidPdfMessage, FilePreviewPdfRules.DescribeLoadFailure(unchecked((int)0x80004005), "E_FAIL"));
        Assert.Equal(FilePreviewPdfRules.InvalidPdfMessage, FilePreviewPdfRules.DescribeLoadFailure(unchecked((int)0x80048018), "0x80048018"));
        Assert.Equal(FilePreviewPdfRules.InvalidPdfMessage, FilePreviewPdfRules.DescribeLoadFailure(0, null));
        Assert.Contains("损坏", FilePreviewPdfRules.InvalidPdfMessage);
    }
}
