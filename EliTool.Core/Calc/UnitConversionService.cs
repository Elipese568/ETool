#nullable enable

using System.Globalization;
using System.Text.RegularExpressions;

namespace EliTool.Core.Calc;

/// <summary>单位所属的分组；只有同组单位之间才能换算。</summary>
public enum UnitCategory
{
    Storage,
    Length,
    Mass,
    Time,
    Temperature
}

/// <summary>
/// 一个可换算单位的定义。换算统一先转到该组的基准单位：base = value * Scale + Offset。
/// 线性单位的 Offset 为 0；温度使用仿射变换（基准单位为开尔文）。
/// </summary>
public sealed class UnitDefinition
{
    internal UnitDefinition(
        UnitCategory category,
        string symbol,
        string displayName,
        double scale,
        double offset,
        params string[] aliases)
    {
        Category = category;
        Symbol = symbol;
        DisplayName = displayName;
        Scale = scale;
        Offset = offset;
        Aliases = aliases;
    }

    public UnitCategory Category { get; }

    /// <summary>结果的规范写法，例如 KB、KiB、°C。</summary>
    public string Symbol { get; }

    /// <summary>中文名称，仅用于界面提示。</summary>
    public string DisplayName { get; }

    public double Scale { get; }

    public double Offset { get; }

    /// <summary>除 Symbol 之外可接受的别名（大小写不敏感）。</summary>
    public IReadOnlyList<string> Aliases { get; }

    public string CategoryDisplayName => UnitConversionService.GetCategoryDisplayName(Category);
}

/// <summary>字符串输入的单位换算结果状态。</summary>
public enum UnitConversionStatus
{
    Success,
    NotUnitConversion,
    Empty,
    TooLong,
    InvalidNumber,
    UnknownUnit,
    IncompatibleCategory,
    Overflow
}

/// <summary>一次成功的单位换算结果。</summary>
public sealed record UnitConversionResult(
    string InputText,
    double InputValue,
    UnitDefinition FromUnit,
    UnitDefinition ToUnit,
    double Value,
    string ValueText,
    string DisplayText,
    string EquationText);

/// <summary>
/// 常用单位换算（纯逻辑，无网络）。支持存储（全部按 1024 进制，KB 与 KiB 等值）、
/// 长度、重量、时间与温度（C / F / K）。仅支持单个数值加单个单位的简单形式，
/// 例如 “10 km to mi”“32 F to C”；连接词可用 to / in / as。
/// 货币、速度、面积、复合单位等不在支持范围内。
/// </summary>
public static class UnitConversionService
{
    public const int MaxInputLength = 160;

    private const string SupportedUnitsHint =
        "支持的单位：b/kb/kib/mb/mib/gb/gib/tb/tib、mm/cm/m/km/in/ft/yd/mi、mg/g/kg/t/oz/lb、ms/s/min/h/d、C/F/K。";

    // 数值 + 源单位 + 连接词 + 目标单位；数值与单位之间允许没有空格，连接词两侧必须有空白。
    private static readonly Regex ConversionPattern = new(
        @"\A\s*([+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?)\s*([A-Za-z°℃℉][A-Za-z0-9°℃℉]*)\s+(?:to|in|as)\s+([A-Za-z°℃℉][A-Za-z0-9°℃℉]*)\s*\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly UnitDefinition[] AllUnits = CreateUnits();
    private static readonly Dictionary<string, UnitDefinition> UnitsByToken = CreateLookup();

    /// <summary>全部支持的单位（按分组和单位顺序排列）。</summary>
    public static IReadOnlyList<UnitDefinition> Units => AllUnits;

    public static string GetCategoryDisplayName(UnitCategory category) => category switch
    {
        UnitCategory.Storage => "存储",
        UnitCategory.Length => "长度",
        UnitCategory.Mass => "重量",
        UnitCategory.Time => "时间",
        UnitCategory.Temperature => "温度",
        _ => "未知"
    };

    /// <summary>按单位符号或别名查找（大小写不敏感）。</summary>
    public static bool TryGetUnit(string? token, out UnitDefinition? unit)
    {
        unit = null;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        if (UnitsByToken.TryGetValue(token.Trim(), out var found))
        {
            unit = found;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 解析并换算形如 “10 km to mi” 的输入。不是单位换算时返回 NotUnitConversion，
    /// 以便调用方继续当作普通算式处理；任何失败都不会抛出异常。
    /// </summary>
    public static UnitConversionStatus TryConvert(
        string? expression,
        out UnitConversionResult? result,
        out string? error)
    {
        result = null;
        error = null;

        var text = (expression ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            error = "请输入单位换算，例如 10 km to mi。";
            return UnitConversionStatus.Empty;
        }

        if (text.Length > MaxInputLength)
        {
            error = $"单位换算输入过长（{text.Length} 个字符），最多支持 {MaxInputLength} 个字符。";
            return UnitConversionStatus.TooLong;
        }

        // 0x / 0b / 0o 开头的文本是进制字面量（例如 “0xFF to dec”）。
        // 若不先排除，它会被误读成“数值 0 + 单位 xFF”，因此交给计算器继续处理。
        if (text.Length >= 2 && text[0] == '0' && (text[1] is 'x' or 'X' or 'b' or 'B' or 'o' or 'O'))
        {
            return UnitConversionStatus.NotUnitConversion;
        }

        var match = ConversionPattern.Match(text);
        if (!match.Success)
        {
            return UnitConversionStatus.NotUnitConversion;
        }

        var numberText = match.Groups[1].Value;
        if (!double.TryParse(numberText, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || !double.IsFinite(value))
        {
            error = $"无法解析数值“{numberText}”，或数值超出可计算范围。";
            return UnitConversionStatus.InvalidNumber;
        }

        var fromText = match.Groups[2].Value;
        var toText = match.Groups[3].Value;

        if (!TryGetUnit(fromText, out var from) || from is null)
        {
            error = $"无法识别的源单位“{fromText}”。{SupportedUnitsHint}";
            return UnitConversionStatus.UnknownUnit;
        }

        if (!TryGetUnit(toText, out var to) || to is null)
        {
            error = $"无法识别的目标单位“{toText}”。{SupportedUnitsHint}";
            return UnitConversionStatus.UnknownUnit;
        }

        if (from.Category != to.Category)
        {
            error = BuildCategoryError(from, to);
            return UnitConversionStatus.IncompatibleCategory;
        }

        var converted = ConvertValue(value, from, to);
        if (!double.IsFinite(converted))
        {
            error = "换算结果超出可表示的数值范围。";
            return UnitConversionStatus.Overflow;
        }

        result = BuildResult(text, value, from, to, converted);
        return UnitConversionStatus.Success;
    }

    /// <summary>直接以数值和单位符号换算，适合界面上下拉框选单位的场景。</summary>
    public static bool TryConvert(
        double value,
        string? fromUnit,
        string? toUnit,
        out UnitConversionResult? result,
        out string? error)
    {
        result = null;
        error = null;

        if (!double.IsFinite(value))
        {
            error = "待换算的数值必须是有限数。";
            return false;
        }

        if (!TryGetUnit(fromUnit, out var from) || from is null)
        {
            error = fromUnit is null
                ? "请选择源单位。"
                : $"无法识别的源单位“{fromUnit.Trim()}”。{SupportedUnitsHint}";
            return false;
        }

        if (!TryGetUnit(toUnit, out var to) || to is null)
        {
            error = toUnit is null
                ? "请选择目标单位。"
                : $"无法识别的目标单位“{toUnit.Trim()}”。{SupportedUnitsHint}";
            return false;
        }

        if (from.Category != to.Category)
        {
            error = BuildCategoryError(from, to);
            return false;
        }

        var converted = ConvertValue(value, from, to);
        if (!double.IsFinite(converted))
        {
            error = "换算结果超出可表示的数值范围。";
            return false;
        }

        var inputText = string.Concat(CalcValueFormatter.Format(value), " ", from.Symbol, " to ", to.Symbol);
        result = BuildResult(inputText, value, from, to, converted);
        return true;
    }

    private static double ConvertValue(double value, UnitDefinition from, UnitDefinition to)
    {
        var baseValue = value * from.Scale + from.Offset;
        return (baseValue - to.Offset) / to.Scale;
    }

    private static UnitConversionResult BuildResult(
        string inputText,
        double inputValue,
        UnitDefinition from,
        UnitDefinition to,
        double converted)
    {
        var valueText = CalcValueFormatter.Format(converted);
        var displayText = string.Concat(valueText, " ", to.Symbol);
        var equationText = string.Concat(
            CalcValueFormatter.Format(inputValue), " ", from.Symbol, " = ", displayText);

        return new UnitConversionResult(
            inputText,
            inputValue,
            from,
            to,
            converted,
            valueText,
            displayText,
            equationText);
    }

    private static string BuildCategoryError(UnitDefinition from, UnitDefinition to) =>
        $"不能在“{GetCategoryDisplayName(from.Category)}”和“{GetCategoryDisplayName(to.Category)}”单位之间换算：{from.Symbol} → {to.Symbol}。";

    private static Dictionary<string, UnitDefinition> CreateLookup()
    {
        var map = new Dictionary<string, UnitDefinition>(StringComparer.OrdinalIgnoreCase);

        foreach (var unit in AllUnits)
        {
            Add(unit.Symbol, unit);
            foreach (var alias in unit.Aliases)
            {
                Add(alias, unit);
            }
        }

        return map;

        void Add(string token, UnitDefinition unit)
        {
            // 允许别名覆盖符号，但同一别名不应指向两个不同单位。
            map[token.Trim()] = unit;
        }
    }

    private static UnitDefinition[] CreateUnits()
    {
        // 存储：全部按 1024 进位，b 表示字节（byte）；KB 与 KiB 数值相同，只是写法不同。
        const double K = 1024d;
        const double M = K * 1024d;
        const double G = M * 1024d;
        const double T = G * 1024d;

        var units = new List<UnitDefinition>
        {
            new UnitDefinition(UnitCategory.Storage, "B", "字节", 1d, 0d, "byte", "bytes", "字节"),
            new UnitDefinition(UnitCategory.Storage, "KB", "千字节（1024 B）", K, 0d, "kilobyte", "kilobytes", "千字节"),
            new UnitDefinition(UnitCategory.Storage, "KiB", "Kibibyte（1024 B）", K, 0d, "kibibyte", "kibibytes"),
            new UnitDefinition(UnitCategory.Storage, "MB", "兆字节（1024 KB）", M, 0d, "megabyte", "megabytes", "兆字节"),
            new UnitDefinition(UnitCategory.Storage, "MiB", "Mebibyte（1024 KiB）", M, 0d, "mebibyte", "mebibytes"),
            new UnitDefinition(UnitCategory.Storage, "GB", "吉字节（1024 MB）", G, 0d, "gigabyte", "gigabytes", "吉字节"),
            new UnitDefinition(UnitCategory.Storage, "GiB", "Gibibyte（1024 MiB）", G, 0d, "gibibyte", "gibibytes"),
            new UnitDefinition(UnitCategory.Storage, "TB", "太字节（1024 GB）", T, 0d, "terabyte", "terabytes", "太字节"),
            new UnitDefinition(UnitCategory.Storage, "TiB", "Tebibyte（1024 GiB）", T, 0d, "tebibyte", "tebibytes"),

            new UnitDefinition(UnitCategory.Length, "mm", "毫米", 0.001d, 0d, "millimeter", "millimeters", "millimetre", "millimetres", "毫米"),
            new UnitDefinition(UnitCategory.Length, "cm", "厘米", 0.01d, 0d, "centimeter", "centimeters", "centimetre", "centimetres", "厘米"),
            new UnitDefinition(UnitCategory.Length, "m", "米", 1d, 0d, "meter", "meters", "metre", "metres", "米"),
            new UnitDefinition(UnitCategory.Length, "km", "千米", 1000d, 0d, "kilometer", "kilometers", "kilometre", "kilometres", "千米", "公里"),
            new UnitDefinition(UnitCategory.Length, "in", "英寸", 0.0254d, 0d, "inch", "inches", "英寸"),
            new UnitDefinition(UnitCategory.Length, "ft", "英尺", 0.3048d, 0d, "foot", "feet", "英尺"),
            new UnitDefinition(UnitCategory.Length, "yd", "码", 0.9144d, 0d, "yard", "yards", "码"),
            new UnitDefinition(UnitCategory.Length, "mi", "英里", 1609.344d, 0d, "mile", "miles", "英里"),

            new UnitDefinition(UnitCategory.Mass, "mg", "毫克", 0.001d, 0d, "milligram", "milligrams", "milligramme", "milligrammes", "毫克"),
            new UnitDefinition(UnitCategory.Mass, "g", "克", 1d, 0d, "gram", "grams", "gramme", "grammes", "克"),
            new UnitDefinition(UnitCategory.Mass, "kg", "千克", 1000d, 0d, "kilogram", "kilograms", "kilogramme", "kilogrammes", "千克", "公斤"),
            new UnitDefinition(UnitCategory.Mass, "t", "公吨", 1_000_000d, 0d, "tonne", "tonnes", "metricton", "公吨", "吨"),
            new UnitDefinition(UnitCategory.Mass, "oz", "盎司", 28.349523125d, 0d, "ounce", "ounces", "盎司"),
            new UnitDefinition(UnitCategory.Mass, "lb", "磅", 453.59237d, 0d, "lbs", "pound", "pounds", "磅"),

            new UnitDefinition(UnitCategory.Time, "ms", "毫秒", 0.001d, 0d, "millisecond", "milliseconds", "毫秒"),
            new UnitDefinition(UnitCategory.Time, "s", "秒", 1d, 0d, "sec", "secs", "second", "seconds", "秒"),
            new UnitDefinition(UnitCategory.Time, "min", "分钟", 60d, 0d, "mins", "minute", "minutes", "分钟"),
            new UnitDefinition(UnitCategory.Time, "h", "小时", 3600d, 0d, "hr", "hrs", "hour", "hours", "小时"),
            new UnitDefinition(UnitCategory.Time, "d", "天", 86400d, 0d, "day", "days", "天"),

            // 温度：先把输入转换为开尔文，再转换为目标单位。
            new UnitDefinition(UnitCategory.Temperature, "°C", "摄氏度", 1d, 273.15d, "c", "celsius", "centigrade", "摄氏度"),
            new UnitDefinition(UnitCategory.Temperature, "°F", "华氏度", 5d / 9d, 273.15d - (32d * 5d / 9d), "f", "fahrenheit", "华氏度"),
            new UnitDefinition(UnitCategory.Temperature, "K", "开尔文", 1d, 0d, "kelvin", "kelvins", "开尔文")
        };

        return units.ToArray();
    }
}
