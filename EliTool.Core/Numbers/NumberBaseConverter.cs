#nullable enable

using System;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace EliTool.Core.Numbers;

/// <summary>
/// 数字进制转换的纯逻辑实现：不引用任何 UI 框架，便于单元测试与复用。
/// 支持 2 / 8 / 10 / 16 进制，数值使用 <see cref="BigInteger"/>，不受 64 位宽度限制。
/// 输入允许可选正负号、字母大小写不敏感，并忽略空格、制表符等空白与下划线分隔符。
/// </summary>
public static class NumberBaseConverter
{
    public const int RadixBinary = 2;
    public const int RadixOctal = 8;
    public const int RadixDecimal = 10;
    public const int RadixHexadecimal = 16;

    private const string UppercaseDigits = "0123456789ABCDEF";

    /// <summary>当前支持的进制集合（升序）。</summary>
    public static readonly int[] SupportedRadixes = { RadixBinary, RadixOctal, RadixDecimal, RadixHexadecimal };

    public static bool IsSupportedRadix(int radix) =>
        radix is RadixBinary or RadixOctal or RadixDecimal or RadixHexadecimal;

    #region 解析

    /// <summary>
    /// 尝试把文本按指定进制解析为整数。
    /// </summary>
    /// <param name="text">待解析文本，可为 null/空白。</param>
    /// <param name="radix">输入进制，仅支持 2 / 8 / 10 / 16。</param>
    /// <param name="value">解析成功时的数值；失败时为 0。</param>
    /// <param name="error">失败原因（中文，可直接展示给用户）；成功时为 null。</param>
    /// <returns>解析成功返回 true。</returns>
    public static bool TryParse(string? text, int radix, out BigInteger value, out string? error) =>
        TryParse(text, radix, out value, out error, out _);

    /// <summary>
    /// 尝试把文本按指定进制解析为整数，并给出可区分“空输入 / 只有符号 / 非法字符”的状态。
    /// </summary>
    public static bool TryParse(string? text, int radix, out BigInteger value, out string? error, out NumberParseStatus status)
    {
        value = BigInteger.Zero;
        error = null;
        status = NumberParseStatus.Success;

        if (!IsSupportedRadix(radix))
        {
            status = NumberParseStatus.UnsupportedRadix;
            error = "不支持的进制，仅支持 2、8、10、16 进制。";
            return false;
        }

        var digits = ExtractDigits(text, out var negative, out var signSeen);

        if (digits.Length == 0)
        {
            if (signSeen)
            {
                status = NumberParseStatus.Incomplete;
                error = "只包含正负号，缺少数字。";
            }
            else
            {
                status = NumberParseStatus.Empty;
                error = "请输入要转换的数值。";
            }

            return false;
        }

        var result = BigInteger.Zero;

        for (var index = 0; index < digits.Length; index++)
        {
            var digit = DigitValue(digits[index]);

            if (digit < 0 || digit >= radix)
            {
                status = NumberParseStatus.InvalidFormat;
                error = string.Format(
                    CultureInfo.CurrentCulture,
                    "“{0}”不是 {1} 进制可用的字符（第 {2} 个有效字符）。",
                    digits[index],
                    radix,
                    index + 1);
                return false;
            }

            result = result * radix + digit;
        }

        value = negative ? -result : result;
        return true;
    }

    #endregion

    #region 输出

    /// <summary>把整数格式化为指定进制（大写字母、带负号，不加前缀）。</summary>
    /// <exception cref="ArgumentOutOfRangeException">进制不在 2 / 8 / 10 / 16 内。</exception>
    public static string ToBase(BigInteger value, int radix)
    {
        if (!IsSupportedRadix(radix))
        {
            throw new ArgumentOutOfRangeException(nameof(radix), radix, "仅支持 2、8、10、16 进制。");
        }

        if (radix == RadixDecimal)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        if (value.IsZero)
        {
            return "0";
        }

        var magnitude = BigInteger.Abs(value);

        // 二进制最高位数量即上限：radix 越大，所需字符越少，因此 bits + 2 一定够用。
        var buffer = new char[(int)magnitude.GetBitLength() + 2];
        var start = buffer.Length;

        while (!magnitude.IsZero)
        {
            magnitude = BigInteger.DivRem(magnitude, radix, out var remainder);
            buffer[--start] = UppercaseDigits[(int)remainder];
        }

        if (value.Sign < 0)
        {
            buffer[--start] = '-';
        }

        return new string(buffer, start, buffer.Length - start);
    }

    /// <summary>把同一个数值同时转换成四种进制的文本。</summary>
    /// <exception cref="ArgumentOutOfRangeException">输入进制不在 2 / 8 / 10 / 16 内。</exception>
    public static NumberConversion Convert(BigInteger value, int inputRadix)
    {
        if (!IsSupportedRadix(inputRadix))
        {
            throw new ArgumentOutOfRangeException(nameof(inputRadix), inputRadix, "仅支持 2、8、10、16 进制。");
        }

        return new NumberConversion(
            value,
            inputRadix,
            ToBase(value, RadixBinary),
            ToBase(value, RadixOctal),
            ToBase(value, RadixDecimal),
            ToBase(value, RadixHexadecimal));
    }

    /// <summary>解析 + 一次性生成四种进制结果。</summary>
    /// <param name="text">待解析文本。</param>
    /// <param name="radix">输入进制。</param>
    /// <param name="conversion">成功时的转换结果；失败时为 default。</param>
    /// <param name="error">失败原因（中文）；成功时为 null。</param>
    public static bool TryConvert(string? text, int radix, out NumberConversion conversion, out string? error)
    {
        if (!TryParse(text, radix, out var value, out error))
        {
            conversion = default;
            return false;
        }

        conversion = Convert(value, radix);
        return true;
    }

    #endregion

    #region 内部实现

    /// <summary>
    /// 去掉空白与下划线，取出可选的符号位与纯数字串。
    /// 符号只在整个文本的第一个有效字符处生效，之后出现的 +/- 会作为非法字符交给上层报错。
    /// </summary>
    private static string ExtractDigits(string? text, out bool negative, out bool signSeen)
    {
        negative = false;
        signSeen = false;

        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);

        foreach (var character in text)
        {
            if (char.IsWhiteSpace(character) || character == '_')
            {
                continue;
            }

            if (!signSeen && builder.Length == 0 && (character == '+' || character == '-'))
            {
                signSeen = true;
                negative = character == '-';
                continue;
            }

            builder.Append(character);
        }

        return builder.ToString();
    }

    private static int DigitValue(char character)
    {
        if (character is >= '0' and <= '9')
        {
            return character - '0';
        }

        if (character is >= 'a' and <= 'f')
        {
            return character - 'a' + 10;
        }

        if (character is >= 'A' and <= 'F')
        {
            return character - 'A' + 10;
        }

        return -1;
    }

    #endregion
}

/// <summary>解析结果状态，用于区分“空输入”“只有符号”“非法字符”等场景。</summary>
public enum NumberParseStatus
{
    /// <summary>解析成功。</summary>
    Success = 0,

    /// <summary>没有任何有效字符（空白、下划线或 null）。</summary>
    Empty,

    /// <summary>只有正负号，缺少数字。</summary>
    Incomplete,

    /// <summary>包含当前进制不可用的字符。</summary>
    InvalidFormat,

    /// <summary>进制不在 2 / 8 / 10 / 16 内。</summary>
    UnsupportedRadix
}

/// <summary>同一个数值在四种进制下的文本表示。</summary>
public readonly record struct NumberConversion(
    BigInteger Value,
    int InputRadix,
    string BinaryText,
    string OctalText,
    string DecimalText,
    string HexadecimalText)
{
    /// <summary>按进制取对应文本；进制不受支持时返回空串。</summary>
    public string GetText(int radix) => radix switch
    {
        NumberBaseConverter.RadixBinary => BinaryText,
        NumberBaseConverter.RadixOctal => OctalText,
        NumberBaseConverter.RadixDecimal => DecimalText,
        NumberBaseConverter.RadixHexadecimal => HexadecimalText,
        _ => string.Empty
    };
}
