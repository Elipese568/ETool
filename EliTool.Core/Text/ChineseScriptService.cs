#nullable enable

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: InternalsVisibleTo("EliTool.Tests")]

namespace EliTool.Core.Text;

/// <summary>简繁转换方向。</summary>
public enum ChineseScriptMode
{
    /// <summary>
    /// 自动判断方向：分别用系统映射试算「转简体」与「转繁体」，统计各有多少个字符会改变。
    /// 会因「转简体」而改变的字是繁体特征字，会因「转繁体」而改变的字是简体特征字；
    /// 繁体特征字更多时转简体，否则转繁体（两者相等或都为零时默认简体 → 繁体）。
    /// </summary>
    Auto = 0,

    /// <summary>简体 → 繁体。</summary>
    SimplifiedToTraditional = 1,

    /// <summary>繁体 → 简体。</summary>
    TraditionalToSimplified = 2
}

/// <summary>一次简繁转换的结果状态。</summary>
public enum ChineseScriptStatus
{
    /// <summary>转换成功；<see cref="ChineseScriptResult.Text"/> 为转换后的文本。</summary>
    Success,

    /// <summary>输入为 null 或空串，没有可转换的内容。</summary>
    EmptyInput,

    /// <summary>输入超过 <see cref="ChineseScriptService.MaxInputLength"/>，未执行转换。</summary>
    InputTooLong,

    /// <summary>传入了未定义的 <see cref="ChineseScriptMode"/> 值。</summary>
    InvalidMode,

    /// <summary>当前系统（非 Windows）不提供 LCMapStringEx。</summary>
    UnsupportedPlatform,

    /// <summary>Windows 系统 API 调用失败；<see cref="ChineseScriptResult.ErrorMessage"/> 给出中文提示。</summary>
    ConversionFailed
}

/// <summary>一次简繁转换的结果：状态、转换后文本、实际方向与自动判断的统计信息。</summary>
public sealed class ChineseScriptResult
{
    private ChineseScriptResult(
        ChineseScriptStatus status,
        string text,
        ChineseScriptMode requestedMode,
        ChineseScriptMode? effectiveMode,
        int? simplifiedCharacterCount,
        int? traditionalCharacterCount,
        bool changed,
        string? errorMessage)
    {
        Status = status;
        Text = text;
        RequestedMode = requestedMode;
        EffectiveMode = effectiveMode;
        SimplifiedCharacterCount = simplifiedCharacterCount;
        TraditionalCharacterCount = traditionalCharacterCount;
        Changed = changed;
        ErrorMessage = errorMessage;
    }

    /// <summary>结果状态。</summary>
    public ChineseScriptStatus Status { get; }

    /// <summary>转换后的文本；失败时为空串。</summary>
    public string Text { get; }

    /// <summary>调用方请求的方向（可能是 <see cref="ChineseScriptMode.Auto"/>）。</summary>
    public ChineseScriptMode RequestedMode { get; }

    /// <summary>实际采用的方向（永远是简体 → 繁体或繁体 → 简体）；失败时为 null。</summary>
    public ChineseScriptMode? EffectiveMode { get; }

    /// <summary>
    /// 自动模式下「转繁体」会改变的字符数，即文本中简体特征字的数量；
    /// 显式方向或失败时为 null。
    /// </summary>
    public int? SimplifiedCharacterCount { get; }

    /// <summary>
    /// 自动模式下「转简体」会改变的字符数，即文本中繁体特征字的数量；
    /// 显式方向或失败时为 null。
    /// </summary>
    public int? TraditionalCharacterCount { get; }

    /// <summary>转换后的文本是否与输入不同（按 Ordinal 比较）。</summary>
    public bool Changed { get; }

    /// <summary>失败时的中文提示；成功或空输入时为 null。</summary>
    public string? ErrorMessage { get; }

    /// <summary>是否转换成功。</summary>
    public bool IsSuccess => Status == ChineseScriptStatus.Success;

    internal static ChineseScriptResult Success(
        string text,
        ChineseScriptMode requestedMode,
        ChineseScriptMode effectiveMode,
        int? simplifiedCharacterCount,
        int? traditionalCharacterCount,
        bool changed) =>
        new(
            ChineseScriptStatus.Success,
            text,
            requestedMode,
            effectiveMode,
            simplifiedCharacterCount,
            traditionalCharacterCount,
            changed,
            null);

    internal static ChineseScriptResult Failure(ChineseScriptStatus status, ChineseScriptMode requestedMode, string? errorMessage) =>
        new(status, string.Empty, requestedMode, null, null, null, false, errorMessage);
}

/// <summary>
/// 纯离线的简繁转换服务。默认实现调用 Windows 的 <c>LCMapStringEx</c>（零新增依赖），
/// 只做字符级字形映射：不做词组/语境消歧，不做地区用词转换，不等同于 OpenCC。
/// 不读写文件、不联网、不访问剪贴板，也没有全局热键或后台任务。
/// </summary>
public static class ChineseScriptService
{
    /// <summary>输入文本的最大长度（UTF-16 码元数，2 MiB），与文本清理页保持一致。</summary>
    public const int MaxInputLength = 2 * 1024 * 1024;

    /// <summary>
    /// 按指定方向转换文本。null 或空串返回 <see cref="ChineseScriptStatus.EmptyInput"/>；
    /// 超过 <see cref="MaxInputLength"/> 返回 <see cref="ChineseScriptStatus.InputTooLong"/>；
    /// 系统不支持或系统 API 失败时返回对应状态与中文提示，不抛出异常。
    /// </summary>
    public static ChineseScriptResult Convert(string? input, ChineseScriptMode mode = ChineseScriptMode.Auto)
    {
        if (!IsSupportedMode(mode))
        {
            return ChineseScriptResult.Failure(ChineseScriptStatus.InvalidMode, mode, "不支持的转换模式。");
        }

        if (string.IsNullOrEmpty(input))
        {
            return ChineseScriptResult.Failure(ChineseScriptStatus.EmptyInput, mode, null);
        }

        if (input.Length > MaxInputLength)
        {
            return ChineseScriptResult.Failure(
                ChineseScriptStatus.InputTooLong,
                mode,
                string.Format(
                    CultureInfo.CurrentCulture,
                    "输入过长：最多支持 {0:N0} 个字符，当前 {1:N0} 个字符。请缩短文本后再转换。",
                    MaxInputLength,
                    input.Length));
        }

        if (mode == ChineseScriptMode.Auto)
        {
            return ConvertAuto(input);
        }

        var mapped = ChineseScriptMapperProvider.Current.Map(input, mode);
        if (!mapped.IsSuccess)
        {
            return ChineseScriptResult.Failure(mapped.Status, mode, mapped.ErrorMessage);
        }

        var text = mapped.Text ?? string.Empty;
        return ChineseScriptResult.Success(
            text,
            mode,
            mode,
            null,
            null,
            !string.Equals(text, input, StringComparison.Ordinal));
    }

    /// <summary>
    /// <see cref="Convert"/> 的 Try 形式：成功时返回 true 并给出结果；失败时返回 false，
    /// <paramref name="errorMessage"/> 为可直接显示的中文提示（空输入也有提示）。
    /// </summary>
    public static bool TryConvert(string? input, ChineseScriptMode mode, out string output, out string? errorMessage)
    {
        var result = Convert(input, mode);
        if (result.IsSuccess)
        {
            output = result.Text;
            errorMessage = null;
            return true;
        }

        output = string.Empty;
        errorMessage = result.Status == ChineseScriptStatus.EmptyInput
            ? "请先输入要转换的文本。"
            : result.ErrorMessage ?? "简繁转换失败。";
        return false;
    }

    private static ChineseScriptResult ConvertAuto(string input)
    {
        var mapper = ChineseScriptMapperProvider.Current;

        // 先分别试算两个方向：会因「转简体」而改变的字是繁体特征字，会因「转繁体」而改变的字是简体特征字。
        var toSimplified = mapper.Map(input, ChineseScriptMode.TraditionalToSimplified);
        if (!toSimplified.IsSuccess)
        {
            return ChineseScriptResult.Failure(toSimplified.Status, ChineseScriptMode.Auto, toSimplified.ErrorMessage);
        }

        var toTraditional = mapper.Map(input, ChineseScriptMode.SimplifiedToTraditional);
        if (!toTraditional.IsSuccess)
        {
            return ChineseScriptResult.Failure(toTraditional.Status, ChineseScriptMode.Auto, toTraditional.ErrorMessage);
        }

        var simplifiedText = toSimplified.Text ?? string.Empty;
        var traditionalText = toTraditional.Text ?? string.Empty;
        var traditionalCharacterCount = CountDifferences(input, simplifiedText);
        var simplifiedCharacterCount = CountDifferences(input, traditionalText);

        // 繁体特征字更多 → 转简体；否则（简体特征字更多、两者相等或都为零）→ 转繁体，作为默认方向。
        var effectiveMode = traditionalCharacterCount > simplifiedCharacterCount
            ? ChineseScriptMode.TraditionalToSimplified
            : ChineseScriptMode.SimplifiedToTraditional;
        var text = effectiveMode == ChineseScriptMode.TraditionalToSimplified ? simplifiedText : traditionalText;

        return ChineseScriptResult.Success(
            text,
            ChineseScriptMode.Auto,
            effectiveMode,
            simplifiedCharacterCount,
            traditionalCharacterCount,
            !string.Equals(text, input, StringComparison.Ordinal));
    }

    /// <summary>逐 UTF-16 码元比较两段文本的差异数量；长度不同时把长度差也计入。</summary>
    private static int CountDifferences(string original, string mapped)
    {
        var commonLength = Math.Min(original.Length, mapped.Length);
        var differences = Math.Abs(original.Length - mapped.Length);
        for (var i = 0; i < commonLength; i++)
        {
            if (original[i] != mapped[i])
            {
                differences++;
            }
        }

        return differences;
    }

    private static bool IsSupportedMode(ChineseScriptMode mode) =>
        mode is ChineseScriptMode.Auto or ChineseScriptMode.SimplifiedToTraditional or ChineseScriptMode.TraditionalToSimplified;
}

/// <summary>平台映射结果：成功时带转换文本，失败时带状态与中文提示。</summary>
internal sealed class ChineseScriptMapResult
{
    private ChineseScriptMapResult(bool isSuccess, string text, ChineseScriptStatus status, string? errorMessage)
    {
        IsSuccess = isSuccess;
        Text = text;
        Status = status;
        ErrorMessage = errorMessage;
    }

    internal bool IsSuccess { get; }

    internal string Text { get; }

    internal ChineseScriptStatus Status { get; }

    internal string? ErrorMessage { get; }

    internal static ChineseScriptMapResult Success(string text) =>
        new(true, text, ChineseScriptStatus.Success, null);

    internal static ChineseScriptMapResult Failure(ChineseScriptStatus status, string errorMessage) =>
        new(false, string.Empty, status, errorMessage);
}

/// <summary>单个方向的文本映射器；默认实现是 <see cref="WindowsChineseScriptMapper"/>，测试可替换。</summary>
internal interface IChineseScriptMapper
{
    ChineseScriptMapResult Map(string text, ChineseScriptMode direction);
}

/// <summary>
/// 当前使用的映射器。默认是 Windows 实现；测试通过 <c>InternalsVisibleTo</c> 调用 <see cref="Use"/>，
/// 只在当前异步执行流（AsyncLocal）内生效，用完即恢复，不会干扰并行运行的其他测试。
/// </summary>
internal static class ChineseScriptMapperProvider
{
    private static readonly AsyncLocal<IChineseScriptMapper?> Override = new();

    internal static IChineseScriptMapper Current => Override.Value ?? WindowsChineseScriptMapper.Instance;

    /// <summary>在当前异步执行流内临时改用指定映射器；Dispose 后恢复之前的值。</summary>
    internal static IDisposable Use(IChineseScriptMapper mapper)
    {
        ArgumentNullException.ThrowIfNull(mapper);
        return new MapperOverrideScope(mapper);
    }

    private sealed class MapperOverrideScope : IDisposable
    {
        private readonly IChineseScriptMapper? _previous;
        private bool _disposed;

        internal MapperOverrideScope(IChineseScriptMapper mapper)
        {
            _previous = Override.Value;
            Override.Value = mapper;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Override.Value = _previous;
        }
    }
}

/// <summary>
/// 基于 Windows <c>LCMapStringEx</c> 的字符级简繁映射。
/// 简体方向使用 <c>zh-CN</c> + <c>LCMAP_SIMPLIFIED_CHINESE</c>，
/// 繁体方向使用 <c>zh-TW</c> + <c>LCMAP_TRADITIONAL_CHINESE</c>。
/// 只在本机进程内同步调用，不写文件、不联网。
/// </summary>
internal sealed class WindowsChineseScriptMapper : IChineseScriptMapper
{
    private const uint LcmapSimplifiedChinese = 0x02000000;
    private const uint LcmapTraditionalChinese = 0x04000000;
    private const string LocaleSimplifiedChinese = "zh-CN";
    private const string LocaleTraditionalChinese = "zh-TW";

    internal static WindowsChineseScriptMapper Instance { get; } = new();

    private WindowsChineseScriptMapper()
    {
    }

    public ChineseScriptMapResult Map(string text, ChineseScriptMode direction)
    {
        if (!OperatingSystem.IsWindows())
        {
            return UnsupportedPlatformResult();
        }

        if (string.IsNullOrEmpty(text))
        {
            return ChineseScriptMapResult.Success(string.Empty);
        }

        var toSimplified = direction == ChineseScriptMode.TraditionalToSimplified;
        var localeName = toSimplified ? LocaleSimplifiedChinese : LocaleTraditionalChinese;
        var mapFlags = toSimplified ? LcmapSimplifiedChinese : LcmapTraditionalChinese;

        try
        {
            // cchSrc 显式传长度（不用 -1）：空串在 LCMapStringEx 里会返回 ERROR_INVALID_PARAMETER，
            // 所以空串已在上面短路。cchDest = 0 时返回所需的 UTF-16 码元数（不含结尾 NUL）。
            var required = LCMapStringEx(localeName, mapFlags, text, text.Length, null, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (required <= 0)
            {
                return FailureFromLastError(Marshal.GetLastWin32Error());
            }

            // 多留一个字符放结尾 NUL（缓冲区足够时 API 会写入）。
            var buffer = new char[required + 1];
            var written = LCMapStringEx(localeName, mapFlags, text, text.Length, buffer, buffer.Length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (written <= 0)
            {
                return FailureFromLastError(Marshal.GetLastWin32Error());
            }

            // 第一次调用返回的长度不含结尾 NUL；用 Math.Min 防止个别系统版本把结尾 NUL 计入 written，
            // 同时保留文本中原本就有的内嵌 NUL（实测 LCMapStringEx 会原样传递）。
            var length = Math.Min(written, required);
            return ChineseScriptMapResult.Success(new string(buffer, 0, length));
        }
        catch (DllNotFoundException)
        {
            return UnsupportedPlatformResult();
        }
        catch (EntryPointNotFoundException)
        {
            return UnsupportedPlatformResult();
        }
        catch (BadImageFormatException)
        {
            return UnsupportedPlatformResult();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return ChineseScriptMapResult.Failure(
                ChineseScriptStatus.ConversionFailed,
                string.Format(CultureInfo.CurrentCulture, "Windows 系统简繁转换失败：{0}", exception.Message));
        }
    }

    private static ChineseScriptMapResult FailureFromLastError(int errorCode)
    {
        var detail = errorCode != 0
            ? string.Format(CultureInfo.CurrentCulture, "（Win32 错误码 {0}）", errorCode)
            : string.Empty;
        return ChineseScriptMapResult.Failure(
            ChineseScriptStatus.ConversionFailed,
            string.Format(
                CultureInfo.CurrentCulture,
                "Windows 系统简繁转换失败{0}。请确认系统已安装中文语言支持后重试。",
                detail));
    }

    private static ChineseScriptMapResult UnsupportedPlatformResult() =>
        ChineseScriptMapResult.Failure(
            ChineseScriptStatus.UnsupportedPlatform,
            "当前系统不支持 Windows 简繁转换（需要 LCMapStringEx）。请在 Windows 上使用本功能。");

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern int LCMapStringEx(
        string lpLocaleName,
        uint dwMapFlags,
        string lpSrcStr,
        int cchSrc,
        [Out] char[]? lpDestStr,
        int cchDest,
        IntPtr lpVersionInformation,
        IntPtr lpReserved,
        IntPtr sortHandle);
}
