using System.Globalization;

namespace EliTool.Core.Color;

/// <summary>颜色解析结果：成功时带统一颜色模型，失败时带中文错误说明。</summary>
public readonly struct ColorParseResult
{
    private ColorParseResult(bool success, RgbaColor color, string errorMessage)
    {
        Success = success;
        Color = color;
        ErrorMessage = errorMessage;
    }

    public bool Success { get; }

    public RgbaColor Color { get; }

    /// <summary>成功时为空串；失败时为面向用户的中文错误。</summary>
    public string ErrorMessage { get; }

    internal static ColorParseResult Ok(RgbaColor color) => new(true, color, string.Empty);

    internal static ColorParseResult Fail(string message) => new(false, default, message);
}

/// <summary>
/// 手工颜色输入解析（独立实现），支持：
/// <list type="bullet">
/// <item>#RGB、#RGBA、#RRGGBB、#RRGGBBAA（均需 #，大小写不敏感）。</item>
/// <item>0xRRGGBB（alpha=255）与 0xRRGGBBAA（与 HEX_0x 输出对应）。</item>
/// <item>rgb()/rgba()/hsl()/hsla()：逗号语法与 CSS4 空格/斜杠语法；rgb 通道可为 0–255 数值或 0%–100% 百分比；</item>
/// <item>alpha 可为 0–1 数值或 0%–100% 百分比；HSL 的 S/L 必须带 %；H 为 0–360°（支持 deg/rad/grad/turn）。</item>
/// </list>
/// 越界输入直接拒绝（不做 CSS 浏览器式裁剪）；空值与超长输入有独立中文提示。
/// 所有 .5 的通道/alpha 取整统一使用 MidpointRounding.AwayFromZero。
/// </summary>
public static class CssColorParser
{
    public const int MaxInputLength = 512;

    public const string EmptyInputMessage =
        "请输入颜色值，例如 #FF8000、rgb(255 128 0) 或 hsl(32 100% 50%)。";

    private const string GenericFormatMessage =
        "无法识别的颜色写法。支持 #RGB、#RGBA、#RRGGBB、#RRGGBBAA、0xRRGGBB(AA)、rgb()/rgba() 与 hsl()/hsla()。";

    private const string HashHexMessage =
        "无法识别的 HEX 颜色：请使用 #RGB、#RGBA、#RRGGBB 或 #RRGGBBAA（仅十六进制数字 0–9、A–F）。";

    private const string PrefixHexMessage =
        "无法识别的 0x 颜色：请使用 0xRRGGBB 或 0xRRGGBBAA（8 位时顺序为 RRGGBBAA，末两位为 alpha）。";

    private static readonly char[] CssWhitespace = { ' ', '\t', '\r', '\n', '\f' };

    /// <summary>解析颜色文本；任何失败都返回带中文说明的 <see cref="ColorParseResult"/>，不抛异常。</summary>
    public static ColorParseResult Parse(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return ColorParseResult.Fail(EmptyInputMessage);
        }

        string text = input.Trim();
        if (text.Length > MaxInputLength)
        {
            return ColorParseResult.Fail($"颜色值过长（最多 {MaxInputLength} 个字符），请检查输入。");
        }

        if (text[0] == '#')
        {
            return ParseHashHex(text);
        }

        if (text.Length >= 2 && text[0] == '0' && (text[1] == 'x' || text[1] == 'X'))
        {
            return ParsePrefixedHex(text);
        }

        return ParseFunction(text);
    }

    /// <summary>解析成功返回 true 且 <paramref name="color"/> 为统一颜色模型；失败时 <paramref name="error"/> 为中文错误。</summary>
    public static bool TryParse(string input, out RgbaColor color, out string error)
    {
        ColorParseResult result = Parse(input);
        if (result.Success)
        {
            color = result.Color;
            error = string.Empty;
            return true;
        }

        color = default;
        error = result.ErrorMessage;
        return false;
    }

    private static ColorParseResult ParseHashHex(string text)
    {
        string body = text.Substring(1);
        if (body.Length is not (3 or 4 or 6 or 8) || !AreHexDigits(body))
        {
            return ColorParseResult.Fail(HashHexMessage);
        }

        byte r, g, b, a;
        if (body.Length is 3 or 4)
        {
            r = ExpandNibble(body[0]);
            g = ExpandNibble(body[1]);
            b = ExpandNibble(body[2]);
            a = body.Length == 4 ? ExpandNibble(body[3]) : (byte)255;
        }
        else
        {
            r = ParseByte(body, 0);
            g = ParseByte(body, 2);
            b = ParseByte(body, 4);
            a = body.Length == 8 ? ParseByte(body, 6) : (byte)255;
        }

        return ColorParseResult.Ok(new RgbaColor(r, g, b, a));
    }

    private static ColorParseResult ParsePrefixedHex(string text)
    {
        string body = text.Substring(2);
        if (body.Length is not (6 or 8) || !AreHexDigits(body))
        {
            return ColorParseResult.Fail(PrefixHexMessage);
        }

        byte r = ParseByte(body, 0);
        byte g = ParseByte(body, 2);
        byte b = ParseByte(body, 4);
        byte a = body.Length == 8 ? ParseByte(body, 6) : (byte)255;
        return ColorParseResult.Ok(new RgbaColor(r, g, b, a));
    }

    private static ColorParseResult ParseFunction(string text)
    {
        int open = text.IndexOf('(');
        if (open <= 0 || text[text.Length - 1] != ')' || text.IndexOf(')', open) != text.Length - 1)
        {
            return ColorParseResult.Fail(GenericFormatMessage);
        }

        string name = text.Substring(0, open).ToLowerInvariant();
        bool isRgb;
        if (name is "rgb" or "rgba")
        {
            isRgb = true;
        }
        else if (name is "hsl" or "hsla")
        {
            isRgb = false;
        }
        else
        {
            return ColorParseResult.Fail(GenericFormatMessage);
        }

        string inner = text.Substring(open + 1, text.Length - open - 2).Trim();
        if (inner.Length == 0)
        {
            return ColorParseResult.Fail($"{name}() 缺少颜色参数。");
        }

        string[] channels;
        string alphaToken = null;
        string formatError = isRgb
            ? $"{name}() 参数格式无法识别：请使用逗号语法 {name}(R, G, B[, A])，或 CSS4 空格语法 {name}(R G B[ / A])。"
            : $"{name}() 参数格式无法识别：请使用逗号语法 {name}(H, S%, L%[, A])，或 CSS4 空格语法 {name}(H S% L%[ / A])。";

        if (inner.IndexOf(',') >= 0)
        {
            // 旧式逗号语法：不接受斜杠，参数必须是 3 个通道加可选的第 4 个 alpha。
            string[] parts = inner.Split(',');
            if (parts.Length is not (3 or 4))
            {
                return ColorParseResult.Fail(formatError);
            }

            channels = new string[3];
            for (int i = 0; i < 3; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0 || ContainsWhitespace(part))
                {
                    return ColorParseResult.Fail(formatError);
                }

                channels[i] = part;
            }

            if (parts.Length == 4)
            {
                alphaToken = parts[3].Trim();
                if (alphaToken.Length == 0 || ContainsWhitespace(alphaToken))
                {
                    return ColorParseResult.Fail(formatError);
                }
            }
        }
        else
        {
            // CSS Color 4 空格语法：H S L 或 R G B 三个通道，可选 “/ alpha”；不接受逗号混用。
            string[] slashParts = inner.Split('/');
            if (slashParts.Length > 2)
            {
                return ColorParseResult.Fail(formatError);
            }

            channels = slashParts[0].Split(CssWhitespace, StringSplitOptions.RemoveEmptyEntries);
            if (channels.Length != 3)
            {
                return ColorParseResult.Fail(formatError);
            }

            if (slashParts.Length == 2)
            {
                alphaToken = slashParts[1].Trim();
                if (alphaToken.Length == 0 || alphaToken.IndexOfAny(CssWhitespace) >= 0)
                {
                    return ColorParseResult.Fail(formatError);
                }
            }
        }

        return isRgb
            ? ParseRgbComponents(channels, alphaToken, formatError)
            : ParseHslComponents(channels, alphaToken, formatError);
    }

    private static ColorParseResult ParseRgbComponents(string[] channels, string alphaToken, string formatError)
    {
        string error;
        if (!TryParseRgbChannel(channels[0], out double red, out error)
            || !TryParseRgbChannel(channels[1], out double green, out error)
            || !TryParseRgbChannel(channels[2], out double blue, out error))
        {
            return ColorParseResult.Fail(error);
        }

        byte alpha = 255;
        if (alphaToken != null)
        {
            if (alphaToken.IndexOfAny(CssWhitespace) >= 0 || alphaToken.IndexOf('/') >= 0)
            {
                return ColorParseResult.Fail(formatError);
            }

            if (!TryParseAlpha(alphaToken, out alpha, out error))
            {
                return ColorParseResult.Fail(error);
            }
        }

        return ColorParseResult.Ok(new RgbaColor(RoundChannel(red), RoundChannel(green), RoundChannel(blue), alpha));
    }

    private static ColorParseResult ParseHslComponents(string[] channels, string alphaToken, string formatError)
    {
        string error;
        if (!TryParseHue(channels[0], out double hue, out error)
            || !TryParsePercentage(channels[1], "饱和度", out double saturation, out error)
            || !TryParsePercentage(channels[2], "亮度", out double lightness, out error))
        {
            return ColorParseResult.Fail(error);
        }

        byte alpha = 255;
        if (alphaToken != null)
        {
            if (alphaToken.IndexOfAny(CssWhitespace) >= 0 || alphaToken.IndexOf('/') >= 0)
            {
                return ColorParseResult.Fail(formatError);
            }

            if (!TryParseAlpha(alphaToken, out alpha, out error))
            {
                return ColorParseResult.Fail(error);
            }
        }

        return ColorParseResult.Ok(ColorFormatService.FromHsl(hue, saturation, lightness, alpha));
    }

    private static bool TryParseRgbChannel(string token, out double value, out string error)
    {
        error = string.Empty;
        value = 0d;
        if (!TryParseCssNumber(token, out double number, out bool isPercent))
        {
            error = $"RGB 通道“{token}”格式无效：数值应为 0–255，百分比应为 0%–100%。";
            return false;
        }

        if (isPercent)
        {
            if (number < 0d || number > 100d)
            {
                error = $"RGB 百分比超出范围：应在 0%–100% 之间（收到“{token}”）。";
                return false;
            }

            value = number / 100d * 255d;
            return true;
        }

        if (number < 0d || number > 255d)
        {
            error = $"RGB 数值超出范围：应在 0–255 之间（收到“{token}”）。";
            return false;
        }

        value = number;
        return true;
    }

    private static bool TryParseAlpha(string token, out byte alpha, out string error)
    {
        error = string.Empty;
        alpha = 255;
        if (!TryParseCssNumber(token, out double number, out bool isPercent))
        {
            error = $"Alpha “{token}”格式无效：数值应为 0–1，百分比应为 0%–100%。";
            return false;
        }

        double unit;
        if (isPercent)
        {
            if (number < 0d || number > 100d)
            {
                error = $"Alpha 百分比超出范围：应在 0%–100% 之间（收到“{token}”）。";
                return false;
            }

            unit = number / 100d;
        }
        else
        {
            if (number < 0d || number > 1d)
            {
                error = $"Alpha 数值超出范围：应在 0–1 之间（收到“{token}”）。";
                return false;
            }

            unit = number;
        }

        alpha = RoundAlpha(unit);
        return true;
    }

    private static bool TryParsePercentage(string token, string label, out double value, out string error)
    {
        error = string.Empty;
        value = 0d;
        if (!TryParseCssNumber(token, out double number, out bool isPercent) || !isPercent)
        {
            error = $"{label}必须是 0%–100% 的百分比（收到“{token}”）。";
            return false;
        }

        if (number < 0d || number > 100d)
        {
            error = $"{label}百分比超出范围：应在 0%–100% 之间（收到“{token}”）。";
            return false;
        }

        value = number;
        return true;
    }

    private static bool TryParseHue(string token, out double degrees, out string error)
    {
        error = string.Empty;
        degrees = 0d;
        if (token.Length == 0)
        {
            error = "色相格式无效：应为 0–360°（可带 deg、rad、grad 或 turn）。";
            return false;
        }

        if (token[token.Length - 1] == '%')
        {
            error = "色相不能使用百分比：应为 0–360°（可带 deg、rad、grad 或 turn）。";
            return false;
        }

        double factor = 1d;
        string numeric = token;
        if (token.Length > 4 && token.EndsWith("grad", StringComparison.OrdinalIgnoreCase))
        {
            factor = 0.9d;
            numeric = token.Substring(0, token.Length - 4);
        }
        else if (token.Length > 3 && token.EndsWith("deg", StringComparison.OrdinalIgnoreCase))
        {
            factor = 1d;
            numeric = token.Substring(0, token.Length - 3);
        }
        else if (token.Length > 3 && token.EndsWith("rad", StringComparison.OrdinalIgnoreCase))
        {
            factor = 180d / Math.PI;
            numeric = token.Substring(0, token.Length - 3);
        }
        else if (token.Length > 4 && token.EndsWith("turn", StringComparison.OrdinalIgnoreCase))
        {
            factor = 360d;
            numeric = token.Substring(0, token.Length - 4);
        }

        if (!TryParseCssNumber(numeric, out double number, out bool isPercent) || isPercent)
        {
            error = $"色相“{token}”格式无效：应为 0–360°（可带 deg、rad、grad 或 turn）。";
            return false;
        }

        double result = number * factor;
        if (!double.IsFinite(result) || result < 0d || result > 360d)
        {
            // 浮点乘积在 2π rad / 400 grad 等角度上可能有极小上偏；容忍 1e-9 并钳到 360。
            if (!double.IsFinite(result) || result < 0d || result - 360d > 1e-9)
            {
                error = $"色相超出范围：应在 0–360° 之间（收到“{token}”）。";
                return false;
            }

            result = 360d;
        }

        degrees = result;
        return true;
    }

    private static bool TryParseCssNumber(string token, out double number, out bool isPercent)
    {
        number = 0d;
        isPercent = false;
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        string numeric = token;
        if (token[token.Length - 1] == '%')
        {
            isPercent = true;
            numeric = token.Substring(0, token.Length - 1);
        }

        if (numeric.Length == 0 || !IsAsciiNumberCandidate(numeric))
        {
            return false;
        }

        return double.TryParse(numeric, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
            && double.IsFinite(number);
    }

    private static bool IsAsciiNumberCandidate(string text)
    {
        foreach (char c in text)
        {
            if ((c >= '0' && c <= '9') || c == '+' || c == '-' || c == '.' || c == 'e' || c == 'E')
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private static bool ContainsWhitespace(string text) => text.IndexOfAny(CssWhitespace) >= 0;

    private static bool AreHexDigits(string body)
    {
        foreach (char c in body)
        {
            if (!IsHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsHexDigit(char c) =>
        (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

    private static int HexValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        _ => c - 'A' + 10
    };

    private static byte ExpandNibble(char c)
    {
        int nibble = HexValue(c);
        return (byte)(nibble * 17);
    }

    private static byte ParseByte(string body, int start) =>
        (byte)((HexValue(body[start]) << 4) | HexValue(body[start + 1]));

    private static byte RoundChannel(double value)
    {
        double rounded = Math.Round(value, MidpointRounding.AwayFromZero);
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

    private static byte RoundAlpha(double unit)
    {
        if (unit <= 0d)
        {
            return 0;
        }

        if (unit >= 1d)
        {
            return 255;
        }

        return (byte)Math.Round(unit * 255d, MidpointRounding.AwayFromZero);
    }
}
