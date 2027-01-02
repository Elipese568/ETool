namespace EliTool.Core.Imaging;

/// <summary>
/// 图片在画布控件中的等比居中布局结果：Scale 是“显示 DIP / 源像素”，Offset 是显示 DIP 偏移。
/// 指针位置与画布绘制都使用同一份布局，因此高 DPI 下不会出现点击偏移。
/// </summary>
public readonly record struct AnnotationViewportFit(double Scale, double OffsetX, double OffsetY)
{
    public bool IsValid => Scale > 0d && double.IsFinite(Scale) && double.IsFinite(OffsetX) && double.IsFinite(OffsetY);

    public double Width(int imageWidth) => imageWidth * Scale;

    public double Height(int imageHeight) => imageHeight * Scale;

    /// <summary>显示坐标是否落在图片可见区域内（留边与图片外的点击不算）。</summary>
    public bool IsInside(double viewportX, double viewportY, int imageWidth, int imageHeight)
    {
        if (!IsValid || imageWidth <= 0 || imageHeight <= 0)
        {
            return false;
        }

        double right = OffsetX + (imageWidth * Scale);
        double bottom = OffsetY + (imageHeight * Scale);
        return viewportX >= OffsetX && viewportX <= right && viewportY >= OffsetY && viewportY <= bottom;
    }

    /// <summary>把显示坐标（DIP）换算为源图像素坐标，并夹取到 [0, Width] × [0, Height]（指针拖出画布时仍可继续画到边缘）。</summary>
    public AnnotationPoint ToImage(double viewportX, double viewportY, int imageWidth, int imageHeight)
    {
        if (!IsValid)
        {
            return default;
        }

        double x = (viewportX - OffsetX) / Scale;
        double y = (viewportY - OffsetY) / Scale;
        return new AnnotationPoint(
            Math.Clamp(x, 0d, Math.Max(0, imageWidth)),
            Math.Clamp(y, 0d, Math.Max(0, imageHeight)));
    }

    public AnnotationPoint ToViewport(AnnotationPoint imagePoint) =>
        new(OffsetX + (imagePoint.X * Scale), OffsetY + (imagePoint.Y * Scale));
}

/// <summary>
/// T14 图片标注的纯几何：包围盒、命中测试、箭头头部、裁剪取整、画布适配与坐标映射。
/// 所有坐标均以源图像素为单位；显示缩放只在 <see cref="AnnotationViewportFit"/> 中处理。
/// </summary>
public static class ImageAnnotationGeometry
{
    public const double MinimumStrokeWidth = 2d;

    public const double MaximumStrokeWidth = 24d;

    /// <summary>高亮线的可见宽度倍率：高亮使用比画笔更宽的半透明描边。</summary>
    public const double HighlightWidthMultiplier = 4d;

    public const double TextLineHeightFactor = 1.3d;

    /// <summary>把图片等比居中适配到显示区域（DIP）。参数非法时返回 Scale = 0 的无效结果。</summary>
    public static AnnotationViewportFit FitImageToViewport(
        int imageWidth,
        int imageHeight,
        double viewportWidth,
        double viewportHeight,
        double padding = 0d)
    {
        if (imageWidth <= 0 || imageHeight <= 0)
        {
            return default;
        }

        if (!double.IsFinite(viewportWidth) || !double.IsFinite(viewportHeight) || viewportWidth <= 0d || viewportHeight <= 0d)
        {
            return default;
        }

        double safePadding = double.IsFinite(padding) ? Math.Max(0d, padding) : 0d;
        double availableWidth = viewportWidth - (safePadding * 2d);
        double availableHeight = viewportHeight - (safePadding * 2d);
        if (availableWidth <= 0d || availableHeight <= 0d)
        {
            return default;
        }

        double scale = Math.Min(availableWidth / imageWidth, availableHeight / imageHeight);
        if (!double.IsFinite(scale) || scale <= 0d)
        {
            return default;
        }

        double offsetX = (viewportWidth - (imageWidth * scale)) / 2d;
        double offsetY = (viewportHeight - (imageHeight * scale)) / 2d;
        return new AnnotationViewportFit(scale, offsetX, offsetY);
    }

    /// <summary>由拖动的起止点构造矩形（自动规范化为左上角 + 非负宽高）。</summary>
    public static AnnotationRect RectFromDrag(AnnotationPoint start, AnnotationPoint end) =>
        AnnotationRect.FromPoints(start, end);

    /// <summary>把任意矩形夹取到文档范围内；完全在外或非有限时返回空矩形。</summary>
    public static AnnotationRect ClampRect(AnnotationRect rect, int width, int height)
    {
        if (!rect.IsFinite || width <= 0 || height <= 0)
        {
            return default;
        }

        double left = Math.Clamp(Math.Min(rect.Left, rect.Right), 0d, width);
        double top = Math.Clamp(Math.Min(rect.Top, rect.Bottom), 0d, height);
        double right = Math.Clamp(Math.Max(rect.Left, rect.Right), 0d, width);
        double bottom = Math.Clamp(Math.Max(rect.Top, rect.Bottom), 0d, height);
        if (right <= left || bottom <= top)
        {
            return default;
        }

        return new AnnotationRect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// 把拖出的裁剪框规范化为整数像素并夹取到当前文档范围：左/上向下取整、右/下向上取整。
    /// 结果为空表示没有可裁剪的交集；结果等于整张图时调用方应视为无变化。
    /// </summary>
    public static AnnotationCropRect ClampCrop(AnnotationRect requested, int width, int height)
    {
        if (!requested.IsFinite || width <= 0 || height <= 0)
        {
            return default;
        }

        double minX = Math.Min(requested.Left, requested.Right);
        double minY = Math.Min(requested.Top, requested.Bottom);
        double maxX = Math.Max(requested.Left, requested.Right);
        double maxY = Math.Max(requested.Top, requested.Bottom);
        int left = (int)Math.Clamp(Math.Floor(minX), 0d, width);
        int top = (int)Math.Clamp(Math.Floor(minY), 0d, height);
        int right = (int)Math.Clamp(Math.Ceiling(maxX), 0d, width);
        int bottom = (int)Math.Clamp(Math.Ceiling(maxY), 0d, height);
        if (right <= left || bottom <= top)
        {
            return default;
        }

        return new AnnotationCropRect(left, top, right - left, bottom - top);
    }

    /// <summary>马赛克块边长（源图像素）：线宽 2–24 映射为 4–48 像素。</summary>
    public static int GetMosaicBlockSize(double strokeWidth) =>
        (int)Math.Clamp(Math.Round(strokeWidth * 2d), 4d, 64d);

    /// <summary>盒式模糊半径（源图像素）：线宽 2–24 映射为 1–12 像素。</summary>
    public static int GetBlurRadius(double strokeWidth) =>
        (int)Math.Clamp(Math.Round(strokeWidth / 2d), 1d, 24d);

    /// <summary>按图片短边给出默认可读字号（源图像素），范围 16–96。</summary>
    public static double GetDefaultFontSize(int imageWidth, int imageHeight)
    {
        int minEdge = Math.Min(imageWidth, imageHeight);
        if (minEdge <= 0)
        {
            return 24d;
        }

        return Math.Clamp(Math.Round(minEdge / 20d), 16d, 96d);
    }

    public static double GetArrowHeadLength(double strokeWidth) =>
        Math.Max(12d, Math.Max(1d, strokeWidth) * 4d);

    public static double GetHighlightWidth(AnnotationItem item) => item.StrokeWidth * HighlightWidthMultiplier;

    /// <summary>序号圆形的半径（源图像素），随字号变化。</summary>
    public static double GetNumberRadius(AnnotationItem item) => Math.Max(10d, item.FontSize * 0.75d);

    /// <summary>粗略估算单行文字宽度：中日韩等宽字符按 1 个字号，其余按 0.62 个字号。</summary>
    public static double EstimateTextWidth(string text, double fontSize)
    {
        if (string.IsNullOrEmpty(text) || fontSize <= 0d)
        {
            return 0d;
        }

        double units = 0d;
        foreach (char c in text)
        {
            if (c == '\r' || c == '\n')
            {
                continue;
            }

            units += c >= 0x2E80 ? 1d : 0.62d;
        }

        return units * fontSize;
    }

    /// <summary>取矩形类标注（矩形/椭圆/马赛克/模糊）的矩形；其他类型返回空矩形。</summary>
    public static bool TryGetRect(AnnotationItem item, out AnnotationRect rect)
    {
        rect = default;
        if (item is null || item.Points is null || item.Points.Count < 2)
        {
            return false;
        }

        switch (item.Kind)
        {
            case AnnotationKind.Rectangle:
            case AnnotationKind.Ellipse:
            case AnnotationKind.Mosaic:
            case AnnotationKind.Blur:
                rect = AnnotationRect.FromPoints(item.Points[0], item.Points[item.Points.Count - 1]);
                return true;
            default:
                return false;
        }
    }

    /// <summary>当前标注的可见包围盒（含描边、箭头头部、文字估算宽度等外扩）。</summary>
    public static AnnotationRect GetBounds(AnnotationItem item)
    {
        if (item is null)
        {
            throw new ArgumentNullException(nameof(item));
        }

        IReadOnlyList<AnnotationPoint> points = item.Points;
        if (points is null || points.Count == 0)
        {
            return default;
        }

        double halfStroke = Math.Max(0d, item.StrokeWidth) / 2d;
        switch (item.Kind)
        {
            case AnnotationKind.Rectangle:
            case AnnotationKind.Ellipse:
                return GetRectFromPoints(points).Inflate(halfStroke);
            case AnnotationKind.Mosaic:
            case AnnotationKind.Blur:
                return GetRectFromPoints(points);
            case AnnotationKind.Line:
                return GetPointBounds(points).Inflate(halfStroke);
            case AnnotationKind.Arrow:
                return GetPointBounds(points).Inflate(Math.Max(halfStroke, GetArrowHeadLength(item.StrokeWidth)));
            case AnnotationKind.Pen:
                return GetPointBounds(points).Inflate(halfStroke);
            case AnnotationKind.Highlight:
                return GetPointBounds(points).Inflate(GetHighlightWidth(item) / 2d);
            case AnnotationKind.Text:
                return new AnnotationRect(
                    points[0].X,
                    points[0].Y,
                    EstimateTextWidth(item.Text, item.FontSize),
                    Math.Max(0d, item.FontSize) * TextLineHeightFactor);
            case AnnotationKind.Number:
            {
                double radius = GetNumberRadius(item);
                return new AnnotationRect(points[0].X - radius, points[0].Y - radius, radius * 2d, radius * 2d);
            }
            default:
                return default;
        }
    }

    /// <summary>
    /// 命中测试（用于橡皮擦）：点在标注的可见范围内（含 tolerance 的外扩）。
    /// 矩形/椭圆/文字/序号/马赛克/模糊命中内部也算命中；线、箭头、画笔按到折线的距离判定。
    /// </summary>
    public static bool HitTest(AnnotationItem item, AnnotationPoint point, double tolerance = 0d)
    {
        if (item is null)
        {
            throw new ArgumentNullException(nameof(item));
        }

        if (!point.IsFinite)
        {
            return false;
        }

        IReadOnlyList<AnnotationPoint> points = item.Points;
        if (points is null || points.Count == 0)
        {
            return false;
        }

        double pad = double.IsFinite(tolerance) ? Math.Max(0d, tolerance) : 0d;
        double halfStroke = Math.Max(0d, item.StrokeWidth) / 2d;
        switch (item.Kind)
        {
            case AnnotationKind.Rectangle:
                return GetRectFromPoints(points).Inflate(pad + halfStroke).Contains(point);
            case AnnotationKind.Ellipse:
            {
                AnnotationRect rect = GetRectFromPoints(points);
                double rx = (rect.Width / 2d) + pad + halfStroke;
                double ry = (rect.Height / 2d) + pad + halfStroke;
                if (rx <= 0d || ry <= 0d)
                {
                    return false;
                }

                double dx = (point.X - rect.CenterX) / rx;
                double dy = (point.Y - rect.CenterY) / ry;
                return (dx * dx) + (dy * dy) <= 1d;
            }
            case AnnotationKind.Mosaic:
            case AnnotationKind.Blur:
                return GetRectFromPoints(points).Inflate(pad).Contains(point);
            case AnnotationKind.Line:
            case AnnotationKind.Arrow:
                return DistanceToSegment(point, points[0], points[points.Count - 1]) <= pad + halfStroke;
            case AnnotationKind.Pen:
                return DistanceToPolyline(point, points) <= pad + halfStroke;
            case AnnotationKind.Highlight:
                return DistanceToPolyline(point, points) <= pad + (GetHighlightWidth(item) / 2d);
            case AnnotationKind.Text:
                return GetBounds(item).Inflate(pad).Contains(point);
            case AnnotationKind.Number:
                return Distance(point, points[0]) <= GetNumberRadius(item) + pad;
            default:
                return false;
        }
    }

    /// <summary>箭头头部两条翼线的端点：从终点向后、与箭杆成 ±30°，长度随线宽（12–96 像素）。</summary>
    public static void GetArrowHead(
        AnnotationPoint start,
        AnnotationPoint end,
        double strokeWidth,
        out AnnotationPoint left,
        out AnnotationPoint right)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double length = Math.Sqrt((dx * dx) + (dy * dy));
        if (!double.IsFinite(length) || length < 1e-6)
        {
            left = end;
            right = end;
            return;
        }

        double headLength = Math.Min(GetArrowHeadLength(strokeWidth), length * 0.9d);
        double baseAngle = Math.Atan2(dy, dx);
        const double spread = Math.PI / 6d;
        left = new AnnotationPoint(
            end.X - (headLength * Math.Cos(baseAngle - spread)),
            end.Y - (headLength * Math.Sin(baseAngle - spread)));
        right = new AnnotationPoint(
            end.X - (headLength * Math.Cos(baseAngle + spread)),
            end.Y - (headLength * Math.Sin(baseAngle + spread)));
    }

    public static double Distance(AnnotationPoint a, AnnotationPoint b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    /// <summary>点到线段的最短距离。</summary>
    public static double DistanceToSegment(AnnotationPoint point, AnnotationPoint start, AnnotationPoint end)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double lengthSquared = (dx * dx) + (dy * dy);
        if (lengthSquared <= 1e-12d)
        {
            return Distance(point, start);
        }

        double t = (((point.X - start.X) * dx) + ((point.Y - start.Y) * dy)) / lengthSquared;
        t = Math.Clamp(t, 0d, 1d);
        AnnotationPoint projection = new(start.X + (dx * t), start.Y + (dy * t));
        return Distance(point, projection);
    }

    /// <summary>点到折线的最短距离；只有一个点时退化为点到点距离。</summary>
    public static double DistanceToPolyline(AnnotationPoint point, IReadOnlyList<AnnotationPoint> points)
    {
        if (points is null || points.Count == 0)
        {
            return double.PositiveInfinity;
        }

        if (points.Count == 1)
        {
            return Distance(point, points[0]);
        }

        double best = double.PositiveInfinity;
        for (int i = 1; i < points.Count; i++)
        {
            double distance = DistanceToSegment(point, points[i - 1], points[i]);
            if (distance < best)
            {
                best = distance;
            }
        }

        return best;
    }

    private static AnnotationRect GetRectFromPoints(IReadOnlyList<AnnotationPoint> points) =>
        AnnotationRect.FromPoints(points[0], points[points.Count - 1]);

    private static AnnotationRect GetPointBounds(IReadOnlyList<AnnotationPoint> points)
    {
        double left = points[0].X;
        double top = points[0].Y;
        double right = left;
        double bottom = top;
        for (int i = 1; i < points.Count; i++)
        {
            AnnotationPoint point = points[i];
            if (point.X < left)
            {
                left = point.X;
            }
            else if (point.X > right)
            {
                right = point.X;
            }

            if (point.Y < top)
            {
                top = point.Y;
            }
            else if (point.Y > bottom)
            {
                bottom = point.Y;
            }
        }

        return new AnnotationRect(left, top, right - left, bottom - top);
    }
}
