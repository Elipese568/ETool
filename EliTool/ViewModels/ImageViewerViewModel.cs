using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
/// 「图片查看器」页的状态与交互。选图、同级目录自然排序切换（环绕）、缩放/平移相关状态、
/// 降采样与错误提示都在这里；纯策略来自 EliTool.Core.Imaging.ImageViewerLogic，
/// 目录枚举与 WIC 解码来自 EliTool.Services.ImageViewerService。
/// 只读查看，不保存、不覆盖原图；异常一律在方法内捕获并转换为中文 InfoBar 提示，不向 UI 线程抛出。
/// </summary>
public sealed partial class ImageViewerViewModel : ObservableRecipient
{
    private const double ViewportPadding = 24.0;
    private const string NoFileHint = "点击「打开图片…」选择一张本机图片，载入后可在同一文件夹内连续浏览。";
    private const string FailedHint = "该文件未能解码显示。请查看上方的错误提示，或使用「上一张 / 下一张」继续浏览其它图片。";

    private readonly ImageViewerService _service = new ImageViewerService();
    private readonly List<string> _paths = new List<string>();

    private SoftwareBitmap? _softwareBitmap;
    private ImageSource? _imageSource;
    private string? _currentPath;
    private int _currentIndex = -1;
    private string? _scanWarning;

    private double _zoom = 1.0;
    private int _decodedWidth;
    private int _decodedHeight;
    private uint _sourceWidth;
    private uint _sourceHeight;
    private long _fileSize;
    private bool _hasFileSize;
    private bool _isDownsampled;
    private uint _frameCount;
    private bool _hasImage;
    private bool _isBusy;
    private double _viewportWidth;
    private double _viewportHeight;

    private bool _isStatusOpen;
    private InfoBarSeverity _statusSeverity = InfoBarSeverity.Informational;
    private string _statusTitle = string.Empty;
    private string _statusMessage = string.Empty;

    public ImageViewerViewModel()
    {
    }

    // ---------- 静态标题 ----------

    public string PageTitle => "图片查看器";

    public string PageSubtitle => "打开本机图片，在窗口内缩放、平移，并按自然排序浏览同一文件夹中的受支持图片。只读查看，不会修改或覆盖原文件。";

    // ---------- 图片与缩放 ----------

    /// <summary>当前显示的位图源（SoftwareBitmapSource）；加载失败或尚未打开时为 null。</summary>
    public ImageSource? ImageSource
    {
        get => _imageSource;
        private set => SetProperty(ref _imageSource, value);
    }

    /// <summary>当前缩放系数（0.25–8.0）。缩放时同步刷新显示尺寸与百分比文本。</summary>
    public double Zoom
    {
        get => _zoom;
        private set
        {
            if (SetProperty(ref _zoom, value))
            {
                OnPropertyChanged(nameof(RenderWidth));
                OnPropertyChanged(nameof(RenderHeight));
                OnPropertyChanged(nameof(ZoomPercentText));
            }
        }
    }

    /// <summary>图片显示宽度（DIP）= 解码后像素宽 × 缩放。无图片时为 0。</summary>
    public double RenderWidth => _hasImage ? Math.Max(1.0, _decodedWidth * _zoom) : 0.0;

    /// <summary>图片显示高度（DIP）= 解码后像素高 × 缩放。无图片时为 0。</summary>
    public double RenderHeight => _hasImage ? Math.Max(1.0, _decodedHeight * _zoom) : 0.0;

    /// <summary>缩放百分比文本，如「100%」。</summary>
    public string ZoomPercentText => ImageViewerLogic.FormatZoomPercent(_zoom);

    /// <summary>是否已成功显示一张图片。</summary>
    public bool HasImage
    {
        get => _hasImage;
        private set
        {
            if (SetProperty(ref _hasImage, value))
            {
                OnPropertyChanged(nameof(RenderWidth));
                OnPropertyChanged(nameof(RenderHeight));
                OnPropertyChanged(nameof(EmptyVisibility));
                OnPropertyChanged(nameof(DownsampleVisibility));
                OnPropertyChanged(nameof(CanZoom));
            }
        }
    }

    /// <summary>是否正在枚举/解码；此时打开与切换按钮禁用，并显示进度指示。</summary>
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
            OnPropertyChanged(nameof(EmptyVisibility));
            OnPropertyChanged(nameof(CanOpen));
            OnPropertyChanged(nameof(CanNavigate));
            OnPropertyChanged(nameof(CanZoom));
        }
    }

    /// <summary>空状态是否可见（未解开图片且不在加载中）。</summary>
    public Visibility EmptyVisibility => !_hasImage && !_isBusy ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>加载进度层的可见性。</summary>
    public Visibility BusyVisibility => _isBusy ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>降采样说明是否可见。</summary>
    public Visibility DownsampleVisibility => _hasImage && _isDownsampled ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>空状态/失败状态的标题：未选过图片与解码失败时区分，避免失败后仍显示「尚未打开图片」。</summary>
    public string EmptyStateTitle => string.IsNullOrEmpty(_currentPath) ? "尚未打开图片" : "无法显示这张图片";

    /// <summary>空状态/失败状态的说明文本。</summary>
    public string EmptyStateText => string.IsNullOrEmpty(_currentPath) ? NoFileHint : FailedHint;

    public string DownsampleText => _isDownsampled
        ? $"为保护内存，原图已按上限降采样为 {_decodedWidth} × {_decodedHeight} 像素显示；「100%」对应降采样后的 1:1。"
        : string.Empty;

    public bool CanOpen => !_isBusy;

    public bool HasMultipleImages => _paths.Count > 1;

    /// <summary>上一张/下一张是否可用：至少两张且不在加载中。当前张解码失败时仍可切换。</summary>
    public bool CanNavigate => !_isBusy && _paths.Count > 1;

    /// <summary>适配窗口/100%/放大/缩小是否可用：已有成功显示的图片且不在加载中。</summary>
    public bool CanZoom => !_isBusy && _hasImage;

    // ---------- 信息栏（当前文件） ----------

    /// <summary>序号文本，如「第 3 / 12 张」；无列表时为「—」。</summary>
    public string IndexText => _currentIndex >= 0 && _paths.Count > 0
        ? $"第 {_currentIndex + 1} / {_paths.Count} 张"
        : "—";

    /// <summary>当前文件名（不含目录）；未打开时为占位文案。</summary>
    public string FileName => string.IsNullOrEmpty(_currentPath) ? "尚未打开图片" : Path.GetFileName(_currentPath);

    /// <summary>分辨率文本：成功时显示按 EXIF 方向校正后的源图尺寸；失败为「不可用」；未打开为「—」。</summary>
    public string ResolutionText => _hasImage
        ? $"{_sourceWidth} × {_sourceHeight} 像素"
        : string.IsNullOrEmpty(_currentPath) ? "—" : "不可用";

    /// <summary>文件大小文本（B/KB/MB/GB）；尚未打开或读不到时为「—」。</summary>
    public string FileSizeText => _hasFileSize ? ImageViewerLogic.FormatFileSize(_fileSize) : "—";

    /// <summary>信息栏的合并行：分辨率 + 文件大小。</summary>
    public string MetaLineText => $"分辨率 {ResolutionText}　·　文件大小 {FileSizeText}";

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

    /// <summary>用系统文件选择器打开一张图片，并重新扫描其所在文件夹。</summary>
    [RelayCommand]
    private async Task OpenAsync()
    {
        if (_isBusy)
        {
            return;
        }

        try
        {
            FileOpenPicker picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                ViewMode = PickerViewMode.Thumbnail,
            };
            foreach (string extension in ImageViewerLogic.SupportedExtensions)
            {
                picker.FileTypeFilter.Add(extension);
            }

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
                ShowStatus(InfoBarSeverity.Error, "无法打开图片", "无法获取所选文件的本地路径。请从本机文件夹中选择图片。");
                return;
            }

            await LoadAsync(path, rescan: true);
        }
        catch (Exception exception)
        {
            ShowStatus(InfoBarSeverity.Error, "无法打开图片", $"打开图片时出错：{exception.Message}");
        }
    }

    /// <summary>切换到文件夹列表中的下一张（到末尾后环绕到第一张）。</summary>
    [RelayCommand]
    private async Task GoNextAsync()
    {
        if (!CanNavigate || _currentIndex < 0 || _currentIndex >= _paths.Count)
        {
            return;
        }

        int next = ImageViewerLogic.NextIndex(_currentIndex, _paths.Count);
        if (next < 0 || next == _currentIndex)
        {
            return;
        }

        try
        {
            await LoadAsync(_paths[next], rescan: false);
        }
        catch (Exception exception)
        {
            ShowStatus(InfoBarSeverity.Error, "无法显示图片", DescribeFailure(exception));
        }
    }

    /// <summary>切换到文件夹列表中的上一张（到第一张后环绕到末张）。</summary>
    [RelayCommand]
    private async Task GoPreviousAsync()
    {
        if (!CanNavigate || _currentIndex < 0 || _currentIndex >= _paths.Count)
        {
            return;
        }

        int previous = ImageViewerLogic.PreviousIndex(_currentIndex, _paths.Count);
        if (previous < 0 || previous == _currentIndex)
        {
            return;
        }

        try
        {
            await LoadAsync(_paths[previous], rescan: false);
        }
        catch (Exception exception)
        {
            ShowStatus(InfoBarSeverity.Error, "无法显示图片", DescribeFailure(exception));
        }
    }

    /// <summary>放大一档（×1.25），不超过 800%。</summary>
    [RelayCommand]
    private void ZoomIn()
    {
        if (!CanZoom)
        {
            return;
        }

        ApplyZoom(ImageViewerLogic.ZoomIn(_zoom));
    }

    /// <summary>缩小一档（÷1.25），不低于 25%。</summary>
    [RelayCommand]
    private void ZoomOut()
    {
        if (!CanZoom)
        {
            return;
        }

        ApplyZoom(ImageViewerLogic.ZoomOut(_zoom));
    }

    // ---------- 页面调用的公开方法 ----------

    /// <summary>以编程方式打开指定路径的图片（等价于选择器选中它）。已加载中或路径为空时忽略。</summary>
    public async Task OpenPathAsync(string path)
    {
        if (_isBusy || string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            await LoadAsync(path, rescan: true);
        }
        catch (Exception exception)
        {
            ShowStatus(InfoBarSeverity.Error, "无法显示图片", DescribeFailure(exception));
        }
    }

    /// <summary>页面把查看区域（ScrollViewer）的可用宽高告知 VM，供「适配窗口」与初始适配缩放使用。</summary>
    public void SetViewport(double width, double height)
    {
        if (double.IsNaN(width) || double.IsNaN(height) || double.IsInfinity(width) || double.IsInfinity(height))
        {
            return;
        }

        _viewportWidth = Math.Max(0.0, width);
        _viewportHeight = Math.Max(0.0, height);
    }

    /// <summary>适配窗口：整张图片可见（允许放大到上限），并限制在 25%–800%。</summary>
    public void FitToWindow()
    {
        if (!CanZoom)
        {
            return;
        }

        ApplyZoom(ComputeFitZoomForViewport(_decodedWidth, _decodedHeight));
    }

    /// <summary>按 1:1 显示（100%：解码后的一个像素对应一个 DIP）。</summary>
    public void SetActualSize()
    {
        if (!CanZoom)
        {
            return;
        }

        ApplyZoom(1.0);
    }

    /// <summary>把滚轮增量换算为缩放（每 120 增量一档 ×1.25，限制在 25%–800%）。页面负责保持指针下的锚点。</summary>
    public void ZoomByWheel(int wheelDelta)
    {
        if (!CanZoom || wheelDelta == 0)
        {
            return;
        }

        double notches = Math.Clamp(wheelDelta / 120.0, -4.0, 4.0);
        double requested = _zoom * Math.Pow(ImageViewerLogic.ZoomStepFactor, notches);
        ApplyZoom(requested);
    }

    // ---------- 内部实现 ----------

    private void ApplyZoom(double requested)
    {
        Zoom = ImageViewerLogic.ClampZoom(requested);
    }

    private double ComputeFitZoomForViewport(int width, int height)
    {
        double fit = ImageViewerLogic.ComputeFitZoom(
            width, height, _viewportWidth - ViewportPadding, _viewportHeight - ViewportPadding);
        return ImageViewerLogic.ClampZoom(fit);
    }

    private async Task LoadAsync(string path, bool rescan)
    {
        if (_isBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception exception)
        {
            ShowStatus(InfoBarSeverity.Error, "无法显示图片", $"文件路径无效：{exception.Message}");
            return;
        }

        IsBusy = true;
        try
        {
            if (rescan)
            {
                IReadOnlyList<string> images;
                string? warning = null;
                try
                {
                    images = _service.GetSiblingImages(fullPath, out warning);
                }
                catch (Exception exception)
                {
                    images = new[] { fullPath };
                    warning = $"无法读取所在文件夹的其它图片（{exception.Message}）。当前仅能浏览所选图片。";
                }

                _paths.Clear();
                _paths.AddRange(images);
                _scanWarning = warning;
            }

            _currentPath = fullPath;
            int foundIndex = FindIndex(fullPath);
            if (foundIndex >= 0)
            {
                _currentIndex = foundIndex;
            }
            else if (rescan)
            {
                _paths.Add(fullPath);
                _currentIndex = _paths.Count - 1;
            }

            ClearImageState();
            IsStatusOpen = false;
            ReadFileSize(fullPath);
            RaiseInfoChanged();

            try
            {
                ImageViewerDecodedImage decoded = await _service.DecodeAsync(fullPath);
                SoftwareBitmapSource source = new SoftwareBitmapSource();
                try
                {
                    await source.SetBitmapAsync(decoded.Bitmap);
                }
                catch
                {
                    decoded.Dispose();
                    throw;
                }

                _softwareBitmap = decoded.Bitmap;
                _decodedWidth = decoded.Bitmap.PixelWidth;
                _decodedHeight = decoded.Bitmap.PixelHeight;
                _sourceWidth = decoded.SourceWidth > 0 ? decoded.SourceWidth : (uint)decoded.Bitmap.PixelWidth;
                _sourceHeight = decoded.SourceHeight > 0 ? decoded.SourceHeight : (uint)decoded.Bitmap.PixelHeight;
                _isDownsampled = decoded.IsDownsampled;
                _frameCount = decoded.FrameCount;
                _fileSize = decoded.FileLength;
                _hasFileSize = true;

                ImageSource = source;
                HasImage = true;
                Zoom = ComputeFitZoomForViewport(_decodedWidth, _decodedHeight);
                RaiseInfoChanged();
                ReportDecodeSuccess(decoded, _scanWarning);
            }
            catch (Exception exception)
            {
                ClearImageState();
                RaiseInfoChanged();
                ShowStatus(InfoBarSeverity.Error, "无法显示图片", DescribeFailure(exception));
            }
        }
        catch (Exception exception)
        {
            ClearImageState();
            RaiseInfoChanged();
            ShowStatus(InfoBarSeverity.Error, "无法显示图片", DescribeFailure(exception));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private int FindIndex(string path)
    {
        for (int index = 0; index < _paths.Count; index++)
        {
            if (string.Equals(_paths[index], path, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    private void ClearImageState()
    {
        ImageSource = null;
        _softwareBitmap?.Dispose();
        _softwareBitmap = null;
        _decodedWidth = 0;
        _decodedHeight = 0;
        _sourceWidth = 0;
        _sourceHeight = 0;
        _isDownsampled = false;
        _frameCount = 0;
        HasImage = false;
        Zoom = 1.0;
    }

    private void ReadFileSize(string path)
    {
        _hasFileSize = false;
        _fileSize = 0;
        try
        {
            FileInfo info = new FileInfo(path);
            if (info.Exists)
            {
                _fileSize = info.Length;
                _hasFileSize = true;
            }
        }
        catch (Exception)
        {
            // 大小读不到不影响解码；信息栏保持「—」。
        }
    }

    private void RaiseInfoChanged()
    {
        OnPropertyChanged(nameof(IndexText));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(ResolutionText));
        OnPropertyChanged(nameof(FileSizeText));
        OnPropertyChanged(nameof(MetaLineText));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateText));
        OnPropertyChanged(nameof(HasMultipleImages));
        OnPropertyChanged(nameof(CanNavigate));
        OnPropertyChanged(nameof(DownsampleText));
        OnPropertyChanged(nameof(DownsampleVisibility));
    }

    private void ReportDecodeSuccess(ImageViewerDecodedImage decoded, string? warning)
    {
        List<string> notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(warning))
        {
            notes.Add(warning);
        }

        if (decoded.IsDownsampled)
        {
            notes.Add($"原图 {_sourceWidth} × {_sourceHeight} 像素，为保护内存已降采样为 {_decodedWidth} × {_decodedHeight} 像素显示；「100%」对应降采样后的像素。");
        }

        if (decoded.FrameCount > 1)
        {
            notes.Add($"该文件共有 {decoded.FrameCount} 帧，本查看器仅显示首帧。");
        }

        if (notes.Count == 0)
        {
            IsStatusOpen = false;
            return;
        }

        bool hasWarning = !string.IsNullOrWhiteSpace(warning);
        string title = hasWarning ? "提示" : decoded.IsDownsampled ? "已降采样显示" : "仅显示首帧";
        InfoBarSeverity severity = hasWarning ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        ShowStatus(severity, title, string.Join(" ", notes));
    }

    private static string DescribeFailure(Exception exception)
    {
        switch (exception)
        {
            case InvalidDataException invalid:
                return string.IsNullOrWhiteSpace(invalid.Message) ? "无法解码此图片。" : invalid.Message;
            case FileNotFoundException:
            case DirectoryNotFoundException:
                return "找不到图片文件，可能已被移动或删除。";
            case UnauthorizedAccessException:
                return "没有读取该图片文件的权限。";
            case IOException io:
                return $"读取图片文件时出错：{io.Message}";
            default:
                return $"无法解码此图片：{exception.Message}";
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
