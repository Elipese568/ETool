using EliTool.Core.Imaging;

namespace EliTool.Tests;

public class ImageViewerLogicTests
{
    private static List<string> SortedNames(params string[] names)
    {
        List<string> paths = names.Select(name => Path.Combine(@"C:\images", name)).ToList();
        return ImageViewerLogic.FilterAndSortImagePaths(paths).Select(Path.GetFileName).Select(name => name!).ToList();
    }

    // ---------- 自然排序 ----------

    [Fact]
    public void NaturalSort_OrdersNumericRunsByValue()
    {
        Assert.Equal(
            new[] { "img1.png", "img2.png", "img10.png", "img100.png" },
            SortedNames("img10.png", "img2.png", "img100.png", "img1.png"));
    }

    [Fact]
    public void NaturalSort_HandlesEmbeddedNumbersAndSeparators()
    {
        Assert.Equal(
            new[] { "shot2024-2-1.jpg", "shot2024-10-9.jpg", "shot2024-10-10.jpg" },
            SortedNames("shot2024-10-10.jpg", "shot2024-2-1.jpg", "shot2024-10-9.jpg"));
    }

    [Fact]
    public void NaturalSort_HandlesMultipleNumberRuns()
    {
        Assert.Equal(
            new[] { "a2b1.png", "a2b9.png", "a2b10.png", "a10b1.png" },
            SortedNames("a2b10.png", "a2b9.png", "a10b1.png", "a2b1.png"));
    }

    [Fact]
    public void NaturalSort_IgnoresCaseForPrimaryOrder()
    {
        Assert.Equal(new[] { "A.png", "b.png", "C.png" }, SortedNames("b.png", "C.png", "A.png"));
        Assert.Equal(new[] { "IMG2.png", "img10.png" }, SortedNames("img10.png", "IMG2.png"));
    }

    [Fact]
    public void NaturalSort_CaseOnlyDifferenceHasDeterministicOrdinalOrder()
    {
        NaturalStringComparer comparer = NaturalStringComparer.Instance;
        Assert.NotEqual(0, comparer.Compare("Apple", "apple"));
        Assert.Equal(Math.Sign(string.CompareOrdinal("Apple", "apple")), Math.Sign(comparer.Compare("Apple", "apple")));
        Assert.Equal(new[] { "APPLE.png", "Apple.png", "apple.png" }, SortedNames("apple.png", "Apple.png", "APPLE.png"));
    }

    [Fact]
    public void NaturalSort_ShorterPrefixComesFirst()
    {
        Assert.Equal(new[] { "cat.png", "cat1.png", "cat2.png", "cat10.png" }, SortedNames("cat10.png", "cat2.png", "cat.png", "cat1.png"));
    }

    [Fact]
    public void NaturalSort_EqualNumericValuesStillCompareDeterministically()
    {
        NaturalStringComparer comparer = NaturalStringComparer.Instance;
        Assert.Equal(0, comparer.Compare("a1", "a1"));
        int forward = comparer.Compare("a2", "a02");
        int backward = comparer.Compare("a02", "a2");
        Assert.NotEqual(0, forward);
        Assert.Equal(-Math.Sign(forward), Math.Sign(backward));
        Assert.Equal(new[] { "a002.png", "a02.png", "a2.png" }, SortedNames("a2.png", "a02.png", "a002.png"));
    }

    [Fact]
    public void NaturalSort_VeryLongDigitRunsDoNotOverflow()
    {
        string thirtyNines = new('9', 30);
        string oneAndThirtyZeros = "1" + new string('0', 30);
        string fortyNines = new('9', 40);
        string oneAndThirtyNineZeros = "1" + new string('0', 39);
        Assert.True(NaturalStringComparer.Instance.Compare("f" + thirtyNines, "f" + oneAndThirtyZeros) < 0);
        Assert.True(NaturalStringComparer.Instance.Compare("f" + fortyNines, "f" + oneAndThirtyNineZeros) > 0);
        Assert.True(NaturalStringComparer.Instance.Compare("f" + thirtyNines, "f" + fortyNines) < 0);
    }

    [Fact]
    public void NaturalSort_HandlesNullAndEmptyInputs()
    {
        NaturalStringComparer comparer = NaturalStringComparer.Instance;
        Assert.True(comparer.Compare(null!, "a") < 0);
        Assert.True(comparer.Compare("a", null!) > 0);
        Assert.Equal(0, comparer.Compare(null!, null!));
        Assert.True(comparer.Compare("", "a") < 0);
        Assert.Equal(0, comparer.Compare("", ""));
    }

    [Fact]
    public void NaturalSort_IsAntisymmetricForSampleSet()
    {
        NaturalStringComparer comparer = NaturalStringComparer.Instance;
        string[] samples = { "a", "A2", "a10", "a02", "b1", "b001", "img2", "img10", "", "图2", "图10" };
        foreach (string left in samples)
        {
            Assert.Equal(0, comparer.Compare(left, left));
            foreach (string right in samples)
            {
                int forward = comparer.Compare(left, right);
                int backward = comparer.Compare(right, left);
                Assert.Equal(-Math.Sign(forward), Math.Sign(backward));
            }
        }
    }

    [Fact]
    public void NaturalSort_WorksForNonAsciiPrefixWithNumbers()
    {
        Assert.Equal(new[] { "图片1.png", "图片2.png", "图片10.png" }, SortedNames("图片10.png", "图片2.png", "图片1.png"));
    }

    // ---------- 扩展名候选与目录列表纯逻辑 ----------

    [Theory]
    [InlineData("a.png")]
    [InlineData("a.PNG")]
    [InlineData("a.jpg")]
    [InlineData("a.JpEg")]
    [InlineData("a.jfif")]
    [InlineData("a.bmp")]
    [InlineData("a.dib")]
    [InlineData("a.gif")]
    [InlineData("a.tif")]
    [InlineData("a.tiff")]
    [InlineData("a.webp")]
    [InlineData("a.heic")]
    [InlineData("a.HEIF")]
    [InlineData("a.avif")]
    [InlineData("a.ico")]
    [InlineData("a.jxr")]
    [InlineData("a.wdp")]
    [InlineData("a.hdp")]
    [InlineData("a.dng")]
    [InlineData("a.cr2")]
    [InlineData("a.nef")]
    [InlineData("a.arw")]
    public void IsSupportedImagePath_AcceptsCandidateExtensions(string path)
    {
        Assert.True(ImageViewerLogic.IsSupportedImagePath(path));
    }

    [Theory]
    [InlineData("a.svg")]
    [InlineData("a.SVG")]
    [InlineData("a.qoi")]
    [InlineData("a.pnm")]
    [InlineData("a.tga")]
    [InlineData("a.psd")]
    [InlineData("a.txt")]
    [InlineData("a.pdf")]
    [InlineData("a.apng")]
    [InlineData("noextension")]
    [InlineData("")]
    [InlineData("   ")]
    public void IsSupportedImagePath_RejectsUnsupportedOrMissingExtension(string path)
    {
        Assert.False(ImageViewerLogic.IsSupportedImagePath(path));
    }

    [Fact]
    public void IsSupportedImagePath_RejectsNull()
    {
        Assert.False(ImageViewerLogic.IsSupportedImagePath(null!));
    }

    [Fact]
    public void SupportedExtensions_AreLowercaseDottedAndUnique()
    {
        IReadOnlyList<string> extensions = ImageViewerLogic.SupportedExtensions;
        Assert.NotEmpty(extensions);
        Assert.Equal(extensions.Count, extensions.Distinct(StringComparer.Ordinal).Count());
        Assert.All(extensions, extension =>
        {
            Assert.StartsWith(".", extension);
            Assert.Equal(extension.ToLowerInvariant(), extension);
        });
        Assert.Contains(".png", extensions);
        Assert.Contains(".webp", extensions);
        Assert.Contains(".heic", extensions);
        Assert.DoesNotContain(".svg", extensions);
        Assert.DoesNotContain(".qoi", extensions);
        Assert.DoesNotContain(".pnm", extensions);
        Assert.DoesNotContain(".tga", extensions);
    }

    [Fact]
    public void FilterAndSortImagePaths_FiltersUnsupportedAndSortsNaturally()
    {
        string[] input =
        {
            @"C:\pics\b10.png", @"C:\pics\a.jpg", @"C:\pics\notes.txt",
            @"C:\pics\b2.png", @"C:\pics\scan.SVG", @"C:\pics\c.webp",
            @"C:\pics\b02.png"
        };
        List<string> result = ImageViewerLogic.FilterAndSortImagePaths(input);
        Assert.Equal(
            new[] { @"C:\pics\a.jpg", @"C:\pics\b02.png", @"C:\pics\b2.png", @"C:\pics\b10.png", @"C:\pics\c.webp" },
            result);
    }

    [Fact]
    public void FilterAndSortImagePaths_EmptyOrNullReturnsEmpty()
    {
        Assert.Empty(ImageViewerLogic.FilterAndSortImagePaths(Array.Empty<string>()));
        Assert.Empty(ImageViewerLogic.FilterAndSortImagePaths(null!));
        Assert.Empty(ImageViewerLogic.FilterAndSortImagePaths(new[] { "a.txt", "b.svg", "" }));
    }

    [Fact]
    public void FilterAndSortImagePaths_SortsByFileNameIgnoringDirectoryPrefix()
    {
        string[] input = { @"C:\x\z10.png", @"C:\x\z2.png", @"C:\x\z1.png" };
        Assert.Equal(new[] { @"C:\x\z1.png", @"C:\x\z2.png", @"C:\x\z10.png" }, ImageViewerLogic.FilterAndSortImagePaths(input));
    }

    [Fact]
    public void FilterAndSortImagePaths_DoesNotTouchTheFileSystem()
    {
        string[] input = { @"Z:\definitely-missing\b2.png", @"Z:\definitely-missing\b10.png", @"Z:\definitely-missing\a.png" };
        Assert.Equal(new[] { @"Z:\definitely-missing\a.png", @"Z:\definitely-missing\b2.png", @"Z:\definitely-missing\b10.png" },
            ImageViewerLogic.FilterAndSortImagePaths(input));
    }

    // ---------- 环绕导航 ----------

    [Fact]
    public void Navigation_NextAndPreviousWrapAround()
    {
        Assert.Equal(1, ImageViewerLogic.NextIndex(0, 3));
        Assert.Equal(2, ImageViewerLogic.NextIndex(1, 3));
        Assert.Equal(0, ImageViewerLogic.NextIndex(2, 3));
        Assert.Equal(2, ImageViewerLogic.PreviousIndex(0, 3));
        Assert.Equal(0, ImageViewerLogic.PreviousIndex(1, 3));
        Assert.Equal(1, ImageViewerLogic.PreviousIndex(2, 3));
    }

    [Fact]
    public void Navigation_SingleImageStaysOnItself()
    {
        Assert.Equal(0, ImageViewerLogic.NextIndex(0, 1));
        Assert.Equal(0, ImageViewerLogic.PreviousIndex(0, 1));
    }

    [Fact]
    public void Navigation_EmptyOrInvalidIndexReturnsMinusOne()
    {
        Assert.Equal(-1, ImageViewerLogic.NextIndex(0, 0));
        Assert.Equal(-1, ImageViewerLogic.PreviousIndex(0, 0));
        Assert.Equal(-1, ImageViewerLogic.NextIndex(0, -2));
        Assert.Equal(-1, ImageViewerLogic.NextIndex(-1, 3));
        Assert.Equal(-1, ImageViewerLogic.NextIndex(3, 3));
        Assert.Equal(-1, ImageViewerLogic.PreviousIndex(-1, 3));
        Assert.Equal(-1, ImageViewerLogic.PreviousIndex(3, 3));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(37)]
    public void Navigation_NextThenPreviousReturnsToStartForEveryIndex(int count)
    {
        for (int index = 0; index < count; index++)
        {
            int next = ImageViewerLogic.NextIndex(index, count);
            Assert.InRange(next, 0, count - 1);
            Assert.Equal(index, ImageViewerLogic.PreviousIndex(next, count));
            int previous = ImageViewerLogic.PreviousIndex(index, count);
            Assert.Equal(index, ImageViewerLogic.NextIndex(previous, count));
        }
    }

    // ---------- 缩放与适配 ----------

    [Fact]
    public void ClampZoom_Enforces25To800Percent()
    {
        Assert.Equal(ImageViewerLogic.MinZoom, ImageViewerLogic.ClampZoom(0.1));
        Assert.Equal(ImageViewerLogic.MinZoom, ImageViewerLogic.ClampZoom(0.25));
        Assert.Equal(1.0, ImageViewerLogic.ClampZoom(1.0));
        Assert.Equal(ImageViewerLogic.MaxZoom, ImageViewerLogic.ClampZoom(8.0));
        Assert.Equal(ImageViewerLogic.MaxZoom, ImageViewerLogic.ClampZoom(9.5));
        Assert.Equal(ImageViewerLogic.MinZoom, ImageViewerLogic.ClampZoom(0.0));
        Assert.Equal(ImageViewerLogic.MinZoom, ImageViewerLogic.ClampZoom(-3.0));
        Assert.Equal(1.0, ImageViewerLogic.ClampZoom(double.NaN));
        Assert.Equal(ImageViewerLogic.MaxZoom, ImageViewerLogic.ClampZoom(double.PositiveInfinity));
        Assert.Equal(ImageViewerLogic.MinZoom, ImageViewerLogic.ClampZoom(double.NegativeInfinity));
    }

    [Fact]
    public void ZoomSteps_MoveByStepFactorAndClampAtTheEnds()
    {
        Assert.Equal(1.25, ImageViewerLogic.ZoomIn(1.0));
        Assert.Equal(1.0, ImageViewerLogic.ZoomIn(0.8), 10);
        Assert.Equal(8.0, ImageViewerLogic.ZoomIn(7.9));
        Assert.Equal(8.0, ImageViewerLogic.ZoomIn(8.0));
        Assert.Equal(0.8, ImageViewerLogic.ZoomOut(1.0), 10);
        Assert.Equal(0.25, ImageViewerLogic.ZoomOut(0.25));
        Assert.Equal(0.25, ImageViewerLogic.ZoomOut(0.3));
        Assert.Equal(0.3125, ImageViewerLogic.ZoomIn(0.25), 10);
    }

    [Fact]
    public void ZoomSteps_RepeatedClicksNeverEscapeRange()
    {
        double zoomIn = 0.25;
        double zoomOut = 8.0;
        for (int index = 0; index < 200; index++)
        {
            zoomIn = ImageViewerLogic.ZoomIn(zoomIn);
            zoomOut = ImageViewerLogic.ZoomOut(zoomOut);
            Assert.InRange(zoomIn, ImageViewerLogic.MinZoom, ImageViewerLogic.MaxZoom);
            Assert.InRange(zoomOut, ImageViewerLogic.MinZoom, ImageViewerLogic.MaxZoom);
        }

        Assert.Equal(ImageViewerLogic.MaxZoom, zoomIn);
        Assert.Equal(ImageViewerLogic.MinZoom, zoomOut);
    }

    [Fact]
    public void FormatZoomPercent_RoundsAndClamps()
    {
        Assert.Equal("100%", ImageViewerLogic.FormatZoomPercent(1.0));
        Assert.Equal("25%", ImageViewerLogic.FormatZoomPercent(0.25));
        Assert.Equal("800%", ImageViewerLogic.FormatZoomPercent(8.0));
        Assert.Equal("33%", ImageViewerLogic.FormatZoomPercent(1.0 / 3.0));
        Assert.Equal("80%", ImageViewerLogic.FormatZoomPercent(0.8));
        Assert.Equal("800%", ImageViewerLogic.FormatZoomPercent(12.0));
        Assert.Equal("25%", ImageViewerLogic.FormatZoomPercent(0.01));
        Assert.Equal("100%", ImageViewerLogic.FormatZoomPercent(double.NaN));
    }

    [Fact]
    public void ComputeFitZoom_UsesSmallerAxisRatioAndClamps()
    {
        Assert.Equal(1.0, ImageViewerLogic.ComputeFitZoom(800, 600, 800, 600), 10);
        Assert.Equal(0.5, ImageViewerLogic.ComputeFitZoom(1600, 1200, 800, 600), 10);
        Assert.Equal(0.25, ImageViewerLogic.ComputeFitZoom(4000, 3000, 800, 600), 10);
        Assert.Equal(0.6, ImageViewerLogic.ComputeFitZoom(100, 1000, 800, 600), 10);
        Assert.Equal(4.0, ImageViewerLogic.ComputeFitZoom(200, 100, 800, 600), 10);
        Assert.Equal(1.2, ImageViewerLogic.ComputeFitZoom(50, 50, 80, 60), 10);
    }

    [Fact]
    public void ComputeFitZoom_InvalidDimensionsFallBackTo100Percent()
    {
        Assert.Equal(1.0, ImageViewerLogic.ComputeFitZoom(0, 600, 800, 600));
        Assert.Equal(1.0, ImageViewerLogic.ComputeFitZoom(800, 0, 800, 600));
        Assert.Equal(1.0, ImageViewerLogic.ComputeFitZoom(800, 600, 0, 600));
        Assert.Equal(1.0, ImageViewerLogic.ComputeFitZoom(800, 600, 800, -1));
        Assert.Equal(1.0, ImageViewerLogic.ComputeFitZoom(double.NaN, 600, 800, 600));
        Assert.Equal(1.0, ImageViewerLogic.ComputeFitZoom(800, 600, double.PositiveInfinity, 600));
    }

    [Fact]
    public void ComputeFitZoom_AlwaysStaysInClampRange()
    {
        for (int width = 1; width <= 20000; width *= 3)
        {
            for (int height = 1; height <= 20000; height *= 3)
            {
                double fit = ImageViewerLogic.ComputeFitZoom(width, height, 937, 521);
                Assert.InRange(fit, ImageViewerLogic.MinZoom, ImageViewerLogic.MaxZoom);
            }
        }
    }

    // ---------- 解码计划：大小/像素上限与降采样 ----------

    [Fact]
    public void PlanDecode_NormalImageIsAllowedWithoutDownsampling()
    {
        ImageDecodePlan plan = ImageViewerLogic.PlanDecode(1234, 1920, 1080);
        Assert.True(plan.IsAllowed);
        Assert.Equal(1920, plan.ScaledWidth);
        Assert.Equal(1080, plan.ScaledHeight);
        Assert.False(plan.IsDownsampled);
        Assert.Null(plan.ErrorMessage);
    }

    [Fact]
    public void PlanDecode_FileAtSizeLimitIsAcceptedAndOverIsRejected()
    {
        ImageDecodePlan atLimit = ImageViewerLogic.PlanDecode(ImageViewerLogic.MaxFileBytes, 100, 100);
        Assert.True(atLimit.IsAllowed);
        ImageDecodePlan overLimit = ImageViewerLogic.PlanDecode(ImageViewerLogic.MaxFileBytes + 1, 100, 100);
        Assert.False(overLimit.IsAllowed);
        Assert.False(string.IsNullOrWhiteSpace(overLimit.ErrorMessage));
        Assert.Contains("128 MB", overLimit.ErrorMessage);
        Assert.Equal(0, overLimit.ScaledWidth);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void PlanDecode_EmptyOrNegativeLengthIsRejected(long bytes)
    {
        ImageDecodePlan plan = ImageViewerLogic.PlanDecode(bytes, 100, 100);
        Assert.False(plan.IsAllowed);
        Assert.False(string.IsNullOrWhiteSpace(plan.ErrorMessage));
    }

    [Fact]
    public void PlanDecode_ZeroOrInvalidDimensionsAreRejected()
    {
        Assert.False(ImageViewerLogic.PlanDecode(100, 0, 100).IsAllowed);
        Assert.False(ImageViewerLogic.PlanDecode(100, 100, 0).IsAllowed);
        Assert.False(ImageViewerLogic.PlanDecode(100, 0, 0).IsAllowed);
    }

    [Theory]
    [InlineData(16385u, 10u)]
    [InlineData(10u, 16385u)]
    [InlineData(20000u, 1u)]
    public void PlanDecode_SourceEdgeOverLimitIsRejected(uint width, uint height)
    {
        ImageDecodePlan plan = ImageViewerLogic.PlanDecode(1024, width, height);
        Assert.False(plan.IsAllowed);
        Assert.Contains("16384", plan.ErrorMessage);
    }

    [Fact]
    public void PlanDecode_SourcePixelTotalOverLimitIsRejectedEvenIfEdgesFit()
    {
        ImageDecodePlan plan = ImageViewerLogic.PlanDecode(1024, 10000, 6000);
        Assert.False(plan.IsAllowed);
        Assert.Contains("50 MP", plan.ErrorMessage);
        ImageDecodePlan boundary = ImageViewerLogic.PlanDecode(1024, 10000, 5000);
        Assert.True(boundary.IsAllowed);
        Assert.True(boundary.IsDownsampled);
    }

    [Fact]
    public void PlanDecode_DownsamplesLargeImageWithinDisplayLimits()
    {
        ImageDecodePlan plan = ImageViewerLogic.PlanDecode(5_000_000, 8000, 6000);
        Assert.True(plan.IsAllowed);
        Assert.True(plan.IsDownsampled);
        Assert.InRange(plan.ScaledWidth, 1, ImageViewerLogic.MaxDecodedEdge);
        Assert.InRange(plan.ScaledHeight, 1, ImageViewerLogic.MaxDecodedEdge);
        Assert.True((long)plan.ScaledWidth * plan.ScaledHeight <= ImageViewerLogic.MaxDecodedPixels);
        Assert.InRange(Math.Abs((double)plan.ScaledWidth / plan.ScaledHeight - 8000.0 / 6000.0), 0, 0.01);
        Assert.Null(plan.ErrorMessage);
    }

    [Theory]
    [InlineData(16384u, 100u, 8192, 50)]
    [InlineData(100u, 16384u, 50, 8192)]
    [InlineData(16384u, 1u, 8192, 1)]
    public void PlanDecode_DownsamplesByEdgeLimit(uint width, uint height, int expectedWidth, int expectedHeight)
    {
        ImageDecodePlan plan = ImageViewerLogic.PlanDecode(1024, width, height);
        Assert.True(plan.IsAllowed);
        Assert.True(plan.IsDownsampled);
        Assert.Equal(expectedWidth, plan.ScaledWidth);
        Assert.Equal(expectedHeight, plan.ScaledHeight);
    }

    [Fact]
    public void PlanDecode_ExactlyAtDisplayLimitsIsNotDownsampled()
    {
        ImageDecodePlan square = ImageViewerLogic.PlanDecode(1024, 4000, 4000);
        Assert.True(square.IsAllowed);
        Assert.False(square.IsDownsampled);
        Assert.Equal(4000, square.ScaledWidth);
        Assert.Equal(4000, square.ScaledHeight);

        ImageDecodePlan edge = ImageViewerLogic.PlanDecode(1024, 8192, 1953);
        Assert.True(edge.IsAllowed);
        Assert.False(edge.IsDownsampled);
        Assert.Equal(8192, edge.ScaledWidth);
        Assert.Equal(1953, edge.ScaledHeight);
    }

    [Fact]
    public void PlanDecode_JustOverPixelLimitIsDownsampled()
    {
        ImageDecodePlan plan = ImageViewerLogic.PlanDecode(1024, 4096, 4097);
        Assert.True(plan.IsAllowed);
        Assert.True(plan.IsDownsampled);
        Assert.True((long)plan.ScaledWidth * plan.ScaledHeight <= ImageViewerLogic.MaxDecodedPixels);
        Assert.True(plan.ScaledWidth < 4096 || plan.ScaledHeight < 4097);
    }

    [Theory]
    [InlineData(16384u, 3049u)]
    [InlineData(3049u, 16384u)]
    [InlineData(7000u, 5000u)]
    [InlineData(1u, 16384u)]
    [InlineData(16384u, 16384u - 1u)]
    public void PlanDecode_AnyAllowedPlanStaysWithinDisplayLimits(uint width, uint height)
    {
        ImageDecodePlan plan = ImageViewerLogic.PlanDecode(1024, width, height);
        if (!plan.IsAllowed)
        {
            Assert.False(string.IsNullOrWhiteSpace(plan.ErrorMessage));
            return;
        }

        Assert.InRange(plan.ScaledWidth, 1, ImageViewerLogic.MaxDecodedEdge);
        Assert.InRange(plan.ScaledHeight, 1, ImageViewerLogic.MaxDecodedEdge);
        Assert.InRange((long)plan.ScaledWidth * plan.ScaledHeight, 1, ImageViewerLogic.MaxDecodedPixels);
        Assert.False(plan.IsDownsampled && (plan.ScaledWidth == (int)width && plan.ScaledHeight == (int)height));
        if (!plan.IsDownsampled)
        {
            Assert.Equal((int)width, plan.ScaledWidth);
            Assert.Equal((int)height, plan.ScaledHeight);
        }
    }

    [Fact]
    public void PlanDecode_ZeroAreaAfterScalingStillProducesAtLeastOnePixelPerSide()
    {
        ImageDecodePlan plan = ImageViewerLogic.PlanDecode(1024, 16384, 1);
        Assert.True(plan.IsAllowed);
        Assert.Equal(8192, plan.ScaledWidth);
        Assert.Equal(1, plan.ScaledHeight);
    }

    // ---------- 格式化 ----------

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1, "1 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1024L * 1024, "1 MB")]
    [InlineData(1024L * 1024 + 512 * 1024, "1.5 MB")]
    [InlineData(134217728L, "128 MB")]
    [InlineData(5L * 1024 * 1024 * 1024, "5 GB")]
    [InlineData(1024L * 1024 * 1024 * 1024, "1 TB")]
    public void FormatFileSize_UsesBinaryUnits(long bytes, string expected)
    {
        Assert.Equal(expected, ImageViewerLogic.FormatFileSize(bytes));
    }

    [Fact]
    public void FormatFileSize_NegativeIsPlaceholder()
    {
        Assert.Equal("—", ImageViewerLogic.FormatFileSize(-1));
    }
}
