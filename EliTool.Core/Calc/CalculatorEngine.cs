#nullable enable

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using EliTool.Core.Numbers;

namespace EliTool.Core.Calc;

/// <summary>一次计算结果的种类。</summary>
public enum CalculationKind
{
    Empty,
    Number,
    Radix,
    Unit,
    Error
}

/// <summary>失败时的错误分类，便于界面和测试区分。</summary>
public enum CalculatorErrorCode
{
    None,
    EmptyInput,
    ExpressionTooLong,
    SyntaxError,
    UnknownIdentifier,
    UnknownFunction,
    WrongArgumentCount,
    DivisionByZero,
    DomainError,
    Overflow,
    NonFiniteResult,
    UnsupportedRadixTarget,
    RadixRequiresNonNegativeInteger,
    UnitConversionError,
    InternalError
}

/// <summary>进制转换的目标。</summary>
public enum RadixTarget
{
    Binary,
    Octal,
    Decimal,
    Hexadecimal
}

/// <summary>同一个非负整数同时给出的四种进制文本，均带常用前缀（十进制除外）。</summary>
public sealed record BaseRepresentation(
    BigInteger IntegerValue,
    string DecimalText,
    string HexadecimalText,
    string BinaryText,
    string OctalText)
{
    public string GetText(RadixTarget target) => target switch
    {
        RadixTarget.Binary => BinaryText,
        RadixTarget.Octal => OctalText,
        RadixTarget.Decimal => DecimalText,
        RadixTarget.Hexadecimal => HexadecimalText,
        _ => DecimalText
    };
}

/// <summary>一次计算的完整结果；失败时 Success 为 false，ErrorCode 与 ErrorMessage 说明原因。</summary>
public sealed class CalculatorResult
{
    public bool Success { get; init; }

    public CalculationKind Kind { get; init; }

    /// <summary>去掉首尾空白后的原始输入。</summary>
    public string Input { get; init; } = string.Empty;

    /// <summary>大号结果文本；单位换算时包含目标单位，例如 “6.21371192237 mi”。</summary>
    public string DisplayText { get; init; } = string.Empty;

    /// <summary>便于展示的等式，例如 “2^10 = 1024”。</summary>
    public string EquationText { get; init; } = string.Empty;

    public string ErrorMessage { get; init; } = string.Empty;

    public CalculatorErrorCode ErrorCode { get; init; }

    public bool HasNumericValue { get; init; }

    public double NumericValue { get; init; }

    /// <summary>当结果有精确整数表示时给出的整数值。</summary>
    public BigInteger? IntegerValue { get; init; }

    /// <summary>仅当 Kind 为 Radix 时给出目标进制。</summary>
    public RadixTarget? TargetRadix { get; init; }

    /// <summary>非负整数结果可附带的十 / 十六 / 二 / 八进制表示；没有时为空。</summary>
    public BaseRepresentation? Bases { get; init; }

    /// <summary>Kind 为 Unit 时的详细换算结果。</summary>
    public UnitConversionResult? UnitResult { get; init; }

    public bool HasBases => Bases is not null;

    public bool IsEmpty => Kind == CalculationKind.Empty;
}

/// <summary>
/// 独立实现的递归下降计算器。支持 + - * / ^（右结合）、括号、一元正负号、
/// 后缀百分号、隐式乘法、常用函数与常量、0x / 0b / 0o 字面量、
/// “数值 单位 to 单位”换算，以及 “表达式 to hex|bin|oct|dec” 进制转换。
/// 全部使用普通 .NET 数值运算，不使用 dynamic、反射求值或 DataTable.Compute。
/// 表达式长度上限 160 个字符；任何失败都通过返回值表达，不会向调用方抛出异常。
/// </summary>
public static class CalculatorEngine
{
    public const int MaxExpressionLength = 160;

    /// <summary>精确整数中间结果允许的最大二进制位数，避免超大乘方占用过多内存。</summary>
    private const int MaxExactIntegerBits = 2048;

    /// <summary>整数结果最多以完整十进制展示的位数，超过后改用科学计数法。</summary>
    private const int MaxExactDisplayDigits = 64;

    /// <summary>普通数值结果附带进制辅助信息时的最大位数。</summary>
    private const int MaxAuxiliaryBits = 256;

    private static readonly Regex RadixSuffixPattern = new(
        @"\A(?<lhs>.+)\s+(?:to|in|as)\s+(?<target>[A-Za-z][A-Za-z0-9]*)\s*\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly HashSet<string> OneArgumentFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "sqrt", "cbrt", "abs", "sign", "round", "floor", "ceil", "trunc",
        "sin", "cos", "tan", "asin", "acos", "atan",
        "sinh", "cosh", "tanh", "exp", "ln", "log", "log10", "log2"
    };

    private static readonly HashSet<string> TwoArgumentFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "atan2", "pow"
    };

    /// <summary>计算一个表达式或单位换算，保证不抛出异常。</summary>
    public static CalculatorResult Evaluate(string? expression)
    {
        var text = (expression ?? string.Empty).Trim();

        if (text.Length == 0)
        {
            return new CalculatorResult
            {
                Success = false,
                Kind = CalculationKind.Empty,
                Input = text,
                ErrorCode = CalculatorErrorCode.EmptyInput,
                ErrorMessage = "请输入算式，例如 2^10。"
            };
        }

        if (text.Length > MaxExpressionLength)
        {
            return Failure(
                text,
                CalculatorErrorCode.ExpressionTooLong,
                $"表达式过长（{text.Length} 个字符），最多支持 {MaxExpressionLength} 个字符。");
        }

        try
        {
            // 1. 单位换算优先识别：10 km to mi、32 F to C 等。
            var unitStatus = UnitConversionService.TryConvert(text, out var unitResult, out var unitError);
            if (unitStatus == UnitConversionStatus.Success && unitResult is not null)
            {
                return new CalculatorResult
                {
                    Success = true,
                    Kind = CalculationKind.Unit,
                    Input = text,
                    DisplayText = unitResult.DisplayText,
                    EquationText = unitResult.EquationText,
                    HasNumericValue = true,
                    NumericValue = unitResult.Value,
                    UnitResult = unitResult
                };
            }

            if (unitStatus != UnitConversionStatus.NotUnitConversion)
            {
                return Failure(
                    text,
                    CalculatorErrorCode.UnitConversionError,
                    unitError ?? "无法完成单位换算。");
            }

            // 2. 进制转换：左侧仍是普通算式。
            var radixMatch = RadixSuffixPattern.Match(text);
            if (radixMatch.Success)
            {
                var lhs = radixMatch.Groups["lhs"].Value.Trim();
                var targetText = radixMatch.Groups["target"].Value;
                var target = ParseRadixTarget(targetText);
                if (target is null)
                {
                    return Failure(
                        text,
                        CalculatorErrorCode.UnsupportedRadixTarget,
                        $"不支持的进制目标“{targetText}”，可用 hex、bin、oct、dec。若要做单位换算，请写成“数值 源单位 to 目标单位”，例如 10 km to mi。");
                }

                EvalValue lhsValue;
                try
                {
                    lhsValue = EvaluateNumeric(lhs);
                }
                catch (CalcException exception)
                {
                    return Failure(text, exception.Code, exception.Message);
                }

                return ConvertToRadix(text, target.Value, lhsValue);
            }

            // 3. 普通数值计算。
            var value = EvaluateNumeric(text);
            return BuildNumberResult(text, value);
        }
        catch (CalcException exception)
        {
            return Failure(text, exception.Code, exception.Message);
        }
        catch (Exception)
        {
            // 核心接口的约定是不把意外异常抛到界面层。
            return Failure(text, CalculatorErrorCode.InternalError, "计算时出现意外错误，请检查输入。");
        }
    }

    /// <summary>Evaluate 的 Try 形式：成功时返回 true。</summary>
    public static bool TryEvaluate(string? expression, out CalculatorResult result)
    {
        result = Evaluate(expression);
        return result.Success;
    }

    private static CalculatorResult Failure(string input, CalculatorErrorCode code, string message) =>
        new()
        {
            Success = false,
            Kind = CalculationKind.Error,
            Input = input,
            ErrorCode = code,
            ErrorMessage = message
        };

    private static CalculatorResult BuildNumberResult(string input, EvalValue value)
    {
        var display = FormatNumberResult(value);
        var bases = TryBuildAuxiliaryBases(value);

        return new CalculatorResult
        {
            Success = true,
            Kind = CalculationKind.Number,
            Input = input,
            DisplayText = display,
            EquationText = string.Concat(input, " = ", display),
            HasNumericValue = true,
            NumericValue = value.Number,
            IntegerValue = value.HasExact ? value.Exact : bases?.IntegerValue,
            Bases = bases
        };
    }

    private static string FormatNumberResult(EvalValue value)
    {
        if (value.HasExact)
        {
            var digits = value.Exact.ToString(CultureInfo.InvariantCulture);
            if (digits.Length <= MaxExactDisplayDigits)
            {
                return digits;
            }
        }

        return CalcValueFormatter.Format(value.Number);
    }

    private static BaseRepresentation? TryBuildAuxiliaryBases(EvalValue value)
    {
        BigInteger integer;
        if (value.HasExact)
        {
            integer = value.Exact;
        }
        else if (double.IsFinite(value.Number)
                 && value.Number >= 0d
                 && Math.Floor(value.Number) == value.Number)
        {
            integer = new BigInteger(value.Number);
        }
        else
        {
            return null;
        }

        if (integer.Sign < 0 || integer.GetBitLength() > MaxAuxiliaryBits)
        {
            return null;
        }

        return BuildBases(integer);
    }

    private static CalculatorResult ConvertToRadix(string input, RadixTarget target, EvalValue value)
    {
        BigInteger integer;
        if (value.HasExact)
        {
            integer = value.Exact;
        }
        else if (double.IsFinite(value.Number)
                 && value.Number >= 0d
                 && Math.Floor(value.Number) == value.Number)
        {
            // 使用已有 NumberBaseConverter 支持任意精度：这里从 double 的整数值构造 BigInteger。
            integer = new BigInteger(value.Number);
        }
        else
        {
            return Failure(
                input,
                CalculatorErrorCode.RadixRequiresNonNegativeInteger,
                "进制转换只支持非负整数结果（当前结果不是非负整数）。");
        }

        if (integer.Sign < 0)
        {
            return Failure(
                input,
                CalculatorErrorCode.RadixRequiresNonNegativeInteger,
                "进制转换只支持非负整数结果（当前结果为负数）。");
        }

        var bases = BuildBases(integer);
        var display = bases.GetText(target);

        return new CalculatorResult
        {
            Success = true,
            Kind = CalculationKind.Radix,
            Input = input,
            DisplayText = display,
            EquationText = string.Concat(input, " = ", display),
            HasNumericValue = false,
            IntegerValue = integer,
            TargetRadix = target,
            Bases = bases
        };
    }

    private static BaseRepresentation BuildBases(BigInteger value)
    {
        var decimalText = NumberBaseConverter.ToBase(value, NumberBaseConverter.RadixDecimal);
        var hex = string.Concat("0x", NumberBaseConverter.ToBase(value, NumberBaseConverter.RadixHexadecimal));
        var bin = string.Concat("0b", NumberBaseConverter.ToBase(value, NumberBaseConverter.RadixBinary));
        var oct = string.Concat("0o", NumberBaseConverter.ToBase(value, NumberBaseConverter.RadixOctal));
        return new BaseRepresentation(value, decimalText, hex, bin, oct);
    }

    private static RadixTarget? ParseRadixTarget(string text) => text.ToLowerInvariant() switch
    {
        "hex" or "hexadecimal" => RadixTarget.Hexadecimal,
        "bin" or "binary" => RadixTarget.Binary,
        "oct" or "octal" => RadixTarget.Octal,
        "dec" or "decimal" => RadixTarget.Decimal,
        _ => null
    };

    private static EvalValue EvaluateNumeric(string text)
    {
        var tokens = Tokenize(text);
        var parser = new Parser(tokens);
        var value = parser.ParseAll();
        EnsureFinite(value.Number);
        return value;
    }

    private static bool IsFunctionName(string name) =>
        OneArgumentFunctions.Contains(name) || TwoArgumentFunctions.Contains(name) || name is "min" or "max";

    #region 词法分析

    private enum TokenKind
    {
        Number,
        Identifier,
        Plus,
        Minus,
        Star,
        Slash,
        Caret,
        Percent,
        LeftParen,
        RightParen,
        Comma,
        Of,
        End
    }

    private readonly struct Token
    {
        public Token(TokenKind kind, string text, int position)
            : this(kind, text, position, 0d, false, BigInteger.Zero)
        {
        }

        public Token(
            TokenKind kind,
            string text,
            int position,
            double number,
            bool hasExactInteger,
            BigInteger exactInteger)
        {
            Kind = kind;
            Text = text;
            Position = position;
            Number = number;
            HasExactInteger = hasExactInteger;
            ExactInteger = exactInteger;
        }

        public TokenKind Kind { get; }

        public string Text { get; }

        public int Position { get; }

        public double Number { get; }

        public bool HasExactInteger { get; }

        public BigInteger ExactInteger { get; }
    }

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        var index = 0;

        while (index < text.Length)
        {
            var character = text[index];
            if (char.IsWhiteSpace(character))
            {
                index++;
                continue;
            }

            switch (character)
            {
                case '+':
                    tokens.Add(new Token(TokenKind.Plus, "+", index));
                    index++;
                    continue;
                case '-':
                case '−':
                    tokens.Add(new Token(TokenKind.Minus, "-", index));
                    index++;
                    continue;
                case '*':
                case '×':
                    tokens.Add(new Token(TokenKind.Star, "*", index));
                    index++;
                    continue;
                case '/':
                case '÷':
                    tokens.Add(new Token(TokenKind.Slash, "/", index));
                    index++;
                    continue;
                case '^':
                    tokens.Add(new Token(TokenKind.Caret, "^", index));
                    index++;
                    continue;
                case '%':
                    tokens.Add(new Token(TokenKind.Percent, "%", index));
                    index++;
                    continue;
                case '(':
                    tokens.Add(new Token(TokenKind.LeftParen, "(", index));
                    index++;
                    continue;
                case ')':
                    tokens.Add(new Token(TokenKind.RightParen, ")", index));
                    index++;
                    continue;
                case ',':
                    tokens.Add(new Token(TokenKind.Comma, ",", index));
                    index++;
                    continue;
            }

            if (char.IsDigit(character)
                || (character == '.' && index + 1 < text.Length && char.IsDigit(text[index + 1])))
            {
                index = ReadNumber(text, index, tokens);
                continue;
            }

            if (char.IsLetter(character) || character == '_')
            {
                index = ReadIdentifier(text, index, tokens);
                continue;
            }

            throw new CalcException(
                CalculatorErrorCode.SyntaxError,
                $"不支持的字符“{character}”（第 {index + 1} 个字符）。");
        }

        tokens.Add(new Token(TokenKind.End, string.Empty, text.Length));
        return tokens;
    }

    private static int ReadIdentifier(string text, int start, List<Token> tokens)
    {
        var index = start + 1;
        while (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] == '_'))
        {
            index++;
        }

        var word = text.Substring(start, index - start);
        if (word.Equals("of", StringComparison.OrdinalIgnoreCase))
        {
            tokens.Add(new Token(TokenKind.Of, word, start));
        }
        else
        {
            tokens.Add(new Token(TokenKind.Identifier, word, start));
        }

        return index;
    }

    private static int ReadNumber(string text, int start, List<Token> tokens)
    {
        var index = start;

        // 0x / 0b / 0o 字面量。
        if (text[index] == '0'
            && index + 1 < text.Length
            && (text[index + 1] is 'x' or 'X' or 'b' or 'B' or 'o' or 'O'))
        {
            var prefix = char.ToLowerInvariant(text[index + 1]);
            var radix = prefix switch { 'x' => 16, 'b' => 2, _ => 8 };
            index += 2;
            var digitsStart = index;
            var value = BigInteger.Zero;

            while (index < text.Length)
            {
                var digit = DigitValue(text[index], radix);
                if (digit < 0)
                {
                    break;
                }

                value = value * radix + digit;
                index++;
            }

            if (index == digitsStart)
            {
                throw new CalcException(
                    CalculatorErrorCode.SyntaxError,
                    $"“0{prefix}”后缺少{GetRadixName(radix)}数字。");
            }

            if (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] == '_'))
            {
                throw new CalcException(
                    CalculatorErrorCode.SyntaxError,
                    $"无效的{GetRadixName(radix)}字面量：第 {index + 1} 个字符“{text[index]}”不属于该进制，或字面量后缺少运算符。");
            }

            var number = (double)value;
            if (!double.IsFinite(number))
            {
                throw new CalcException(
                    CalculatorErrorCode.Overflow,
                    "该进制字面量超出可表示的数值范围。");
            }

            tokens.Add(new Token(
                TokenKind.Number,
                text.Substring(start, index - start),
                start,
                number,
                true,
                value));
            return index;
        }

        // 十进制字面量，可带小数点和科学计数法指数。
        while (index < text.Length && char.IsDigit(text[index]))
        {
            index++;
        }

        var hasDot = false;
        if (index < text.Length && text[index] == '.')
        {
            hasDot = true;
            index++;
            while (index < text.Length && char.IsDigit(text[index]))
            {
                index++;
            }
        }

        var hasExponent = false;
        if (index < text.Length && (text[index] == 'e' || text[index] == 'E'))
        {
            var lookahead = index + 1;
            if (lookahead < text.Length && (text[lookahead] == '+' || text[lookahead] == '-'))
            {
                lookahead++;
            }

            var digitStart = lookahead;
            while (lookahead < text.Length && char.IsDigit(text[lookahead]))
            {
                lookahead++;
            }

            if (lookahead > digitStart)
            {
                hasExponent = true;
                index = lookahead;
            }
        }

        var literal = text.Substring(start, index - start);
        if (!double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            throw new CalcException(CalculatorErrorCode.SyntaxError, $"无法解析数字“{literal}”。");
        }

        if (!double.IsFinite(parsed))
        {
            throw new CalcException(CalculatorErrorCode.Overflow, $"数字“{literal}”超出可表示的数值范围。");
        }

        if (!hasDot && !hasExponent)
        {
            if (!BigInteger.TryParse(literal, NumberStyles.None, CultureInfo.InvariantCulture, out var exact))
            {
                throw new CalcException(CalculatorErrorCode.SyntaxError, $"无法解析整数“{literal}”。");
            }

            tokens.Add(new Token(TokenKind.Number, literal, start, parsed, true, exact));
        }
        else
        {
            tokens.Add(new Token(TokenKind.Number, literal, start, parsed, false, BigInteger.Zero));
        }

        return index;
    }

    private static int DigitValue(char character, int radix)
    {
        int value;
        if (character is >= '0' and <= '9')
        {
            value = character - '0';
        }
        else if (character is >= 'a' and <= 'f')
        {
            value = character - 'a' + 10;
        }
        else if (character is >= 'A' and <= 'F')
        {
            value = character - 'A' + 10;
        }
        else
        {
            return -1;
        }

        return value < radix ? value : -1;
    }

    private static string GetRadixName(int radix) => radix switch
    {
        2 => "二进制",
        8 => "八进制",
        16 => "十六进制",
        _ => "十进制"
    };

    #endregion

    #region 语法分析与求值

    /// <summary>一个求值中间结果。HasExact 为 true 时 Exact 是对应的精确整数。</summary>
    private readonly record struct EvalValue(double Number, bool HasExact, BigInteger Exact, bool IsBarePercent);

    private sealed class CalcException : Exception
    {
        public CalcException(CalculatorErrorCode code, string message)
            : base(message)
        {
            Code = code;
        }

        public CalculatorErrorCode Code { get; }
    }

    private sealed class Parser
    {
        private readonly List<Token> _tokens;
        private int _index;

        public Parser(List<Token> tokens)
        {
            _tokens = tokens;
        }

        private Token Peek => _tokens[_index];

        public EvalValue ParseAll()
        {
            var value = ParseAdditive();
            if (Peek.Kind != TokenKind.End)
            {
                throw new CalcException(CalculatorErrorCode.SyntaxError, BuildUnexpectedTokenMessage(Peek));
            }

            return value;
        }

        private Token Consume()
        {
            var token = _tokens[_index];
            if (_index < _tokens.Count - 1)
            {
                _index++;
            }

            return token;
        }

        private EvalValue ParseAdditive()
        {
            var left = ParseMultiplicative();

            while (Peek.Kind is TokenKind.Plus or TokenKind.Minus)
            {
                var op = Consume().Kind;
                var right = ParseMultiplicative();

                // 常见计算器语义：加减法中的裸百分数按左值的百分比计算，例如 100 + 10% = 110。
                if (right.IsBarePercent && !left.IsBarePercent)
                {
                    right = Multiply(left, FromNumber(right.Number));
                }

                left = op == TokenKind.Plus ? Add(left, right) : Subtract(left, right);
            }

            return left;
        }

        private EvalValue ParseMultiplicative()
        {
            var left = ParseUnary();
            var combined = false;

            while (true)
            {
                var kind = Peek.Kind;
                if (kind == TokenKind.Star)
                {
                    Consume();
                    left = Multiply(left, ParseUnary());
                    combined = true;
                }
                else if (kind == TokenKind.Slash)
                {
                    Consume();
                    left = Divide(left, ParseUnary());
                    combined = true;
                }
                else if (kind == TokenKind.Of)
                {
                    Consume();
                    left = Multiply(left, ParseUnary());
                    combined = true;
                }
                else if (IsImplicitMultiplicationStart())
                {
                    left = Multiply(left, ParseUnary());
                    combined = true;
                }
                else
                {
                    break;
                }
            }

            return combined
                ? new EvalValue(left.Number, left.HasExact, left.Exact, false)
                : left;
        }

        private bool IsImplicitMultiplicationStart()
        {
            var next = Peek.Kind;
            if (next is TokenKind.Identifier or TokenKind.LeftParen)
            {
                return true;
            }

            if (next == TokenKind.Number && _index > 0)
            {
                // 允许 (2)3 或 pi 2 这样的写法；但 “2 3” 是错误，而不是 2×3。
                var previous = _tokens[_index - 1];
                return previous.Kind == TokenKind.RightParen
                    || (previous.Kind == TokenKind.Identifier && !IsFunctionName(previous.Text));
            }

            return false;
        }

        private EvalValue ParseUnary()
        {
            if (Peek.Kind == TokenKind.Plus)
            {
                Consume();
                return ParseUnary();
            }

            if (Peek.Kind == TokenKind.Minus)
            {
                Consume();
                var operand = ParseUnary();
                return Negate(operand);
            }

            return ParsePower();
        }

        private EvalValue ParsePower()
        {
            var baseValue = ParsePostfix();
            if (Peek.Kind == TokenKind.Caret)
            {
                Consume();
                var exponent = ParseUnary();
                return Power(baseValue, exponent);
            }

            return baseValue;
        }

        private EvalValue ParsePostfix()
        {
            var value = ParsePrimary();
            while (Peek.Kind == TokenKind.Percent)
            {
                Consume();
                value = ApplyPercent(value);
            }

            return value;
        }

        private EvalValue ParsePrimary()
        {
            var token = Peek;
            switch (token.Kind)
            {
                case TokenKind.Number:
                    Consume();
                    return new EvalValue(token.Number, token.HasExactInteger, token.ExactInteger, false);

                case TokenKind.Identifier:
                    Consume();
                    return ParseIdentifier(token);

                case TokenKind.LeftParen:
                {
                    Consume();
                    var inner = ParseAdditive();
                    if (Peek.Kind != TokenKind.RightParen)
                    {
                        throw new CalcException(
                            CalculatorErrorCode.SyntaxError,
                            $"缺少右括号“)”（起始于第 {token.Position + 1} 个字符）。");
                    }

                    Consume();
                    return inner;
                }

                case TokenKind.End:
                    throw new CalcException(CalculatorErrorCode.SyntaxError, "表达式不完整，末尾缺少数值。");

                case TokenKind.RightParen:
                    throw new CalcException(
                        CalculatorErrorCode.SyntaxError,
                        $"括号内缺少表达式（第 {token.Position + 1} 个字符）。");

                default:
                    throw new CalcException(
                        CalculatorErrorCode.SyntaxError,
                        $"第 {token.Position + 1} 个字符处应为数值、常量、函数或左括号。");
            }
        }

        private EvalValue ParseIdentifier(Token token)
        {
            var name = token.Text.ToLowerInvariant();
            switch (name)
            {
                case "pi":
                case "π":
                    return FromNumber(Math.PI);
                case "tau":
                case "τ":
                    return FromNumber(Math.Tau);
                case "e":
                    return FromNumber(Math.E);
            }

            if (!IsFunctionName(name))
            {
                if (Peek.Kind == TokenKind.LeftParen)
                {
                    throw new CalcException(
                        CalculatorErrorCode.UnknownFunction,
                        $"不支持的函数“{token.Text}”。");
                }

                throw new CalcException(
                    CalculatorErrorCode.UnknownIdentifier,
                    $"未知的常量或函数“{token.Text}”。");
            }

            if (Peek.Kind != TokenKind.LeftParen)
            {
                throw new CalcException(
                    CalculatorErrorCode.SyntaxError,
                    $"函数 {name} 需要括号，例如 {name}(1)。");
            }

            Consume(); // '('

            var args = new List<EvalValue>();
            if (Peek.Kind == TokenKind.RightParen)
            {
                Consume();
                return ApplyFunction(name, args);
            }

            while (true)
            {
                args.Add(ParseAdditive());
                if (Peek.Kind == TokenKind.Comma)
                {
                    Consume();
                    continue;
                }

                break;
            }

            if (Peek.Kind != TokenKind.RightParen)
            {
                throw new CalcException(
                    CalculatorErrorCode.SyntaxError,
                    $"函数 {name} 的参数列表缺少右括号“)”。");
            }

            Consume();
            return ApplyFunction(name, args);
        }

        private static string BuildUnexpectedTokenMessage(Token token) => token.Kind switch
        {
            TokenKind.Number => $"数字“{token.Text}”前缺少运算符（第 {token.Position + 1} 个字符）。",
            TokenKind.RightParen => $"多余的右括号“)”（第 {token.Position + 1} 个字符）。",
            TokenKind.Comma => $"逗号只能用于分隔函数参数（第 {token.Position + 1} 个字符）。",
            TokenKind.Identifier => $"标识符“{token.Text}”前缺少运算符（第 {token.Position + 1} 个字符）。",
            _ => $"无法解析第 {token.Position + 1} 个字符附近的内容。"
        };
    }

    private static EvalValue FromNumber(double number) => new(number, false, BigInteger.Zero, false);

    private static EvalValue Add(EvalValue left, EvalValue right)
    {
        var value = left.Number + right.Number;
        EnsureFinite(value);
        var hasExact = left.HasExact && right.HasExact;
        return new EvalValue(value, hasExact, hasExact ? left.Exact + right.Exact : BigInteger.Zero, false);
    }

    private static EvalValue Subtract(EvalValue left, EvalValue right)
    {
        var value = left.Number - right.Number;
        EnsureFinite(value);
        var hasExact = left.HasExact && right.HasExact;
        return new EvalValue(value, hasExact, hasExact ? left.Exact - right.Exact : BigInteger.Zero, false);
    }

    private static EvalValue Multiply(EvalValue left, EvalValue right)
    {
        var value = left.Number * right.Number;
        EnsureFinite(value);
        var hasExact = left.HasExact && right.HasExact;
        return new EvalValue(value, hasExact, hasExact ? left.Exact * right.Exact : BigInteger.Zero, false);
    }

    private static EvalValue Divide(EvalValue left, EvalValue right)
    {
        if (right.Number == 0d)
        {
            throw new CalcException(CalculatorErrorCode.DivisionByZero, "除数不能为零。");
        }

        var value = left.Number / right.Number;
        EnsureFinite(value);

        var hasExact = left.HasExact
            && right.HasExact
            && !right.Exact.IsZero
            && (left.Exact % right.Exact).IsZero;
        return new EvalValue(value, hasExact, hasExact ? left.Exact / right.Exact : BigInteger.Zero, false);
    }

    private static EvalValue Negate(EvalValue value) =>
        new(
            -value.Number,
            value.HasExact,
            value.HasExact ? -value.Exact : BigInteger.Zero,
            value.IsBarePercent);

    private static EvalValue ApplyPercent(EvalValue value)
    {
        var number = value.Number / 100d;
        EnsureFinite(number);
        return new EvalValue(number, false, BigInteger.Zero, true);
    }

    private static EvalValue Power(EvalValue left, EvalValue right)
    {
        var value = Math.Pow(left.Number, right.Number);
        if (double.IsNaN(value))
        {
            throw new CalcException(
                CalculatorErrorCode.DomainError,
                "乘方没有实数结果（底数为负数且指数不是整数）。");
        }

        if (double.IsInfinity(value))
        {
            throw new CalcException(
                CalculatorErrorCode.Overflow,
                "乘方结果溢出，超出可表示的数值范围。");
        }

        var hasExact = false;
        var exact = BigInteger.Zero;

        if (left.HasExact
            && right.HasExact
            && right.Exact.Sign >= 0
            && right.Exact <= int.MaxValue)
        {
            var exponent = (int)right.Exact;
            if (exponent == 0)
            {
                hasExact = true;
                exact = BigInteger.One;
            }
            else if (left.Exact.IsZero)
            {
                hasExact = true;
                exact = BigInteger.Zero;
            }
            else
            {
                var bitLength = BigInteger.Abs(left.Exact).GetBitLength();
                if (bitLength * (long)exponent <= MaxExactIntegerBits)
                {
                    hasExact = true;
                    exact = BigInteger.Pow(left.Exact, exponent);
                }
            }
        }

        if (!hasExact && TryGetExactFromDouble(value, out var fallback))
        {
            hasExact = true;
            exact = fallback;
        }

        return new EvalValue(value, hasExact, exact, false);
    }

    private static EvalValue ApplyFunction(string name, List<EvalValue> args)
    {
        if (name is "min" or "max")
        {
            if (args.Count == 0)
            {
                throw new CalcException(
                    CalculatorErrorCode.WrongArgumentCount,
                    $"函数 {name} 至少需要 1 个参数。");
            }

            var chosen = args[0];
            for (var index = 1; index < args.Count; index++)
            {
                var candidate = args[index];
                if (name == "min" ? candidate.Number < chosen.Number : candidate.Number > chosen.Number)
                {
                    chosen = candidate;
                }
            }

            return new EvalValue(chosen.Number, chosen.HasExact, chosen.Exact, false);
        }

        if (name is "atan2" or "pow")
        {
            if (args.Count != 2)
            {
                throw new CalcException(
                    CalculatorErrorCode.WrongArgumentCount,
                    $"函数 {name} 需要 2 个参数，当前为 {args.Count} 个。");
            }

            if (name == "atan2")
            {
                var angle = Math.Atan2(args[0].Number, args[1].Number);
                EnsureFinite(angle);
                return FromNumber(angle);
            }

            return Power(args[0], args[1]);
        }

        if (args.Count != 1)
        {
            throw new CalcException(
                CalculatorErrorCode.WrongArgumentCount,
                $"函数 {name} 需要 1 个参数，当前为 {args.Count} 个。");
        }

        var argument = args[0];
        var x = argument.Number;
        double result;

        switch (name)
        {
            case "sqrt":
                if (x < 0d)
                {
                    throw new CalcException(CalculatorErrorCode.DomainError, "sqrt 的参数不能小于 0。");
                }

                result = Math.Sqrt(x);
                break;

            case "cbrt":
                result = Math.Cbrt(x);
                break;

            case "abs":
                result = Math.Abs(x);
                return new EvalValue(
                    result,
                    argument.HasExact,
                    argument.HasExact ? BigInteger.Abs(argument.Exact) : BigInteger.Zero,
                    false);

            case "sign":
            {
                var sign = Math.Sign(x);
                return new EvalValue(sign, true, new BigInteger(sign), false);
            }

            case "round":
                result = Math.Round(x, MidpointRounding.AwayFromZero);
                break;

            case "floor":
                result = Math.Floor(x);
                break;

            case "ceil":
                result = Math.Ceiling(x);
                break;

            case "trunc":
                result = Math.Truncate(x);
                break;

            case "sin":
                result = Math.Sin(x);
                break;

            case "cos":
                result = Math.Cos(x);
                break;

            case "tan":
                result = Math.Tan(x);
                break;

            case "asin":
                if (x < -1d || x > 1d)
                {
                    throw new CalcException(CalculatorErrorCode.DomainError, "asin 的参数必须在 [-1, 1] 内。");
                }

                result = Math.Asin(x);
                break;

            case "acos":
                if (x < -1d || x > 1d)
                {
                    throw new CalcException(CalculatorErrorCode.DomainError, "acos 的参数必须在 [-1, 1] 内。");
                }

                result = Math.Acos(x);
                break;

            case "atan":
                result = Math.Atan(x);
                break;

            case "sinh":
                result = Math.Sinh(x);
                break;

            case "cosh":
                result = Math.Cosh(x);
                break;

            case "tanh":
                result = Math.Tanh(x);
                break;

            case "exp":
                result = Math.Exp(x);
                break;

            case "ln":
                if (x <= 0d)
                {
                    throw new CalcException(CalculatorErrorCode.DomainError, "ln 的参数必须大于 0。");
                }

                result = Math.Log(x);
                break;

            case "log":
            case "log10":
                if (x <= 0d)
                {
                    throw new CalcException(CalculatorErrorCode.DomainError, $"{name} 的参数必须大于 0。");
                }

                result = Math.Log10(x);
                break;

            case "log2":
                if (x <= 0d)
                {
                    throw new CalcException(CalculatorErrorCode.DomainError, "log2 的参数必须大于 0。");
                }

                result = Math.Log2(x);
                break;

            default:
                throw new CalcException(CalculatorErrorCode.UnknownFunction, $"不支持的函数“{name}”。");
        }

        EnsureFinite(result);

        // floor / ceil / trunc / round 等在精确整数输入上保持不变。
        if (argument.HasExact && (name is "floor" or "ceil" or "trunc" or "round"))
        {
            return new EvalValue(result, true, argument.Exact, false);
        }

        var hasExact = TryGetExactFromDouble(result, out var exact);
        return new EvalValue(result, hasExact, exact, false);
    }

    private static bool TryGetExactFromDouble(double number, out BigInteger exact)
    {
        if (double.IsFinite(number) && Math.Floor(number) == number)
        {
            exact = new BigInteger(number);
            return true;
        }

        exact = BigInteger.Zero;
        return false;
    }

    private static void EnsureFinite(double value)
    {
        if (double.IsNaN(value))
        {
            throw new CalcException(CalculatorErrorCode.NonFiniteResult, "计算结果不是有限数值（NaN）。");
        }

        if (double.IsInfinity(value))
        {
            throw new CalcException(CalculatorErrorCode.Overflow, "计算结果溢出，超出可表示的数值范围。");
        }
    }

    #endregion
}

/// <summary>统一的数值文本格式化：12 位有效数字，整数不带千分位以便直接复制。</summary>
internal static class CalcValueFormatter
{
    public static string Format(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsPositiveInfinity(value))
        {
            return "∞";
        }

        if (double.IsNegativeInfinity(value))
        {
            return "-∞";
        }

        if (value == 0d)
        {
            return "0";
        }

        // 中等大小的整数值直接写全，避免 1 TB = 1.09951162778E+12 B 这种不必要的科学计数法。
        if (Math.Abs(value) < 1e15d && Math.Truncate(value) == value)
        {
            return value.ToString("0", CultureInfo.InvariantCulture);
        }

        return value.ToString("G12", CultureInfo.InvariantCulture);
    }
}
