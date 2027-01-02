#nullable enable

using System.Globalization;

namespace EliTool.Core.FileTools;

/// <summary>文件占用的风险等级。仅用于展示与排序，任何等级都不会触发结束进程等操作。</summary>
public enum FileLockRiskLevel
{
    /// <summary>应用名与可执行路径都未知，无法判断风险。</summary>
    Unknown,

    /// <summary>普通应用进程。</summary>
    Normal,

    /// <summary>Windows 资源管理器（explorer.exe）；结束它会导致桌面重启，仅展示。</summary>
    Explorer,

    /// <summary>Windows 关键系统进程（PID 0/4、System、lsass、csrss 等）；绝不能结束。</summary>
    Critical
}

/// <summary>输入路径的校验状态。</summary>
public enum FileLockPathStatus
{
    Valid,
    EmptyPath,
    InvalidPath,
    NotFound,
    Directory,
    AccessDenied
}

/// <summary>一次只读占用扫描的状态。除 Completed 外均不产生进程结果。</summary>
public enum FileLockScanStatus
{
    /// <summary>扫描完成（Processes 可能为空）。</summary>
    Completed,
    EmptyPath,
    InvalidPath,
    NotFound,
    /// <summary>目标路径是目录；首版仅支持单个文件。</summary>
    IsDirectory,
    AccessDenied,
    /// <summary>当前系统无法使用 Restart Manager（rstrtmgr.dll 不可用）。</summary>
    RestartManagerUnavailable,
    Failed,
    Cancelled
}

/// <summary>尝试读取进程可执行路径的结果。</summary>
public enum FileLockExecutablePathStatus
{
    Available,
    /// <summary>OpenProcess 或 QueryFullProcessImageNameW 返回拒绝访问（受保护进程等）。</summary>
    AccessDenied,
    /// <summary>进程在读取路径前已退出。</summary>
    ProcessExited,
    Unavailable
}

/// <summary>Restart Manager 报告的应用程序类型（RM_APP_TYPE 的托管映射）。</summary>
public enum FileLockApplicationType
{
    Unknown,
    MainWindow,
    OtherWindow,
    Service,
    Explorer,
    Console,
    Critical
}

/// <summary>路径校验结果：状态、规范化后的完整路径与面向用户的中文说明。</summary>
public sealed record FileLockPathValidation
{
    public FileLockPathStatus Status { get; init; } = FileLockPathStatus.InvalidPath;

    /// <summary>Path.GetFullPath 规范化后的完整路径；输入无法解析时为空串。</summary>
    public string NormalizedPath { get; init; } = string.Empty;

    public string Message { get; init; } = string.Empty;

    public bool IsValid => Status == FileLockPathStatus.Valid;
}

/// <summary>一个占用目标文件的进程（来自 Restart Manager 的只读快照）。</summary>
public sealed record FileLockProcessInfo
{
    public int ProcessId { get; init; }

    /// <summary>Restart Manager 报告的应用名；为空时回退为可执行文件名或“PID n”。</summary>
    public string ApplicationName { get; init; } = string.Empty;

    /// <summary>可执行文件完整路径；仅当 <see cref="ExecutablePathStatus"/> 为 Available 时有效。</summary>
    public string ExecutablePath { get; init; } = string.Empty;

    public FileLockExecutablePathStatus ExecutablePathStatus { get; init; } = FileLockExecutablePathStatus.Unavailable;

    /// <summary>Restart Manager 报告的服务短名；非服务进程为空串。</summary>
    public string ServiceShortName { get; init; } = string.Empty;

    public FileLockApplicationType ApplicationType { get; init; } = FileLockApplicationType.Unknown;

    public bool IsRestartable { get; init; }

    /// <summary>本次扫描注册的目标文件（Restart Manager 单文件会话下即目标文件）。</summary>
    public string LockedFilePath { get; init; } = string.Empty;

    public FileLockRiskLevel RiskLevel { get; init; } = FileLockRiskLevel.Unknown;

    /// <summary>风险等级的中文说明（只读提示）。</summary>
    public string RiskReason { get; init; } = string.Empty;

    public bool HasExecutablePath => ExecutablePath.Length > 0 && ExecutablePathStatus == FileLockExecutablePathStatus.Available;

    public bool IsCritical => RiskLevel == FileLockRiskLevel.Critical;
}

/// <summary>一次只读占用扫描的结果。</summary>
public sealed record FileLockScanResult
{
    public FileLockScanStatus Status { get; init; } = FileLockScanStatus.Failed;

    public string Message { get; init; } = string.Empty;

    /// <summary>校验通过后的目标文件完整路径；输入无效时为空串。</summary>
    public string NormalizedPath { get; init; } = string.Empty;

    /// <summary>占用进程（按风险等级从高到低、再按 PID 升序）；仅 Completed 时可能非空。</summary>
    public IReadOnlyList<FileLockProcessInfo> Processes { get; init; } = Array.Empty<FileLockProcessInfo>();

    public bool Succeeded => Status == FileLockScanStatus.Completed;

    /// <summary>扫描成功且 Restart Manager 没有报告任何占用进程。</summary>
    public bool IsEmpty => Succeeded && Processes.Count == 0;

    /// <summary>可执行路径不可读的进程数（仍保留 PID 与应用名）。</summary>
    public int UnreadableExecutablePathCount =>
        Processes.Count(process => process.ExecutablePathStatus != FileLockExecutablePathStatus.Available);

    public bool HasUnreadableExecutablePaths => UnreadableExecutablePathCount > 0;
}

/// <summary>扫描服务与界面共用的中文文案。</summary>
public static class FileLockMessages
{
    /// <summary>Restart Manager 扫描成功但没有任何占用进程时的明确提示。</summary>
    public const string NoLocksFound = "未发现占用（Restart Manager 范围内）。";

    public const string ReadOnlyNotice = "只读检测：不会结束进程，也不会修改、移动或删除文件。";

    public const string ScopeNotice = "Restart Manager 只能报告通过文件句柄占用该文件的进程；内核映射、内存映射或某些未注册的句柄可能不会出现在结果中。以管理员身份运行通常可以扩大可见范围。";

    public const string FileOnlyNotice = "首版仅支持检测单个文件，不支持目录；请选择目录中的具体文件。不使用未文档化的系统接口，不联网。";

    public static string FoundLocks(int processCount) =>
        string.Format(CultureInfo.CurrentCulture, "发现 {0:N0} 个占用进程（Restart Manager 范围内）。", processCount);
}
