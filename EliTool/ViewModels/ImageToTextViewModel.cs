using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Contracts.Services;
using EliTool.Core.Text;
using EliTool.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Streams;

namespace EliTool.ViewModels;

/// <summary>状态条提示类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum ImageToTextStatusKind
{
    None,
    Hint,
    Success,
    Error
}

/// <summary>识别结果列表中的一行：序号 + 格式化后的文本。</summary>
public sealed class OcrResultLineItem
{
    public OcrResultLineItem(int index, string text)
    {
        Index = index;
        Text = text ?? string.Empty;
    }

    /// <summary>从 0 开始的行序号。</summary>
    public int Index { get; }

    /// <summary>显示用序号（01、02…）。</summary>
    public string NumberText => (Index + 1).ToString("00", CultureInfo.InvariantCulture);

    public string Text { get; }
}

/// <summary>
/// 图片转文字页面的交互状态。图片选择/剪贴板读取/预览在页面与 ViewModel 中完成，
/// WinRT 解码、缩放与 Windows.Media.Ocr 识别由 <see cref="IWindowsOcrService"/> 完成，
/// 行合并、空白清理、分段与复制文本由 <see cref="OcrTextFormatter"/> 完成。
/// 识别只在本机进行，不联网、不保存图片或结果；页面实例关闭后即丢弃。
/// </summary>
public partial class ImageToTextViewModel : ObservableRecipient
{
    /// <summary>记住用户所选 OCR 语言的本地设置键。</summary>
    public const string LanguageSettingKey = "ImageToText/LanguageTag";

    /// <summary>预览图解码的最长边（像素）：只影响屏幕预览，不影响 OCR 输入。</summary>
    public const int PreviewDecodeWidth = 1200;

    private const string DefaultResultSummary = "尚未识别。";

    private readonly IWindowsOcrService _ocrService;
    private readonly ILocalSettingsService? _settings;

    private byte[]? _imageBytes;
    private string _imageSourceLabel = string.Empty;
    private bool _hasImage;
    private BitmapImage? _previewImage;

    private bool _isBusy;
    private bool _isCancelling;
    private string _progressText = string.Empty;

    private bool _languagesLoaded;
    private bool _isLoadingLanguages;
    private bool _hasLanguagePacks;
    private int _selectedLanguageIndex;
    private bool _suppressLanguageSave;

    private CancellationTokenSource? _recognitionCancellation;
    private int _recognitionGeneration;

    private string _statusMessage = string.Empty;
    private ImageToTextStatusKind _statusKind = ImageToTextStatusKind.None;

    private string _resultText = string.Empty;
    private string _resultSummary = DefaultResultSummary;
    private string _resultMetaText = string.Empty;
    private bool _mergeWrappedLines;
    private OcrRecognitionResult? _lastResult;
    private int _resultViewIndex;
    private OcrTableResult? _tableResult;
    private string _tableSummary = string.Empty;
    private string _tablePreviewText = string.Empty;
    private bool _hasTable;

    public ImageToTextViewModel()
        : this(new WindowsOcrService(), TryGetSettings())
    {
    }

    /// <summary>可注入的服务构造函数（供替换平台服务使用）；正常由 DI 调用无参构造。</summary>
    internal ImageToTextViewModel(IWindowsOcrService ocrService, ILocalSettingsService? settings = null)
    {
        _ocrService = ocrService ?? throw new ArgumentNullException(nameof(ocrService));
        _settings = settings;
        Languages = new ObservableCollection<OcrLanguageOption> { OcrLanguageOption.Automatic };
        ResultLines = new ObservableCollection<OcrResultLineItem>();
    }

    /// <summary>语言下拉项：第一项固定为“自动”，其后为系统已安装的 OCR 语言。</summary>
    public ObservableCollection<OcrLanguageOption> Languages { get; }

    /// <summary>逐行识别结果（已清理空白），用于列表显示与单行复制。</summary>
    public ObservableCollection<OcrResultLineItem> ResultLines { get; }

    public string PageTitle => "图片转文字";

    public string PageSubtitle => "用 Windows 本地 OCR 从图片中提取文字 · 简单表格可重建并导出 Markdown / CSV · 全程本机";

    // ---------- 图片与预览 ----------

    /// <summary>预览位图（仅用于显示；解码宽度限制为 <see cref="PreviewDecodeWidth"/>）。</summary>
    public BitmapImage? PreviewImage
    {
        get => _previewImage;
        private set => SetProperty(ref _previewImage, value);
    }

    public bool HasImage
    {
        get => _hasImage;
        private set
        {
            if (SetProperty(ref _hasImage, value))
            {
                OnPropertyChanged(nameof(ImageEmptyVisibility));
                OnPropertyChanged(nameof(PreviewVisibility));
                OnPropertyChanged(nameof(SourceText));
                OnPropertyChanged(nameof(CanRecognize));
                OnPropertyChanged(nameof(ResultEmptyHint));
            }
        }
    }

    public Visibility ImageEmptyVisibility => _hasImage ? Visibility.Collapsed : Visibility.Visible;

    public Visibility PreviewVisibility => _hasImage ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>当前图片来源说明（文件名或“剪贴板图片”）。</summary>
    public string SourceText => _hasImage ? $"当前图片：{_imageSourceLabel}" : "尚未选择图片";

    // ---------- 语言 ----------

    /// <summary>是否检测到至少一种本机 OCR 语言包（“自动”不计）。</summary>
    public bool HasLanguagePacks
    {
        get => _hasLanguagePacks;
        private set
        {
            if (SetProperty(ref _hasLanguagePacks, value))
            {
                OnPropertyChanged(nameof(CanRecognize));
                OnPropertyChanged(nameof(NoLanguagePackVisibility));
            }
        }
    }

    /// <summary>语言列表读取完成后仍无语言包时显示安装提示。</summary>
    public Visibility NoLanguagePackVisibility =>
        _languagesLoaded && !_hasLanguagePacks ? Visibility.Visible : Visibility.Collapsed;

    public bool IsLoadingLanguages
    {
        get => _isLoadingLanguages;
        private set
        {
            if (SetProperty(ref _isLoadingLanguages, value))
            {
                OnPropertyChanged(nameof(CanRecognize));
                OnPropertyChanged(nameof(ProgressVisibility));
                OnPropertyChanged(nameof(IsProgressActive));
            }
        }
    }

    /// <summary>当前选中的语言下标；0 为“自动（跟随 Windows 语言设置）”。</summary>
    public int SelectedLanguageIndex
    {
        get => _selectedLanguageIndex;
        set
        {
            if (value < 0 || value >= Languages.Count)
            {
                return;
            }

            if (!SetProperty(ref _selectedLanguageIndex, value))
            {
                return;
            }

            if (_suppressLanguageSave)
            {
                return;
            }

            _ = SaveLanguageSettingAsync(Languages[value].LanguageTag);
            if (HasResult)
            {
                ReportHint("已切换识别语言；点击“重新识别”可按新语言识别当前图片。");
            }
        }
    }

    public string LanguageHint => "只列出本机已安装的 Windows OCR 语言，不会下载语言包。所选语言会被记住，下次打开时沿用。";

    public string LanguagePackHint =>
        "未检测到可用的 Windows OCR 语言包。请打开“设置 → 时间和语言 → 语言和区域”，在目标语言的“可选语言功能”中安装“光学字符识别”，完成后重新打开本页。";

    // ---------- 进度 / 按钮可用性 ----------

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                NotifyBusyChanged();
            }
        }
    }

    public bool IsCancelling
    {
        get => _isCancelling;
        private set
        {
            if (SetProperty(ref _isCancelling, value))
            {
                OnPropertyChanged(nameof(CanCancel));
                OnPropertyChanged(nameof(CancelButtonText));
            }
        }
    }

    public bool CanRecognize => _hasImage && !_isBusy && _hasLanguagePacks && !_isLoadingLanguages;

    public bool CanCancel => _isBusy && !_isCancelling;

    public bool CanChangeImage => !_isBusy;

    public bool CanClearResult => !_isBusy && HasResult;

    public Visibility ProgressVisibility =>
        _isBusy || _isLoadingLanguages ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>进度圈是否转动（识别或读取语言列表时）。</summary>
    public bool IsProgressActive => _isBusy || _isLoadingLanguages;

    public string ProgressText
    {
        get => _progressText;
        private set => SetProperty(ref _progressText, value);
    }

    public string RecognizeButtonText => HasResult ? "重新识别" : "识别文字";

    public string CancelButtonText => _isCancelling ? "正在取消…" : "取消";

    // ---------- 结果 ----------

    /// <summary>格式化后的完整识别文本（用于只读文本框与“复制全部”）。</summary>
    public string ResultText
    {
        get => _resultText;
        private set
        {
            if (SetProperty(ref _resultText, value))
            {
                OnPropertyChanged(nameof(HasResult));
                OnPropertyChanged(nameof(ResultVisibility));
                OnPropertyChanged(nameof(ResultEmptyVisibility));
                OnPropertyChanged(nameof(ResultLinesVisibility));
                OnPropertyChanged(nameof(ResultViewSelectorVisibility));
                OnPropertyChanged(nameof(TextResultVisibility));
                OnPropertyChanged(nameof(TextResultLinesVisibility));
                OnPropertyChanged(nameof(TableResultVisibility));
                OnPropertyChanged(nameof(TablePreviewVisibility));
                OnPropertyChanged(nameof(CanClearResult));
                OnPropertyChanged(nameof(RecognizeButtonText));
                OnPropertyChanged(nameof(ResultEmptyHint));
            }
        }
    }

    public bool HasResult => _resultText.Length > 0;

    public Visibility ResultVisibility => HasResult ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ResultEmptyVisibility => HasResult ? Visibility.Collapsed : Visibility.Visible;

    public Visibility ResultLinesVisibility => HasResult ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>0 = 纯文本，1 = 表格（按坐标聚类）。</summary>
    public int ResultViewIndex
    {
        get => _resultViewIndex;
        set
        {
            var normalized = value == 1 ? 1 : 0;
            if (SetProperty(ref _resultViewIndex, normalized)) NotifyResultViewVisibility();
        }
    }

    public void SetResultViewIndex(int index) => ResultViewIndex = index;

    public Visibility ResultViewSelectorVisibility => HasResult ? Visibility.Visible : Visibility.Collapsed;

    public Visibility TextResultVisibility => HasResult && _resultViewIndex == 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility TextResultLinesVisibility => TextResultVisibility;

    public Visibility TableResultVisibility => HasResult && _resultViewIndex == 1 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility TablePreviewVisibility => HasResult && _resultViewIndex == 1 && _hasTable ? Visibility.Visible : Visibility.Collapsed;

    public bool HasTable => _hasTable;

    public string TableSummary
    {
        get => _tableSummary;
        private set => SetProperty(ref _tableSummary, value);
    }

    public string TablePreviewText
    {
        get => _tablePreviewText;
        private set => SetProperty(ref _tablePreviewText, value);
    }

    public string TableHint => "按 OCR 行的坐标聚类，仅适合简单表格；合并单元格、多行单元格、多栏或竖排可能误判。Markdown 第一行作为表头。";

    public string ResultSummary
    {
        get => _resultSummary;
        private set => SetProperty(ref _resultSummary, value);
    }

    /// <summary>识别引擎、语言、原图与缩放信息。</summary>
    public string ResultMetaText
    {
        get => _resultMetaText;
        private set
        {
            if (SetProperty(ref _resultMetaText, value))
            {
                OnPropertyChanged(nameof(ResultMetaVisibility));
            }
        }
    }

    public Visibility ResultMetaVisibility => _resultMetaText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string ResultEmptyHint =>
        _isBusy
            ? "正在识别，请稍候…"
            : (_hasImage ? "点击“识别文字”开始识别当前图片。" : "选择或粘贴图片后，识别结果会显示在这里。");

    /// <summary>
    /// 是否把同一段落内的多行合并成一行（中文直接相连、英文补空格）。
    /// 切换后会按新的方式重新排版最近一次识别结果，不需要再次识别。
    /// </summary>
    public bool MergeWrappedLines
    {
        get => _mergeWrappedLines;
        set
        {
            if (!SetProperty(ref _mergeWrappedLines, value))
            {
                return;
            }

            if (_lastResult is null)
            {
                return;
            }

            ApplyRecognitionResult(_lastResult, reportSuccess: false);
            if (HasResult)
            {
                ReportHint("已按新的换行方式重新排版当前结果。");
            }
        }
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

    public ImageToTextStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    // ---------- 初始化：读取本机 OCR 语言 ----------

    /// <summary>
    /// 读取 OcrEngine.AvailableRecognizerLanguages 并恢复上次选择的语言。可重复调用（只执行一次）；
    /// 本方法自行捕获异常，不把异常抛给页面。
    /// </summary>
    public async Task InitializeAsync()
    {
        if (_languagesLoaded || _isLoadingLanguages)
        {
            return;
        }

        IsLoadingLanguages = true;
        ProgressText = "正在读取本机 OCR 语言…";

        try
        {
            var options = await _ocrService.GetAvailableLanguagesAsync();

            _suppressLanguageSave = true;
            try
            {
                Languages.Clear();
                Languages.Add(OcrLanguageOption.Automatic);
                if (options is not null)
                {
                    foreach (var option in options)
                    {
                        if (option is null || option.IsAutomatic)
                        {
                            continue;
                        }

                        var duplicate = false;
                        for (var i = 1; i < Languages.Count; i++)
                        {
                            if (string.Equals(Languages[i].LanguageTag, option.LanguageTag, StringComparison.OrdinalIgnoreCase))
                            {
                                duplicate = true;
                                break;
                            }
                        }

                        if (!duplicate)
                        {
                            Languages.Add(option);
                        }
                    }
                }

                HasLanguagePacks = Languages.Count > 1;

                var savedTag = await ReadSavedLanguageAsync();
                var index = 0;
                if (!string.IsNullOrWhiteSpace(savedTag))
                {
                    for (var i = 1; i < Languages.Count; i++)
                    {
                        if (string.Equals(Languages[i].LanguageTag, savedTag, StringComparison.OrdinalIgnoreCase))
                        {
                            index = i;
                            break;
                        }
                    }
                }

                SelectedLanguageIndex = index;
                OnPropertyChanged(nameof(SelectedLanguageIndex));
            }
            finally
            {
                _suppressLanguageSave = false;
            }

            _languagesLoaded = true;
            OnPropertyChanged(nameof(NoLanguagePackVisibility));

            if (HasLanguagePacks)
            {
                ReportHint($"已检测到 {Languages.Count - 1} 种本机 OCR 语言。选择或粘贴图片后点击“识别文字”。");
            }
            else
            {
                ReportError(LanguagePackHint);
            }
        }
        catch (Exception exception)
        {
            _languagesLoaded = true;
            HasLanguagePacks = false;
            OnPropertyChanged(nameof(NoLanguagePackVisibility));
            ReportError($"读取本机 OCR 语言列表失败：{exception.Message}");
        }
        finally
        {
            IsLoadingLanguages = false;
            ProgressText = string.Empty;
        }
    }

    // ---------- 图片来源：文件 / 剪贴板 ----------

    /// <summary>从文件选择器返回的 StorageFile 读取图片字节并更新预览；不抛出异常。</summary>
    public async Task LoadImageFromFileAsync(StorageFile? file)
    {
        if (file is null)
        {
            return;
        }

        if (IsBusy)
        {
            ReportHint("正在识别中，请等待完成或先取消识别。");
            return;
        }

        try
        {
            byte[] bytes;
            using (IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read))
            using (Stream netStream = stream.AsStreamForRead())
            {
                bytes = await ReadBytesWithLimitAsync(netStream, WindowsOcrService.MaxEncodedImageBytes);
            }

            await LoadImageFromBytesAsync(bytes, file.Name);
        }
        catch (InvalidDataException exception)
        {
            ReportError($"无法读取图片：{exception.Message}");
        }
        catch (Exception exception)
        {
            ReportError($"无法读取图片：{exception.Message}");
        }
    }

    /// <summary>读取剪贴板位图（StandardDataFormats.Bitmap）并更新预览；不抛出异常。</summary>
    public async Task PasteImageFromClipboardAsync()
    {
        if (IsBusy)
        {
            ReportHint("正在识别中，请等待完成或先取消识别。");
            return;
        }

        try
        {
            DataPackageView package = Clipboard.GetContent();
            if (!package.Contains(StandardDataFormats.Bitmap))
            {
                ReportHint("剪贴板中没有图片。请先复制一张图片，再点击“粘贴图片”。");
                return;
            }

            RandomAccessStreamReference? reference = await package.GetBitmapAsync();
            if (reference is null)
            {
                ReportHint("剪贴板里没有可读取的位图数据。");
                return;
            }

            byte[] bytes;
            using (IRandomAccessStreamWithContentType stream = await reference.OpenReadAsync())
            using (Stream netStream = stream.AsStreamForRead())
            {
                bytes = await ReadBytesWithLimitAsync(netStream, WindowsOcrService.MaxEncodedImageBytes);
            }

            await LoadImageFromBytesAsync(bytes, "剪贴板图片");
        }
        catch (InvalidDataException exception)
        {
            ReportError($"无法读取剪贴板图片：{exception.Message}");
        }
        catch (Exception exception)
        {
            ReportError($"无法读取剪贴板图片：{exception.Message}");
        }
    }

    /// <summary>
    /// 用编码图片字节替换当前图片：解码预览（限制宽度）、清除旧结果并提示下一步。
    /// 解码失败时保留原图片与原结果，仅报告中文错误。
    /// </summary>
    public async Task LoadImageFromBytesAsync(byte[]? encodedBytes, string? sourceLabel)
    {
        if (IsBusy)
        {
            ReportHint("正在识别中，请等待完成或先取消识别。");
            return;
        }

        if (encodedBytes is null || encodedBytes.Length == 0)
        {
            ReportError("图片数据为空，请重新选择或粘贴图片。");
            return;
        }

        if (encodedBytes.Length > WindowsOcrService.MaxEncodedImageBytes)
        {
            ReportError($"图片数据超过 {WindowsOcrService.MaxEncodedImageBytes / (1024 * 1024)} MB 上限，请先缩小或压缩图片。");
            return;
        }

        try
        {
            var preview = new BitmapImage { DecodePixelWidth = PreviewDecodeWidth };
            using (var stream = new MemoryStream(encodedBytes, writable: false).AsRandomAccessStream())
            {
                await preview.SetSourceAsync(stream);
            }

            _imageBytes = encodedBytes;
            _imageSourceLabel = string.IsNullOrWhiteSpace(sourceLabel) ? "图片" : sourceLabel!.Trim();
            PreviewImage = preview;
            HasImage = true;
            OnPropertyChanged(nameof(SourceText));
            ClearResultsInternal();
            ReportHint("已载入图片。点击“识别文字”开始识别。");
        }
        catch (Exception exception)
        {
            ReportError($"无法加载图片：格式不受支持、文件已损坏或缺少系统解码器（{exception.Message}）");
        }
    }

    // ---------- 识别 / 取消 / 清空 ----------

    /// <summary>
    /// 对当前图片调用 Windows OCR。忙碌时直接返回（重入保护）；取消为协作式：
    /// 在解码前后与 OCR 完成后检查取消标记，已取消的结果会被丢弃。本方法不抛出异常。
    /// </summary>
    public async Task RecognizeAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (!HasImage || _imageBytes is null)
        {
            ReportHint("请先选择或粘贴一张图片。");
            return;
        }

        if (!HasLanguagePacks)
        {
            ReportError("未检测到可用的 Windows OCR 语言包。请先在 Windows 设置中安装“光学字符识别”可选功能，或重新打开本页。");
            return;
        }

        var imageBytes = _imageBytes;
        var languageTag = GetSelectedLanguageTag();
        var generation = ++_recognitionGeneration;
        var cancellation = new CancellationTokenSource();
        _recognitionCancellation = cancellation;

        IsCancelling = false;
        IsBusy = true;
        ProgressText = "正在识别图片中的文字…";
        ClearResultsInternal();
        ReportHint("正在识别图片中的文字，请稍候…");

        try
        {
            var result = await _ocrService.RecognizeAsync(imageBytes, languageTag, cancellation.Token);
            if (generation != _recognitionGeneration)
            {
                return;
            }

            if (result.WasCancelled || cancellation.IsCancellationRequested)
            {
                ResultSummary = "已取消识别。";
                ReportHint("已取消识别。可点击“识别文字”重新开始。");
                return;
            }

            if (!result.Succeeded)
            {
                ResultSummary = "识别失败。";
                ReportError(result.ErrorMessage.Length > 0 ? result.ErrorMessage : "识别失败，请换一张更清晰的图片后重试。");
                return;
            }

            ApplyRecognitionResult(result, reportSuccess: true);
        }
        catch (OperationCanceledException)
        {
            if (generation == _recognitionGeneration)
            {
                ResultSummary = "已取消识别。";
                ReportHint("已取消识别。可点击“识别文字”重新开始。");
            }
        }
        catch (Exception exception)
        {
            if (generation == _recognitionGeneration)
            {
                ResultSummary = "识别失败。";
                ReportError($"识别失败：{exception.Message}");
            }
        }
        finally
        {
            if (ReferenceEquals(_recognitionCancellation, cancellation))
            {
                _recognitionCancellation = null;
                IsCancelling = false;
                IsBusy = false;
                ProgressText = string.Empty;
            }

            cancellation.Dispose();
        }
    }

    /// <summary>请求取消正在进行的识别；WinRT OCR 自身不能中断，结果会在当前步骤结束后丢弃。</summary>
    public void CancelRecognition()
    {
        var cancellation = _recognitionCancellation;
        if (cancellation is null || IsCancelling)
        {
            return;
        }

        IsCancelling = true;
        ReportHint("正在取消识别…（Windows OCR 会先完成当前步骤）");
        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>清除当前图片与识别结果。</summary>
    public void ClearImage()
    {
        if (IsBusy)
        {
            ReportHint("正在识别中，请等待完成或先取消识别。");
            return;
        }

        if (!HasImage && !HasResult)
        {
            ReportHint("当前没有可清除的图片。");
            return;
        }

        _imageBytes = null;
        _imageSourceLabel = string.Empty;
        PreviewImage = null;
        HasImage = false;
        ClearResultsInternal();
        ReportHint("已清除图片与识别结果。");
    }

    /// <summary>只清空识别结果，保留当前图片与语言选择。</summary>
    public void ClearResult()
    {
        if (IsBusy)
        {
            ReportHint("正在识别中，请等待完成或先取消识别。");
            return;
        }

        if (!HasResult)
        {
            ReportHint("当前没有可清空的识别结果。");
            return;
        }

        ClearResultsInternal();
        ReportHint("已清空识别结果，图片仍然保留。");
    }

    /// <summary>取“复制全部”使用的文本；没有结果时为空串。</summary>
    public string GetCopyText() => _resultText;

    public string GetTableMarkdown() => _hasTable ? OcrTableExporter.ToMarkdown(_tableResult) : string.Empty;

    public string GetTableCsv() => _hasTable ? OcrTableExporter.ToCsv(_tableResult) : string.Empty;

    public byte[] GetTableCsvBytes() => _hasTable ? OcrTableExporter.ToCsvBytes(_tableResult) : Array.Empty<byte>();

    public void ReportHint(string message)
    {
        StatusKind = ImageToTextStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = ImageToTextStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = ImageToTextStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = ImageToTextStatusKind.None;
        StatusMessage = string.Empty;
    }

    // ---------- 内部实现 ----------

    private static ILocalSettingsService? TryGetSettings()
    {
        try
        {
            return App.GetService<ILocalSettingsService>();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private string GetSelectedLanguageTag()
    {
        var index = _selectedLanguageIndex;
        return index > 0 && index < Languages.Count ? Languages[index].LanguageTag : string.Empty;
    }

    private async Task<string?> ReadSavedLanguageAsync()
    {
        if (_settings is null)
        {
            return null;
        }

        try
        {
            return await _settings.ReadSettingAsync<string>(LanguageSettingKey);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task SaveLanguageSettingAsync(string languageTag)
    {
        if (_settings is null)
        {
            return;
        }

        try
        {
            await _settings.SaveSettingAsync(LanguageSettingKey, languageTag ?? string.Empty);
        }
        catch (Exception)
        {
            // 记住语言只是便利功能，保存失败不影响识别。
        }
    }

    private static async Task<byte[]> ReadBytesWithLimitAsync(Stream source, int maxBytes)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length));
            if (read <= 0)
            {
                break;
            }

            if (memory.Length + read > maxBytes)
            {
                throw new InvalidDataException(
                    $"图片数据超过 {maxBytes / (1024 * 1024)} MB 上限，请先缩小或压缩图片。");
            }

            memory.Write(buffer, 0, read);
        }

        if (memory.Length == 0)
        {
            throw new InvalidDataException("图片数据为空。");
        }

        return memory.ToArray();
    }

    private void ApplyRecognitionResult(OcrRecognitionResult result, bool reportSuccess)
    {
        _lastResult = result;
        UpdateTableResult(result.Lines);

        var formatted = OcrTextFormatter.Format(
            result.Lines,
            new OcrFormatOptions { MergeWrappedLines = _mergeWrappedLines });

        ResultLines.Clear();
        for (var i = 0; i < formatted.Lines.Count; i++)
        {
            ResultLines.Add(new OcrResultLineItem(i, formatted.Lines[i]));
        }

        ResultText = formatted.Text;
        ResultMetaText = BuildMetaText(result);
        OnPropertyChanged(nameof(ResultViewSelectorVisibility));
        OnPropertyChanged(nameof(TextResultVisibility));
        OnPropertyChanged(nameof(TextResultLinesVisibility));
        OnPropertyChanged(nameof(TableResultVisibility));
        OnPropertyChanged(nameof(TablePreviewVisibility));

        if (formatted.IsEmpty)
        {
            ResultSummary = "未识别到文字。";
            if (reportSuccess)
            {
                ReportHint("没有识别到文字。可尝试更换识别语言、放大或换一张更清晰的图片。");
            }

            return;
        }

        var summary = string.Format(
            CultureInfo.CurrentCulture,
            "共 {0:N0} 行 · {1:N0} 段 · {2:N0} 字符",
            formatted.LineCount,
            formatted.ParagraphCount,
            formatted.CharacterCount);
        if (formatted.WasTruncated)
        {
            summary += " · 已截断";
        }

        if (_hasTable) summary += $" · 检测到 {_tableResult!.RowCount}×{_tableResult.ColumnCount} 表格";
        ResultSummary = summary;
        if (reportSuccess)
        {
            ReportSuccess($"识别完成：{summary}。");
        }
    }

    private void ClearResultsInternal()
    {
        _lastResult = null;
        _tableResult = null;
        _hasTable = false;
        _resultViewIndex = 0;
        TableSummary = string.Empty;
        TablePreviewText = string.Empty;
        ResultLines.Clear();
        ResultText = string.Empty;
        ResultSummary = DefaultResultSummary;
        ResultMetaText = string.Empty;
        OnPropertyChanged(nameof(ResultViewIndex));
        OnPropertyChanged(nameof(HasTable));
        OnPropertyChanged(nameof(TableSummary));
        OnPropertyChanged(nameof(TablePreviewText));
        NotifyResultViewVisibility();
        OnPropertyChanged(nameof(ResultEmptyHint));
    }

    private void UpdateTableResult(IReadOnlyList<OcrLineSource>? lines)
    {
        _tableResult = OcrTableReconstructor.Reconstruct(lines);
        _hasTable = _tableResult.IsSuccess;
        TableSummary = _hasTable
            ? $"{_tableResult.RowCount} 行 × {_tableResult.ColumnCount} 列 · 第一行作为 Markdown 表头"
            : _tableResult.Message;
        TablePreviewText = _hasTable ? OcrTableExporter.ToMarkdown(_tableResult) : string.Empty;
        OnPropertyChanged(nameof(HasTable));
        OnPropertyChanged(nameof(TableSummary));
        OnPropertyChanged(nameof(TablePreviewText));
        OnPropertyChanged(nameof(TablePreviewVisibility));
    }

    private void NotifyResultViewVisibility()
    {
        OnPropertyChanged(nameof(TextResultVisibility));
        OnPropertyChanged(nameof(TextResultLinesVisibility));
        OnPropertyChanged(nameof(TableResultVisibility));
        OnPropertyChanged(nameof(TablePreviewVisibility));
    }

    private static string BuildMetaText(OcrRecognitionResult result)
    {
        var builder = new StringBuilder("Windows 本地 OCR");
        if (!string.IsNullOrWhiteSpace(result.LanguageDisplayName))
        {
            builder.Append(" · ").Append(result.LanguageDisplayName);
        }

        if (!string.IsNullOrWhiteSpace(result.LanguageTag))
        {
            builder.Append("（").Append(result.LanguageTag).Append("）");
        }

        if (result.SourceWidth > 0 && result.SourceHeight > 0)
        {
            builder.Append(" · 原图 ").Append(result.SourceWidth).Append(" × ").Append(result.SourceHeight);
            if (result.WasScaled)
            {
                builder.Append(" → ").Append(result.RecognizedWidth).Append(" × ").Append(result.RecognizedHeight);
            }
        }

        return builder.ToString();
    }

    private void NotifyBusyChanged()
    {
        OnPropertyChanged(nameof(CanRecognize));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanChangeImage));
        OnPropertyChanged(nameof(CanClearResult));
        OnPropertyChanged(nameof(ProgressVisibility));
        OnPropertyChanged(nameof(IsProgressActive));
        OnPropertyChanged(nameof(RecognizeButtonText));
        OnPropertyChanged(nameof(CancelButtonText));
        OnPropertyChanged(nameof(ResultEmptyHint));
    }
}
