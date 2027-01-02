using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Text;
using Microsoft.UI.Xaml;

namespace EliTool.ViewModels;

/// <summary>状态条提示类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum FileHashStatusKind
{
    None,
    Hint,
    Success,
    Error
}

/// <summary>结果列表中的一条展示项：把 Core 的 <see cref="FileHashResult"/> 映射为可绑定的文本与可见性。</summary>
public sealed class FileHashDisplayItem
{
    public FileHashDisplayItem(FileHashResult result)
    {
        Result = result;

        var name = result.FileName.Length > 0 ? result.FileName : result.FilePath;
        DisplayName = name.Length > 0 ? name : "（空路径）";
        PathText = result.FilePath.Length > 0 ? result.FilePath : "（空路径）";
        SizeText = result.SizeBytes is long bytes ? FormatSize(bytes) : "大小未知";
        ErrorMessage = result.ErrorMessage;
    }

    public FileHashResult Result { get; }

    public string DisplayName { get; }

    public string PathText { get; }

    public string SizeText { get; }

    public string Sha256Hex => Result.Sha256Hex;

    public string Md5Hex => Result.Md5Hex;

    public bool IsSuccess => Result.Succeeded;

    public string ErrorMessage { get; }

    public Visibility SuccessVisibility => IsSuccess ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ErrorVisibility => IsSuccess ? Visibility.Collapsed : Visibility.Visible;

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return string.Format(CultureInfo.CurrentCulture, "{0:N0} 字节", bytes);
        }

        if (bytes < 1024L * 1024)
        {
            return string.Format(CultureInfo.CurrentCulture, "{0:N0} 字节（{1:N1} KiB）", bytes, bytes / 1024.0);
        }

        return string.Format(CultureInfo.CurrentCulture, "{0:N0} 字节（{1:N2} MiB）", bytes, bytes / 1048576.0);
    }
}

/// <summary>
/// 路径与文件哈希页面：模式一从多行文本提取路径/文件名（纯文本，不校验存在性）；
/// 模式二对选择或粘贴的文件路径逐个异步流式计算 SHA-256 与 MD5。
/// 解析、限制、哈希与格式化全部委托给 <see cref="FilePathTextParser"/> / <see cref="FileHashService"/>；
/// 本类只负责输入状态、模式切换、逐条进度、取消与状态条。
/// </summary>
public partial class FileHashViewModel : ObservableRecipient
{
    private const string DefaultPathHeader = "提取结果";
    private const string DefaultPathSummary = "尚未提取。";
    private const string DefaultHashSummary = "尚无结果。";
    private const string HashEmptyHintIdle = "尚未计算。选择文件或粘贴路径后，点击“计算哈希”。";
    private const string HashEmptyHintBusy = "正在计算，结果会逐条显示…";

    private string _pathInputText = string.Empty;
    private string _pathOutputText = string.Empty;
    private string _pathOutputHeader = DefaultPathHeader;
    private string _pathResultSummary = DefaultPathSummary;
    private string _hashInputText = string.Empty;
    private int _modeIndex;
    private bool _isBusy;
    private string _hashProgressText = string.Empty;
    private double _hashProgressValue;
    private string _statusMessage = string.Empty;
    private FileHashStatusKind _statusKind = FileHashStatusKind.None;
    private CancellationTokenSource? _hashCancellation;

    public FileHashViewModel()
    {
        HashResults = new ObservableCollection<FileHashDisplayItem>();
    }

    /// <summary>哈希结果（按完成顺序逐条添加，页面内有效、不持久化）。</summary>
    public ObservableCollection<FileHashDisplayItem> HashResults { get; }

    public string PageTitle => "路径与文件哈希";

    public string PageSubtitle => "路径 / 文件名提取 · SHA-256 与 MD5 流式文件哈希 · 全部在本地完成，不联网";

    /// <summary>当前模式：0 路径 / 文件名，1 文件哈希。</summary>
    public int ModeIndex => _modeIndex;

    public bool IsPathMode => _modeIndex == 0;

    public Visibility PathModeVisibility => _modeIndex == 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility HashModeVisibility => _modeIndex == 1 ? Visibility.Visible : Visibility.Collapsed;

    // ---------- 模式一：路径 / 文件名提取 ----------

    /// <summary>路径提取的原始多行输入；变更会作废旧结果并清除提示。</summary>
    public string PathInputText
    {
        get => _pathInputText;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _pathInputText, text))
            {
                OnPropertyChanged(nameof(PathInputLengthText));
                OnPropertyChanged(nameof(IsPathInputTooLong));
                InvalidatePathOutput();
                DismissStatus();
            }
        }
    }

    public string PathInputLengthText
    {
        get
        {
            var current = _pathInputText.Length.ToString("N0", CultureInfo.CurrentCulture);
            var max = FilePathTextParser.MaxInputLength.ToString("N0", CultureInfo.CurrentCulture);
            return IsPathInputTooLong
                ? $"{current} / {max} 字符 · 已超过上限，请缩短后再提取"
                : $"{current} / {max} 字符";
        }
    }

    public bool IsPathInputTooLong => _pathInputText.Length > FilePathTextParser.MaxInputLength;

    public string PathOutputText
    {
        get => _pathOutputText;
        private set
        {
            if (SetProperty(ref _pathOutputText, value))
            {
                OnPropertyChanged(nameof(HasPathOutput));
            }
        }
    }

    public bool HasPathOutput => _pathOutputText.Length > 0;

    public string PathOutputHeader
    {
        get => _pathOutputHeader;
        private set => SetProperty(ref _pathOutputHeader, value);
    }

    public string PathResultSummary
    {
        get => _pathResultSummary;
        private set => SetProperty(ref _pathResultSummary, value);
    }

    /// <summary>提取完整路径（规范化文本）并刷新输出。</summary>
    public void ExtractFullPaths() => ExtractPaths(FilePathOutputKind.FullPath);

    /// <summary>只提取最后的文件名并刷新输出。</summary>
    public void ExtractFileNames() => ExtractPaths(FilePathOutputKind.FileName);

    /// <summary>取当前提取结果（用于复制）；没有结果时为空串。</summary>
    public string GetPathOutputText() => _pathOutputText;

    /// <summary>清空路径输入与提取结果。</summary>
    public void ClearPaths()
    {
        var hadSomething = _pathInputText.Length > 0 || _pathOutputText.Length > 0;
        if (_pathInputText.Length > 0)
        {
            PathInputText = string.Empty;
        }
        else
        {
            InvalidatePathOutput();
            DismissStatus();
        }

        if (hadSomething)
        {
            ReportHint("已清空路径输入与提取结果。");
        }
        else
        {
            ReportHint("当前没有可清空的路径输入或结果。");
        }
    }

    private void ExtractPaths(FilePathOutputKind outputKind)
    {
        var result = FilePathTextParser.Parse(_pathInputText, outputKind);
        if (!result.Succeeded)
        {
            InvalidatePathOutput();
            if (result.Status == FilePathParseStatus.InputTooLong)
            {
                ReportError(result.Message);
            }
            else
            {
                ReportHint(result.Message);
            }

            return;
        }

        PathOutputText = result.OutputText;
        PathOutputHeader = result.OutputKind == FilePathOutputKind.FileName ? "文件名列表" : "完整路径列表";
        PathResultSummary = result.IgnoredBlankLineCount > 0
            ? string.Format(CultureInfo.CurrentCulture, "共 {0:N0} 条，已忽略 {1:N0} 个空行", result.Items.Count, result.IgnoredBlankLineCount)
            : string.Format(CultureInfo.CurrentCulture, "共 {0:N0} 条", result.Items.Count);
        ReportSuccess(result.Message);
    }

    private void InvalidatePathOutput()
    {
        var changed = _pathOutputText.Length > 0
            || _pathOutputHeader != DefaultPathHeader
            || _pathResultSummary != DefaultPathSummary;
        if (!changed)
        {
            return;
        }

        _pathOutputText = string.Empty;
        _pathOutputHeader = DefaultPathHeader;
        _pathResultSummary = DefaultPathSummary;
        OnPropertyChanged(nameof(PathOutputText));
        OnPropertyChanged(nameof(HasPathOutput));
        OnPropertyChanged(nameof(PathOutputHeader));
        OnPropertyChanged(nameof(PathResultSummary));
    }

    // ---------- 模式二：文件哈希 ----------

    /// <summary>待计算的文件路径（每行一个）；选择文件会合并到这里，变更会作废旧结果。</summary>
    public string HashInputText
    {
        get => _hashInputText;
        set
        {
            if (_isBusy)
            {
                return;
            }

            var text = value ?? string.Empty;
            if (SetProperty(ref _hashInputText, text))
            {
                OnPropertyChanged(nameof(HashInputLengthText));
                OnPropertyChanged(nameof(IsHashInputTooLong));
                OnPropertyChanged(nameof(CanCompute));
                ClearHashResults();
                DismissStatus();
            }
        }
    }

    public string HashInputLengthText
    {
        get
        {
            var current = _hashInputText.Length.ToString("N0", CultureInfo.CurrentCulture);
            var max = FilePathTextParser.MaxInputLength.ToString("N0", CultureInfo.CurrentCulture);
            return IsHashInputTooLong
                ? $"{current} / {max} 字符 · 已超过上限，请缩短后再计算"
                : $"{current} / {max} 字符";
        }
    }

    public bool IsHashInputTooLong => _hashInputText.Length > FilePathTextParser.MaxInputLength;

    public string HashLimitHint =>
        "单文件上限 256 MiB，一次最多 32 个文件；按 64 KiB 缓冲区分块读取，不把整个文件载入内存。MD5 仅用于完整性校验，不能用于安全用途。";

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanEditHashInput));
                OnPropertyChanged(nameof(CanCompute));
                OnPropertyChanged(nameof(CanCancel));
                OnPropertyChanged(nameof(HashProgressVisibility));
                OnPropertyChanged(nameof(HashEmptyHint));
            }
        }
    }

    /// <summary>计算中禁止编辑哈希输入（避免运行中作废结果）；取消或完成后恢复。</summary>
    public bool CanEditHashInput => !_isBusy;

    public bool CanCompute => !_isBusy && !IsHashInputTooLong;

    public bool CanCancel => _isBusy;

    public Visibility HashProgressVisibility => _isBusy ? Visibility.Visible : Visibility.Collapsed;

    public string HashProgressText
    {
        get => _hashProgressText;
        private set => SetProperty(ref _hashProgressText, value);
    }

    /// <summary>按已完成的文件数折算的百分比（0–100）；取消或完成后进度区隐藏。</summary>
    public double HashProgressValue
    {
        get => _hashProgressValue;
        private set => SetProperty(ref _hashProgressValue, value);
    }

    public bool HasHashResults => HashResults.Count > 0;

    public Visibility HashResultsVisibility => HasHashResults ? Visibility.Visible : Visibility.Collapsed;

    public Visibility HashEmptyVisibility => HasHashResults ? Visibility.Collapsed : Visibility.Visible;

    public string HashEmptyHint => _isBusy ? HashEmptyHintBusy : HashEmptyHintIdle;

    public string HashSummaryText
    {
        get
        {
            if (HashResults.Count == 0)
            {
                return DefaultHashSummary;
            }

            var succeeded = 0;
            foreach (var item in HashResults)
            {
                if (item.IsSuccess)
                {
                    succeeded++;
                }
            }

            return string.Format(
                CultureInfo.CurrentCulture,
                "已处理 {0:N0} 个文件 · 成功 {1:N0} · 失败 {2:N0}",
                HashResults.Count,
                succeeded,
                HashResults.Count - succeeded);
        }
    }

    public bool CanCopyHashResults => HasHashResults;

    /// <summary>把文件选择器得到的路径合并进路径输入框；去重、跳过空路径，并把总数限制在 32 条。</summary>
    public void AddPickedPaths(IEnumerable<string?>? pickedPaths)
    {
        if (_isBusy || pickedPaths is null)
        {
            return;
        }

        if (IsHashInputTooLong)
        {
            ReportError("输入过长，请先缩短路径列表后再添加文件。");
            return;
        }

        var existing = FilePathTextParser.ExtractPaths(_hashInputText);
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in existing)
        {
            known.Add(path);
        }

        var added = new List<string>();
        var duplicates = 0;
        var overLimit = 0;

        foreach (var raw in pickedPaths)
        {
            var normalized = FilePathTextParser.NormalizeLine(raw);
            if (normalized is null)
            {
                continue;
            }

            if (known.Contains(normalized))
            {
                duplicates++;
                continue;
            }

            if (existing.Count + added.Count >= FileHashService.MaxFileCount)
            {
                overLimit++;
                continue;
            }

            known.Add(normalized);
            added.Add(normalized);
        }

        if (added.Count == 0)
        {
            if (overLimit > 0)
            {
                ReportHint($"未添加：列表已有 {existing.Count} 条路径，单次最多计算 {FileHashService.MaxFileCount} 个文件。");
            }
            else if (duplicates > 0)
            {
                ReportHint("所选文件已全部在列表中，未添加重复路径。");
            }
            else
            {
                ReportHint("没有选择可添加的文件路径。");
            }

            return;
        }

        var combined = existing.Count > 0
            ? string.Join("\n", existing) + "\n" + string.Join("\n", added)
            : string.Join("\n", added);

        if (combined.Length > FilePathTextParser.MaxInputLength)
        {
            ReportError("添加后路径列表将超过输入长度上限，请先缩短列表后再选择文件。");
            return;
        }

        HashInputText = combined;

        var message = $"已添加 {added.Count} 条路径";
        if (duplicates > 0)
        {
            message += $"，跳过 {duplicates} 条重复路径";
        }

        if (overLimit > 0)
        {
            message += $"，{overLimit} 条因超过单次 {FileHashService.MaxFileCount} 条上限未添加";
        }

        message += "。点击“计算哈希”开始。";
        ReportHint(message);
    }

    /// <summary>清空哈希路径输入与结果。</summary>
    public void ClearHash()
    {
        if (_isBusy)
        {
            return;
        }

        var hadSomething = _hashInputText.Length > 0 || HashResults.Count > 0;
        if (_hashInputText.Length > 0)
        {
            HashInputText = string.Empty;
        }
        else
        {
            ClearHashResults();
            DismissStatus();
        }

        if (hadSomething)
        {
            ReportHint("已清空文件路径与哈希结果。");
        }
        else
        {
            ReportHint("当前没有可清空的文件路径或结果。");
        }
    }

    /// <summary>请求取消正在进行的哈希计算；未在计算时无操作。</summary>
    public void CancelHash()
    {
        var cancellation = _hashCancellation;
        if (cancellation is null)
        {
            return;
        }

        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// 对当前输入的每个路径逐个异步计算哈希。每次 await 后回到 UI 线程逐条添加结果并更新进度；
    /// 取消时保留已完成的条目，单个文件错误只记录在对应结果中。本方法捕获除取消外的意外异常，
    /// 不把异常抛给页面（页面可安全地 fire-and-forget 调用）。
    /// </summary>
    public async Task ComputeHashesAsync()
    {
        if (_isBusy)
        {
            return;
        }

        var parsed = FilePathTextParser.Parse(_hashInputText, FilePathOutputKind.FullPath);
        if (parsed.Status == FilePathParseStatus.InputTooLong)
        {
            ReportError(parsed.Message);
            return;
        }

        if (!parsed.Succeeded)
        {
            ReportHint("请先选择文件或输入至少一个文件路径（每行一个）。");
            return;
        }

        var paths = parsed.Items;
        if (paths.Count > FileHashService.MaxFileCount)
        {
            ReportError(FileHashService.BuildTooManyFilesMessage(paths.Count));
            return;
        }

        ClearHashResults();
        DismissStatus();

        var cancellation = new CancellationTokenSource();
        _hashCancellation = cancellation;
        var token = cancellation.Token;
        IsBusy = true;
        HashProgressValue = 0;

        var succeeded = 0;
        var failed = 0;

        try
        {
            for (var index = 0; index < paths.Count; index++)
            {
                token.ThrowIfCancellationRequested();

                var path = paths[index];
                HashProgressText = $"正在计算第 {index + 1} / {paths.Count} 个文件：{FilePathTextParser.GetFileName(path)}";

                var result = await FileHashService.ComputeFileAsync(path, token);

                HashResults.Add(new FileHashDisplayItem(result));
                if (result.Succeeded)
                {
                    succeeded++;
                }
                else
                {
                    failed++;
                }

                HashProgressValue = (index + 1) * 100.0 / paths.Count;
                NotifyHashResultsChanged();
            }

            if (failed == 0)
            {
                ReportSuccess($"哈希计算完成：{succeeded} 个文件全部成功。");
            }
            else
            {
                ReportError($"哈希计算完成：{succeeded} 个成功，{failed} 个失败。请查看列表中的错误信息。");
            }
        }
        catch (OperationCanceledException)
        {
            ReportHint(HashResults.Count == 0
                ? "已取消哈希计算。"
                : $"已取消哈希计算；已完成的 {HashResults.Count} 个结果保留在列表中。");
        }
        catch (Exception exception)
        {
            ReportError($"计算哈希时出现意外错误：{exception.Message}");
        }
        finally
        {
            IsBusy = false;
            HashProgressText = string.Empty;
            _hashCancellation = null;
            cancellation.Dispose();
        }
    }

    /// <summary>取“复制全部”文本：成功的文件每个两行（SHA-256 / MD5），失败文件一行错误。</summary>
    public string GetHashCopyText()
    {
        if (HashResults.Count == 0)
        {
            return string.Empty;
        }

        var results = new List<FileHashResult>(HashResults.Count);
        foreach (var item in HashResults)
        {
            results.Add(item.Result);
        }

        return FileHashService.FormatForClipboard(results);
    }

    private void ClearHashResults()
    {
        if (HashResults.Count > 0)
        {
            HashResults.Clear();
        }

        HashProgressValue = 0;
        NotifyHashResultsChanged();
    }

    private void NotifyHashResultsChanged()
    {
        OnPropertyChanged(nameof(HasHashResults));
        OnPropertyChanged(nameof(HashResultsVisibility));
        OnPropertyChanged(nameof(HashEmptyVisibility));
        OnPropertyChanged(nameof(CanCopyHashResults));
        OnPropertyChanged(nameof(HashSummaryText));
    }

    // ---------- 模式与状态条 ----------

    /// <summary>切换模式（0 路径 / 文件名，1 文件哈希）；范围外或与当前相同时忽略。</summary>
    public void SetMode(int index)
    {
        if (index < 0 || index > 1 || index == _modeIndex)
        {
            return;
        }

        _modeIndex = index;
        OnPropertyChanged(nameof(ModeIndex));
        OnPropertyChanged(nameof(IsPathMode));
        OnPropertyChanged(nameof(PathModeVisibility));
        OnPropertyChanged(nameof(HashModeVisibility));
        DismissStatus();
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    public FileHashStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    public void ReportHint(string message)
    {
        StatusKind = FileHashStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = FileHashStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = FileHashStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = FileHashStatusKind.None;
        StatusMessage = string.Empty;
    }
}
