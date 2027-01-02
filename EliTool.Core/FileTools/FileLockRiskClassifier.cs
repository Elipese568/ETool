#nullable enable

using System.IO;

namespace EliTool.Core.FileTools;

/// <summary>
/// 文件占用进程的风险分类（纯函数、可单测）。分类只用于界面徽标与排序，
/// 本工具不提供结束进程、重启资源管理器或解锁文件的任何能力。
/// 规则是保守的名称启发式：PID 0/4 与一组 Windows 核心进程名为 Critical，
/// explorer 为 Explorer，其余有名称的进程为 Normal，名称完全未知时为 Unknown。
/// 它不能替代对具体进程用途的人工判断。
/// </summary>
public static class FileLockRiskClassifier
{
    // 仅列出 Windows 核心进程/内核伪进程；精确匹配（忽略大小写与 .exe/.sys 扩展名），
    // 不做前缀匹配，避免把 SystemSettings.exe 之类的普通应用误判为系统关键进程。
    private static readonly HashSet<string> CriticalProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "system",
        "idle",
        "registry",
        "memory compression",
        "secure system",
        "csrss",
        "wininit",
        "services",
        "lsass",
        "winlogon",
        "smss",
        "win32kfull",
        "win32kbase",
        "win32k"
    };

    /// <summary>
    /// 对占用进程做风险分类。优先使用 Restart Manager 的应用名；应用名为空时回退到可执行文件名。
    /// PID 0 与 4 始终为 Critical（System Idle Process 与 System）。
    /// </summary>
    public static FileLockRiskLevel Classify(int processId, string? applicationName, string? executablePath = null)
    {
        if (processId == 0 || processId == 4)
        {
            return FileLockRiskLevel.Critical;
        }

        if (processId < 0)
        {
            return FileLockRiskLevel.Unknown;
        }

        var name = GetProcessName(applicationName, executablePath);
        if (name.Length == 0)
        {
            return FileLockRiskLevel.Unknown;
        }

        if (CriticalProcessNames.Contains(name))
        {
            return FileLockRiskLevel.Critical;
        }

        return string.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase)
            ? FileLockRiskLevel.Explorer
            : FileLockRiskLevel.Normal;
    }

    /// <summary>把应用名或可执行文件名规范化为不带目录、不带扩展名、已去空白的进程名。</summary>
    public static string NormalizeProcessName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var name = value.Trim().Trim('"').Trim();
        if (name.Length == 0)
        {
            return string.Empty;
        }

        // Restart Manager 的应用名通常是文件名，但调用方也可能传入完整路径。
        var lastSeparator = name.LastIndexOfAny(new[] { '\\', '/' });
        if (lastSeparator >= 0)
        {
            name = name[(lastSeparator + 1)..].Trim();
        }

        if (name.Length == 0)
        {
            return string.Empty;
        }

        var extension = Path.GetExtension(name);
        if (extension.Length > 0 && extension.Length < name.Length)
        {
            name = name[..^extension.Length];
        }

        return name.Trim();
    }

    /// <summary>名称是否属于内置的 Windows 关键进程名清单。</summary>
    public static bool IsCriticalProcessName(string? name) =>
        CriticalProcessNames.Contains(NormalizeProcessName(name));

    /// <summary>风险等级的中文短标签（界面徽标文字）。</summary>
    public static string GetDisplayName(FileLockRiskLevel level) => level switch
    {
        FileLockRiskLevel.Critical => "关键系统进程",
        FileLockRiskLevel.Explorer => "资源管理器",
        FileLockRiskLevel.Normal => "普通进程",
        _ => "未知进程"
    };

    /// <summary>风险等级的中文说明（只读提示，强调不会执行结束操作）。</summary>
    public static string Describe(FileLockRiskLevel level) => level switch
    {
        FileLockRiskLevel.Critical => "Windows 关键系统进程：结束它可能导致蓝屏、登录会话丢失或系统不稳定；本工具仅展示，不会结束进程。",
        FileLockRiskLevel.Explorer => "Windows 资源管理器：结束它会导致桌面与任务栏重启；本工具仅展示，不会结束进程。",
        FileLockRiskLevel.Normal => "普通应用进程：本工具仅展示，不会结束进程；如需释放文件，请在对应应用中自行保存并关闭。",
        _ => "无法从 Restart Manager 的应用名与可执行路径判断进程用途；本工具仅展示，不会结束进程。"
    };

    private static string GetProcessName(string? applicationName, string? executablePath)
    {
        var name = NormalizeProcessName(applicationName);
        if (name.Length > 0)
        {
            return name;
        }

        return NormalizeProcessName(executablePath);
    }
}
