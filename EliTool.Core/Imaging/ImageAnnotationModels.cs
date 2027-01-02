namespace EliTool.Core.Imaging;

/// <summary>
/// T14 图片标注的 12 种核心工具。
/// <see cref="Eraser"/> 与 <see cref="Crop"/> 是文档级操作，不会作为 <see cref="AnnotationItem"/> 保存；
/// 其余 10 种以不可变标注项的形式进入 <see cref="AnnotationDocument"/>。
/// </summary>
public enum AnnotationKind
{
    Rectangle,
    Ellipse,
    Line,
    Arrow,
    Pen,
    Text,
    Number,
    Highlight,
    Mosaic,
    Blur,
    Eraser,
    Crop
}

/// <summary>源图像素坐标系中的一个点（原点在左上角，X 向右、Y 向下；单位是源图像素，不是显示 DIP）。</summary>
public readonly record struct AnnotationPoint(double X, double Y)
{
    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y);

    public AnnotationPoint Translate(double dx, double dy) => new(X + dx, Y + dy);

    public override string ToString() => FormattableString.Invariant($"({X:0.##}, {Y:0.##})");
}

/// <summary>轴对齐矩形（X/Y 为左上角，Width/Height 必须为非负才是有效区域）。</summary>
public readonly record struct AnnotationRect(double X, double Y, double Width, double Height)
{
    public double Left => X;

    public double Top => Y;

    public double Right => X + Width;

    public double Bottom => Y + Height;

    public double CenterX => X + (Width / 2d);

    public double CenterY => Y + (Height / 2d);

    public bool IsEmpty => Width <= 0d || Height <= 0d;

    public bool IsFinite =>
        double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Width) && double.IsFinite(Height);

    public static AnnotationRect FromPoints(AnnotationPoint a, AnnotationPoint b)
    {
        double left = Math.Min(a.X, b.X);
        double top = Math.Min(a.Y, b.Y);
        return new AnnotationRect(left, top, Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
    }

    public static AnnotationRect FromPoints(AnnotationPoint a, AnnotationPoint b, AnnotationPoint c, AnnotationPoint d)
    {
        double left = Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X));
        double top = Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y));
        double right = Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X));
        double bottom = Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y));
        return new AnnotationRect(left, top, right - left, bottom - top);
    }

    public bool Contains(AnnotationPoint point) =>
        point.X >= Left && point.X <= Right && point.Y >= Top && point.Y <= Bottom;

    public AnnotationRect Translate(double dx, double dy) => new(X + dx, Y + dy, Width, Height);

    public AnnotationRect Inflate(double amount) => new(X - amount, Y - amount, Width + (amount * 2d), Height + (amount * 2d));

    public bool Intersects(AnnotationRect other) =>
        !IsEmpty && !other.IsEmpty && Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;

    public AnnotationRect Intersect(AnnotationRect other)
    {
        double left = Math.Max(Left, other.Left);
        double top = Math.Max(Top, other.Top);
        double right = Math.Min(Right, other.Right);
        double bottom = Math.Min(Bottom, other.Bottom);
        return right <= left || bottom <= top ? default : new AnnotationRect(left, top, right - left, bottom - top);
    }
}

/// <summary>整数像素矩形：用于裁剪区域与像素处理区域，半开区间 [X, X+Width) × [Y, Y+Height)。</summary>
public readonly record struct AnnotationCropRect(int X, int Y, int Width, int Height)
{
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public AnnotationRect ToRect() => new(X, Y, Width, Height);

    public override string ToString() => FormattableString.Invariant($"{Width} × {Height} @ ({X}, {Y})");
}

/// <summary>标注颜色（直通道 sRGB，0–255）。Core 不引用 WinUI，因此单独定义；界面层再转换为 Windows.UI.Color。</summary>
public readonly record struct AnnotationColor(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>打包为 0xAARRGGBB。</summary>
    public uint ToArgb() => ((uint)A << 24) | ((uint)R << 16) | ((uint)G << 8) | B;

    public string ToHex() => FormattableString.Invariant($"#{R:X2}{G:X2}{B:X2}");

    public AnnotationColor WithAlpha(byte alpha) => new(R, G, B, alpha);
}

/// <summary>工具栏可选颜色：中文名、HEX 文本与颜色值。</summary>
public sealed class AnnotationColorOption
{
    public AnnotationColorOption(string name, AnnotationColor color)
    {
        Name = name ?? string.Empty;
        Color = color;
    }

    public string Name { get; }

    public AnnotationColor Color { get; }

    public string Hex => Color.ToHex();

    public string DisplayText => $"{Name} {Hex}";
}

/// <summary>工具栏固定调色板：红、琥珀、青绿、蓝、紫、白、黑 7 色（顺序稳定，供界面与测试共用）。</summary>
public static class AnnotationPalette
{
    public static IReadOnlyList<AnnotationColorOption> Colors { get; } = new AnnotationColorOption[]
    {
        new("红", new AnnotationColor(0xE5, 0x39, 0x35)),
        new("琥珀", new AnnotationColor(0xF9, 0xA8, 0x25)),
        new("青绿", new AnnotationColor(0x00, 0xA8, 0x84)),
        new("蓝", new AnnotationColor(0x1E, 0x88, 0xE5)),
        new("紫", new AnnotationColor(0x8E, 0x24, 0xAA)),
        new("白", new AnnotationColor(0xFF, 0xFF, 0xFF)),
        new("黑", new AnnotationColor(0x00, 0x00, 0x00))
    };

    /// <summary>按颜色名取颜色；找不到时返回红色（不抛异常，便于容错）。</summary>
    public static AnnotationColor Find(string name)
    {
        foreach (AnnotationColorOption option in Colors)
        {
            if (string.Equals(option.Name, name, StringComparison.Ordinal))
            {
                return option.Color;
            }
        }

        return Colors[0].Color;
    }
}

/// <summary>
/// 一个不可变的标注项。坐标、线宽、字号均以源图像素为单位；显示缩放只在渲染时通过矩阵完成。
/// <see cref="Points"/> 的含义：
/// 矩形 / 椭圆 / 马赛克 / 模糊 取首尾两点为对角；直线 / 箭头取首尾两点；
/// 画笔 / 高亮是折线顶点；文字取左上角一点；序号取圆心一点。
/// </summary>
public sealed class AnnotationItem
{
    public AnnotationItem()
    {
    }

    private AnnotationItem(AnnotationItem other, int number)
    {
        Id = other.Id;
        Kind = other.Kind;
        Color = other.Color;
        StrokeWidth = other.StrokeWidth;
        Points = other.Points;
        Text = other.Text;
        FontSize = other.FontSize;
        Number = number;
    }

    /// <summary>稳定标识：撤销/重做与渲染缓存（马赛克/模糊贴片）用它关联同一条标注。</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    public AnnotationKind Kind { get; init; }

    public AnnotationColor Color { get; init; } = new(0xE5, 0x39, 0x35);

    /// <summary>线宽（源图像素）。文字与序号不使用它；马赛克/模糊由它换算块大小与模糊半径。</summary>
    public double StrokeWidth { get; init; } = 4d;

    public IReadOnlyList<AnnotationPoint> Points { get; init; } = Array.Empty<AnnotationPoint>();

    /// <summary>文字内容（仅 <see cref="AnnotationKind.Text"/> 使用）。</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>字号（源图像素），文字与序号使用。</summary>
    public double FontSize { get; init; }

    /// <summary>序号（仅 <see cref="AnnotationKind.Number"/> 使用）；由文档在添加时自动分配。</summary>
    public int Number { get; init; }

    /// <summary>当前几何包围盒（源图像素，包含描边等可见外扩）。</summary>
    public AnnotationRect Bounds => ImageAnnotationGeometry.GetBounds(this);

    /// <summary>复制一份（点集合也复制），Id 保持不变。</summary>
    public AnnotationItem Clone() => new(this, Number);

    /// <summary>复制一份并替换序号，Id 保持不变。</summary>
    public AnnotationItem WithNumber(int number) => new(this, number);

    /// <summary>整体平移（裁剪时使用），Id、序号与样式保持不变。</summary>
    public AnnotationItem Translate(double dx, double dy)
    {
        if (dx == 0d && dy == 0d)
        {
            return Clone();
        }

        AnnotationPoint[] points = new AnnotationPoint[Points.Count];
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = Points[i].Translate(dx, dy);
        }

        return new AnnotationItem
        {
            Id = Id,
            Kind = Kind,
            Color = Color,
            StrokeWidth = StrokeWidth,
            Points = points,
            Text = Text,
            FontSize = FontSize,
            Number = Number
        };
    }
}
