#nullable enable

using System.Security;
using EliTool.Core.Imaging;

namespace EliTool.Core.FileTools;

/// <summary>
/// 文件预览分类器：按扩展名 + 未知类型的内容嗅探，决定用文本、Markdown、图片还是 PDF 方式预览。
/// 文本 / 代码 / Markdown 不因大小被拒绝（超过上限时由 FilePreviewTextLoader 截断）；
/// 图片与 PDF 在分类阶段按文件大小直接拒绝。未知扩展名会读取前 4 KB 嗅探是否为文本。
/// 未知或暂不支持的类型仍返回文件名、大小与中文原因，不会抛出异常。
/// </summary>
public static class FilePreviewClassifier
{
    /// <summary>未知扩展名时读取并嗅探的最大字节数。</summary>
    public const int SniffBytes = 4096;

    /// <summary>图片文件大小上限，与「图片查看器」一致（128 MB）。</summary>
    public const long MaxImageBytes = ImageViewerLogic.MaxFileBytes;

    /// <summary>PDF 文件大小上限（100 MB）。</summary>
    public const long MaxPdfBytes = FilePreviewPdfRules.MaxFileBytes;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".text", ".log", ".out", ".err", ".nfo", ".me", ".readme",
        ".json", ".jsonl", ".ndjson", ".jsonc", ".json5", ".geojson", ".har", ".ipynb", ".webmanifest",
        ".xml", ".xaml", ".axaml", ".xsd", ".xsl", ".xslt", ".dtd", ".rss", ".atom", ".svg", ".plist", ".resx",
        ".csproj", ".vbproj", ".fsproj", ".vcxproj", ".props", ".targets", ".nuspec", ".filters", ".user", ".config", ".manifest",
        ".yml", ".yaml", ".toml", ".ini", ".cfg", ".conf", ".properties", ".env", ".flaskenv",
        ".editorconfig", ".gitignore", ".gitattributes", ".gitmodules", ".gitconfig", ".gitkeep",
        ".dockerignore", ".npmrc", ".yarnrc", ".prettierrc", ".eslintrc", ".babelrc", ".browserslistrc",
        ".clang-format", ".clang-tidy", ".mailmap", ".bashrc", ".zshrc", ".profile", ".vimrc", ".bazelrc", ".bazelignore",
        ".csv", ".tsv",
        ".html", ".htm", ".xhtml", ".css", ".scss", ".sass", ".less", ".styl",
        ".js", ".mjs", ".cjs", ".jsx", ".ts", ".mts", ".cts", ".tsx", ".vue", ".svelte", ".astro",
        ".cs", ".csx", ".vb", ".fs", ".fsx", ".fsi", ".razor", ".cshtml", ".aspx", ".jsp",
        ".c", ".h", ".cc", ".cpp", ".cxx", ".hpp", ".hh", ".hxx", ".inl",
        ".java", ".kt", ".kts", ".scala", ".groovy", ".gradle", ".clj", ".cljs", ".cljc", ".edn",
        ".go", ".rs", ".rb", ".php", ".pl", ".pm", ".lua", ".r", ".jl", ".dart", ".swift", ".m", ".mm", ".nim", ".zig",
        ".v", ".vh", ".sv", ".svh", ".vhd", ".vhdl",
        ".sql", ".graphql", ".gql", ".proto", ".thrift", ".avsc", ".wsdl",
        ".sh", ".bash", ".zsh", ".fish", ".ksh", ".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".vbs",
        ".py", ".pyw", ".pyi", ".awk", ".sed",
        ".tex", ".latex", ".bib", ".sty", ".cls", ".rst", ".adoc", ".asciidoc", ".org", ".wiki",
        ".diff", ".patch", ".reg", ".inf", ".iss", ".nsi", ".nsh", ".cmake", ".mk", ".mak", ".bzl", ".bazel",
        ".sln", ".slnx", ".rc", ".def", ".idl", ".ld", ".map", ".lock", ".sum", ".mod", ".work",
        ".hbs", ".mustache", ".twig", ".liquid", ".ejs", ".pug", ".jade", ".njk", ".jinja", ".jinja2",
        ".dockerfile"
    };

    private static readonly HashSet<string> MarkdownExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md", ".markdown", ".mdown", ".mkd", ".mkdn", ".mdwn", ".mdtxt", ".mdtext", ".mdx", ".rmd"
    };

    private static readonly HashSet<string> SpecialTextFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "dockerfile", "containerfile", "makefile", "gnumakefile", "justfile", "procfile",
        "gemfile", "rakefile", "vagrantfile", "jenkinsfile", "brewfile", "podfile", "pipfile", "caddyfile",
        "license", "licence", "readme", "changelog", "changes", "notice", "authors", "contributing",
        "codeowners", "todo", "version"
    };

    private static readonly HashSet<string> OfficeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".doc", ".docx", ".docm", ".dot", ".dotx", ".dotm",
        ".xls", ".xlsx", ".xlsm", ".xlsb", ".xlt", ".xltx", ".xltm",
        ".ppt", ".pptx", ".pptm", ".pot", ".potx", ".potm", ".pps", ".ppsx", ".ppsm",
        ".odt", ".ods", ".odp", ".odg", ".vsd", ".vsdx", ".one", ".onepkg"
    };

    private static readonly HashSet<string> OtherDocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".rtf", ".xps", ".oxps", ".epub", ".mobi", ".azw", ".azw3", ".djvu", ".chm",
        ".wps", ".et", ".dps", ".pages", ".numbers", ".key"
    };

    private static readonly HashSet<string> AudioVideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".oga", ".opus", ".wma", ".aiff", ".aif",
        ".ape", ".amr", ".au", ".mid", ".midi",
        ".mp4", ".m4v", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv", ".mpg", ".mpeg", ".mpe",
        ".3gp", ".3g2", ".m2ts", ".vob", ".ogv", ".rm", ".rmvb", ".asf", ".divx", ".f4v"
    };

    private static readonly HashSet<string> FontExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ttf", ".otf", ".ttc", ".woff", ".woff2", ".eot", ".fon", ".fnt", ".pfb", ".pfm", ".afm"
    };

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".tbz2", ".xz", ".txz", ".zst", ".zstd",
        ".lz", ".lzma", ".cab", ".iso", ".jar", ".war", ".ear", ".apk", ".nupkg", ".msix", ".msixbundle",
        ".appx", ".appxbundle", ".dmg", ".vhd", ".vhdx", ".wim", ".arj", ".ace", ".zoo"
    };

    private static readonly HashSet<string> CadExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dwg", ".dxf", ".dwf", ".dwfx", ".step", ".stp", ".iges", ".igs", ".stl", ".obj", ".3mf",
        ".fbx", ".gltf", ".glb", ".skp", ".rvt", ".rfa", ".ifc", ".dgn", ".max", ".ma", ".mb", ".blend"
    };

    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".sys", ".msi", ".com", ".scr", ".ocx", ".cpl", ".drv",
        ".bin", ".dat", ".class", ".pyc", ".pyo", ".o", ".a", ".so", ".dylib", ".lib", ".pdb",
        ".db", ".sqlite", ".sqlite3", ".mdb", ".accdb", ".wasm", ".lnk", ".pst", ".ost", ".pak"
    };

    /// <summary>
    /// 纯分类：不访问文件系统。<paramref name="path"/> 只用于取文件名与扩展名；
    /// <paramref name="sizeBytes"/> 为文件字节数（负数按 0 处理）；<paramref name="sample"/> 为文件开头的嗅探样本。
    /// </summary>
    public static FilePreviewClassification Classify(string? path, long sizeBytes, ReadOnlySpan<byte> sample)
    {
        string normalized = NormalizeInputPath(path);
        if (normalized.Length == 0)
        {
            return Unsupported(string.Empty, string.Empty, string.Empty, 0, FilePreviewUnsupportedReason.EmptyPath,
                "未知类型", "请输入或选择一个文件路径。");
        }

        string fileName = SafeFileName(normalized);
        string extension = SafeExtension(normalized);
        long size = Math.Max(0, sizeBytes);

        if (extension == ".pdf")
        {
            if (size <= 0)
            {
                return Unsupported(normalized, fileName, extension, size, FilePreviewUnsupportedReason.EmptyFile,
                    "PDF 文档", "PDF 文件为空（0 字节），没有可预览的内容。");
            }

            if (size > MaxPdfBytes)
            {
                return Unsupported(normalized, fileName, extension, size, FilePreviewUnsupportedReason.TooLarge,
                    "PDF 文档", $"PDF 文件超过 {MaxPdfBytes / (1024 * 1024)} MB 上限，无法预览。");
            }

            return Supported(normalized, fileName, extension, size, FilePreviewKind.Pdf, "PDF 文档");
        }

        if (IsImageExtension(extension))
        {
            if (size <= 0)
            {
                return Unsupported(normalized, fileName, extension, size, FilePreviewUnsupportedReason.EmptyFile,
                    "图片", "图片文件为空（0 字节），无法预览。");
            }

            if (size > MaxImageBytes)
            {
                return Unsupported(normalized, fileName, extension, size, FilePreviewUnsupportedReason.TooLarge,
                    "图片", $"图片文件超过 {MaxImageBytes / (1024 * 1024)} MB 上限，无法预览。");
            }

            return Supported(normalized, fileName, extension, size, FilePreviewKind.Image, "图片");
        }

        if (MarkdownExtensions.Contains(extension))
        {
            return Supported(normalized, fileName, extension, size, FilePreviewKind.Markdown, "Markdown");
        }

        if (TextExtensions.Contains(extension) || IsTextFileName(fileName))
        {
            return Supported(normalized, fileName, extension, size, FilePreviewKind.Text, "文本 / 代码");
        }

        if (TryGetUnsupportedType(extension, out string typeLabel, out string message))
        {
            return Unsupported(normalized, fileName, extension, size, FilePreviewUnsupportedReason.UnsupportedType,
                typeLabel, message);
        }

        // 未知扩展名（或没有扩展名）：按内容嗅探。
        if (sample.IsEmpty)
        {
            if (size == 0)
            {
                return Unsupported(normalized, fileName, extension, size, FilePreviewUnsupportedReason.EmptyFile,
                    "未知类型", "文件为空，无法判断文件类型。");
            }

            return Unsupported(normalized, fileName, extension, size, FilePreviewUnsupportedReason.BinaryContent,
                "未知类型", "无法识别该文件类型：无法读取内容样本，不能作为文本预览。");
        }

        if (LooksLikeText(sample))
        {
            return Supported(normalized, fileName, extension, size, FilePreviewKind.Text, "文本（按内容识别）");
        }

        return Unsupported(normalized, fileName, extension, size, FilePreviewUnsupportedReason.BinaryContent,
            "未知类型", "无法识别该文件类型：内容看起来是二进制数据，不能作为文本预览。");
    }

    /// <summary>
    /// 分类磁盘上的文件：校验路径、读取大小；只有未知扩展名才打开文件读取前 4 KB 嗅探。
    /// 文件不存在、是目录、无权读取等都以 Unsupported 结果返回（带中文原因），不抛出异常。
    /// 本方法只读，不修改文件。
    /// </summary>
    public static FilePreviewClassification ClassifyFile(string? path)
    {
        string normalized = NormalizeInputPath(path);
        if (normalized.Length == 0)
        {
            return Unsupported(string.Empty, string.Empty, string.Empty, 0, FilePreviewUnsupportedReason.EmptyPath,
                "未知类型", "请输入或选择一个文件路径。");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(normalized);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or SecurityException or IOException)
        {
            return Unsupported(normalized, SafeFileName(normalized), SafeExtension(normalized), 0,
                FilePreviewUnsupportedReason.InvalidPath, "未知类型", $"路径无效：{exception.Message}");
        }

        string fileName = SafeFileName(fullPath);
        string extension = SafeExtension(fullPath);

        try
        {
            if (Directory.Exists(fullPath))
            {
                return Unsupported(fullPath, fileName, extension, 0, FilePreviewUnsupportedReason.NotAFile,
                    "文件夹", "该路径是文件夹，请选择单个文件。");
            }

            FileInfo info = new FileInfo(fullPath);
            if (!info.Exists)
            {
                return Unsupported(fullPath, fileName, extension, 0, FilePreviewUnsupportedReason.NotFound,
                    "未知类型", "找不到该文件，或没有读取它的权限（文件可能已被移动或删除）。");
            }

            long size = info.Length;
            if (NeedsContentSniff(fullPath))
            {
                byte[] sample = new byte[SniffBytes];
                int read = 0;
                using (FileStream stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, SniffBytes, FileOptions.SequentialScan))
                {
                    while (read < sample.Length)
                    {
                        int count = stream.Read(sample, read, sample.Length - read);
                        if (count <= 0)
                        {
                            break;
                        }

                        read += count;
                    }
                }

                if (read != sample.Length)
                {
                    Array.Resize(ref sample, read);
                }

                return Classify(fullPath, size, sample);
            }

            return Classify(fullPath, size, ReadOnlySpan<byte>.Empty);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException or NotSupportedException or ArgumentException)
        {
            return Unsupported(fullPath, fileName, extension, 0, FilePreviewUnsupportedReason.ReadError,
                "未知类型", $"无法读取该文件：{exception.Message}");
        }
    }

    /// <summary>去掉首尾空白以及成对的双引号（例如「复制文件地址」得到的带引号路径）。</summary>
    public static string NormalizeInputPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        string value = path.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
        {
            value = value.Substring(1, value.Length - 2).Trim();
        }

        return value;
    }

    /// <summary>
    /// 判断样本是否像文本：含 Unicode BOM 直接视为文本；含 NUL 字节视为二进制；
    /// 其余控制字符（除 Tab / LF / CR / FF 外）占比超过 2% 视为二进制。空样本返回 false。
    /// </summary>
    public static bool LooksLikeText(ReadOnlySpan<byte> sample)
    {
        if (sample.IsEmpty)
        {
            return false;
        }

        if (HasUnicodeBom(sample))
        {
            return true;
        }

        int suspicious = 0;
        for (int index = 0; index < sample.Length; index++)
        {
            byte value = sample[index];
            if (value == 0)
            {
                return false;
            }

            if (value == 0x7F || (value < 0x20 && value != 0x09 && value != 0x0A && value != 0x0D && value != 0x0C))
            {
                suspicious++;
            }
        }

        return suspicious * 100 <= sample.Length * 2;
    }

    /// <summary>样本是否以 UTF-8 / UTF-16 / UTF-32 的 Unicode BOM 开头。</summary>
    public static bool HasUnicodeBom(ReadOnlySpan<byte> sample)
    {
        if (sample.Length >= 4 && sample[0] == 0x00 && sample[1] == 0x00 && sample[2] == 0xFE && sample[3] == 0xFF)
        {
            return true;
        }

        if (sample.Length >= 4 && sample[0] == 0xFF && sample[1] == 0xFE && sample[2] == 0x00 && sample[3] == 0x00)
        {
            return true;
        }

        if (sample.Length >= 3 && sample[0] == 0xEF && sample[1] == 0xBB && sample[2] == 0xBF)
        {
            return true;
        }

        if (sample.Length >= 2 && ((sample[0] == 0xFF && sample[1] == 0xFE) || (sample[0] == 0xFE && sample[1] == 0xFF)))
        {
            return true;
        }

        return false;
    }

    private static bool NeedsContentSniff(string path)
    {
        string extension = SafeExtension(path);
        string fileName = SafeFileName(path);
        if (IsTextFileName(fileName) || TextExtensions.Contains(extension) || MarkdownExtensions.Contains(extension)
            || IsImageExtension(extension) || extension == ".pdf")
        {
            return false;
        }

        return !TryGetUnsupportedType(extension, out _, out _);
    }

    private static bool IsImageExtension(string extension)
    {
        if (extension.Length == 0)
        {
            return false;
        }

        IReadOnlyList<string> candidates = ImageViewerLogic.SupportedExtensions;
        for (int index = 0; index < candidates.Count; index++)
        {
            if (string.Equals(candidates[index], extension, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTextFileName(string fileName)
    {
        if (fileName.Length == 0)
        {
            return false;
        }

        if (SpecialTextFileNames.Contains(fileName))
        {
            return true;
        }

        return fileName.StartsWith(".env.", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetUnsupportedType(string extension, out string typeLabel, out string message)
    {
        if (OfficeExtensions.Contains(extension))
        {
            typeLabel = "Office 文档";
            message = "暂不支持预览 Office 文档（如 DOCX / XLSX / PPTX）。本页不调用 Office/COM，请用原应用打开。";
            return true;
        }

        if (OtherDocumentExtensions.Contains(extension))
        {
            typeLabel = "文档";
            message = "暂不支持预览该文档格式（如 RTF、EPUB、XPS、WPS 等）。请用原应用打开。";
            return true;
        }

        if (AudioVideoExtensions.Contains(extension))
        {
            typeLabel = "音频 / 视频";
            message = "暂不支持预览音频或视频文件。";
            return true;
        }

        if (FontExtensions.Contains(extension))
        {
            typeLabel = "字体";
            message = "暂不支持预览字体文件。";
            return true;
        }

        if (ArchiveExtensions.Contains(extension))
        {
            typeLabel = "压缩包 / 镜像";
            message = "暂不支持预览压缩包或镜像文件。";
            return true;
        }

        if (CadExtensions.Contains(extension))
        {
            typeLabel = "CAD / 3D 模型";
            message = "暂不支持预览 CAD 图纸或 3D 模型文件。";
            return true;
        }

        if (BinaryExtensions.Contains(extension))
        {
            typeLabel = "二进制文件";
            message = "这是二进制文件，本页仅支持文本 / 代码、图片与 PDF 的只读预览。";
            return true;
        }

        typeLabel = string.Empty;
        message = string.Empty;
        return false;
    }

    private static string SafeFileName(string path)
    {
        try
        {
            return Path.GetFileName(path);
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }

    private static string SafeExtension(string path)
    {
        try
        {
            return Path.GetExtension(path).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }

    private static FilePreviewClassification Supported(string path, string fileName, string extension, long size,
        FilePreviewKind kind, string typeLabel)
    {
        return new FilePreviewClassification
        {
            FilePath = path,
            FileName = fileName,
            Extension = extension,
            SizeBytes = size,
            Kind = kind,
            UnsupportedReason = FilePreviewUnsupportedReason.None,
            TypeLabel = typeLabel,
            Message = string.Empty
        };
    }

    private static FilePreviewClassification Unsupported(string path, string fileName, string extension, long size,
        FilePreviewUnsupportedReason reason, string typeLabel, string message)
    {
        return new FilePreviewClassification
        {
            FilePath = path,
            FileName = fileName,
            Extension = extension,
            SizeBytes = size,
            Kind = FilePreviewKind.Unsupported,
            UnsupportedReason = reason,
            TypeLabel = typeLabel,
            Message = message
        };
    }
}
