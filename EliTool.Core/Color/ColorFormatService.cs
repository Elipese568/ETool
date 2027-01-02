using System.Globalization;

namespace EliTool.Core.Color;

/// <summary>T10 的八种颜色文本格式，顺序与页面展示顺序一致。</summary>
public enum ColorFormatKind
{
    Hex,
    Rgb,
    Rgba,
    Hex0x,
    Hsl,
    Hsv,
    Cmyk,
    Dec
}

/// <summary>一种颜色格式的只读展示项：名称、说明与当前颜色的文本。</summary>
public sealed class ColorFormatEntry
{
    public ColorFormatEntry(
        ColorFormatKind kind,
        string key,
        string label,
        string description,
        string value)
    {
        Kind = kind;
        Key = key;
        Label = label;
        Description = description;
        Value = value;
    }

    public ColorFormatKind Kind { get; }

    /// <summary>稳定的英文小写键，例如 hex、rgb、hex0x。</summary>
    public string Key { get; }

    public string Label { get; }

    /// <summary>中文格式说明（包含取值范围与 alpha 约定）。</summary>
    public string Description { get; }

    /// <summary>可直接复制的格式文本。</summary>
    public string Value { get; }
}

/// <summary>
/// 颜色格式与分量换算（纯逻辑，独立实现）。约定如下：
/// <list type="bullet">
/// <item>HEX 不透明时为 #RRGGBB，半透明时为 #RRGGBBAA；大写十六进制。</item>
/// <item>RGB 固定为 rgb(R, G, B) 整数；RGBA 的 alpha 为 0–1，四舍五入到 3 位小数并去掉尾随零。</item>
/// <item>HEX_0x 为 0xRRGGBBAA（始终 8 位）；DEC 是同一 32 位值的无符号十进制。</item>
/// <item>HSL / HSV 的 H 四舍五入到整数度并回绕到 0–359；S/L/V 为四舍五入后的整数百分比。</item>
/// <item>HSL / HSV 带透明度时分别写成 hsla(…, A) / hsva(…, A)；CMYK 只描述颜色通道。</item>
/// <item>所有 .5 的中点一律远离零取整（MidpointRounding.AwayFromZero），不使用银行家舍入。</item>
/// </list>
/// </summary>
public static class ColorFormatService
{
    private const string HexDescription = "#RRGGBB 不透明；含透明度时为 #RRGGBBAA（大写）";
    private const string RgbDescription = "rgb(R, G, B) · 0–255 整数，不含 alpha";
    private const string RgbaDescription = "rgba(R, G, B, A) · A 为 0–1，最多 3 位小数";
    private const string Hex0xDescription = "0xRRGGBBAA · 8 位十六进制，始终包含 alpha";
    private const string HslDescription = "hsl(H, S%, L%) · H 整数度，S/L 整数百分比；带透明度时用 hsla(…, A)";
    private const string HsvDescription = "hsv(H, S%, V%) · H 整数度，S/V 整数百分比；带透明度时用 hsva(…, A)";
    private const string CmykDescription = "cmyk(C%, M%, Y%, K%) · 整数百分比，不含 alpha";
    private const string DecDescription = "0xRRGGBBAA 的无符号十进制（0–4294967295）";

    /// <summary>按固定顺序返回当前颜色的八种格式条目。</summary>
    public static IReadOnlyList<ColorFormatEntry> FormatAll(RgbaColor color) => new[]
    {
        new ColorFormatEntry(ColorFormatKind.Hex, "hex", "HEX", HexDescription, FormatHex(color)),
        new ColorFormatEntry(ColorFormatKind.Rgb, "rgb", "RGB", RgbDescription, FormatRgb(color)),
        new ColorFormatEntry(ColorFormatKind.Rgba, "rgba", "RGBA", RgbaDescription, FormatRgba(color)),
        new ColorFormatEntry(ColorFormatKind.Hex0x, "hex0x", "HEX_0x", Hex0xDescription, FormatHex0x(color)),
        new ColorFormatEntry(ColorFormatKind.Hsl, "hsl", "HSL", HslDescription, FormatHsl(color)),
        new ColorFormatEntry(ColorFormatKind.Hsv, "hsv", "HSV", HsvDescription, FormatHsv(color)),
        new ColorFormatEntry(ColorFormatKind.Cmyk, "cmyk", "CMYK", CmykDescription, FormatCmyk(color)),
        new ColorFormatEntry(ColorFormatKind.Dec, "dec", "DEC", DecDescription, FormatDec(color))
    };

    /// <summary>按格式类型返回文本。</summary>
    public static string Format(RgbaColor color, ColorFormatKind kind) => kind switch
    {
        ColorFormatKind.Hex => FormatHex(color),
        ColorFormatKind.Rgb => FormatRgb(color),
        ColorFormatKind.Rgba => FormatRgba(color),
        ColorFormatKind.Hex0x => FormatHex0x(color),
        ColorFormatKind.Hsl => FormatHsl(color),
        ColorFormatKind.Hsv => FormatHsv(color),
        ColorFormatKind.Cmyk => FormatCmyk(color),
        ColorFormatKind.Dec => FormatDec(color),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的颜色格式。")
    };

    /// <summary>#RRGGBB；alpha 小于 255 时追加 AA（#RRGGBBAA）。</summary>
    public static string FormatHex(RgbaColor color)
    {
        string rgb = string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
        return color.A == 255
            ? rgb
            : string.Format(CultureInfo.InvariantCulture, "{0}{1:X2}", rgb, color.A);
    }

    /// <summary>rgb(R, G, B)，整数 0–255。</summary>
    public static string FormatRgb(RgbaColor color) =>
        string.Format(CultureInfo.InvariantCulture, "rgb({0}, {1}, {2})", color.R, color.G, color.B);

    /// <summary>rgba(R, G, B, A)，A 为 0–1 且最多 3 位小数。</summary>
    public static string FormatRgba(RgbaColor color) =>
        string.Format(CultureInfo.InvariantCulture, "rgba({0}, {1}, {2}, {3})", color.R, color.G, color.B, FormatAlpha(color.A));

    /// <summary>0xRRGGBBAA，始终 8 位十六进制。</summary>
    public static string FormatHex0x(RgbaColor color) =>
        string.Format(CultureInfo.InvariantCulture, "0x{0:X8}", color.ToPackedRgba());

    /// <summary>hsl(H, S%, L%)；半透明时为 hsla(H, S%, L%, A)。H 为 0–359 的整数度。</summary>
    public static string FormatHsl(RgbaColor color)
    {
        ColorHsl hsl = ToHslComponents(color);
        int hue = RoundHue(hsl.Hue);
        int saturation = RoundPercent(hsl.Saturation);
        int lightness = RoundPercent(hsl.Lightness);
        return color.A == 255
            ? string.Format(CultureInfo.InvariantCulture, "hsl({0}, {1}%, {2}%)", hue, saturation, lightness)
            : string.Format(CultureInfo.InvariantCulture, "hsla({0}, {1}%, {2}%, {3})", hue, saturation, lightness, FormatAlpha(color.A));
    }

    /// <summary>hsv(H, S%, V%)；半透明时为 hsva(H, S%, V%, A)。H 为 0–359 的整数度。</summary>
    public static string FormatHsv(RgbaColor color)
    {
        ColorHsv hsv = ToHsvComponents(color);
        int hue = RoundHue(hsv.Hue);
        int saturation = RoundPercent(hsv.Saturation);
        int value = RoundPercent(hsv.Value);
        return color.A == 255
            ? string.Format(CultureInfo.InvariantCulture, "hsv({0}, {1}%, {2}%)", hue, saturation, value)
            : string.Format(CultureInfo.InvariantCulture, "hsva({0}, {1}%, {2}%, {3})", hue, saturation, value, FormatAlpha(color.A));
    }

    /// <summary>cmyk(C%, M%, Y%, K%)，整数百分比；不含 alpha。</summary>
    public static string FormatCmyk(RgbaColor color)
    {
        ColorCmyk cmyk = ToCmykComponents(color);
        return string.Format(
            CultureInfo.InvariantCulture,
            "cmyk({0}%, {1}%, {2}%, {3}%)",
            RoundPercent(cmyk.Cyan),
            RoundPercent(cmyk.Magenta),
            RoundPercent(cmyk.Yellow),
            RoundPercent(cmyk.Key));
    }

    /// <summary>0xRRGGBBAA 对应的无符号十进制文本。</summary>
    public static string FormatDec(RgbaColor color) =>
        color.ToPackedRgba().ToString(CultureInfo.InvariantCulture);

    /// <summary>RGB 到 HSL 的浮点分量（不舍入；H 0–360，S/L 0–100）；灰色 Hue 记为 0。</summary>
    public static ColorHsl ToHslComponents(RgbaColor color)
    {
        double r = color.R / 255d;
        double g = color.G / 255d;
        double b = color.B / 255d;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        double lightness = (max + min) / 2d;
        if (delta <= 0d)
        {
            return new ColorHsl(0d, 0d, Math.Clamp(lightness, 0d, 1d) * 100d);
        }

        double saturation = delta / (1d - Math.Abs(2d * lightness - 1d));
        double hue;
        if (max == r)
        {
            hue = 60d * ((g - b) / delta);
        }
        else if (max == g)
        {
            hue = 60d * (((b - r) / delta) + 2d);
        }
        else
        {
            hue = 60d * (((r - g) / delta) + 4d);
        }

        return new ColorHsl(
            NormalizeHue(hue),
            Math.Clamp(saturation, 0d, 1d) * 100d,
            Math.Clamp(lightness, 0d, 1d) * 100d);
    }

    /// <summary>RGB 到 HSV 的浮点分量（不舍入；H 0–360，S/V 0–100）；灰色 Hue 记为 0。</summary>
    public static ColorHsv ToHsvComponents(RgbaColor color)
    {
        double r = color.R / 255d;
        double g = color.G / 255d;
        double b = color.B / 255d;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        if (delta <= 0d)
        {
            return new ColorHsv(0d, 0d, Math.Clamp(max, 0d, 1d) * 100d);
        }

        double saturation = max <= 0d ? 0d : delta / max;
        double hue;
        if (max == r)
        {
            hue = 60d * ((g - b) / delta);
        }
        else if (max == g)
        {
            hue = 60d * (((b - r) / delta) + 2d);
        }
        else
        {
            hue = 60d * (((r - g) / delta) + 4d);
        }

        return new ColorHsv(
            NormalizeHue(hue),
            Math.Clamp(saturation, 0d, 1d) * 100d,
            Math.Clamp(max, 0d, 1d) * 100d);
    }

    /// <summary>RGB 到 CMYK 的浮点分量（0–100）；纯黑返回 C=M=Y=0、K=100。</summary>
    public static ColorCmyk ToCmykComponents(RgbaColor color)
    {
        double r = color.R / 255d;
        double g = color.G / 255d;
        double b = color.B / 255d;
        double max = Math.Max(r, Math.Max(g, b));
        if (max <= 0d)
        {
            return new ColorCmyk(0d, 0d, 0d, 100d);
        }

        return new ColorCmyk(
            Math.Clamp(1d - r / max, 0d, 1d) * 100d,
            Math.Clamp(1d - g / max, 0d, 1d) * 100d,
            Math.Clamp(1d - b / max, 0d, 1d) * 100d,
            Math.Clamp(1d - max, 0d, 1d) * 100d);
    }

    /// <summary>
    /// HSL 分量转 RGB。Hue 允许 0–360（360 等价于 0），Saturation / Lightness 为 0–100；
    /// 每个通道乘以 255 后按 .5 远离零取整。超出范围或非有限值抛 <see cref="ArgumentOutOfRangeException"/>。
    /// </summary>
    public static RgbaColor FromHsl(double hue, double saturation, double lightness, byte alpha = 255)
    {
        ValidateRange(hue, 0d, 360d, nameof(hue));
        ValidateRange(saturation, 0d, 100d, nameof(saturation));
        ValidateRange(lightness, 0d, 100d, nameof(lightness));

        double h = NormalizeHue(hue);
        double s = saturation / 100d;
        double l = lightness / 100d;
        double c = (1d - Math.Abs(2d * l - 1d)) * s;
        double hp = h / 60d;
        double x = c * (1d - Math.Abs((hp % 2d) - 1d));
        (double r1, double g1, double b1) = GetSectorColor(Math.Floor(hp), c, x);
        double m = l - c / 2d;
        return new RgbaColor(
            RoundUnitToByte(r1 + m),
            RoundUnitToByte(g1 + m),
            RoundUnitToByte(b1 + m),
            alpha);
    }

    /// <summary>
    /// HSV 分量转 RGB。Hue 允许 0–360（360 等价于 0），Saturation / Value 为 0–100；
    /// 通道取整规则与 <see cref="FromHsl"/> 一致。
    /// </summary>
    public static RgbaColor FromHsv(double hue, double saturation, double value, byte alpha = 255)
    {
        ValidateRange(hue, 0d, 360d, nameof(hue));
        ValidateRange(saturation, 0d, 100d, nameof(saturation));
        ValidateRange(value, 0d, 100d, nameof(value));

        double h = NormalizeHue(hue);
        double s = saturation / 100d;
        double v = value / 100d;
        double c = v * s;
        double hp = h / 60d;
        double x = c * (1d - Math.Abs((hp % 2d) - 1d));
        (double r1, double g1, double b1) = GetSectorColor(Math.Floor(hp), c, x);
        double m = v - c;
        return new RgbaColor(
            RoundUnitToByte(r1 + m),
            RoundUnitToByte(g1 + m),
            RoundUnitToByte(b1 + m),
            alpha);
    }

    /// <summary>CMYK（各 0–100）转 RGB；通道取整规则与 <see cref="FromHsl"/> 一致。</summary>
    public static RgbaColor FromCmyk(double cyan, double magenta, double yellow, double key, byte alpha = 255)
    {
        ValidateRange(cyan, 0d, 100d, nameof(cyan));
        ValidateRange(magenta, 0d, 100d, nameof(magenta));
        ValidateRange(yellow, 0d, 100d, nameof(yellow));
        ValidateRange(key, 0d, 100d, nameof(key));

        double c = cyan / 100d;
        double m = magenta / 100d;
        double y = yellow / 100d;
        double k = key / 100d;
        return new RgbaColor(
            RoundUnitToByte((1d - c) * (1d - k)),
            RoundUnitToByte((1d - m) * (1d - k)),
            RoundUnitToByte((1d - y) * (1d - k)),
            alpha);
    }

    /// <summary>alpha 0–255 的 RGBA 文本：0 写作 0，255 写作 1，其余四舍五入到 3 位小数并去掉尾随零。</summary>
    public static string FormatAlpha(byte alpha)
    {
        if (alpha == 255)
        {
            return "1";
        }

        if (alpha == 0)
        {
            return "0";
        }

        double value = Math.Round(alpha / 255d, 3, MidpointRounding.AwayFromZero);
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static (double R, double G, double B) GetSectorColor(double sector, double c, double x)
    {
        return (int)sector switch
        {
            0 => (c, x, 0d),
            1 => (x, c, 0d),
            2 => (0d, c, x),
            3 => (0d, x, c),
            4 => (x, 0d, c),
            _ => (c, 0d, x)
        };
    }

    private static void ValidateRange(double value, double min, double max, string name)
    {
        if (!double.IsFinite(value) || value < min || value > max)
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} 必须在 {min}–{max} 之间，且必须是有限数值。");
        }
    }

    private static double NormalizeHue(double hue)
    {
        if (!double.IsFinite(hue))
        {
            return 0d;
        }

        double normalized = hue % 360d;
        if (normalized < 0d)
        {
            normalized += 360d;
        }

        return normalized == 0d ? 0d : normalized;
    }

    private static byte RoundUnitToByte(double unitValue)
    {
        double rounded = Math.Round(unitValue * 255d, MidpointRounding.AwayFromZero);
        if (rounded <= 0d)
        {
            return 0;
        }

        if (rounded >= 255d)
        {
            return 255;
        }

        return (byte)rounded;
    }

    private static int RoundPercent(double percent)
    {
        double clamped = Math.Clamp(percent, 0d, 100d);
        return (int)Math.Round(clamped, MidpointRounding.AwayFromZero);
    }

    private static int RoundHue(double hue)
    {
        int rounded = (int)Math.Round(NormalizeHue(hue), MidpointRounding.AwayFromZero);
        return rounded >= 360 ? 0 : rounded;
    }
}
