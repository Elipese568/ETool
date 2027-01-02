using EliTool.Core.Imaging;

namespace EliTool.Tests;

/// <summary>
/// T15 拼图工作台布局引擎的纯逻辑测试：默认值、各布局在 1/2/4/9 张图片下的几何、
/// gap / padding / 圆角参数、90° 旋转、画布上限与缩放、非法输入拒绝。
/// </summary>
public class CollageLayoutTests
{
    private static CollageOptions Options(
        CollageLayoutMode layout,
        int gap = 12,
        int padding = 20,
        int radius = 12,
        CollageBackgroundKind background = CollageBackgroundKind.White,
        bool shadow = false) =>
        new()
        {
            Layout = layout,
            Gap = gap,
            Padding = padding,
            CornerRadius = radius,
            Background = background,
            DropShadow = shadow
        };

    private static CollageImageSpec[] Same(int count, int width, int height, int rotation = 0) =>
        Enumerable.Range(0, count).Select(_ => new CollageImageSpec(width, height, rotation)).ToArray();

    /// <summary>混合宽高比与旋转的图片，用来覆盖网格 contain 与 90° 旋转的边界。</summary>
    private static CollageImageSpec[] Mixed(int count)
    {
        (int Width, int Height, int Rotation)[] pool =
        {
            (400, 300, 0), (300, 400, 0), (500, 500, 0), (640, 360, 90),
            (200, 500, 270), (1024, 768, 180), (333, 777, 0), (800, 450, 90),
            (450, 800, 0)
        };
        return pool.Take(count).Select(item => new CollageImageSpec(item.Width, item.Height, item.Rotation)).ToArray();
    }

    private static CollageLayoutResult Layout(CollageImageSpec[] images, CollageOptions options)
    {
        Assert.True(
            CollageLayoutEngine.TryComputeLayout(images, options, out CollageLayoutResult result, out string error),
            error);
        Assert.NotNull(result);
        return result;
    }

    private static void AssertValidGeometry(CollageLayoutResult layout)
    {
        Assert.True(layout.CanvasWidth > 0 && layout.CanvasHeight > 0, "画布尺寸必须为正");
        Assert.InRange(layout.CanvasWidth, 1, CollageLayoutEngine.MaxCanvasEdge);
        Assert.InRange(layout.CanvasHeight, 1, CollageLayoutEngine.MaxCanvasEdge);
        Assert.InRange(layout.PixelCount, 1, CollageLayoutEngine.MaxCanvasPixels);

        var canvas = new CollageRect(0, 0, layout.CanvasWidth, layout.CanvasHeight);
        for (int i = 0; i < layout.Slots.Count; i++)
        {
            CollageSlot slot = layout.Slots[i];
            Assert.Equal(i, slot.Index);
            Assert.True(slot.Cell.Width > 0 && slot.Cell.Height > 0, $"第 {i} 个格子必须为正尺寸");
            Assert.True(slot.DrawRect.Width > 0 && slot.DrawRect.Height > 0, $"第 {i} 张图片必须为正尺寸");
            Assert.True(canvas.Contains(slot.Cell), $"第 {i} 个格子越出画布");
            Assert.True(slot.Cell.Contains(slot.DrawRect), $"第 {i} 张图片越出格子");
            Assert.True(slot.DrawRect.X >= layout.Options.Padding && slot.DrawRect.Y >= layout.Options.Padding, "图片落在内边距以内");
            Assert.True(slot.DrawRect.Right <= layout.CanvasWidth - layout.Options.Padding, "图片越过右侧内边距");
            Assert.True(slot.DrawRect.Bottom <= layout.CanvasHeight - layout.Options.Padding, "图片越过下侧内边距");

            // 旋转后的宽高比：整数四舍五入的误差不超过两条边各 0.5 像素。
            long cross = Math.Abs((long)slot.DrawRect.Width * slot.EffectiveHeight - (long)slot.DrawRect.Height * slot.EffectiveWidth);
            Assert.True(
                cross * 2 <= slot.EffectiveWidth + slot.EffectiveHeight,
                $"第 {i} 张图片的宽高比偏差过大：{slot.DrawRect.Width}×{slot.DrawRect.Height}，有效源 {slot.EffectiveWidth}×{slot.EffectiveHeight}");

            for (int j = i + 1; j < layout.Slots.Count; j++)
            {
                Assert.False(layout.Slots[i].Cell.IntersectsWith(layout.Slots[j].Cell), $"格子 {i} 与 {j} 重叠");
                Assert.False(layout.Slots[i].DrawRect.IntersectsWith(layout.Slots[j].DrawRect), $"图片 {i} 与 {j} 重叠");
            }
        }
    }

    // ------------------------------------------------------------ 默认值与预设

    [Fact]
    public void DefaultOptions_MatchDocumentedDefaults()
    {
        CollageOptions options = CollageOptions.Default;
        Assert.Equal(CollageLayoutMode.Grid2, options.Layout);
        Assert.Equal(CollageBackgroundKind.White, options.Background);
        Assert.Equal(12, options.Gap);
        Assert.Equal(20, options.Padding);
        Assert.Equal(12, options.CornerRadius);
        Assert.False(options.DropShadow);
        Assert.Equal(options, new CollageOptions());
        Assert.Same(CollageOptions.Default, CollageOptions.Default);
    }

    [Fact]
    public void Presets_MatchSpecification()
    {
        Assert.Equal(new[] { 0, 8, 12, 20, 32 }, CollageLayoutEngine.GapPresets);
        Assert.Equal(new[] { 0, 12, 20, 36, 48 }, CollageLayoutEngine.PaddingPresets);
        Assert.Equal(new[] { 0, 8, 12, 20 }, CollageLayoutEngine.CornerRadiusPresets);
        Assert.Equal(
            new[] { CollageLayoutMode.Vertical, CollageLayoutMode.Horizontal, CollageLayoutMode.Grid2, CollageLayoutMode.Grid3, CollageLayoutMode.Grid4 },
            CollageLayoutEngine.AllLayouts);
        Assert.Equal(
            new[]
            {
                CollageBackgroundKind.White, CollageBackgroundKind.Dark, CollageBackgroundKind.Transparent,
                CollageBackgroundKind.GradientSky, CollageBackgroundKind.GradientSunset, CollageBackgroundKind.GradientEmerald
            },
            CollageLayoutEngine.AllBackgrounds);
        Assert.Equal(9, CollageLayoutEngine.MaxImages);
        Assert.Equal(8000, CollageLayoutEngine.MaxCanvasEdge);
        Assert.Equal(32_000_000L, CollageLayoutEngine.MaxCanvasPixels);
    }

    [Fact]
    public void Backgrounds_IncludeThreeCoordinatedGradientsAndTransparent()
    {
        int gradientCount = 0;
        foreach (CollageBackgroundKind background in CollageLayoutEngine.AllBackgrounds)
        {
            (uint start, uint end) = CollagePalette.GetColors(background);
            if (background == CollageBackgroundKind.Transparent)
            {
                Assert.Equal(0u, start >> 24);
                Assert.Equal(0u, end >> 24);
            }
            else
            {
                Assert.Equal(0xFFu, start >> 24);
                Assert.Equal(0xFFu, end >> 24);
            }

            if (CollagePalette.IsGradient(background))
            {
                gradientCount++;
                Assert.NotEqual(start, end);
                Assert.False(string.IsNullOrWhiteSpace(CollageLayoutEngine.GetBackgroundDisplayName(background)));
            }
            else
            {
                Assert.Equal(start, end);
            }
        }

        Assert.True(gradientCount >= 2);
        Assert.True(CollagePalette.IsGradient(CollageBackgroundKind.GradientSky));
        Assert.True(CollagePalette.IsGradient(CollageBackgroundKind.GradientSunset));
        Assert.True(CollagePalette.IsGradient(CollageBackgroundKind.GradientEmerald));
        Assert.False(CollagePalette.IsGradient(CollageBackgroundKind.White));
        Assert.False(CollagePalette.IsGradient(CollageBackgroundKind.Transparent));
    }

    [Fact]
    public void DisplayNames_AreUniqueAndNonEmpty()
    {
        Assert.Equal(5, CollageLayoutEngine.AllLayouts.Select(CollageLayoutEngine.GetLayoutDisplayName).Distinct().Count());
        Assert.Equal(6, CollageLayoutEngine.AllBackgrounds.Select(CollageLayoutEngine.GetBackgroundDisplayName).Distinct().Count());
        Assert.All(CollageLayoutEngine.AllLayouts, layout => Assert.False(string.IsNullOrWhiteSpace(CollageLayoutEngine.GetLayoutDisplayName(layout))));
        Assert.All(CollageLayoutEngine.AllBackgrounds, background => Assert.False(string.IsNullOrWhiteSpace(CollageLayoutEngine.GetBackgroundDisplayName(background))));
    }

    // ------------------------------------------------------------ 全布局 × 张数

    public static IEnumerable<object[]> LayoutCounts()
    {
        foreach (CollageLayoutMode layout in CollageLayoutEngine.AllLayouts)
        {
            foreach (int count in new[] { 1, 2, 4, 9 })
            {
                yield return new object[] { layout, count };
            }
        }
    }

    [Theory]
    [MemberData(nameof(LayoutCounts))]
    public void EveryLayout_ForOneTwoFourNineImages_ProducesValidGeometry(CollageLayoutMode layout, int count)
    {
        CollageLayoutResult result = Layout(Mixed(count), Options(layout));
        Assert.Equal(count, result.Slots.Count);
        Assert.Equal(count, result.ImageCount);
        Assert.Equal(layout, result.Options.Layout);
        AssertValidGeometry(result);
    }

    public static IEnumerable<object[]> LayoutCountOptions()
    {
        foreach (CollageLayoutMode layout in CollageLayoutEngine.AllLayouts)
        {
            foreach (int count in new[] { 1, 2, 3, 4, 5, 7, 9 })
            {
                yield return new object[] { layout, count, 0, 0 };
                yield return new object[] { layout, count, 8, 12 };
                yield return new object[] { layout, count, 20, 36 };
                yield return new object[] { layout, count, 32, 48 };
            }
        }
    }

    [Theory]
    [MemberData(nameof(LayoutCountOptions))]
    public void EveryLayout_GapPaddingCombinations_RemainWithinBounds(CollageLayoutMode layout, int count, int gap, int padding)
    {
        CollageLayoutResult result = Layout(Mixed(count), Options(layout, gap, padding, radius: 20, background: CollageBackgroundKind.GradientSunset, shadow: true));
        Assert.Equal(count, result.Slots.Count);
        Assert.Equal(gap, result.Options.Gap);
        Assert.Equal(padding, result.Options.Padding);
        AssertValidGeometry(result);

        foreach (CollageSlot slot in result.Slots)
        {
            Assert.True(slot.Cell.X >= padding && slot.Cell.Y >= padding);
            Assert.True(slot.Cell.Right <= result.CanvasWidth - padding);
            Assert.True(slot.Cell.Bottom <= result.CanvasHeight - padding);
        }
    }

    // ------------------------------------------------------------ 各布局的几何语义

    [Fact]
    public void Vertical_UsesCommonWidth_AndStacksWithGapAndPadding()
    {
        var images = new[] { new CollageImageSpec(400, 300), new CollageImageSpec(300, 400) };
        CollageLayoutResult result = Layout(images, Options(CollageLayoutMode.Vertical, gap: 20, padding: 10));

        Assert.Equal(420, result.CanvasWidth);
        Assert.Equal(873, result.CanvasHeight);
        Assert.All(result.Slots, slot => Assert.Equal(400, slot.Cell.Width));
        Assert.Equal(new CollageRect(10, 10, 400, 300), result.Slots[0].Cell);
        Assert.Equal(new CollageRect(10, 330, 400, 533), result.Slots[1].Cell);
        Assert.Equal(result.Slots[0].Cell, result.Slots[0].DrawRect);
        Assert.Equal(result.Slots[1].Cell, result.Slots[1].DrawRect);
        Assert.Equal(20, result.Slots[1].Cell.Y - result.Slots[0].Cell.Bottom);
        Assert.Equal(10, result.Slots[0].Cell.X);
        Assert.Equal(10, result.CanvasWidth - result.Slots[0].Cell.Right);
    }

    [Fact]
    public void Vertical_TwoSquares_SharesWidthAndNoUpScalingBeyondLargest()
    {
        CollageLayoutResult result = Layout(Same(2, 100, 100), Options(CollageLayoutMode.Vertical, gap: 0, padding: 0));
        Assert.Equal(100, result.CanvasWidth);
        Assert.Equal(200, result.CanvasHeight);
        Assert.Equal(new CollageRect(0, 0, 100, 100), result.Slots[0].Cell);
        Assert.Equal(new CollageRect(0, 100, 100, 100), result.Slots[1].Cell);
    }

    [Fact]
    public void Horizontal_UsesCommonHeight_AndPlacesLeftToRight()
    {
        var images = new[] { new CollageImageSpec(100, 100), new CollageImageSpec(200, 100) };
        CollageLayoutResult result = Layout(images, Options(CollageLayoutMode.Horizontal, gap: 10, padding: 0));

        Assert.Equal(310, result.CanvasWidth);
        Assert.Equal(100, result.CanvasHeight);
        Assert.Equal(new CollageRect(0, 0, 100, 100), result.Slots[0].Cell);
        Assert.Equal(new CollageRect(110, 0, 200, 100), result.Slots[1].Cell);
        Assert.Equal(10, result.Slots[1].Cell.X - result.Slots[0].Cell.Right);
        Assert.All(result.Slots, slot => Assert.Equal(100, slot.Cell.Height));
    }

    [Fact]
    public void Horizontal_WideAndTallImages_ScaleToCommonHeight()
    {
        var images = new[] { new CollageImageSpec(400, 200), new CollageImageSpec(100, 400) };
        CollageLayoutResult result = Layout(images, Options(CollageLayoutMode.Horizontal, gap: 8, padding: 12));

        // 统一行高 400：第一张宽 800，第二张宽 100。
        Assert.Equal(12 + 800 + 8 + 100 + 12, result.CanvasWidth);
        Assert.Equal(12 + 400 + 12, result.CanvasHeight);
        Assert.Equal(new CollageRect(12, 12, 800, 400), result.Slots[0].DrawRect);
        Assert.Equal(new CollageRect(820, 12, 100, 400), result.Slots[1].DrawRect);
    }

    [Fact]
    public void Grid2_ThreeSquareImages_LeavesLastRowLeftAligned()
    {
        CollageLayoutResult result = Layout(Same(3, 100, 100), Options(CollageLayoutMode.Grid2, gap: 10, padding: 0));

        Assert.Equal(210, result.CanvasWidth);
        Assert.Equal(210, result.CanvasHeight);
        Assert.Equal(new CollageRect(0, 0, 100, 100), result.Slots[0].Cell);
        Assert.Equal(new CollageRect(110, 0, 100, 100), result.Slots[1].Cell);
        Assert.Equal(new CollageRect(0, 110, 100, 100), result.Slots[2].Cell);
        Assert.Equal(result.Slots[2].Cell, result.Slots[2].DrawRect);
    }

    [Fact]
    public void Grid2_FourWideImages_AreContainedAndCenteredInSquareCells()
    {
        CollageLayoutResult result = Layout(Same(4, 200, 100), Options(CollageLayoutMode.Grid2, gap: 10, padding: 0));

        Assert.Equal(410, result.CanvasWidth);
        Assert.Equal(410, result.CanvasHeight);
        Assert.All(result.Slots, slot => Assert.Equal(200, slot.Cell.Width));
        Assert.All(result.Slots, slot => Assert.Equal(200, slot.Cell.Height));
        Assert.Equal(new CollageRect(0, 50, 200, 100), result.Slots[0].DrawRect);
        Assert.Equal(new CollageRect(210, 50, 200, 100), result.Slots[1].DrawRect);
        Assert.Equal(new CollageRect(0, 260, 200, 100), result.Slots[2].DrawRect);
        Assert.Equal(new CollageRect(210, 260, 200, 100), result.Slots[3].DrawRect);
    }

    [Fact]
    public void Grid2_OneImage_ShrinksToSingleColumn()
    {
        CollageLayoutResult result = Layout(new[] { new CollageImageSpec(400, 300) }, Options(CollageLayoutMode.Grid2, gap: 0, padding: 0));
        Assert.Equal(400, result.CanvasWidth);
        Assert.Equal(400, result.CanvasHeight);
        Assert.Equal(new CollageRect(0, 50, 400, 300), result.Slots[0].DrawRect);
        Assert.Equal((1, 1), CollageLayoutEngine.GetGridShape(CollageLayoutMode.Grid2, 1));
    }

    [Theory]
    [InlineData(CollageLayoutMode.Grid2, 9, 2, 5)]
    [InlineData(CollageLayoutMode.Grid3, 9, 3, 3)]
    [InlineData(CollageLayoutMode.Grid4, 9, 4, 3)]
    [InlineData(CollageLayoutMode.Grid2, 4, 2, 2)]
    [InlineData(CollageLayoutMode.Grid3, 4, 3, 2)]
    [InlineData(CollageLayoutMode.Grid4, 5, 4, 2)]
    [InlineData(CollageLayoutMode.Grid4, 2, 2, 1)]
    [InlineData(CollageLayoutMode.Grid3, 2, 2, 1)]
    [InlineData(CollageLayoutMode.Grid4, 1, 1, 1)]
    [InlineData(CollageLayoutMode.Vertical, 9, 1, 9)]
    [InlineData(CollageLayoutMode.Horizontal, 9, 9, 1)]
    public void GetGridShape_MatchesLayoutCellGrid(CollageLayoutMode layout, int count, int columns, int rows)
    {
        Assert.Equal((columns, rows), CollageLayoutEngine.GetGridShape(layout, count));

        CollageLayoutResult result = Layout(Same(count, 240, 180), Options(layout, gap: 8, padding: 12));
        CollageRect first = result.Slots[0].Cell;
        int actualColumns = result.Slots.Count(slot => slot.Cell.Y == first.Y);
        int actualRows = result.Slots.Select(slot => slot.Cell.Y).Distinct().Count();
        Assert.Equal(columns, actualColumns);
        Assert.Equal(rows, actualRows);
        Assert.Equal(12, first.X);
        Assert.Equal(12, first.Y);

        if (layout is CollageLayoutMode.Grid2 or CollageLayoutMode.Grid3 or CollageLayoutMode.Grid4)
        {
            int cell = first.Width;
            Assert.Equal(24 + (columns * cell) + (8 * (columns - 1)), result.CanvasWidth);
            Assert.Equal(24 + (rows * cell) + (8 * (rows - 1)), result.CanvasHeight);
            Assert.All(result.Slots, slot => Assert.Equal(cell, slot.Cell.Width));
            Assert.All(result.Slots, slot => Assert.Equal(cell, slot.Cell.Height));
        }
    }

    // ------------------------------------------------------------ 旋转 90°

    [Fact]
    public void Rotation90_SwapsEffectiveDimensions_ForEveryLayout()
    {
        foreach (CollageLayoutMode layout in CollageLayoutEngine.AllLayouts)
        {
            CollageLayoutResult upright = Layout(new[] { new CollageImageSpec(800, 400) }, Options(layout, gap: 0, padding: 0));
            CollageLayoutResult turned = Layout(new[] { new CollageImageSpec(800, 400, 90) }, Options(layout, gap: 0, padding: 0));

            CollageSlot uprightSlot = upright.Slots[0];
            CollageSlot turnedSlot = turned.Slots[0];
            Assert.Equal(400, turnedSlot.EffectiveWidth);
            Assert.Equal(800, turnedSlot.EffectiveHeight);
            Assert.Equal(uprightSlot.DrawRect.Width, turnedSlot.DrawRect.Height);
            Assert.Equal(uprightSlot.DrawRect.Height, turnedSlot.DrawRect.Width);
            Assert.Equal(upright.CanvasWidth, turned.CanvasHeight);
            Assert.Equal(upright.CanvasHeight, turned.CanvasWidth);
            Assert.Equal(90, turnedSlot.RotationDegrees);
            AssertValidGeometry(turned);
        }
    }

    [Fact]
    public void Rotation90_Vertical_UsesRotatedAspectRatio()
    {
        CollageLayoutResult result = Layout(new[] { new CollageImageSpec(800, 400, 90) }, Options(CollageLayoutMode.Vertical, gap: 0, padding: 0));
        // 旋转后有效尺寸 400 × 800：统一列宽 400，高 800。
        Assert.Equal(400, result.CanvasWidth);
        Assert.Equal(800, result.CanvasHeight);
        Assert.Equal(new CollageRect(0, 0, 400, 800), result.Slots[0].DrawRect);
        Assert.Equal(new CollageRect(0, 0, 400, 800), result.Slots[0].Cell);
    }

    [Fact]
    public void Rotation180_IsSameAsUpright_And270SameAs90()
    {
        foreach (CollageLayoutMode layout in CollageLayoutEngine.AllLayouts)
        {
            CollageOptions options = Options(layout, gap: 12, padding: 20);
            CollageLayoutResult upright = Layout(new[] { new CollageImageSpec(640, 360) }, options);
            CollageLayoutResult half = Layout(new[] { new CollageImageSpec(640, 360, 180) }, options);
            CollageLayoutResult quarter = Layout(new[] { new CollageImageSpec(640, 360, 90) }, options);
            CollageLayoutResult threeQuarters = Layout(new[] { new CollageImageSpec(640, 360, 270) }, options);

            Assert.Equal(upright.CanvasWidth, half.CanvasWidth);
            Assert.Equal(upright.CanvasHeight, half.CanvasHeight);
            Assert.Equal(upright.Slots[0].DrawRect, half.Slots[0].DrawRect);
            Assert.Equal(quarter.CanvasWidth, threeQuarters.CanvasWidth);
            Assert.Equal(quarter.CanvasHeight, threeQuarters.CanvasHeight);
            Assert.Equal(quarter.Slots[0].DrawRect, threeQuarters.Slots[0].DrawRect);
            Assert.Equal(270, threeQuarters.Slots[0].RotationDegrees);
        }
    }

    [Fact]
    public void Rotation90_MixedImages_ProduceValidGeometryWithNoOverlap()
    {
        foreach (CollageLayoutMode layout in CollageLayoutEngine.AllLayouts)
        {
            CollageLayoutResult result = Layout(Mixed(9), Options(layout, gap: 8, padding: 20));
            AssertValidGeometry(result);
            for (int i = 0; i < 9; i++)
            {
                CollageImageSpec source = Mixed(9)[i];
                CollageSlot slot = result.Slots[i];
                int expectedRotation = source.RotationDegrees;
                Assert.Equal(expectedRotation, slot.RotationDegrees);
                int expectedWidth = expectedRotation is 90 or 270 ? source.Height : source.Width;
                int expectedHeight = expectedRotation is 90 or 270 ? source.Width : source.Height;
                Assert.Equal(expectedWidth, slot.EffectiveWidth);
                Assert.Equal(expectedHeight, slot.EffectiveHeight);
            }
        }
    }

    // ------------------------------------------------------------ 上限与缩放

    [Fact]
    public void LargeSingleImage_IsScaledDownToMaxEdge()
    {
        // 16000 × 1000 = 1600 万像素，单边 16000 未超 16384；垂直布局自然列宽 16000 会被压到 8000 以内。
        CollageLayoutResult result = Layout(new[] { new CollageImageSpec(16000, 1000) }, Options(CollageLayoutMode.Vertical, gap: 0, padding: 0));
        Assert.InRange(result.CanvasWidth, 1, 8000);
        Assert.True(result.CanvasWidth < 16000, "自然尺寸超限时必须缩小");
        Assert.Equal(8000, result.CanvasWidth);
        Assert.Equal(500, result.CanvasHeight);
        AssertValidGeometry(result);
    }

    [Fact]
    public void NineLargeImages_Grid2_RespectsEdgeAndPixelLimits()
    {
        CollageImageSpec[] images = Same(9, 4000, 3000);
        foreach (CollageLayoutMode layout in new[] { CollageLayoutMode.Grid2, CollageLayoutMode.Grid3, CollageLayoutMode.Grid4, CollageLayoutMode.Vertical, CollageLayoutMode.Horizontal })
        {
            CollageLayoutResult result = Layout(images, Options(layout, gap: 12, padding: 20));
            AssertValidGeometry(result);
            Assert.True(result.CanvasWidth <= 8000 && result.CanvasHeight <= 8000);
            Assert.True(result.PixelCount <= 32_000_000L);
            Assert.Equal(9, result.Slots.Count);
            CollageSlot first = result.Slots[0];
            Assert.True(first.Cell.Width < 4000 || first.Cell.Height < 3000, "应相对自然尺寸缩小");
        }
    }

    [Fact]
    public void PixelLimit_CanBindBeforeEdgeLimit()
    {
        // 4 列 3 行：约 12 × S² ≤ 3200 万 → S 被总像素上限约束，而不是 8000 边长。
        CollageImageSpec[] images = Same(9, 8000, 1000);
        CollageLayoutResult result = Layout(images, Options(CollageLayoutMode.Grid4, gap: 0, padding: 0));
        AssertValidGeometry(result);
        Assert.True(result.PixelCount <= CollageLayoutEngine.MaxCanvasPixels);
        Assert.True(result.CanvasWidth < CollageLayoutEngine.MaxCanvasEdge);
        Assert.True(result.CanvasHeight < CollageLayoutEngine.MaxCanvasEdge);
        Assert.True(result.PixelCount > 28_000_000L, $"应尽量用满像素预算，实际 {result.PixelCount}");
        Assert.Equal(4 * result.Slots[0].Cell.Width, result.CanvasWidth);
        Assert.Equal(3 * result.Slots[0].Cell.Height, result.CanvasHeight);
    }

    [Fact]
    public void SmallImages_AreNotUpScaledBeyondNaturalSize()
    {
        CollageLayoutResult vertical = Layout(Same(3, 320, 180), Options(CollageLayoutMode.Vertical, gap: 8, padding: 12));
        Assert.Equal(320 + 24, vertical.CanvasWidth);
        Assert.Equal(12 + 180 + 8 + 180 + 8 + 180 + 12, vertical.CanvasHeight);

        CollageLayoutResult grid = Layout(Same(4, 320, 180), Options(CollageLayoutMode.Grid2, gap: 8, padding: 12));
        Assert.Equal(12 + 320 + 8 + 320 + 12, grid.CanvasWidth);
        Assert.Equal(12 + 320 + 8 + 320 + 12, grid.CanvasHeight);
        Assert.All(grid.Slots, slot => Assert.Equal(320, slot.DrawRect.Width));
        Assert.All(grid.Slots, slot => Assert.Equal(180, slot.DrawRect.Height));
    }

    [Fact]
    public void ExtremeAspectRatio_TinyCells_StillHavePositiveSizes()
    {
        CollageImageSpec[] images = Same(9, 16384, 100);
        foreach (CollageLayoutMode layout in CollageLayoutEngine.AllLayouts)
        {
            CollageLayoutResult result = Layout(images, Options(layout, gap: 32, padding: 48));
            Assert.All(result.Slots, slot => Assert.True(slot.DrawRect.Width >= 1 && slot.DrawRect.Height >= 1));
            Assert.All(result.Slots, slot => Assert.True(slot.Cell.Width >= 1 && slot.Cell.Height >= 1));
            Assert.True(result.CanvasWidth <= 8000 && result.CanvasHeight <= 8000);
            Assert.True(result.PixelCount <= CollageLayoutEngine.MaxCanvasPixels);
            AssertValidGeometry(result);
        }
    }

    [Fact]
    public void UnfittableExtremeAspectRatio_IsRejectedGracefully()
    {
        // 9 张 16384 × 1 的极端宽图：水平布局即使把统一行高压到 1 像素，总宽仍超过 8000。
        CollageImageSpec[] images = Same(9, 16384, 1);
        Assert.False(CollageLayoutEngine.TryComputeLayout(images, Options(CollageLayoutMode.Horizontal, gap: 32, padding: 48), out CollageLayoutResult result, out string error, out CollageErrorCode code));
        Assert.Null(result);
        Assert.Equal(CollageErrorCode.CanvasTooLarge, code);
        Assert.Contains("8000", error, StringComparison.Ordinal);
        Assert.Throws<CollageLayoutException>(() => CollageLayoutEngine.ComputeLayout(images, Options(CollageLayoutMode.Horizontal, gap: 32, padding: 48)));
    }

    // ------------------------------------------------------------ 拒绝非法输入

    [Fact]
    public void TenImages_AreRejected()
    {
        CollageImageSpec[] images = Same(10, 100, 100);
        foreach (CollageLayoutMode layout in CollageLayoutEngine.AllLayouts)
        {
            Assert.False(CollageLayoutEngine.TryComputeLayout(images, Options(layout), out CollageLayoutResult result, out string error, out CollageErrorCode code));
            Assert.Null(result);
            Assert.Equal(CollageErrorCode.TooManyImages, code);
            Assert.Contains("最多支持 9 张", error, StringComparison.Ordinal);
            CollageLayoutException exception = Assert.Throws<CollageLayoutException>(() => CollageLayoutEngine.ComputeLayout(images, Options(layout)));
            Assert.Equal(CollageErrorCode.TooManyImages, exception.ErrorCode);
            Assert.Contains("最多支持 9 张", exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void NineImages_AreAccepted()
    {
        CollageLayoutResult result = Layout(Same(9, 100, 100), Options(CollageLayoutMode.Grid3));
        Assert.Equal(9, result.Slots.Count);
    }

    [Fact]
    public void NoImages_AreRejected()
    {
        Assert.False(CollageLayoutEngine.TryComputeLayout(Array.Empty<CollageImageSpec>(), CollageOptions.Default, out CollageLayoutResult result, out string error, out CollageErrorCode code));
        Assert.Null(result);
        Assert.Equal(CollageErrorCode.NoImages, code);
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.False(CollageLayoutEngine.TryComputeLayout(null!, CollageOptions.Default, out _, out _, out CollageErrorCode nullCode));
        Assert.Equal(CollageErrorCode.NoImages, nullCode);
        Assert.Throws<CollageLayoutException>(() => CollageLayoutEngine.ComputeLayout(Array.Empty<CollageImageSpec>(), CollageOptions.Default));
    }

    [Theory]
    [InlineData(0, 100, 0)]
    [InlineData(100, 0, 0)]
    [InlineData(-1, 100, 0)]
    [InlineData(100, -5, 0)]
    public void InvalidImageSizes_AreRejected(int width, int height, int rotation)
    {
        var images = new[] { new CollageImageSpec(width, height, rotation) };
        Assert.False(CollageLayoutEngine.TryComputeLayout(images, CollageOptions.Default, out _, out string error, out CollageErrorCode code));
        Assert.Equal(CollageErrorCode.InvalidImageSize, code);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(45)]
    [InlineData(89)]
    [InlineData(135)]
    [InlineData(-90)]
    [InlineData(360)]
    [InlineData(450)]
    public void InvalidRotations_AreRejected(int rotation)
    {
        var images = new[] { new CollageImageSpec(100, 100, rotation) };
        Assert.False(CollageLayoutEngine.TryComputeLayout(images, CollageOptions.Default, out _, out string error, out CollageErrorCode code));
        Assert.Equal(CollageErrorCode.InvalidRotation, code);
        Assert.Contains("旋转", error, StringComparison.Ordinal);
        Assert.False(CollageLayoutEngine.TryValidateImageSpec(images[0], out _));
    }

    [Fact]
    public void OversizedSourceImages_AreRejected()
    {
        var overPixels = new[] { new CollageImageSpec(4000, 4001) };
        Assert.False(CollageLayoutEngine.TryComputeLayout(overPixels, CollageOptions.Default, out _, out string pixelError, out CollageErrorCode pixelCode));
        Assert.Equal(CollageErrorCode.SourceImageTooLarge, pixelCode);
        Assert.Contains("16", pixelError, StringComparison.Ordinal);

        var overEdge = new[] { new CollageImageSpec(17000, 10) };
        Assert.False(CollageLayoutEngine.TryComputeLayout(overEdge, CollageOptions.Default, out _, out _, out CollageErrorCode edgeCode));
        Assert.Equal(CollageErrorCode.SourceImageTooLarge, edgeCode);

        Assert.True(CollageLayoutEngine.TryValidateImageSpec(new CollageImageSpec(4000, 4000), out string ok));
        Assert.Equal(string.Empty, ok);
    }

    [Fact]
    public void InvalidOptions_AreRejected()
    {
        CollageImageSpec[] images = Same(2, 100, 100);
        var cases = new (CollageOptions Options, string Fragment)[]
        {
            (Options(CollageLayoutMode.Grid2, gap: -1), "间距"),
            (Options(CollageLayoutMode.Grid2, gap: CollageLayoutEngine.MaxGap + 1), "间距"),
            (Options(CollageLayoutMode.Grid2, padding: -1), "内边距"),
            (Options(CollageLayoutMode.Grid2, padding: CollageLayoutEngine.MaxPadding + 1), "内边距"),
            (Options(CollageLayoutMode.Grid2, radius: -1), "圆角"),
            (Options(CollageLayoutMode.Grid2, radius: CollageLayoutEngine.MaxCornerRadius + 1), "圆角"),
            (new CollageOptions { Layout = (CollageLayoutMode)99 }, "布局"),
            (new CollageOptions { Background = (CollageBackgroundKind)99 }, "背景")
        };

        foreach ((CollageOptions option, string fragment) in cases)
        {
            Assert.False(CollageLayoutEngine.TryComputeLayout(images, option, out CollageLayoutResult result, out string error, out CollageErrorCode code));
            Assert.Null(result);
            Assert.Equal(CollageErrorCode.InvalidOptions, code);
            Assert.Contains(fragment, error, StringComparison.Ordinal);
            CollageLayoutException exception = Assert.Throws<CollageLayoutException>(() => CollageLayoutEngine.ComputeLayout(images, option));
            Assert.Equal(CollageErrorCode.InvalidOptions, exception.ErrorCode);
        }

        Assert.False(CollageLayoutEngine.TryComputeLayout(images, null!, out _, out _, out CollageErrorCode nullOptionCode));
        Assert.Equal(CollageErrorCode.InvalidOptions, nullOptionCode);
    }

    [Fact]
    public void BoundaryOptions_AreAccepted()
    {
        CollageOptions options = Options(
            CollageLayoutMode.Grid4,
            gap: CollageLayoutEngine.MaxGap,
            padding: CollageLayoutEngine.MaxPadding,
            radius: CollageLayoutEngine.MaxCornerRadius,
            background: CollageBackgroundKind.Transparent,
            shadow: true);
        CollageLayoutResult result = Layout(Same(9, 640, 480), options);
        Assert.Equal(options, result.Options);
        AssertValidGeometry(result);
        Assert.True(result.Options.DropShadow);
        Assert.Equal(CollageBackgroundKind.Transparent, result.Options.Background);
    }

    [Fact]
    public void ComputeLayout_DoesNotMutateInputs()
    {
        CollageImageSpec[] images = Mixed(4);
        CollageImageSpec[] copy = images.ToArray();
        CollageOptions options = Options(CollageLayoutMode.Grid2, gap: 20, padding: 36, radius: 20, background: CollageBackgroundKind.GradientEmerald, shadow: true);
        CollageLayoutResult result = CollageLayoutEngine.ComputeLayout(images, options);
        Assert.Equal(copy, images);
        Assert.Equal(options, result.Options);
        Assert.Equal(20, result.Options.Gap);
        Assert.Equal(36, result.Options.Padding);
        Assert.Equal(20, result.Options.CornerRadius);
        Assert.Equal(CollageBackgroundKind.GradientEmerald, result.Options.Background);
        Assert.True(result.Options.DropShadow);
        Assert.Same(options, result.Options);
    }

    [Fact]
    public void Geometry_IsDeterministic()
    {
        CollageImageSpec[] images = Mixed(7);
        CollageOptions options = Options(CollageLayoutMode.Grid3, gap: 12, padding: 20);
        CollageLayoutResult first = CollageLayoutEngine.ComputeLayout(images, options);
        CollageLayoutResult second = CollageLayoutEngine.ComputeLayout(images, options);
        Assert.Equal(first.CanvasWidth, second.CanvasWidth);
        Assert.Equal(first.CanvasHeight, second.CanvasHeight);
        Assert.Equal(first.Slots, second.Slots);
    }

    // ------------------------------------------------------------ 边界函数

    [Theory]
    [InlineData(CollageLayoutMode.Grid2, 0, 0, 0)]
    [InlineData(CollageLayoutMode.Grid3, 0, 0, 0)]
    [InlineData(CollageLayoutMode.Vertical, 0, 0, 0)]
    [InlineData(CollageLayoutMode.Horizontal, -3, 0, 0)]
    public void GetGridShape_ForNonPositiveCounts_ReturnsZeros(CollageLayoutMode layout, int count, int columns, int rows)
    {
        Assert.Equal((columns, rows), CollageLayoutEngine.GetGridShape(layout, count));
    }

    [Fact]
    public void CollageRect_IntersectionAndContainment_IgnoreEdgeTouching()
    {
        var a = new CollageRect(0, 0, 10, 10);
        var b = new CollageRect(10, 0, 10, 10);
        var c = new CollageRect(9, 0, 10, 10);
        var inner = new CollageRect(2, 2, 5, 5);
        Assert.False(a.IntersectsWith(b));
        Assert.True(a.IntersectsWith(c));
        Assert.True(a.Contains(a));
        Assert.True(a.Contains(inner));
        Assert.False(a.Contains(b));
        Assert.Equal(10, a.Right);
        Assert.Equal(10, a.Bottom);
    }
}
