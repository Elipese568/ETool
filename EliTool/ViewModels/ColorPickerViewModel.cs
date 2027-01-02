using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Color;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace EliTool.ViewModels;

/// <summary>取色页 InfoBar 状态类型。</summary>
public enum ColorPickerStatusKind
{
    None,
    Hint,
    Success,
    Error
}

/// <summary>
/// 取色与色值转换页面的交互状态。
/// 当前颜色模型（<see cref="RgbaColor"/>）由手工输入和图片点击取色共享；
/// 解析、八格式文本、BGRA 采样与坐标映射全部委托给 EliTool.Core.Color，本类只做状态映射。
/// 非法的手工输入会通过 InfoBar 报告，但不会替换上一次有效的当前颜色；超长文本由解析器的长度上限拒绝。
/// </summary>
public partial class ColorPickerViewModel : ObservableRecipient
{
    /// <summary>单张图片编码数据的大小上限（32 MB）。</summary>
    public const int MaxImageEncodedBytes = 32 * 1024 * 1024;

    /// <summary>解码后的总像素上限（16 MP = 16,777,216 像素）。</summary>
    public const long MaxImagePixelCount = 16L * 1024 * 1024;

    /// <summary>解码后的单边宽度/高度上限（8192 像素）。</summary>
    public const int MaxImageEdge = 8192;

    private const string EmptyInputHint =
        "请输入颜色值，例如 #FF8000、rgb(255 128 0) 或 hsl(32 100% 50%)；也可以在下方从图片取色。";

    private const string InitialHint =
        "输入 HEX、RGB 或 HSL 颜色文本，或选择/粘贴图片后点击预览取色；两种方式共享同一个当前颜色。";

    private const string NoImageInfo =
        "尚未选择图片。支持 PNG、JPEG、BMP、GIF、TIFF（仅首帧）；上限 32 MB、16 MP、单边 8192 像素。";

    private string _manualInputText = string.Empty;
    private RgbaColor _currentColor = RgbaColor.White;
    private IReadOnlyList<ColorFormatEntry> _formatEntries = Array.Empty<ColorFormatEntry>();

    private byte[]? _imagePixels;
    private int _imageWidth;
    private int _imageHeight;
    private string _sourceLabel = string.Empty;
    private bool _hasSamplePoint;
    private int _lastSamplePixelX = -1;
    private int _lastSamplePixelY = -1;

    private string _statusMessage = string.Empty;
    private ColorPickerStatusKind _statusKind = ColorPickerStatusKind.None;

    public ColorPickerViewModel()
    {
        PreviewBrush = CreateBrush(_currentColor);
        _formatEntries = ColorFormatService.FormatAll(_currentColor);
        _statusKind = ColorPickerStatusKind.Hint;
        _statusMessage = InitialHint;
    }

    public string PageTitle => "取色与色值转换";

    public string PageSubtitle => "手工输入颜色或点击图片取色 · 即时生成 HEX、RGB、HSL、HSV、CMYK 等八种格式 · 全程在本地完成";

    /// <summary>手工输入文本。每次按键变更立即解析；合法则替换当前颜色，非法则只报告错误并保留当前颜色。</summary>
    public string ManualInputText
    {
        get => _manualInputText;
        set
        {
            string normalized = value ?? string.Empty;
            if (SetProperty(ref _manualInputText, normalized))
            {
                ApplyManualInput();
            }
        }
    }

    /// <summary>当前颜色（统一模型）。默认不透明纯白 #FFFFFF。</summary>
    public RgbaColor CurrentColor => _currentColor;

    /// <summary>用于页面色块预览的画刷；只附着到色块，不铺满工具页背景。</summary>
    public SolidColorBrush PreviewBrush { get; private set; }

    /// <summary>当前颜色的 HEX 文本：不透明为 #RRGGBB，含透明度为 #RRGGBBAA。</summary>
    public string CurrentHexText => ColorFormatService.FormatHex(_currentColor);

    /// <summary>alpha 的 0–255 读数与整数百分比。</summary>
    public string CurrentAlphaText => string.Create(
        CultureInfo.InvariantCulture,
        $"Alpha {_currentColor.A} / 255 · {_currentColor.A * 100 / 255}%");

    /// <summary>当前颜色的八种格式条目（固定顺序：HEX、RGB、RGBA、HEX_0x、HSL、HSV、CMYK、DEC）。</summary>
    public IReadOnlyList<ColorFormatEntry> FormatEntries => _formatEntries;

    /// <summary>是否已载入一张可点击取色的图片。</summary>
    public bool HasImage => _imagePixels is { Length: > 0 } && _imageWidth > 0 && _imageHeight > 0;

    public Visibility ImageVisibility => HasImage ? Visibility.Visible : Visibility.Collapsed;

    public Visibility EmptyImageVisibility => HasImage ? Visibility.Collapsed : Visibility.Visible;

    public int ImagePixelWidth => _imageWidth;

    public int ImagePixelHeight => _imageHeight;

    /// <summary>最近一次点击图片得到的源像素坐标；没有时返回 -1。用于页面放置取色标记。</summary>
    public int LastSamplePixelX => _lastSamplePixelX;

    public int LastSamplePixelY => _lastSamplePixelY;

    /// <summary>当前颜色是否来自最近一次图片取色（用于显示取色标记与采样说明）。</summary>
    public bool HasSamplePoint => _hasSamplePoint;

    /// <summary>图片状态说明，绑定到预览区标题。</summary>
    public string ImageInfoText => !HasImage
        ? NoImageInfo
        : string.Create(
            CultureInfo.InvariantCulture,
            $"{_imageWidth} × {_imageHeight} 像素 · 来源：{_sourceLabel} · 已按 EXIF 方向归一化");

    /// <summary>取色提示或最近采样坐标。</summary>
    public string SamplePointText
    {
        get
        {
            if (_hasSamplePoint)
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"最近采样：源像素 ({_lastSamplePixelX}, {_lastSamplePixelY})；已同步到手工输入框与八种格式。");
            }

            return HasImage
                ? "在预览图片上单击即可取色；显示坐标会自动映射回原图像素。"
                : "选择或粘贴图片后，在预览中单击即可取色。";
        }
    }

    /// <summary>状态条文案；为空表示不显示状态条。</summary>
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

    public ColorPickerStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    /// <summary>按稳定键（hex、rgb、rgba、hex0x、hsl、hsv、cmyk、dec）取当前格式文本；未知键返回空串。</summary>
    public string GetFormatText(string key)
    {
        foreach (ColorFormatEntry entry in _formatEntries)
        {
            if (string.Equals(entry.Key, key, StringComparison.Ordinal))
            {
                return entry.Value;
            }
        }

        return string.Empty;
    }

    /// <summary>按稳定键取格式显示名（例如 HEX_0x）；未知键返回空串。</summary>
    public string GetFormatLabel(string key)
    {
        foreach (ColorFormatEntry entry in _formatEntries)
        {
            if (string.Equals(entry.Key, key, StringComparison.Ordinal))
            {
                return entry.Label;
            }
        }

        return string.Empty;
    }

    /// <summary>清空手工输入文本；当前颜色与已经加载的图片保持不变。空输入只给出温和提示。</summary>
    public void ClearManualInput()
    {
        if (_manualInputText.Length == 0)
        {
            ApplyManualInput();
            return;
        }

        ManualInputText = string.Empty;
    }

    /// <summary>
    /// 由页面在解码成功后设置源图片：<paramref name="bgraPixels"/> 必须是已经按 EXIF 方向归一化的直通道 BGRA8 数据，
    /// 长度必须恰好为 <paramref name="pixelWidth"/> × <paramref name="pixelHeight"/> × 4。
    /// 这里只接管缓冲区引用供取色使用，不改变当前颜色；无效参数或超出大小上限时抛异常。
    /// </summary>
    public void SetImage(byte[] bgraPixels, int pixelWidth, int pixelHeight, string sourceLabel)
    {
        ArgumentNullException.ThrowIfNull(bgraPixels);
        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pixelWidth), "图片尺寸必须大于 0。");
        }

        if (pixelWidth > MaxImageEdge || pixelHeight > MaxImageEdge || (long)pixelWidth * pixelHeight > MaxImagePixelCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pixelWidth), "图片尺寸超过本页的内存上限。");
        }

        if ((long)pixelWidth * pixelHeight * 4L != bgraPixels.Length)
        {
            throw new ArgumentException("BGRA 像素缓冲区长度与图片尺寸不一致。", nameof(bgraPixels));
        }

        _imagePixels = bgraPixels;
        _imageWidth = pixelWidth;
        _imageHeight = pixelHeight;
        _sourceLabel = string.IsNullOrWhiteSpace(sourceLabel) ? "图片" : sourceLabel.Trim();
        ClearSamplePoint();
        RaiseImageChanged();
    }

    /// <summary>清除当前图片与取色标记；共享的当前颜色保持不变。</summary>
    public void ClearImage()
    {
        if (!HasImage)
        {
            return;
        }

        _imagePixels = null;
        _imageWidth = 0;
        _imageHeight = 0;
        _sourceLabel = string.Empty;
        ClearSamplePoint();
        RaiseImageChanged();
    }

    /// <summary>
    /// 处理预览图片上的一次点击：<paramref name="pointerX"/>/<paramref name="pointerY"/> 相对预览控件，
    /// <paramref name="displayWidth"/>/<paramref name="displayHeight"/> 为预览显示宽高（DIP）。
    /// 映射成功时采样源像素、更新共享当前颜色并同步手工输入框，返回 true 且带出源像素坐标；
    /// 没有图片或点击在留边/图片外时报告提示并返回 false。
    /// </summary>
    public bool PickImageColor(
        double pointerX,
        double pointerY,
        double displayWidth,
        double displayHeight,
        out int pixelX,
        out int pixelY)
    {
        pixelX = 0;
        pixelY = 0;
        if (!HasImage || _imagePixels is null)
        {
            ReportHint("请先选择或粘贴一张图片，再在预览中点击取色。");
            return false;
        }

        if (!ColorImageSampler.TryMapDisplayPointToPixel(
                pointerX, pointerY, displayWidth, displayHeight, _imageWidth, _imageHeight, out pixelX, out pixelY))
        {
            ReportHint("点击位置不在图片范围内，请点击预览中的图片像素。");
            return false;
        }

        RgbaColor sampled = ColorImageSampler.SamplePixel(
            _imagePixels, _imageWidth, _imageHeight, pixelX, pixelY, premultipliedAlpha: false);

        _hasSamplePoint = true;
        _lastSamplePixelX = pixelX;
        _lastSamplePixelY = pixelY;
        OnPropertyChanged(nameof(HasSamplePoint));
        OnPropertyChanged(nameof(SamplePointText));

        ApplyColor(sampled, syncManualInput: true, fromImage: true);
        DismissStatus();
        return true;
    }

    public void ReportHint(string message)
    {
        StatusKind = ColorPickerStatusKind.Hint;
        StatusMessage = message;
        OnPropertyChanged(nameof(StatusMessage));
    }

    public void ReportSuccess(string message)
    {
        StatusKind = ColorPickerStatusKind.Success;
        StatusMessage = message;
        OnPropertyChanged(nameof(StatusMessage));
    }

    public void ReportError(string message)
    {
        StatusKind = ColorPickerStatusKind.Error;
        StatusMessage = message;
        OnPropertyChanged(nameof(StatusMessage));
    }

    public void DismissStatus()
    {
        StatusKind = ColorPickerStatusKind.None;
        StatusMessage = string.Empty;
    }

    private void ApplyManualInput()
    {
        ColorParseResult parsed = CssColorParser.Parse(_manualInputText);
        if (!parsed.Success)
        {
            if (string.IsNullOrWhiteSpace(_manualInputText))
            {
                ReportHint(EmptyInputHint);
            }
            else
            {
                ReportError(parsed.ErrorMessage);
            }

            return;
        }

        ApplyColor(parsed.Color, syncManualInput: false, fromImage: false);
        DismissStatus();
    }

    private void ApplyColor(RgbaColor color, bool syncManualInput, bool fromImage)
    {
        _currentColor = color;
        PreviewBrush = CreateBrush(color);
        _formatEntries = ColorFormatService.FormatAll(color);

        OnPropertyChanged(nameof(CurrentColor));
        OnPropertyChanged(nameof(PreviewBrush));
        OnPropertyChanged(nameof(CurrentHexText));
        OnPropertyChanged(nameof(CurrentAlphaText));
        OnPropertyChanged(nameof(FormatEntries));

        if (syncManualInput)
        {
            string hex = ColorFormatService.FormatHex(color);
            if (!string.Equals(_manualInputText, hex, StringComparison.Ordinal))
            {
                _manualInputText = hex;
                OnPropertyChanged(nameof(ManualInputText));
            }
        }

        if (!fromImage)
        {
            ClearSamplePoint();
        }
    }

    private void ClearSamplePoint()
    {
        bool changed = _hasSamplePoint || _lastSamplePixelX != -1 || _lastSamplePixelY != -1;
        _hasSamplePoint = false;
        _lastSamplePixelX = -1;
        _lastSamplePixelY = -1;
        if (changed)
        {
            OnPropertyChanged(nameof(HasSamplePoint));
            OnPropertyChanged(nameof(SamplePointText));
        }
    }

    private void RaiseImageChanged()
    {
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(ImageVisibility));
        OnPropertyChanged(nameof(EmptyImageVisibility));
        OnPropertyChanged(nameof(ImagePixelWidth));
        OnPropertyChanged(nameof(ImagePixelHeight));
        OnPropertyChanged(nameof(ImageInfoText));
        OnPropertyChanged(nameof(SamplePointText));
    }

    private static SolidColorBrush CreateBrush(RgbaColor color) =>
        new(Windows.UI.Color.FromArgb(color.A, color.R, color.G, color.B));
}
