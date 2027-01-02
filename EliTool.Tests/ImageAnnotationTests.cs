using EliTool.Core.Imaging;

namespace EliTool.Tests;

/// <summary>
/// T14 图片标注的纯逻辑测试：模型与调色板、几何/命中测试/坐标映射、文档增删/撤销重做（50 步）/裁剪/序号，
/// 以及马赛克与盒式模糊像素算法（对照朴素实现）。不涉及 Win2D 绘制。
/// </summary>
public class ImageAnnotationTests
{
    // ---------------------------------------------------------------- 辅助

    private static AnnotationItem Shape(AnnotationKind kind, params (double X, double Y)[] points) => new()
    {
        Kind = kind,
        Color = AnnotationPalette.Find("红"),
        StrokeWidth = 4d,
        Points = points.Select(p => new AnnotationPoint(p.X, p.Y)).ToArray()
    };

    private static AnnotationItem RectItem(
        double x1, double y1, double x2, double y2, AnnotationKind kind = AnnotationKind.Rectangle) =>
        Shape(kind, (x1, y1), (x2, y2));

    private static AnnotationItem TextItem(string text, double x, double y, double fontSize = 40d) => new()
    {
        Kind = AnnotationKind.Text,
        Text = text,
        FontSize = fontSize,
        StrokeWidth = 2d,
        Points = new[] { new AnnotationPoint(x, y) }
    };

    private static AnnotationItem NumberItem(double x, double y, double fontSize = 40d) => new()
    {
        Kind = AnnotationKind.Number,
        FontSize = fontSize,
        StrokeWidth = 4d,
        Points = new[] { new AnnotationPoint(x, y) }
    };

    private static byte[] MakePattern(int width, int height, int seed = 17)
    {
        byte[] pixels = new byte[width * height * 4];
        int state = seed;
        for (int i = 0; i < pixels.Length; i++)
        {
            state = ((state * 1103515245) + 12345) & 0x7fffffff;
            pixels[i] = (byte)((state >> 16) & 0xFF);
        }

        return pixels;
    }

    // ---------------------------------------------------------------- 调色板与换算

    [Fact]
    public void Palette_HasSevenDistinctNamedColors()
    {
        Assert.Equal(7, AnnotationPalette.Colors.Count);
        Assert.Equal(new[] { "红", "琥珀", "青绿", "蓝", "紫", "白", "黑" }, AnnotationPalette.Colors.Select(c => c.Name).ToArray());
        Assert.Equal(7, AnnotationPalette.Colors.Select(c => c.Hex).Distinct().Count());
        Assert.Equal("#E53935", AnnotationPalette.Colors[0].Hex);
        Assert.Equal(new AnnotationColor(0xFF, 0xFF, 0xFF), AnnotationPalette.Find("白"));
        Assert.Equal(new AnnotationColor(0x00, 0x00, 0x00), AnnotationPalette.Find("黑"));
        Assert.Equal(AnnotationPalette.Colors[0].Color, AnnotationPalette.Find("不存在的颜色"));
        Assert.Equal(0xFFE53935u, AnnotationPalette.Colors[0].Color.ToArgb());
        Assert.All(AnnotationPalette.Colors, c => Assert.Equal(255, c.Color.A));
    }

    [Fact]
    public void EffectParameters_MapStrokeWidthToDocumentedRanges()
    {
        Assert.Equal(4, ImageAnnotationGeometry.GetMosaicBlockSize(2d));
        Assert.Equal(48, ImageAnnotationGeometry.GetMosaicBlockSize(24d));
        Assert.Equal(1, ImageAnnotationGeometry.GetBlurRadius(2d));
        Assert.Equal(12, ImageAnnotationGeometry.GetBlurRadius(24d));
        Assert.Equal(16d, ImageAnnotationGeometry.GetDefaultFontSize(400, 300));
        Assert.Equal(40d, ImageAnnotationGeometry.GetDefaultFontSize(1000, 800));
        Assert.Equal(96d, ImageAnnotationGeometry.GetDefaultFontSize(4096, 4096));
        Assert.Equal(24d, ImageAnnotationGeometry.GetDefaultFontSize(0, 0));
    }

    [Fact]
    public void ArrowHead_IsSymmetricBehindTip_AndSafeForZeroLength()
    {
        ImageAnnotationGeometry.GetArrowHead(new AnnotationPoint(0, 0), new AnnotationPoint(100, 0), 4d, out var left, out var right);
        Assert.True(left.X < 100d && right.X < 100d);
        Assert.True(left.Y > 0d);
        Assert.True(right.Y < 0d);
        Assert.Equal(left.X, right.X, 6);
        Assert.Equal(left.Y, -right.Y, 6);
        Assert.Equal(16d, ImageAnnotationGeometry.Distance(left, new AnnotationPoint(100, 0)), 6);
        Assert.Equal(16d, ImageAnnotationGeometry.Distance(right, new AnnotationPoint(100, 0)), 6);

        ImageAnnotationGeometry.GetArrowHead(new AnnotationPoint(5, 5), new AnnotationPoint(5, 5), 4d, out var zeroLeft, out var zeroRight);
        Assert.Equal(new AnnotationPoint(5, 5), zeroLeft);
        Assert.Equal(new AnnotationPoint(5, 5), zeroRight);
    }

    // ---------------------------------------------------------------- 画布适配与坐标映射

    [Fact]
    public void FitImageToViewport_CentersWithLetterbox()
    {
        AnnotationViewportFit fit = ImageAnnotationGeometry.FitImageToViewport(800, 600, 400, 400);
        Assert.True(fit.IsValid);
        Assert.Equal(0.5d, fit.Scale, 9);
        Assert.Equal(0d, fit.OffsetX, 9);
        Assert.Equal(50d, fit.OffsetY, 9);
        Assert.True(fit.IsInside(0, 50, 800, 600));
        Assert.True(fit.IsInside(400, 350, 800, 600));
        Assert.False(fit.IsInside(0, 49, 800, 600));
        Assert.False(fit.IsInside(200, 351, 800, 600));
    }

    [Fact]
    public void FitImageToViewport_HonoursPadding_AndRejectsInvalidInput()
    {
        AnnotationViewportFit fit = ImageAnnotationGeometry.FitImageToViewport(800, 600, 440, 440, 20d);
        Assert.Equal(0.5d, fit.Scale, 9);
        Assert.Equal(20d, fit.OffsetX, 9);
        Assert.Equal(70d, fit.OffsetY, 9);

        Assert.False(ImageAnnotationGeometry.FitImageToViewport(0, 600, 400, 400).IsValid);
        Assert.False(ImageAnnotationGeometry.FitImageToViewport(800, 600, 0, 400).IsValid);
        Assert.False(ImageAnnotationGeometry.FitImageToViewport(800, 600, double.NaN, 400).IsValid);
        Assert.False(ImageAnnotationGeometry.FitImageToViewport(800, 600, 30, 30, 20d).IsValid);
        AnnotationViewportFit noPadding = ImageAnnotationGeometry.FitImageToViewport(800, 600, 400, 400, -10d);
        Assert.Equal(0.5d, noPadding.Scale, 9);
    }

    [Fact]
    public void FitMapping_RoundTrips_AndClampsToImage()
    {
        AnnotationViewportFit fit = ImageAnnotationGeometry.FitImageToViewport(800, 600, 400, 400);
        AnnotationPoint image = fit.ToImage(200, 200, 800, 600);
        Assert.Equal(400d, image.X, 9);
        Assert.Equal(300d, image.Y, 9);
        AnnotationPoint viewport = fit.ToViewport(image);
        Assert.Equal(200d, viewport.X, 9);
        Assert.Equal(200d, viewport.Y, 9);

        AnnotationPoint topLeft = fit.ToImage(-50, -50, 800, 600);
        Assert.Equal(new AnnotationPoint(0, 0), topLeft);
        AnnotationPoint bottomRight = fit.ToImage(1000, 1000, 800, 600);
        Assert.Equal(new AnnotationPoint(800, 600), bottomRight);
        Assert.Equal(default, default(AnnotationViewportFit).ToImage(10, 10, 800, 600));
    }

    // ---------------------------------------------------------------- 裁剪矩形与几何包围盒

    [Fact]
    public void ClampCrop_RoundsOutward_AndClampsToDocument()
    {
        AnnotationCropRect rounded = ImageAnnotationGeometry.ClampCrop(new AnnotationRect(10.4, 20.2, 30.2, 40.7), 100, 100);
        Assert.Equal(new AnnotationCropRect(10, 20, 31, 41), rounded);
        Assert.Equal(new AnnotationCropRect(0, 0, 100, 100), ImageAnnotationGeometry.ClampCrop(new AnnotationRect(-10, -10, 200, 200), 100, 100));
        Assert.Equal(new AnnotationCropRect(30, 20, 20, 30), ImageAnnotationGeometry.ClampCrop(new AnnotationRect(50, 50, -20, -30), 100, 100));
        Assert.True(ImageAnnotationGeometry.ClampCrop(new AnnotationRect(200, 200, 10, 10), 100, 100).IsEmpty);
        Assert.True(ImageAnnotationGeometry.ClampCrop(new AnnotationRect(10, 10, 0, 10), 100, 100).IsEmpty);
        Assert.True(ImageAnnotationGeometry.ClampCrop(new AnnotationRect(double.NaN, 0, 10, 10), 100, 100).IsEmpty);
        Assert.True(ImageAnnotationGeometry.ClampCrop(new AnnotationRect(0, 0, 10, 10), 0, 100).IsEmpty);
    }

    [Fact]
    public void ClampRect_NormalizesAndDropsOutsideParts()
    {
        Assert.Equal(new AnnotationRect(0, 20, 20, 30), ImageAnnotationGeometry.ClampRect(new AnnotationRect(-10, 20, 30, 30), 100, 100));
        Assert.Equal(new AnnotationRect(50, 40, 50, 60), ImageAnnotationGeometry.ClampRect(new AnnotationRect(150, 100, -100, -60), 100, 100));
        Assert.True(ImageAnnotationGeometry.ClampRect(new AnnotationRect(900, 900, 100, 100), 100, 100).IsEmpty);
        Assert.True(ImageAnnotationGeometry.ClampRect(new AnnotationRect(double.PositiveInfinity, 0, 10, 10), 100, 100).IsEmpty);
    }

    [Fact]
    public void Bounds_IncludeStrokeTextAndNumberGeometry()
    {
        AnnotationItem rect = RectItem(10, 10, 110, 60);
        AnnotationRect bounds = rect.Bounds;
        Assert.Equal(8d, bounds.Left, 9);
        Assert.Equal(8d, bounds.Top, 9);
        Assert.Equal(112d, bounds.Right, 9);
        Assert.Equal(62d, bounds.Bottom, 9);

        AnnotationItem text = TextItem("AB", 10, 20);
        AnnotationRect textBounds = text.Bounds;
        Assert.Equal(10d, textBounds.X, 9);
        Assert.Equal(20d, textBounds.Y, 9);
        Assert.Equal(49.6d, textBounds.Width, 6);
        Assert.Equal(52d, textBounds.Height, 6);

        AnnotationItem number = NumberItem(100, 100);
        Assert.Equal(30d, ImageAnnotationGeometry.GetNumberRadius(number), 9);
        Assert.Equal(new AnnotationRect(70, 70, 60, 60), number.Bounds);
    }

    // ---------------------------------------------------------------- 命中测试

    [Fact]
    public void HitTest_Rectangle_IncludesStrokeAndTolerance()
    {
        AnnotationItem rect = RectItem(10, 10, 110, 60);
        Assert.True(ImageAnnotationGeometry.HitTest(rect, new AnnotationPoint(60, 35)));
        Assert.True(ImageAnnotationGeometry.HitTest(rect, new AnnotationPoint(60, 62)));
        Assert.False(ImageAnnotationGeometry.HitTest(rect, new AnnotationPoint(60, 63)));
        Assert.True(ImageAnnotationGeometry.HitTest(rect, new AnnotationPoint(60, 63), 2d));
        Assert.False(ImageAnnotationGeometry.HitTest(rect, new AnnotationPoint(0, 35)));
    }

    [Fact]
    public void HitTest_Ellipse_ExcludesRectangleCorners()
    {
        AnnotationItem ellipse = RectItem(10, 10, 110, 60, AnnotationKind.Ellipse);
        Assert.True(ImageAnnotationGeometry.HitTest(ellipse, new AnnotationPoint(60, 35)));
        Assert.True(ImageAnnotationGeometry.HitTest(ellipse, new AnnotationPoint(30, 20)));
        Assert.False(ImageAnnotationGeometry.HitTest(ellipse, new AnnotationPoint(12, 12)));
        Assert.False(ImageAnnotationGeometry.HitTest(ellipse, new AnnotationPoint(60, 70)));
        Assert.True(ImageAnnotationGeometry.HitTest(ellipse, new AnnotationPoint(60, 65), 3d));
        Assert.False(ImageAnnotationGeometry.HitTest(ellipse, new AnnotationPoint(60, 66), 3d));
    }

    [Fact]
    public void HitTest_LineArrowPenAndHighlight_UseDistanceToStroke()
    {
        AnnotationItem line = Shape(AnnotationKind.Line, (0, 0), (100, 0));
        Assert.True(ImageAnnotationGeometry.HitTest(line, new AnnotationPoint(50, 2)));
        Assert.False(ImageAnnotationGeometry.HitTest(line, new AnnotationPoint(50, 3)));
        Assert.True(ImageAnnotationGeometry.HitTest(line, new AnnotationPoint(50, 3), 1d));
        Assert.False(ImageAnnotationGeometry.HitTest(line, new AnnotationPoint(120, 0)));

        AnnotationItem arrow = Shape(AnnotationKind.Arrow, (0, 0), (100, 0));
        Assert.True(ImageAnnotationGeometry.HitTest(arrow, new AnnotationPoint(100, 0)));
        Assert.False(ImageAnnotationGeometry.HitTest(arrow, new AnnotationPoint(50, 3)));

        AnnotationItem pen = Shape(AnnotationKind.Pen, (0, 0), (100, 0), (100, 100));
        Assert.True(ImageAnnotationGeometry.HitTest(pen, new AnnotationPoint(100, 50)));
        Assert.False(ImageAnnotationGeometry.HitTest(pen, new AnnotationPoint(50, 50)));

        AnnotationItem highlight = Shape(AnnotationKind.Highlight, (0, 0), (100, 0));
        Assert.Equal(16d, ImageAnnotationGeometry.GetHighlightWidth(highlight), 9);
        Assert.True(ImageAnnotationGeometry.HitTest(highlight, new AnnotationPoint(50, 7.9)));
        Assert.False(ImageAnnotationGeometry.HitTest(highlight, new AnnotationPoint(50, 9)));
        Assert.True(ImageAnnotationGeometry.HitTest(highlight, new AnnotationPoint(50, 9), 1d));
    }

    [Fact]
    public void HitTest_TextNumberAndPixelRegions()
    {
        AnnotationItem text = TextItem("AB", 10, 20);
        Assert.True(ImageAnnotationGeometry.HitTest(text, new AnnotationPoint(20, 30)));
        Assert.False(ImageAnnotationGeometry.HitTest(text, new AnnotationPoint(80, 30)));
        Assert.True(ImageAnnotationGeometry.HitTest(text, new AnnotationPoint(80, 30), 50d));

        AnnotationItem number = NumberItem(100, 100);
        Assert.True(ImageAnnotationGeometry.HitTest(number, new AnnotationPoint(120, 100)));
        Assert.True(ImageAnnotationGeometry.HitTest(number, new AnnotationPoint(130, 100)));
        Assert.False(ImageAnnotationGeometry.HitTest(number, new AnnotationPoint(131, 100)));

        AnnotationItem mosaic = RectItem(10, 10, 50, 50, AnnotationKind.Mosaic);
        AnnotationItem blur = RectItem(10, 10, 50, 50, AnnotationKind.Blur);
        Assert.True(ImageAnnotationGeometry.HitTest(mosaic, new AnnotationPoint(30, 30)));
        Assert.True(ImageAnnotationGeometry.HitTest(blur, new AnnotationPoint(30, 30)));
        Assert.False(ImageAnnotationGeometry.HitTest(mosaic, new AnnotationPoint(30, 51)));
        Assert.False(ImageAnnotationGeometry.HitTest(Shape(AnnotationKind.Eraser, (0, 0), (10, 10)), new AnnotationPoint(5, 5)));
    }

    // ---------------------------------------------------------------- 文档：添加/校验/序号

    [Fact]
    public void Document_EmptyState_RejectsAddAndUndo()
    {
        var document = new AnnotationDocument();
        Assert.False(document.HasImage);
        Assert.Equal(0, document.Width);
        Assert.Equal(0, document.Height);
        Assert.Empty(document.Items);
        Assert.False(document.CanUndo);
        Assert.False(document.CanRedo);
        Assert.Equal(1, document.NextNumber);
        Assert.Throws<InvalidOperationException>(() => document.Add(RectItem(1, 1, 10, 10)));
        Assert.False(document.Undo());
        Assert.False(document.Redo());
        Assert.False(document.Crop(new AnnotationCropRect(0, 0, 5, 5)));
        Assert.False(document.Clear());
        Assert.ThrowsAny<ArgumentException>(() => new AnnotationDocument(-1, 10));
        Assert.Throws<ArgumentException>(() => new AnnotationDocument(10, 0));
    }

    [Fact]
    public void Add_StoresImmutableCopy_AndSupportsUndoRedo()
    {
        var document = new AnnotationDocument(100, 80);
        AnnotationItem rect = RectItem(10, 10, 50, 50);
        AnnotationItem stored = document.Add(rect);
        Assert.NotSame(rect, stored);
        Assert.Equal(rect.Id, stored.Id);
        Assert.Same(stored, document.Items[0]);
        Assert.Equal(1, document.Count);
        Assert.True(document.CanUndo);
        Assert.False(document.CanRedo);

        AnnotationItem second = document.Add(Shape(AnnotationKind.Pen, (1, 1), (5, 5), (9, 1)));
        Assert.Equal(2, document.Count);
        Assert.True(document.Undo());
        Assert.Single(document.Items);
        Assert.True(document.CanRedo);
        Assert.True(document.Redo());
        Assert.Equal(2, document.Count);
        Assert.Equal(second.Id, document.Items[1].Id);
        Assert.False(document.Redo());

        Assert.True(document.Undo());
        AnnotationItem third = document.Add(Shape(AnnotationKind.Line, (0, 0), (10, 10)));
        Assert.False(document.CanRedo);
        Assert.Equal(2, document.Count);
        Assert.Equal(third.Id, document.Items[1].Id);
    }

    [Fact]
    public void Add_ValidatesKindPointsTextAndStroke()
    {
        var document = new AnnotationDocument(100, 100);
        Assert.Throws<ArgumentNullException>(() => document.Add(null!));
        Assert.Throws<ArgumentException>(() => document.Add(Shape(AnnotationKind.Eraser, (0, 0), (10, 10))));
        Assert.Throws<ArgumentException>(() => document.Add(Shape(AnnotationKind.Crop, (0, 0), (10, 10))));
        Assert.Throws<ArgumentException>(() => document.Add(new AnnotationItem { Kind = AnnotationKind.Rectangle }));
        Assert.Throws<ArgumentException>(() => document.Add(Shape(AnnotationKind.Rectangle, (10, 10), (10, 50))));
        Assert.Throws<ArgumentException>(() => document.Add(Shape(AnnotationKind.Ellipse, (10, 10))));
        Assert.Throws<ArgumentException>(() => document.Add(Shape(AnnotationKind.Line, (10, 10), (10, 10))));
        Assert.Throws<ArgumentException>(() => document.Add(Shape(AnnotationKind.Arrow, (10, 10))));
        Assert.Throws<ArgumentException>(() => document.Add(Shape(AnnotationKind.Pen, (10, 10))));
        Assert.Throws<ArgumentException>(() => document.Add(Shape(AnnotationKind.Highlight, (10, 10))));
        Assert.Throws<ArgumentException>(() => document.Add(TextItem("   ", 10, 10)));
        Assert.Throws<ArgumentException>(() => document.Add(TextItem("A", 10, 10, 0d)));
        Assert.Throws<ArgumentException>(() => document.Add(NumberItem(10, 10, 0d)));
        Assert.Throws<ArgumentException>(() => document.Add(new AnnotationItem { Kind = AnnotationKind.Pen, StrokeWidth = 0d, Points = new[] { new AnnotationPoint(0, 0), new AnnotationPoint(1, 1) } }));
        Assert.Throws<ArgumentException>(() => document.Add(Shape(AnnotationKind.Line, (0, 0), (double.NaN, 5))));
        Assert.Equal(0, document.Count);
        Assert.False(document.CanUndo);
    }

    [Fact]
    public void Number_AutoIncrements_AndFollowsMaxAfterRemovalAndClear()
    {
        var document = new AnnotationDocument(200, 200);
        AnnotationItem first = document.Add(NumberItem(10, 10));
        AnnotationItem second = document.Add(NumberItem(30, 10));
        document.Add(RectItem(0, 0, 20, 20));
        AnnotationItem third = document.Add(NumberItem(50, 10).WithNumber(99));
        Assert.Equal(1, first.Number);
        Assert.Equal(2, second.Number);
        Assert.Equal(3, third.Number);
        Assert.Equal(4, document.NextNumber);

        Assert.True(document.Remove(second.Id));
        Assert.Equal(4, document.NextNumber);
        Assert.True(document.Clear());
        Assert.Equal(1, document.NextNumber);
        Assert.True(document.Undo());
        Assert.Equal(4, document.NextNumber);
        AnnotationItem next = document.Add(NumberItem(70, 10));
        Assert.Equal(4, next.Number);
    }

    // ---------------------------------------------------------------- 文档：删除/撤销栈上限/裁剪

    [Fact]
    public void History_IsLimitedToFiftySteps_BothDirections()
    {
        var document = new AnnotationDocument(100, 100);
        for (int i = 0; i < 60; i++)
        {
            document.Add(NumberItem(10 + i, 10));
        }

        Assert.Equal(50, document.UndoCount);
        Assert.Equal(60, document.Count);
        for (int i = 0; i < 50; i++)
        {
            Assert.True(document.Undo());
        }

        Assert.False(document.Undo());
        Assert.Equal(10, document.Count);
        Assert.Equal(1, document.Items[0].Number);
        Assert.Equal(10, document.Items[9].Number);
        Assert.Equal(50, document.RedoCount);
        for (int i = 0; i < 50; i++)
        {
            Assert.True(document.Redo());
        }

        Assert.False(document.Redo());
        Assert.Equal(60, document.Count);
        Assert.Equal(60, document.Items[59].Number);
    }

    [Fact]
    public void RemoveAndRemoveRange_EachUndoableInOneStep()
    {
        var document = new AnnotationDocument(100, 100);
        AnnotationItem a = document.Add(RectItem(0, 0, 10, 10));
        AnnotationItem b = document.Add(RectItem(20, 20, 30, 30));
        AnnotationItem c = document.Add(RectItem(40, 40, 50, 50));

        Assert.True(document.Remove(b.Id));
        Assert.False(document.Remove(b.Id));
        Assert.Equal(2, document.Count);
        Assert.True(document.Undo());
        Assert.Equal(3, document.Count);
        Assert.Equal(b.Id, document.Items[1].Id);

        Assert.Equal(2, document.RemoveRange(new[] { a.Id, c.Id, Guid.NewGuid() }));
        Assert.Single(document.Items);
        Assert.Equal(0, document.RemoveRange(Array.Empty<Guid>()));
        Assert.True(document.Undo());
        Assert.Equal(3, document.Count);
        Assert.Equal(0, document.RemoveRange(null!));
        Assert.Equal(3, document.Count);
    }

    [Fact]
    public void EraseAt_RemovesTopmostHit_AndCanBeUndone()
    {
        var document = new AnnotationDocument(200, 200);
        AnnotationItem rectangle = document.Add(RectItem(20, 20, 120, 120));
        AnnotationItem ellipse = document.Add(RectItem(30, 30, 110, 110, AnnotationKind.Ellipse));

        AnnotationItem? erased = document.EraseAt(new AnnotationPoint(70, 70));
        Assert.NotNull(erased);
        Assert.Equal(ellipse.Id, erased!.Id);
        Assert.Single(document.Items);
        Assert.Equal(rectangle.Id, document.Items[0].Id);
        Assert.Null(document.EraseAt(new AnnotationPoint(190, 190)));
        Assert.Equal(1, document.Count);

        Assert.True(document.Undo());
        Assert.Equal(2, document.Count);
        Assert.Equal(ellipse.Id, document.Items[1].Id);
        AnnotationItem? hitWithTolerance = document.EraseAt(new AnnotationPoint(120, 125), 10d);
        Assert.NotNull(hitWithTolerance);
    }

    [Fact]
    public void Clear_RemovesOnlyAnnotations_AndIsUndoable()
    {
        var document = new AnnotationDocument(120, 90);
        document.Add(RectItem(1, 1, 20, 20));
        document.Add(NumberItem(30, 30));
        Assert.True(document.Clear());
        Assert.Equal(0, document.Count);
        Assert.Equal(120, document.Width);
        Assert.Equal(90, document.Height);
        Assert.False(document.Clear());
        Assert.True(document.Undo());
        Assert.Equal(2, document.Count);
        Assert.True(document.Redo());
        Assert.Equal(0, document.Count);
    }

    [Fact]
    public void Crop_TranslatesPrunesAndRestoresViaUndoRedo()
    {
        var document = new AnnotationDocument(100, 80);
        AnnotationItem inside = document.Add(RectItem(20, 20, 40, 40));
        AnnotationItem outside = document.Add(RectItem(80, 70, 90, 78));
        AnnotationItem text = document.Add(TextItem("Hi", 15, 15, 20d));
        AnnotationItem line = document.Add(Shape(AnnotationKind.Line, (0, 0), (100, 80)));

        Assert.True(document.Crop(new AnnotationCropRect(10, 15, 50, 40)));
        Assert.Equal(50, document.Width);
        Assert.Equal(40, document.Height);
        Assert.Equal(new AnnotationRect(10, 15, 50, 40), document.SourceRect);
        Assert.Equal(3, document.Count);
        Assert.DoesNotContain(document.Items, i => i.Id == outside.Id);
        Assert.Equal(new AnnotationPoint(10, 5), document.Items[0].Points[0]);
        Assert.Equal(new AnnotationPoint(30, 25), document.Items[0].Points[1]);
        Assert.Equal(new AnnotationPoint(5, 0), document.Items[1].Points[0]);
        Assert.Equal(new AnnotationPoint(-10, -15), document.Items[2].Points[0]);
        Assert.Equal(new AnnotationPoint(90, 65), document.Items[2].Points[1]);
        Assert.Equal(inside.Id, document.Items[0].Id);
        Assert.Equal(text.Id, document.Items[1].Id);

        Assert.True(document.Undo());
        Assert.Equal(100, document.Width);
        Assert.Equal(80, document.Height);
        Assert.Equal(new AnnotationRect(0, 0, 100, 80), document.SourceRect);
        Assert.Equal(4, document.Count);
        Assert.Equal(new AnnotationPoint(20, 20), document.Items[0].Points[0]);
        Assert.Equal(new AnnotationPoint(80, 70), document.Items[1].Points[0]);
        Assert.True(document.Redo());
        Assert.Equal(50, document.Width);
        Assert.Equal(3, document.Count);
        Assert.Equal(line.Id, document.Items[2].Id);
    }

    [Fact]
    public void Crop_ClampsRequests_AccumulatesSourceRect_AndIgnoresNoOps()
    {
        var document = new AnnotationDocument(100, 100);
        Assert.False(document.Crop(new AnnotationCropRect(0, 0, 100, 100)));
        Assert.False(document.Crop(new AnnotationCropRect(200, 200, 10, 10)));
        Assert.False(document.Crop(new AnnotationCropRect(-50, -50, 10, 10)));
        Assert.False(document.CanUndo);

        Assert.True(document.Crop(new AnnotationCropRect(10, 20, 60, 50)));
        Assert.Equal(new AnnotationRect(10, 20, 60, 50), document.SourceRect);
        Assert.True(document.Crop(new AnnotationCropRect(5, 5, 30, 20)));
        Assert.Equal(30, document.Width);
        Assert.Equal(20, document.Height);
        Assert.Equal(new AnnotationRect(15, 25, 30, 20), document.SourceRect);
        Assert.Equal(2, document.UndoCount);
        Assert.True(document.Undo());
        Assert.Equal(new AnnotationRect(10, 20, 60, 50), document.SourceRect);
        Assert.True(document.Undo());
        Assert.Equal(new AnnotationRect(0, 0, 100, 100), document.SourceRect);

        Assert.True(document.Crop(new AnnotationCropRect(80, 60, 100, 100)));
        Assert.Equal(20, document.Width);
        Assert.Equal(40, document.Height);
        Assert.Equal(new AnnotationRect(80, 60, 20, 40), document.SourceRect);
        Assert.False(document.Crop(new AnnotationCropRect(0, 0, 0, 10)));
    }

    [Fact]
    public void SetImage_ResetsAnnotationsAndHistory_AndChangedFires()
    {
        var document = new AnnotationDocument(100, 100);
        int events = 0;
        document.Changed += (_, _) => events++;
        document.Add(RectItem(0, 0, 10, 10));
        Assert.Equal(1, events);
        Assert.True(document.Undo());
        Assert.Equal(2, events);
        Assert.True(document.Redo());
        Assert.Equal(3, events);
        Assert.True(document.Crop(new AnnotationCropRect(0, 0, 50, 50)));
        Assert.Equal(4, events);
        Assert.True(document.Clear());
        Assert.Equal(5, events);

        document.SetImage(30, 20);
        Assert.Equal(6, events);
        Assert.Equal(30, document.Width);
        Assert.Equal(20, document.Height);
        Assert.Empty(document.Items);
        Assert.False(document.CanUndo);
        Assert.False(document.CanRedo);
        Assert.Equal(new AnnotationRect(0, 0, 30, 20), document.SourceRect);
        Assert.Throws<ArgumentException>(() => document.SetImage(0, 0));
        Assert.ThrowsAny<ArgumentException>(() => document.SetImage(-1, 10));

        document.ClearImage();
        Assert.False(document.HasImage);
        Assert.False(document.CanUndo);
    }

    // ---------------------------------------------------------------- 马赛克 / 模糊像素算法

    [Fact]
    public void Mosaic_MatchesNaiveReference_AndDoesNotModifySource()
    {
        const int width = 9;
        const int height = 7;
        byte[] source = MakePattern(width, height);
        byte[] original = (byte[])source.Clone();
        var region = new AnnotationCropRect(1, 2, 6, 4);
        const int block = 3;
        byte[] patch = ImageAnnotationRaster.CreateMosaicPatch(source, width, height, region, block);
        Assert.Equal(region.Width * region.Height * 4, patch.Length);
        Assert.Equal(original, source);

        for (int y = 0; y < region.Height; y++)
        {
            for (int x = 0; x < region.Width; x++)
            {
                int blockX = (x / block) * block;
                int blockY = (y / block) * block;
                int xEnd = Math.Min(region.Width, blockX + block);
                int yEnd = Math.Min(region.Height, blockY + block);
                long count = (long)(xEnd - blockX) * (yEnd - blockY);
                for (int channel = 0; channel < 4; channel++)
                {
                    long sum = 0;
                    for (int sy = blockY; sy < yEnd; sy++)
                    {
                        for (int sx = blockX; sx < xEnd; sx++)
                        {
                            sum += original[(((region.Y + sy) * width) + region.X + sx) * 4 + channel];
                        }
                    }

                    byte expected = (byte)((sum + (count / 2)) / count);
                    Assert.Equal(expected, patch[((y * region.Width) + x) * 4 + channel]);
                }
            }
        }
    }

    [Fact]
    public void Mosaic_BlockSizeOne_ReturnsExactRegionCopy()
    {
        byte[] source = MakePattern(5, 4, 99);
        var region = new AnnotationCropRect(1, 1, 3, 2);
        byte[] patch = ImageAnnotationRaster.CreateMosaicPatch(source, 5, 4, region, 1);
        for (int y = 0; y < region.Height; y++)
        {
            int sourceStart = (((region.Y + y) * 5) + region.X) * 4;
            int patchStart = y * region.Width * 4;
            Assert.Equal(source.Skip(sourceStart).Take(region.Width * 4), patch.Skip(patchStart).Take(region.Width * 4));
        }
    }

    [Fact]
    public void Blur_ConstantImageStaysUnchanged_AndRadiusZeroCopiesRegion()
    {
        byte[] source = new byte[8 * 6 * 4];
        for (int i = 0; i < source.Length; i += 4)
        {
            source[i] = 10;
            source[i + 1] = 20;
            source[i + 2] = 30;
            source[i + 3] = 255;
        }

        byte[] patch = ImageAnnotationRaster.CreateBlurPatch(source, 8, 6, new AnnotationCropRect(0, 0, 8, 6), 2);
        Assert.Equal(8 * 6 * 4, patch.Length);
        for (int i = 0; i < patch.Length; i += 4)
        {
            Assert.Equal(10, patch[i]);
            Assert.Equal(20, patch[i + 1]);
            Assert.Equal(30, patch[i + 2]);
            Assert.Equal(255, patch[i + 3]);
        }

        byte[] copy = ImageAnnotationRaster.CreateBlurPatch(source, 8, 6, new AnnotationCropRect(2, 1, 3, 2), 0);
        Assert.Equal(3 * 2 * 4, copy.Length);
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 3; x++)
            {
                int sourceOffset = (((1 + y) * 8) + 2 + x) * 4;
                int patchOffset = ((y * 3) + x) * 4;
                Assert.Equal(source[sourceOffset], copy[patchOffset]);
                Assert.Equal(source[sourceOffset + 2], copy[patchOffset + 2]);
            }
        }
    }

    [Fact]
    public void Blur_RadiusOne_OnImpulse_MatchesExpectedBoxAverage()
    {
        const int width = 5;
        const int height = 5;
        byte[] source = new byte[width * height * 4];
        int center = (((2 * width) + 2) * 4);
        source[center] = 255;
        source[center + 3] = 255;
        byte[] patch = ImageAnnotationRaster.CreateBlurPatch(source, width, height, new AnnotationCropRect(0, 0, width, height), 1);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = ((y * width) + x) * 4;
                bool inCenter = x >= 1 && x <= 3 && y >= 1 && y <= 3;
                if (inCenter)
                {
                    Assert.Equal(28, patch[offset]);
                    Assert.Equal(28, patch[offset + 3]);
                }
                else
                {
                    Assert.Equal(0, patch[offset]);
                    Assert.Equal(0, patch[offset + 3]);
                }
            }
        }
    }

    [Fact]
    public void Blur_MatchesNaiveBoxAverage_WithinRoundingTolerance()
    {
        const int width = 9;
        const int height = 7;
        const int radius = 2;
        byte[] source = MakePattern(width, height, 5);
        byte[] original = (byte[])source.Clone();
        var region = new AnnotationCropRect(1, 2, 6, 4);
        byte[] patch = ImageAnnotationRaster.CreateBlurPatch(source, width, height, region, radius);
        Assert.Equal(region.Width * region.Height * 4, patch.Length);
        Assert.Equal(original, source);

        int window = (radius * 2) + 1;
        int count = window * window;
        for (int y = 0; y < region.Height; y++)
        {
            for (int x = 0; x < region.Width; x++)
            {
                for (int channel = 0; channel < 4; channel++)
                {
                    int sum = 0;
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        int sy = Math.Clamp(y + dy, 0, region.Height - 1);
                        for (int dx = -radius; dx <= radius; dx++)
                        {
                            int sx = Math.Clamp(x + dx, 0, region.Width - 1);
                            sum += original[(((region.Y + sy) * width) + region.X + sx) * 4 + channel];
                        }
                    }

                    int expected = (sum + (count / 2)) / count;
                    int actual = patch[((y * region.Width) + x) * 4 + channel];
                    Assert.InRange(Math.Abs(expected - actual), 0, 1);
                }
            }
        }
    }

    [Fact]
    public void Raster_RejectsInvalidRegionsAndShortBuffers()
    {
        byte[] source = MakePattern(4, 4);
        Assert.Throws<ArgumentException>(() => ImageAnnotationRaster.CreateMosaicPatch(source, 4, 4, new AnnotationCropRect(0, 0, 0, 2), 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageAnnotationRaster.CreateMosaicPatch(source, 4, 4, new AnnotationCropRect(3, 0, 2, 2), 2));
        Assert.Throws<ArgumentException>(() => ImageAnnotationRaster.CreateBlurPatch(source.AsSpan(0, 8), 4, 4, new AnnotationCropRect(0, 0, 4, 4), 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageAnnotationRaster.CreateBlurPatch(source, 4, 4, new AnnotationCropRect(-1, 0, 2, 2), 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageAnnotationRaster.CreateBlurPatch(source, 0, 4, new AnnotationCropRect(0, 0, 1, 1), 1));
    }
}
