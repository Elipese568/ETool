using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.FileTools;
using EliTool.Services;
using Microsoft.UI.Xaml;

namespace EliTool.ViewModels;

/// <summary>状态条提示类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum FileLockStatusKind
{
    None,
    Hint,
    Success,
    Error
}

/// <summary>结果列表中的一条展示项：把 Core 的 <see cref="FileLockProcessInfo"/> 映射为可绑定的文本与可见性。</summary>
public sealed class FileLockDisplayItem
{
    public FileLockDisplayItem(FileLockProcessInfo process, string lockedFilePath)
    {
        Process = process;
        ProcessId = process.ProcessId;
        ProcessIdText = "PID " + process.ProcessId.ToString(CultureInfo.InvariantCulture);
        ApplicationName = process.ApplicationName.Length > 0 ? process.ApplicationName : "未知进程";
        RiskLevel = process.RiskLevel;
        RiskReason = process.RiskReason.Length > 0 ? process.RiskReason : FileLockRiskClassifier.Describe(process.RiskLevel);
        ExecutablePathAccessible = process.HasExecutablePath;
        ExecutablePathText = ExecutablePathAccessible
            ? process.ExecutablePath
            : process.ExecutablePathStatus switch
            {
                FileLockExecutablePathStatus.AccessDenied => "可执行路径不可读（权限不足）；已保留 PID 与应用名。",
                FileLockExecutablePathStatus.ProcessExited => "可执行路径不可读（进程可能已退出）；已保留 PID 与应用名。",
                _ => "可执行路径不可读（进程可能受保护或已退出）；已保留 PID 与应用名。"
            };
        LockedFilePath = lockedFilePath.Length > 0
            ? lockedFilePath
            : process.LockedFilePath.Length > 0 ? process.LockedFilePath : "（未提供目标路径）";

        // 只展示 Restart Manager 的服务短名；RM_APP_TYPE 不是风险判断依据，不在这里显示，避免与风险徽标混淆。
        ServiceText = process.ServiceShortName.Length > 0 ? "服务短名：" + process.ServiceShortName : string.Empty;
    }

    public FileLockProcessInfo Process { get; }

    public int ProcessId { get; }

    public string ProcessIdText { get; }

    public string ApplicationName { get; }

    public FileLockRiskLevel RiskLevel { get; }

    public string RiskReason { get; }

    public bool ExecutablePathAccessible { get; }

    public string ExecutablePathText { get; }

    public string LockedFilePath { get; }

    public string ServiceText { get; }

    public Visibility ServiceVisibility => ServiceText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility CriticalBadgeVisibility => RiskLevel == FileLockRiskLevel.Critical ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ExplorerBadgeVisibility => RiskLevel == FileLockRiskLevel.Explorer ? Visibility.Visible : Visibility.Collapsed;

    public Visibility NormalBadgeVisibility => RiskLevel == FileLockRiskLevel.Normal ? Visibility.Visible : Visibility.Collapsed;

    public Visibility UnknownBadgeVisibility => RiskLevel == FileLockRiskLevel.Unknown ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>
/// 文件占用检测页面（只读首版）：输入或选择单个文件 → 在后台线程调用 Restart Manager → 展示占用进程与风险等级。
/// 本类只负责输入状态、忙碌/取消状态、结果集合与状态条；路径校验、P/Invoke 与风险分类在 Core / Service 中完成。
/// 不提供结束进程、重启资源管理器或解锁文件的任何入口。
/// </summary>
public partial class FileLockViewModel : ObservableRecipient
{
    private const string IdleHint = "输入或选择一个文件路径，然后点击“扫描占用”。";
    private const string BusyHint = "正在扫描占用进程…";
    private const string NoResultHint = "没有可显示的扫描结果。";
    private const string CancelledHint = "已取消扫描，没有可显示的结果。";
    private const string DefaultProgressText = "正在扫描占用进程…";
    private const string CancellingProgressText = "正在取消，等待当前 Restart Manager 调用返回…";

    private readonly FileLockService _fileLockService = new();
    private string _pathText = string.Empty;
    private bool _isBusy;
    private string _progressText = DefaultProgressText;
    private string _emptyHint = IdleHint;
    private string _statusMessage = string.Empty;
    private FileLockStatusKind _statusKind = FileLockStatusKind.None;
    private CancellationTokenSource? _scanCancellation;

    public FileLockViewModel()
    {
        Processes = new ObservableCollection<FileLockDisplayItem>();
    }

    /// <summary>最近一次扫描的占用进程（按风险从高到低、再按 PID 升序）；不持久化。</summary>
    public ObservableCollection<FileLockDisplayItem> Processes { get; }

    public string PageTitle => "文件占用检测";

    public string PageSubtitle => "只读列出正在占用某个文件的进程 · Windows Restart Manager · 不结束进程、不修改文件";

    public string ReadOnlyNotice => FileLockMessages.ReadOnlyNotice;

    public string ScopeNotice => FileLockMessages.ScopeNotice;

    public string FileOnlyNotice => FileLockMessages.FileOnlyNotice;

    public string PathHint => "输入或粘贴单个文件的完整路径，或点击“选择文件…”选取。相对路径按应用当前目录解析；支持带引号的粘贴文本；不支持目录与通配符。";

    // ---------- 路径输入 ----------

    /// <summary>待检测的文件路径；忙碌时不可修改，修改会作废旧结果并清除提示。</summary>
    public string PathText
    {
        get => _pathText;
        set
        {
            if (_isBusy)
            {
                return;
            }

            var text = value ?? string.Empty;
            if (!SetProperty(ref _pathText, text))
            {
                return;
            }

            OnPropertyChanged(nameof(PathLengthText));
            OnPropertyChanged(nameof(CanScan));
            InvalidateResults();
            DismissStatus();
        }
    }

    public string PathLengthText => string.Format(
        CultureInfo.CurrentCulture,
        "{0:N0} / {1:N0} 字符",
        _pathText.Length,
        FileLockPathValidator.MaxPathLength);

    public bool CanEditPath => !_isBusy;

    public bool CanScan => !_isBusy && !string.IsNullOrWhiteSpace(_pathText);

    public bool CanCancel => _isBusy;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CanEditPath));
            OnPropertyChanged(nameof(CanScan));
            OnPropertyChanged(nameof(CanCancel));
            OnPropertyChanged(nameof(ProgressVisibility));
            OnPropertyChanged(nameof(EmptyHint));
        }
    }

    public Visibility ProgressVisibility => _isBusy ? Visibility.Visible : Visibility.Collapsed;

    public string ProgressText
    {
        get => _progressText;
        private set => SetProperty(ref _progressText, value);
    }

    // ---------- 结果与摘要 ----------

    public bool HasProcesses => Processes.Count > 0;

    public Visibility ResultsVisibility => HasProcesses ? Visibility.Visible : Visibility.Collapsed;

    public Visibility EmptyVisibility => HasProcesses ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>无结果时的占位提示：空闲、扫描中、扫描完成但为空、取消或失败各不相同。</summary>
    public string EmptyHint => _emptyHint;

    public string SummaryText
    {
        get
        {
            if (Processes.Count == 0)
            {
                return "尚无结果。";
            }

            int critical = 0, explorer = 0, normal = 0, unknown = 0;
            foreach (var item in Processes)
            {
                switch (item.RiskLevel)
                {
                    case FileLockRiskLevel.Critical:
                        critical++;
                        break;
                    case FileLockRiskLevel.Explorer:
                        explorer++;
                        break;
                    case FileLockRiskLevel.Normal:
                        normal++;
                        break;
                    default:
                        unknown++;
                        break;
                }
            }

            return string.Format(
                CultureInfo.CurrentCulture,
                "共 {0:N0} 个占用进程 · 关键系统进程 {1:N0} · 资源管理器 {2:N0} · 普通进程 {3:N0} · 未知 {4:N0}",
                Processes.Count,
                critical,
                explorer,
                normal,
                unknown);
        }
    }

    public int UnreadableExecutablePathCount
    {
        get
        {
            var count = 0;
            foreach (var item in Processes)
            {
                if (!item.ExecutablePathAccessible)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public bool HasUnreadableExecutablePaths => UnreadableExecutablePathCount > 0;

    public Visibility UnreadableExecutablePathWarningVisibility =>
        HasUnreadableExecutablePaths ? Visibility.Visible : Visibility.Collapsed;

    public string UnreadableExecutablePathWarning => string.Format(
        CultureInfo.CurrentCulture,
        "其中 {0:N0} 个进程的可执行路径不可读（可能权限不足或进程已退出）；已保留 PID 与应用名。",
        UnreadableExecutablePathCount);

    // ---------- 操作 ----------

    /// <summary>
    /// 扫描当前路径。重活在后台线程执行，本方法在 UI 线程 await；内部捕获所有异常并映射为状态条提示，
    /// 页面可以安全地 fire-and-forget。扫描进行中再次调用会被忽略（防重入）。
    /// </summary>
    public async Task ScanAsync()
    {
        if (_isBusy)
        {
            return;
        }

        var rawPath = _pathText;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            ReportHint("请先输入或选择一个文件路径。");
            return;
        }

        if (rawPath.Length > FileLockPathValidator.MaxPathLength)
        {
            ReportError($"路径过长（{rawPath.Length:N0} 个字符，上限 {FileLockPathValidator.MaxPathLength:N0} 个字符）。");
            return;
        }

        if (Processes.Count > 0)
        {
            Processes.Clear();
        }

        SetEmptyHint(BusyHint);
        NotifyResultsChanged();
        DismissStatus();

        var cancellation = new CancellationTokenSource();
        _scanCancellation = cancellation;
        ProgressText = DefaultProgressText;
        IsBusy = true;

        try
        {
            var result = await _fileLockService.ScanAsync(rawPath, cancellation.Token);

            // 忙碌期间输入框已禁用；这里只是防御扫描期间的程序化修改，避免把旧路径的结果当成新结果。
            if (!string.Equals(_pathText, rawPath, StringComparison.Ordinal))
            {
                return;
            }

            ApplyResult(result);
        }
        catch (OperationCanceledException)
        {
            SetEmptyHint(CancelledHint);
            ReportHint("已取消扫描。");
            NotifyResultsChanged();
        }
        catch (Exception exception)
        {
            SetEmptyHint(NoResultHint);
            ReportError($"扫描时出现意外错误：{exception.Message}");
            NotifyResultsChanged();
        }
        finally
        {
            IsBusy = false;
            _scanCancellation = null;
            ProgressText = DefaultProgressText;
            cancellation.Dispose();
        }
    }

    /// <summary>
    /// 请求取消正在进行的扫描。Restart Manager 的同步调用本身无法中断：取消会在当前调用返回后生效，
    /// 因此进度文案会如实显示“正在取消”。未在扫描时调用无效果。
    /// </summary>
    public void Cancel()
    {
        var cancellation = _scanCancellation;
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
            return;
        }

        ProgressText = CancellingProgressText;
    }

    /// <summary>清空路径与结果；扫描进行中或忙碌时不做任何事。</summary>
    public void Clear()
    {
        if (_isBusy)
        {
            return;
        }

        var hadSomething = _pathText.Length > 0 || Processes.Count > 0 || HasStatus;

        if (_pathText.Length > 0)
        {
            _pathText = string.Empty;
            OnPropertyChanged(nameof(PathText));
            OnPropertyChanged(nameof(PathLengthText));
            OnPropertyChanged(nameof(CanScan));
        }

        if (Processes.Count > 0)
        {
            Processes.Clear();
        }

        SetEmptyHint(IdleHint);
        NotifyResultsChanged();
        ReportHint(hadSomething ? "已清空路径与扫描结果。" : "当前没有可清空的路径或结果。");
    }

    /// <summary>把文件选择器得到的路径填入输入框并清空旧结果；忙碌时忽略。</summary>
    public void ApplyPickedFile(string? path)
    {
        if (_isBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            ReportHint("没有选择文件。");
            return;
        }

        PathText = path;
        ReportHint("已选择文件，点击“扫描占用”开始。");
    }

    // ---------- 状态条 ----------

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

    public FileLockStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    public void ReportHint(string message)
    {
        StatusKind = FileLockStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = FileLockStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = FileLockStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = FileLockStatusKind.None;
        StatusMessage = string.Empty;
    }

    // ---------- 私有辅助 ----------

    private void ApplyResult(FileLockScanResult result)
    {
        if (Processes.Count > 0)
        {
            Processes.Clear();
        }

        foreach (var process in result.Processes)
        {
            Processes.Add(new FileLockDisplayItem(process, result.NormalizedPath));
        }

        switch (result.Status)
        {
            case FileLockScanStatus.Completed:
                if (result.IsEmpty)
                {
                    var emptyMessage = result.Message.Length > 0 ? result.Message : FileLockMessages.NoLocksFound;
                    SetEmptyHint(emptyMessage);
                    ReportHint(emptyMessage);
                }
                else
                {
                    SetEmptyHint(NoResultHint);
                    ReportSuccess(result.Message.Length > 0 ? result.Message : FileLockMessages.FoundLocks(result.Processes.Count));
                }

                break;
            case FileLockScanStatus.Cancelled:
                SetEmptyHint(CancelledHint);
                ReportHint(result.Message.Length > 0 ? result.Message : "已取消扫描。");
                break;
            default:
                SetEmptyHint(NoResultHint);
                ReportError(result.Message.Length > 0 ? result.Message : "扫描失败。");
                break;
        }

        NotifyResultsChanged();
    }

    private void InvalidateResults()
    {
        if (Processes.Count > 0)
        {
            Processes.Clear();
        }

        SetEmptyHint(IdleHint);
        NotifyResultsChanged();
    }

    private void NotifyResultsChanged()
    {
        OnPropertyChanged(nameof(HasProcesses));
        OnPropertyChanged(nameof(ResultsVisibility));
        OnPropertyChanged(nameof(EmptyVisibility));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(UnreadableExecutablePathCount));
        OnPropertyChanged(nameof(HasUnreadableExecutablePaths));
        OnPropertyChanged(nameof(UnreadableExecutablePathWarningVisibility));
        OnPropertyChanged(nameof(UnreadableExecutablePathWarning));
    }

    private void SetEmptyHint(string hint)
    {
        if (_emptyHint == hint)
        {
            return;
        }

        _emptyHint = hint;
        OnPropertyChanged(nameof(EmptyHint));
    }
}
