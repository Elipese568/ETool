using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EliTool.Core.FileTools;
using EliTool.Core.Imaging;
using EliTool.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace EliTool.ViewModels;

/// <summary>
/// 「通用文件预览」页的状态与交互：路径输入 / 文件选择、分类、文本 / 图片 / PDF 三种只读预览、
/// PDF 翻页、取消与 InfoBar 提示。纯规则在 EliTool.Core.FileTools，
/// 平台调用（WIC 解码、Windows.Data.Pdf 渲染）在 EliTool.Services.FilePreviewService。
/// 不写原文件、不联网、不调用 Office/COM；异常一律在方法内捕获并转为中文提示，不向 UI 线程抛出。
/// </summary>
public sealed partial class FilePreviewViewModel : ObservableRecipient
{
    private const string EmptyTitle = "尚未选择文件";
    private const string EmptyText = "在上方输入或粘贴文件路径，或点击「选择文件…」。支持文本 / 代码 / Markdown、常见图片与 PDF 的只读预览。";

    private readonly FilePreviewService _service = new();

    private CancellationTokenSource? _operationCts;
    private int _operationId;

    private bool _isBusy;
    private string _busyText = "正在读取文件…";

    private string _pathText = string.Empty;

    private bool _hasFile;
    private string _fileName = "—";
    private string _fileSizeText = "—";
    private string _typeText = "—";
    private string _detailLabel = "编码";
    private string _detailText = "—";

    private bool _showTextPreview;
    private bool _showImagePreview;
    private bool _showPdfPreview;
    private bool _showPlaceholder = true;
    private bool _isMarkdown;
    private string _placeholderTitle = EmptyTitle;
    private string _placeholderText = EmptyText;

    private string _textContent = string.Empty;
    private bool _isTextEmpty;
    private bool _isNoticeOpen;
    private string _noticeTitle = string.Empty;
    private string _noticeText = string.Empty;

    private ImageSource? _imageSource;
    private SoftwareBitmap? _imageBitmap;

    private ImageSource? _pdfPageImage;
    private SoftwareBitmap? _pdfPageBitmap;
    private FilePreviewPdfSession? _pdfSession;
    private int _pdfPageIndex;
    private int _pdfPageCount;
    private string _pdfPageText = "—";
    private string _pdfPageMetaText = string.Empty;

    private bool _isStatusOpen;
    private InfoBarSeverity _statusSeverity = InfoBarSeverity.Informational;
    private string _statusTitle = string.Empty;
    private string _statusMessage = string.Empty;

    public FilePreviewViewModel()
    {
    }

    // ---------- 静态标题 ----------

    public string PageTitle => "通用文件预览";

    public string PageSubtitle => "只读预览本机的文本 / 代码 / Markdown、图片与 PDF。不会修改原文件，不调用 Office/COM，也不会上传或联网。";

    // ---------- 路径输入 ----------

    /// <summary>路径输入框内容（与 TextBox 双向绑定）。</summary>
    public string PathText
    {
        get => _pathText;
        set => SetProperty(ref _pathText, value);
    }

    // ---------- 忙碌 / 命令可用性 ----------

    /// <summary>是否正在分类 / 读取 / 解码 / 渲染；此时显示遮罩并禁用预览与翻页。</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (_isBusy == value)
            {
                return;
            }

            _isBusy = value;
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(BusyVisibility));
            OnPropertyChanged(nameof(CanLoad));
            OnPropertyChanged(nameof(CanGoPrevious));
            OnPropertyChanged(nameof(CanGoNext));
        }
    }

    /// <summary>忙碌遮罩上的说明文字，如「正在读取文件…」「正在渲染第 2 页…」。</summary>
    public string BusyText
    {
        get => _busyText;
        private set => SetProperty(ref _busyText, value);
    }

    public Visibility BusyVisibility => _isBusy ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>路径输入、预览与选择文件是否可用（读取期间禁用，可先点「取消」）。</summary>
    public bool CanLoad => !_isBusy;

    // ---------- 文件信息 ----------

    public Visibility HasFileVisibility => _hasFile ? Visibility.Visible : Visibility.Collapsed;

    public string FileName => _fileName;

    public string FileSizeText => _fileSizeText;

    public string TypeText => _typeText;

    /// <summary>文件信息第四行的标签：编码 / 尺寸 / 页数 / 详情。</summary>
    public string DetailLabel => _detailLabel;

    public string DetailText => _detailText;

    // ---------- 预览区域可见性 ----------

    public Visibility TextPreviewVisibility => _showTextPreview ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ImagePreviewVisibility => _showImagePreview ? Visibility.Visible : Visibility.Collapsed;

    public Visibility PdfPreviewVisibility => _showPdfPreview ? Visibility.Visible : Visibility.Collapsed;

    public Visibility PlaceholderVisibility => _showPlaceholder ? Visibility.Visible : Visibility.Collapsed;

    public Visibility TextEmptyVisibility => _showTextPreview && _isTextEmpty ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Markdown 仅按纯文本显示时的说明是否可见。</summary>
    public Visibility MarkdownHintVisibility => _showTextPreview && _isMarkdown ? Visibility.Visible : Visibility.Collapsed;

    public string PlaceholderTitle => _placeholderTitle;

    public string PlaceholderText => _placeholderText;

    // ---------- 文本预览 ----------

    /// <summary>只读文本内容（TextBox.Text 单向绑定）。</summary>
    public string TextContent => _textContent;

    /// <summary>文本截断 / 编码提示（InfoBar，Warning）。</summary>
    public bool IsNoticeOpen => _isNoticeOpen;

    public string NoticeTitle => _noticeTitle;

    public string NoticeText => _noticeText;

    // ---------- 图片预览 ----------

    public ImageSource? ImageSource => _imageSource;

    // ---------- PDF 预览 ----------

    public ImageSource? PdfPageImage => _pdfPageImage;

    public string PdfPageText => _pdfPageText;

    public string PdfPageMetaText => _pdfPageMetaText;

    public bool CanGoPrevious => !_isBusy && _showPdfPreview && _pdfSession != null && _pdfPageIndex > 0;

    public bool CanGoNext => !_isBusy && _showPdfPreview && _pdfSession != null && _pdfPageIndex < _pdfPageCount - 1;

    // ---------- InfoBar 状态 ----------

    public bool IsStatusOpen
    {
        get => _isStatusOpen;
        set => SetProperty(ref _isStatusOpen, value);
    }

    public InfoBarSeverity StatusSeverity => _statusSeverity;

    public string StatusTitle => _statusTitle;

    public string StatusMessage => _statusMessage;

    // ---------- 命令 ----------

    /// <summary>按路径输入框的内容加载预览。</summary>
    [RelayCommand]
    private async Task LoadFromPathAsync()
    {
        await LoadAsync(PathText);
    }

    /// <summary>用系统文件选择器选择任意单个文件；不支持的类型在分类后给出中文提示。</summary>
    [RelayCommand]
    private async Task ChooseFileAsync()
    {
        if (_isBusy)
        {
            return;
        }

        try
        {
            FileOpenPicker picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                ViewMode = PickerViewMode.List
            };
            picker.FileTypeFilter.Add("*");

            // 桌面 WinUI 3 必须把选择器绑定到主窗口句柄，否则会抛出无效窗口错误。
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindow.GetWindowHandle());
            StorageFile? file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            string path = file.Path;
            if (string.IsNullOrWhiteSpace(path))
            {
                ShowStatus(InfoBarSeverity.Error, "无法读取所选文件", "无法获取所选文件的本地路径，请从本机磁盘中选择文件。");
                return;
            }

            PathText = path;
            await LoadAsync(path);
        }
        catch (Exception exception)
        {
            ShowStatus(InfoBarSeverity.Error, "无法选择文件", $"打开文件选择器时出错：{exception.Message}");
        }
    }

    /// <summary>取消当前正在进行的读取 / 解码 / 页面渲染（如果还在进行）。</summary>
    [RelayCommand]
    private void Cancel()
    {
        CancellationTokenSource? cts = _operationCts;
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 操作刚好结束并释放了 CTS，无需处理。
        }
    }

    /// <summary>渲染并显示 PDF 的上一页。</summary>
    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (!CanGoPrevious)
        {
            return;
        }

        await ChangePdfPageAsync(_pdfPageIndex - 1);
    }

    /// <summary>渲染并显示 PDF 的下一页。</summary>
    [RelayCommand]
    private async Task NextPageAsync()
    {
        if (!CanGoNext)
        {
            return;
        }

        await ChangePdfPageAsync(_pdfPageIndex + 1);
    }

    // ---------- 加载主流程 ----------

    /// <summary>
    /// 按路径加载预览。空路径会给出错误提示；不支持的类别显示文件基本信息与原因；
    /// 所有异常都在这里转换为 InfoBar 提示，不向调用方抛出。
    /// </summary>
    public async Task LoadAsync(string? path)
    {
        if (_isBusy)
        {
            return;
        }

        string normalized = FilePreviewClassifier.NormalizeInputPath(path);
        if (normalized.Length == 0)
        {
            ShowStatus(InfoBarSeverity.Error, "请输入文件路径", "路径为空。请输入或粘贴一个文件的完整路径，或点击「选择文件…」。");
            return;
        }

        CancellationTokenSource cts = new CancellationTokenSource();
        _operationCts = cts;
        int operationId = ++_operationId;

        IsBusy = true;
        BusyText = "正在读取文件…";
        ResetPreviewState();
        IsStatusOpen = false;

        try
        {
            FilePreviewClassification classification = await Task.Run(() => _service.Classify(normalized), cts.Token);
            if (operationId != _operationId || cts.IsCancellationRequested)
            {
                return;
            }

            if (!string.IsNullOrEmpty(classification.FilePath))
            {
                PathText = classification.FilePath;
            }

            ApplyClassification(classification);
            if (!classification.CanPreview)
            {
                bool isReadError = classification.UnsupportedReason == FilePreviewUnsupportedReason.InvalidPath
                    || classification.UnsupportedReason == FilePreviewUnsupportedReason.NotFound
                    || classification.UnsupportedReason == FilePreviewUnsupportedReason.NotAFile
                    || classification.UnsupportedReason == FilePreviewUnsupportedReason.ReadError;
                SetPlaceholder("无法预览此文件", classification.Message);
                ShowStatus(isReadError ? InfoBarSeverity.Error : InfoBarSeverity.Informational,
                    isReadError ? "无法读取文件" : "暂不支持预览", classification.Message);
                return;
            }

            switch (classification.Kind)
            {
                case FilePreviewKind.Text:
                case FilePreviewKind.Markdown:
                    await LoadTextPreviewAsync(classification, cts.Token);
                    break;
                case FilePreviewKind.Image:
                    await LoadImagePreviewAsync(classification, cts.Token);
                    break;
                case FilePreviewKind.Pdf:
                    await LoadPdfPreviewAsync(classification, cts.Token);
                    break;
                default:
                    SetPlaceholder("无法预览此文件", "未知的预览类型。");
                    ShowStatus(InfoBarSeverity.Informational, "暂不支持预览", "未知的预览类型。");
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            if (operationId == _operationId)
            {
                if (!_showTextPreview && !_showImagePreview && !_showPdfPreview)
                {
                    SetPlaceholder("已取消预览", "已取消本次预览。可重新点击「预览」或选择其它文件。");
                }

                ShowStatus(InfoBarSeverity.Informational, "已取消", "已取消本次预览。");
            }
        }
        catch (Exception exception)
        {
            if (operationId == _operationId)
            {
                string message = DescribeFailure(exception);
                SetPlaceholder("无法显示预览", message);
                ShowStatus(InfoBarSeverity.Error, "无法显示预览", message);
            }
        }
        finally
        {
            if (operationId == _operationId)
            {
                IsBusy = false;
                if (ReferenceEquals(_operationCts, cts))
                {
                    _operationCts = null;
                }
            }

            cts.Dispose();
        }
    }

    private void ApplyClassification(FilePreviewClassification classification)
    {
        _hasFile = true;
        _fileName = string.IsNullOrEmpty(classification.FileName) ? "—" : classification.FileName;
        _fileSizeText = ImageViewerLogic.FormatFileSize(classification.SizeBytes);
        _typeText = classification.TypeLabel;
        _detailLabel = "编码";
        _detailText = "—";
        _isMarkdown = classification.Kind == FilePreviewKind.Markdown;
        RaiseFileInfoChanged();
        RaisePreviewVisibilityChanged();
    }

    private async Task LoadTextPreviewAsync(FilePreviewClassification classification, CancellationToken cancellationToken)
    {
        BusyText = "正在读取文本…";
        FilePreviewTextResult result = await _service.LoadTextAsync(classification.FilePath, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        _textContent = result.Text;
        _isTextEmpty = result.IsEmpty;
        _showTextPreview = true;
        _showPlaceholder = false;
        _detailLabel = "编码";
        _detailText = $"{result.EncodingName} · 显示 {result.LineCount:N0} 行" + (result.IsTruncated ? "（已截断）" : string.Empty);

        List<string> notes = new List<string>();
        if (result.IsTruncatedByBytes)
        {
            notes.Add($"文件较大：仅读取前 {FilePreviewTextLoader.MaxBytes / (1024 * 1024)} MB（文件共 {ImageViewerLogic.FormatFileSize(result.FileSizeBytes)}），后续内容未显示。");
        }

        if (result.IsTruncatedByLines)
        {
            notes.Add($"行数较多：仅显示前 {FilePreviewTextLoader.MaxLines:N0} 行，后续内容未显示。");
        }

        if (result.HadInvalidBytes)
        {
            notes.Add("文件包含无法按识别出的编码解码的字节，已用 � 替换后显示。");
        }

        _isNoticeOpen = notes.Count > 0;
        _noticeTitle = result.IsTruncated ? "内容已截断" : "编码提示";
        _noticeText = string.Join(" ", notes);

        OnPropertyChanged(nameof(TextContent));
        OnPropertyChanged(nameof(DetailLabel));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(IsNoticeOpen));
        OnPropertyChanged(nameof(NoticeTitle));
        OnPropertyChanged(nameof(NoticeText));
        RaisePreviewVisibilityChanged();
    }

    private async Task LoadImagePreviewAsync(FilePreviewClassification classification, CancellationToken cancellationToken)
    {
        BusyText = "正在解码图片…";
        ImageViewerDecodedImage decoded = await _service.LoadImageAsync(classification.FilePath, cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            SoftwareBitmapSource source = new SoftwareBitmapSource();
            await source.SetBitmapAsync(decoded.Bitmap);
            cancellationToken.ThrowIfCancellationRequested();

            _imageBitmap = decoded.Bitmap;
            _imageSource = source;
            _showImagePreview = true;
            _showPlaceholder = false;

            string detail = $"源图 {decoded.SourceWidth} × {decoded.SourceHeight} 像素";
            if (decoded.IsDownsampled)
            {
                detail += $"；为保护内存已降采样为 {decoded.Bitmap.PixelWidth} × {decoded.Bitmap.PixelHeight} 显示";
            }

            if (decoded.FrameCount > 1)
            {
                detail += $"；多帧图（{decoded.FrameCount} 帧）仅显示首帧";
            }

            _detailLabel = "尺寸";
            _detailText = detail;

            OnPropertyChanged(nameof(ImageSource));
            OnPropertyChanged(nameof(DetailLabel));
            OnPropertyChanged(nameof(DetailText));
            RaisePreviewVisibilityChanged();
        }
        catch
        {
            decoded.Dispose();
            throw;
        }
    }

    private async Task LoadPdfPreviewAsync(FilePreviewClassification classification, CancellationToken cancellationToken)
    {
        BusyText = "正在打开 PDF…";
        FilePreviewPdfSession session = await _service.OpenPdfAsync(classification.FilePath, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        _pdfSession = session;
        _pdfPageCount = session.PageCount;
        _pdfPageIndex = 0;
        _pdfPageText = $"第 1 / {session.PageCount} 页";
        _pdfPageMetaText = string.Empty;
        _detailLabel = "页数";
        _detailText = $"共 {session.PageCount} 页";

        OnPropertyChanged(nameof(DetailLabel));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(PdfPageText));
        OnPropertyChanged(nameof(PdfPageMetaText));

        BusyText = "正在渲染第 1 页…";
        await RenderPdfPageAsync(0, cancellationToken);
    }

    private async Task ChangePdfPageAsync(int pageIndex)
    {
        if (_isBusy || _pdfSession is null || pageIndex < 0 || pageIndex >= _pdfPageCount)
        {
            return;
        }

        CancellationTokenSource cts = new CancellationTokenSource();
        _operationCts = cts;
        int operationId = ++_operationId;
        IsBusy = true;
        BusyText = $"正在渲染第 {pageIndex + 1} 页…";
        IsStatusOpen = false;

        try
        {
            await RenderPdfPageAsync(pageIndex, cts.Token);
        }
        catch (OperationCanceledException)
        {
            if (operationId == _operationId)
            {
                ShowStatus(InfoBarSeverity.Informational, "已取消", $"已取消第 {pageIndex + 1} 页的渲染。");
            }
        }
        catch (Exception exception)
        {
            if (operationId == _operationId)
            {
                ShowStatus(InfoBarSeverity.Error, "无法渲染 PDF 页面", DescribeFailure(exception));
            }
        }
        finally
        {
            if (operationId == _operationId)
            {
                IsBusy = false;
                if (ReferenceEquals(_operationCts, cts))
                {
                    _operationCts = null;
                }
            }

            cts.Dispose();
        }
    }

    private async Task RenderPdfPageAsync(int pageIndex, CancellationToken cancellationToken)
    {
        FilePreviewPdfSession session = _pdfSession ?? throw new InvalidOperationException("PDF 尚未打开。");
        FilePreviewPdfPageImage page = await session.RenderPageAsync(pageIndex, cancellationToken);
        bool stored = false;
        try
        {
            SoftwareBitmapSource source = new SoftwareBitmapSource();
            await source.SetBitmapAsync(page.Bitmap);
            cancellationToken.ThrowIfCancellationRequested();

            SoftwareBitmap? previous = _pdfPageBitmap;
            _pdfPageBitmap = page.Bitmap;
            _pdfPageImage = source;
            _pdfPageIndex = pageIndex;
            _pdfPageText = $"第 {pageIndex + 1} / {_pdfPageCount} 页";
            _pdfPageMetaText = $"渲染尺寸 {page.PixelWidth} × {page.PixelHeight} 像素";
            _detailLabel = "页数";
            _detailText = $"共 {_pdfPageCount} 页 · 当前第 {pageIndex + 1} 页";
            _showPdfPreview = true;
            _showPlaceholder = false;
            stored = true;
            previous?.Dispose();

            OnPropertyChanged(nameof(PdfPageImage));
            OnPropertyChanged(nameof(PdfPageText));
            OnPropertyChanged(nameof(PdfPageMetaText));
            OnPropertyChanged(nameof(DetailLabel));
            OnPropertyChanged(nameof(DetailText));
            RaisePreviewVisibilityChanged();
        }
        finally
        {
            if (!stored)
            {
                page.Dispose();
            }
        }
    }

    // ---------- 状态清理 ----------

    private void ResetPreviewState()
    {
        _hasFile = false;
        _fileName = "—";
        _fileSizeText = "—";
        _typeText = "—";
        _detailLabel = "编码";
        _detailText = "—";

        _showTextPreview = false;
        _showImagePreview = false;
        _showPdfPreview = false;
        _showPlaceholder = false;
        _isMarkdown = false;
        _placeholderTitle = string.Empty;
        _placeholderText = string.Empty;

        _textContent = string.Empty;
        _isTextEmpty = false;
        _isNoticeOpen = false;
        _noticeTitle = string.Empty;
        _noticeText = string.Empty;

        _imageSource = null;
        _imageBitmap?.Dispose();
        _imageBitmap = null;

        _pdfPageImage = null;
        _pdfPageBitmap?.Dispose();
        _pdfPageBitmap = null;
        _pdfSession = null;
        _pdfPageIndex = 0;
        _pdfPageCount = 0;
        _pdfPageText = "—";
        _pdfPageMetaText = string.Empty;

        RaiseFileInfoChanged();
        OnPropertyChanged(nameof(TextContent));
        OnPropertyChanged(nameof(IsNoticeOpen));
        OnPropertyChanged(nameof(NoticeTitle));
        OnPropertyChanged(nameof(NoticeText));
        OnPropertyChanged(nameof(ImageSource));
        OnPropertyChanged(nameof(PdfPageImage));
        OnPropertyChanged(nameof(PdfPageText));
        OnPropertyChanged(nameof(PdfPageMetaText));
        OnPropertyChanged(nameof(PlaceholderTitle));
        OnPropertyChanged(nameof(PlaceholderText));
        RaisePreviewVisibilityChanged();
    }

    private void SetPlaceholder(string title, string text)
    {
        _placeholderTitle = title;
        _placeholderText = text;
        _showPlaceholder = true;
        _showTextPreview = false;
        _showImagePreview = false;
        _showPdfPreview = false;
        OnPropertyChanged(nameof(PlaceholderTitle));
        OnPropertyChanged(nameof(PlaceholderText));
        RaisePreviewVisibilityChanged();
    }

    private void RaiseFileInfoChanged()
    {
        OnPropertyChanged(nameof(HasFileVisibility));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(FileSizeText));
        OnPropertyChanged(nameof(TypeText));
        OnPropertyChanged(nameof(DetailLabel));
        OnPropertyChanged(nameof(DetailText));
    }

    private void RaisePreviewVisibilityChanged()
    {
        OnPropertyChanged(nameof(TextPreviewVisibility));
        OnPropertyChanged(nameof(ImagePreviewVisibility));
        OnPropertyChanged(nameof(PdfPreviewVisibility));
        OnPropertyChanged(nameof(PlaceholderVisibility));
        OnPropertyChanged(nameof(TextEmptyVisibility));
        OnPropertyChanged(nameof(MarkdownHintVisibility));
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
    }

    // ---------- 提示与错误文案 ----------

    private static string DescribeFailure(Exception exception)
    {
        switch (exception)
        {
            case InvalidDataException invalid:
                return string.IsNullOrWhiteSpace(invalid.Message) ? "无法预览此文件。" : invalid.Message;
            case FileNotFoundException:
            case DirectoryNotFoundException:
                return "找不到该文件，它可能已被移动或删除。";
            case UnauthorizedAccessException:
                return "没有读取该文件的权限。";
            case IOException io:
                return $"读取文件时出错：{io.Message}";
            case System.Runtime.InteropServices.COMException com:
                return $"系统无法解析该文件（0x{com.HResult:X8}）。";
            default:
                return $"无法预览该文件：{exception.Message}";
        }
    }

    private void ShowStatus(InfoBarSeverity severity, string title, string message)
    {
        _statusSeverity = severity;
        _statusTitle = title;
        _statusMessage = message;
        _isStatusOpen = true;
        OnPropertyChanged(nameof(StatusSeverity));
        OnPropertyChanged(nameof(StatusTitle));
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(IsStatusOpen));
    }
}
