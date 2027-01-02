#nullable enable

using System.IO;

namespace EliTool.Core.FileTools;

/// <summary>
/// 文件占用检测的输入路径校验（纯函数、可单测）。
/// 依次做：去空白与成对双引号 → 长度/非法字符 → Path.GetFullPath 规范化 → 存在性/目录/权限校验。
/// 只读：只调用 Path 与 File.GetAttributes，不打开文件内容，不修改文件。
/// </summary>
public static class FileLockPathValidator
{
    /// <summary>与 Windows 长路径上限一致（32767 个字符，含终止符前的可用长度）。</summary>
    public const int MaxPathLength = 32767;

    /// <summary>校验并规范化用户输入的路径，返回状态、完整路径与中文说明。</summary>
    public static FileLockPathValidation Validate(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return new FileLockPathValidation
            {
                Status = FileLockPathStatus.EmptyPath,
                Message = "请输入或选择一个文件路径。"
            };
        }

        var trimmed = rawPath.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            trimmed = trimmed[1..^1].Trim();
        }

        if (trimmed.Length == 0)
        {
            return new FileLockPathValidation
            {
                Status = FileLockPathStatus.EmptyPath,
                Message = "请输入或选择一个文件路径。"
            };
        }

        if (trimmed.Length > MaxPathLength)
        {
            return Invalid($"路径过长（{trimmed.Length:N0} 个字符，上限 {MaxPathLength:N0} 个字符）。");
        }

        if (trimmed.IndexOf('\0') >= 0)
        {
            return Invalid("路径包含空字符（\\0）。");
        }

        if (trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || trimmed.Contains('*') || trimmed.Contains('?'))
        {
            return Invalid("路径包含非法字符或通配符（* ? \" < > | 或控制字符）。");
        }

        string normalized;
        try
        {
            normalized = Path.GetFullPath(trimmed);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or IOException or System.Security.SecurityException)
        {
            return Invalid($"无法解析为完整路径：{exception.Message}");
        }

        if (normalized.Length > MaxPathLength)
        {
            return Invalid($"规范化后的路径过长（{normalized.Length:N0} 个字符，上限 {MaxPathLength:N0} 个字符）。");
        }

        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(normalized);
        }
        catch (UnauthorizedAccessException)
        {
            return new FileLockPathValidation
            {
                Status = FileLockPathStatus.AccessDenied,
                NormalizedPath = normalized,
                Message = $"无法访问该路径（权限不足）：{normalized}。可尝试以管理员身份运行 ETool 后重试。"
            };
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return NotFound(normalized);
        }
        catch (Exception exception) when (exception is PathTooLongException or NotSupportedException or ArgumentException or System.Security.SecurityException)
        {
            return Invalid($"路径无效：{exception.Message}");
        }
        catch (IOException exception)
        {
            return Invalid($"无法读取路径信息：{exception.Message}");
        }

        if ((attributes & FileAttributes.Directory) != 0)
        {
            return new FileLockPathValidation
            {
                Status = FileLockPathStatus.Directory,
                NormalizedPath = normalized,
                Message = "这是目录，不是文件。首版仅支持检测单个文件，请选择该目录中的具体文件。"
            };
        }

        if ((attributes & FileAttributes.Device) != 0)
        {
            return Invalid($"这是设备路径，不是普通文件：{normalized}");
        }

        if (!File.Exists(normalized))
        {
            return NotFound(normalized);
        }

        return new FileLockPathValidation
        {
            Status = FileLockPathStatus.Valid,
            NormalizedPath = normalized,
            Message = string.Empty
        };
    }

    private static FileLockPathValidation Invalid(string message) =>
        new() { Status = FileLockPathStatus.InvalidPath, Message = message };

    private static FileLockPathValidation NotFound(string normalizedPath) =>
        new()
        {
            Status = FileLockPathStatus.NotFound,
            NormalizedPath = normalizedPath,
            Message = $"找不到文件：{normalizedPath}"
        };
}
