namespace EliTool.Core.Color;

/// <summary>
/// 直通道（非预乘 alpha）的 sRGB 颜色，各通道取值 0–255。
/// 这是 T10 页面各处的统一颜色模型：手工输入、图片取色和八种格式文本都围绕它往返。
/// </summary>
public readonly struct RgbaColor : IEquatable<RgbaColor>
{
    public RgbaColor(byte red, byte green, byte blue, byte alpha = 255)
    {
        R = red;
        G = green;
        B = blue;
        A = alpha;
    }

    public byte R { get; }

    public byte G { get; }

    public byte B { get; }

    /// <summary>不透明度：0 为完全透明，255 为完全不透明。</summary>
    public byte A { get; }

    public static RgbaColor White => new(255, 255, 255);

    public static RgbaColor Black => new(0, 0, 0);

    /// <summary>把颜色打包为 0xRRGGBBAA（R 在最高字节，A 在最低字节）。</summary>
    public uint ToPackedRgba() =>
        ((uint)R << 24) | ((uint)G << 16) | ((uint)B << 8) | A;

    /// <summary>从 0xRRGGBBAA 形式还原颜色。</summary>
    public static RgbaColor FromPackedRgba(uint value) =>
        new((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    public bool Equals(RgbaColor other) =>
        R == other.R && G == other.G && B == other.B && A == other.A;

    public override bool Equals(object obj) => obj is RgbaColor other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(R, G, B, A);

    public static bool operator ==(RgbaColor left, RgbaColor right) => left.Equals(right);

    public static bool operator !=(RgbaColor left, RgbaColor right) => !left.Equals(right);

    public override string ToString() => $"Rgba({R}, {G}, {B}, {A})";
}

/// <summary>HSL 分量：Hue 为 0–360 度，Saturation / Lightness 为 0–100（百分比数值，不带 %）。</summary>
public readonly record struct ColorHsl(double Hue, double Saturation, double Lightness);

/// <summary>HSV 分量：Hue 为 0–360 度，Saturation / Value 为 0–100（百分比数值）。</summary>
public readonly record struct ColorHsv(double Hue, double Saturation, double Value);

/// <summary>CMYK 分量，四个值均为 0–100（百分比数值，不带 %）。</summary>
public readonly record struct ColorCmyk(double Cyan, double Magenta, double Yellow, double Key);
