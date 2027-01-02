using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using EliTool.Core.FileTools;

namespace EliTool.Services;

/// <summary>
/// 文件占用检测服务（只读首版）。对单个文件调用 Windows Restart Manager：
/// RmStartSession → RmRegisterResources → RmGetList（ERROR_MORE_DATA 时按所需数量重试）→ finally RmEndSession。
/// 只使用文档化的 Restart Manager / Process / Kernel32 接口：不结束进程、不重启 Explorer、不修改文件、
/// 不扫描目录、不联网、不使用未文档化 API。
/// </summary>
/// <remarks>
/// 限制：Restart Manager 只能发现通过文件句柄占用目标文件的进程；内核映射、内存映射或某些未注册的句柄
/// 可能漏报。普通权限下受保护进程可能不可见，或只能得到 PID/应用名而读不到可执行路径；
/// 以管理员身份运行可扩大可见范围。RmGetList 是同步的 Win32 调用，无法从外部中断：
/// 取消令牌会在调用开始前、调用之间与结果应用前被检查，已经发起的单次调用返回后才生效。
/// </remarks>
public sealed class FileLockService
{
    private const uint ProcessQueryLimitedInformation = 0x00001000;
    private const int ErrorSuccess = 0;
    private const int ErrorMoreData = 234;
    private const int ErrorInsufficientBuffer = 122;
    private const int ErrorInvalidParameter = 87;
    private const int ErrorAccessDenied = 5;
    private const int RmSessionKeyLength = 32;
    private const int MaxGetListAttempts = 8;
    private const uint MaxProcessCount = 16384;
    private const int InitialPathBufferLength = 1024;
    private const int MaxPathBufferLength = 32768;

    /// <summary>
    /// 在后台线程执行一次只读扫描。返回的结果描述状态与占用进程，不向调用方抛出可预期的异常。
    /// </summary>
    public Task<FileLockScanResult> ScanAsync(string? rawPath, CancellationToken cancellationToken = default)
        => Task.Run(() => Scan(rawPath, cancellationToken));

    /// <summary>
    /// 同步执行一次只读扫描（供后台线程、临时验证或测试使用）。
    /// 输入无效、路径不存在/是目录/无权限、Restart Manager 不可用或调用失败都会体现在返回结果的状态与消息中。
    /// </summary>
    public FileLockScanResult Scan(string? rawPath, CancellationToken cancellationToken = default)
    {
        var validation = FileLockPathValidator.Validate(rawPath);
        if (!validation.IsValid)
        {
            return new FileLockScanResult
            {
                Status = MapPathStatus(validation.Status),
                Message = validation.Message,
                NormalizedPath = validation.NormalizedPath
            };
        }

        var targetPath = validation.NormalizedPath;
        if (cancellationToken.IsCancellationRequested)
        {
            return Cancelled(targetPath);
        }

        uint sessionHandle = 0;
        var sessionStarted = false;

        try
        {
            var sessionKey = new StringBuilder(RmSessionKeyLength + 1);
            var startResult = NativeMethods.RmStartSession(out sessionHandle, 0, sessionKey);
            if (startResult != ErrorSuccess)
            {
                return Failed(targetPath, BuildRmError("无法启动 Restart Manager 会话", startResult));
            }

            sessionStarted = true;
            cancellationToken.ThrowIfCancellationRequested();

            var registerResult = NativeMethods.RmRegisterResources(
                sessionHandle,
                1,
                new[] { targetPath },
                0,
                null,
                0,
                null);
            if (registerResult != ErrorSuccess)
            {
                return Failed(targetPath, BuildRmError("无法把目标文件注册到 Restart Manager 会话", registerResult));
            }

            cancellationToken.ThrowIfCancellationRequested();

            var rawProcesses = new List<RM_PROCESS_INFO>();
            var listResult = QueryProcessInfos(sessionHandle, rawProcesses, cancellationToken, out var listError);
            if (listResult != ErrorSuccess)
            {
                return Failed(targetPath, listError);
            }

            cancellationToken.ThrowIfCancellationRequested();

            var processes = BuildProcesses(rawProcesses, targetPath);
            var message = processes.Count == 0
                ? FileLockMessages.NoLocksFound
                : FileLockMessages.FoundLocks(processes.Count);

            return new FileLockScanResult
            {
                Status = FileLockScanStatus.Completed,
                Message = message,
                NormalizedPath = targetPath,
                Processes = processes
            };
        }
        catch (OperationCanceledException)
        {
            return Cancelled(targetPath);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return Unavailable(targetPath);
        }
        catch (Exception exception)
        {
            return Failed(targetPath, $"扫描时出现意外错误：{exception.Message}");
        }
        finally
        {
            if (sessionStarted)
            {
                try
                {
                    // 无论成功、失败还是取消，只要会话已启动就一定要结束它。
                    NativeMethods.RmEndSession(sessionHandle);
                }
                catch
                {
                    // 清理会话失败不覆盖已经得到的只读结果，也不向 UI 线程抛出。
                }
            }
        }
    }

    /// <summary>
    /// 读取占用进程：先用 nProcInfo=0 询问所需数量，返回 ERROR_MORE_DATA 时按 pnProcInfoNeeded 分配并重试。
    /// 扫描期间列表可能变化，因此最多重试 MaxGetListAttempts 次；返回 0 表示成功（错误说明在 errorMessage）。
    /// </summary>
    private static int QueryProcessInfos(
        uint sessionHandle,
        List<RM_PROCESS_INFO> output,
        CancellationToken cancellationToken,
        out string errorMessage)
    {
        errorMessage = string.Empty;
        uint needed = 0;
        uint count = 0;
        uint rebootReasons = 0;

        var result = NativeMethods.RmGetList(sessionHandle, out needed, ref count, null, ref rebootReasons);
        if (result == ErrorSuccess)
        {
            return ErrorSuccess;
        }

        if (result != ErrorMoreData)
        {
            errorMessage = BuildRmError("无法读取占用进程列表", result);
            return result;
        }

        for (var attempt = 0; attempt < MaxGetListAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (needed == 0)
            {
                return ErrorSuccess;
            }

            if (needed > MaxProcessCount)
            {
                errorMessage = $"Restart Manager 报告的占用进程数异常（{needed}），已停止读取。";
                return ErrorMoreData;
            }

            var buffer = new RM_PROCESS_INFO[needed];
            count = needed;
            uint nextNeeded = 0;
            rebootReasons = 0;

            result = NativeMethods.RmGetList(sessionHandle, out nextNeeded, ref count, buffer, ref rebootReasons);
            if (result == ErrorSuccess)
            {
                var written = (int)Math.Min(count, (uint)buffer.Length);
                for (var index = 0; index < written; index++)
                {
                    output.Add(buffer[index]);
                }

                return ErrorSuccess;
            }

            if (result != ErrorMoreData)
            {
                errorMessage = BuildRmError("无法读取占用进程列表", result);
                return result;
            }

            // 列表在两次调用之间变大：按新的所需数量再试。
            needed = nextNeeded;
        }

        errorMessage = "占用进程列表在扫描期间持续变化，请稍后重试。";
        return ErrorMoreData;
    }

    /// <summary>把 Restart Manager 的原始条目转换为结果模型：去重、读取可执行路径、分类、排序。</summary>
    private static IReadOnlyList<FileLockProcessInfo> BuildProcesses(
        List<RM_PROCESS_INFO> rawProcesses,
        string targetPath)
    {
        var processes = new List<FileLockProcessInfo>(rawProcesses.Count);
        var seenProcessIds = new HashSet<int>();

        foreach (var raw in rawProcesses)
        {
            var processId = raw.Process.dwProcessId;
            if (!seenProcessIds.Add(processId))
            {
                continue;
            }

            var applicationName = (raw.strAppName ?? string.Empty).Trim();
            var (executablePath, executablePathStatus) = TryGetExecutablePath(processId);

            if (applicationName.Length == 0 && executablePath.Length > 0)
            {
                applicationName = Path.GetFileNameWithoutExtension(executablePath);
            }

            if (applicationName.Length == 0)
            {
                applicationName = $"PID {processId}";
            }

            var riskLevel = FileLockRiskClassifier.Classify(processId, applicationName, executablePath);

            processes.Add(new FileLockProcessInfo
            {
                ProcessId = processId,
                ApplicationName = applicationName,
                ExecutablePath = executablePath,
                ExecutablePathStatus = executablePathStatus,
                ServiceShortName = (raw.strServiceShortName ?? string.Empty).Trim(),
                ApplicationType = MapApplicationType(raw.ApplicationType),
                IsRestartable = raw.bRestartable,
                LockedFilePath = targetPath,
                RiskLevel = riskLevel,
                RiskReason = FileLockRiskClassifier.Describe(riskLevel)
            });
        }

        processes.Sort(CompareProcesses);
        return processes;
    }

    private static int CompareProcesses(FileLockProcessInfo left, FileLockProcessInfo right)
    {
        var byRisk = GetRiskOrder(left.RiskLevel).CompareTo(GetRiskOrder(right.RiskLevel));
        if (byRisk != 0)
        {
            return byRisk;
        }

        var byProcessId = left.ProcessId.CompareTo(right.ProcessId);
        if (byProcessId != 0)
        {
            return byProcessId;
        }

        return string.Compare(left.ApplicationName, right.ApplicationName, StringComparison.OrdinalIgnoreCase);
    }

    private static int GetRiskOrder(FileLockRiskLevel level) => level switch
    {
        FileLockRiskLevel.Critical => 0,
        FileLockRiskLevel.Explorer => 1,
        FileLockRiskLevel.Normal => 2,
        _ => 3
    };

    /// <summary>
    /// 用 OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION) + QueryFullProcessImageNameW 读取可执行路径。
    /// 失败时返回空路径与原因，调用方仍保留 PID 与应用名。
    /// </summary>
    private static (string Path, FileLockExecutablePathStatus Status) TryGetExecutablePath(int processId)
    {
        if (processId <= 0)
        {
            return (string.Empty, FileLockExecutablePathStatus.Unavailable);
        }

        var handle = IntPtr.Zero;
        try
        {
            handle = NativeMethods.OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (handle == IntPtr.Zero)
            {
                var openError = Marshal.GetLastWin32Error();
                if (openError == ErrorAccessDenied)
                {
                    return (string.Empty, FileLockExecutablePathStatus.AccessDenied);
                }

                if (openError == ErrorInvalidParameter)
                {
                    return (string.Empty, FileLockExecutablePathStatus.ProcessExited);
                }

                return (string.Empty, FileLockExecutablePathStatus.Unavailable);
            }

            for (var capacity = InitialPathBufferLength; capacity <= MaxPathBufferLength; capacity *= 2)
            {
                var buffer = new StringBuilder(capacity);
                var size = capacity;
                if (NativeMethods.QueryFullProcessImageNameW(handle, 0, buffer, ref size))
                {
                    var path = buffer.ToString();
                    return path.Length > 0
                        ? (path, FileLockExecutablePathStatus.Available)
                        : (string.Empty, FileLockExecutablePathStatus.Unavailable);
                }

                var queryError = Marshal.GetLastWin32Error();
                if (queryError == ErrorInsufficientBuffer)
                {
                    continue;
                }

                if (queryError == ErrorAccessDenied)
                {
                    return (string.Empty, FileLockExecutablePathStatus.AccessDenied);
                }

                return (string.Empty, FileLockExecutablePathStatus.Unavailable);
            }

            return (string.Empty, FileLockExecutablePathStatus.Unavailable);
        }
        catch (Exception)
        {
            return (string.Empty, FileLockExecutablePathStatus.Unavailable);
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(handle);
            }
        }
    }

    private static FileLockScanStatus MapPathStatus(FileLockPathStatus status) => status switch
    {
        FileLockPathStatus.EmptyPath => FileLockScanStatus.EmptyPath,
        FileLockPathStatus.InvalidPath => FileLockScanStatus.InvalidPath,
        FileLockPathStatus.NotFound => FileLockScanStatus.NotFound,
        FileLockPathStatus.Directory => FileLockScanStatus.IsDirectory,
        FileLockPathStatus.AccessDenied => FileLockScanStatus.AccessDenied,
        _ => FileLockScanStatus.Failed
    };

    private static FileLockApplicationType MapApplicationType(RM_APP_TYPE applicationType) => applicationType switch
    {
        RM_APP_TYPE.RmMainWindow => FileLockApplicationType.MainWindow,
        RM_APP_TYPE.RmOtherWindow => FileLockApplicationType.OtherWindow,
        RM_APP_TYPE.RmService => FileLockApplicationType.Service,
        RM_APP_TYPE.RmExplorer => FileLockApplicationType.Explorer,
        RM_APP_TYPE.RmConsole => FileLockApplicationType.Console,
        RM_APP_TYPE.RmCritical => FileLockApplicationType.Critical,
        _ => FileLockApplicationType.Unknown
    };

    private static string BuildRmError(string prefix, int errorCode)
    {
        string detail;
        try
        {
            detail = new Win32Exception(errorCode).Message;
        }
        catch
        {
            detail = string.Empty;
        }

        return detail.Length > 0
            ? $"{prefix}（Restart Manager 错误 {errorCode}：{detail}）。"
            : $"{prefix}（Restart Manager 错误 {errorCode}）。";
    }

    private static FileLockScanResult Cancelled(string targetPath) => new()
    {
        Status = FileLockScanStatus.Cancelled,
        Message = "已取消扫描。",
        NormalizedPath = targetPath
    };

    private static FileLockScanResult Failed(string targetPath, string message) => new()
    {
        Status = FileLockScanStatus.Failed,
        Message = message,
        NormalizedPath = targetPath
    };

    private static FileLockScanResult Unavailable(string targetPath) => new()
    {
        Status = FileLockScanStatus.RestartManagerUnavailable,
        Message = "当前系统无法使用 Windows Restart Manager（rstrtmgr.dll 不可用），无法执行占用检测。",
        NormalizedPath = targetPath
    };

    // ---------- Restart Manager 与进程路径的原生声明 ----------

    private enum RM_APP_TYPE
    {
        RmUnknownApp = 0,
        RmMainWindow = 1,
        RmOtherWindow = 2,
        RmService = 3,
        RmExplorer = 4,
        RmConsole = 5,
        RmCritical = 1000
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strAppName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string strServiceShortName;

        public RM_APP_TYPE ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;

        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    private static class NativeMethods
    {
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        internal static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, StringBuilder strSessionKey);

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        internal static extern int RmRegisterResources(
            uint pSessionHandle,
            uint nFiles,
            [In] string[] rgsFilenames,
            uint nApplications,
            [In] RM_UNIQUE_PROCESS[]? rgApplications,
            uint nServices,
            [In] string[]? rgsServiceNames);

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        internal static extern int RmGetList(
            uint dwSessionHandle,
            out uint pnProcInfoNeeded,
            ref uint pnProcInfo,
            [In, Out] RM_PROCESS_INFO[]? rgAffectedApps,
            ref uint lpdwRebootReasons);

        [DllImport("rstrtmgr.dll")]
        internal static extern int RmEndSession(uint pSessionHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr OpenProcess(
            uint dwDesiredAccess,
            [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
            int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool QueryFullProcessImageNameW(
            IntPtr hProcess,
            int dwFlags,
            StringBuilder lpExeName,
            ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr hObject);
    }
}
