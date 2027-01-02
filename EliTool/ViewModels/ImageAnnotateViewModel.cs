using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Imaging;
using EliTool.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace EliTool.ViewModels;

/// <summary>图片标注页 InfoBar 的状态类型。</summary>
public enum ImageAnnotateStatusKind
{
    None,
    Hint,
    Success,
    Error
}

/// <summary>工具条中的一项：工具类型、中文名与操作提示。</summary>
public sealed class AnnotationToolOption
{
    public AnnotationToolOption(AnnotationKind kind, string name, string hint)
    {
        Kind = kind;
        Name = name;
        Hint = hint;
    }

    public AnnotationKind Kind { get; }

    public string Name { get; }

    public string Hint { get; }
}

/// <summary>
/// 图片标注页面的交互状态：当前图片（解码后的像素）、标注文档、工具/颜色/线宽/文字、
/// 待确认裁剪、忙碌标记与 InfoBar 文案。所有几何、撤销重做与像素算法都在 EliTool.Core.Imaging；
/// 本类不直接触碰 CanvasControl 或文件选择器（由页面负责）。
/// </summary>
public partial class ImageAnnotateViewModel : ObservableRecipient
{
    private const string InitialHint = "请选择或粘贴一张图片，然后选择工具在画布上标注。导出只写入新的 PNG，不会覆盖原图。";

    private const double DefaultLineWidth = 4d;

    private readonly AnnotationDocument _document = new();
    private readonly List<AnnotationToolOption> _tools;

    private AnnotationDecodedImage? _image;
    private string _sourceLabel = string.Empty;
    private string? _sourcePath;
    private string _exportStem = "clipboard";
    private bool _isBusy;
    private int _selectedToolIndex;
    private int _selectedColorIndex;
    private double _lineWidth = DefaultLineWidth;
    private string _textInput = string.Empty;
    private SolidColorBrush _selectedBrush;
    private AnnotationCropRect? _pendingCrop;
    private string _statusMessage = InitialHint;
    private ImageAnnotateStatusKind _statusKind = ImageAnnotateStatusKind.Hint;
    private string _viewportText = "画布显示缩放：—";

    public ImageAnnotateViewModel()
    {
        _tools = new List<AnnotationToolOption>
        {
            new(AnnotationKind.Rectangle, "矩形", "按住拖动绘制矩形（仅描边）。"),
            new(AnnotationKind.Ellipse, "椭圆", "按住拖动绘制椭圆（仅描边）。"),
            new(AnnotationKind.Line, "直线", "按住拖动绘制直线。"),
            new(AnnotationKind.Arrow, "箭头", "按住拖动绘制带箭头头部的直线。"),
            new(AnnotationKind.Pen, "画笔", "按住拖动自由绘制连续线条。"),
            new(AnnotationKind.Text, "文字", "先在右侧输入单行文字，再在画布上点击放置。"),
            new(AnnotationKind.Number, "序号", "在画布上点击放置自动递增的序号（从 1 开始）。"),
            new(AnnotationKind.Highlight, "高亮", "按住拖动绘制半透明高亮线（可见宽度为线宽的 4 倍）。"),
            new(AnnotationKind.Mosaic, "马赛克", "按住拖动框选区域，松开后对原图像素做块平均马赛克（块边长 = 线宽 × 2）。"),
            new(AnnotationKind.Blur, "模糊", "按住拖动框选区域，松开后对原图像素做盒式模糊（半径 = 线宽 ÷ 2）。"),
            new(AnnotationKind.Eraser, "橡皮擦", "按住拖动擦除碰到的整条标注（不改动原图像素）；一次拖动只占一步撤销。"),
            new(AnnotationKind.Crop, "裁剪", "按住拖动选择裁剪区域，松开后点击“应用裁剪”确认；导出只包含裁剪后的画面。")
        };
        _selectedBrush = CreateBrush(SelectedColor);
        _document.Changed += Document_Changed;
    }

    /// <summary>文档（标注、尺寸、裁剪区域、撤销栈）发生变化后触发；页面据此清理贴片缓存并重绘画布。</summary>
    public event EventHandler? DocumentChanged;

    /// <summary>当前标注文档（只通过本 VM 的方法修改）。</summary>
    public AnnotationDocument Document => _document;

    public string PageTitle => "图片标注";

    public string PageSubtitle => "本地图片或剪贴板图片 → 12 种标注工具 → 另存新 PNG · 撤销/重做最多 50 步 · 全程本地处理，不联网";

    /// <summary>当前图片的解码像素；未导入时为 null。</summary>
    public AnnotationDecodedImage? Image => _image;

    public bool HasImage => _image is not null && _document.HasImage;

    public bool HasAnnotations => _document.Count > 0;

    /// <summary>导入、导出或复制进行中（期间禁用相关按钮与画布编辑）。</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RaiseActionProperties();
            }
        }
    }

    public bool CanPickImage => !_isBusy;

    public bool CanUndo => _document.CanUndo && !_isBusy;

    public bool CanRedo => _document.CanRedo && !_isBusy;

    public bool CanClear => _document.Count > 0 && !_isBusy;

    public bool CanExport => HasImage && !_isBusy && !_pendingCrop.HasValue;

    public bool CanCopy => HasImage && !_isBusy && !_pendingCrop.HasValue;

    /// <summary>画布当前是否接受指针编辑：有图片、不忙、且没有等待确认的裁剪框。</summary>
    public bool CanDraw => HasImage && !_isBusy && !_pendingCrop.HasValue;

    public bool CanApplyCrop => _pendingCrop.HasValue && !_isBusy;

    public bool HasPendingCrop => _pendingCrop.HasValue;

    /// <summary>已拖出、等待确认的裁剪框（当前文档像素坐标）；没有时为 null。</summary>
    public AnnotationCropRect? PendingCrop => _pendingCrop;

    public string PendingCropText
    {
        get
        {
            if (_pendingCrop is not { } crop)
            {
                return "未选择裁剪区域";
            }

            return $"待确认裁剪：{crop.Width} × {crop.Height} 像素（从 {crop.X}, {crop.Y} 开始）";
        }
    }

    // ---------- 工具 / 颜色 / 线宽 / 文字 ----------

    /// <summary>12 种核心工具，顺序固定。</summary>
    public IReadOnlyList<AnnotationToolOption> Tools => _tools;

    /// <summary>7 色调色板（红、琥珀、青绿、蓝、紫、白、黑）。</summary>
    public IReadOnlyList<AnnotationColorOption> Colors => AnnotationPalette.Colors;

    public AnnotationKind SelectedTool => _tools[_selectedToolIndex].Kind;

    public string SelectedToolName => _tools[_selectedToolIndex].Name;

    public string ToolHint => _tools[_selectedToolIndex].Hint;

    public bool IsTextTool => SelectedTool == AnnotationKind.Text;

    public bool IsCropTool => SelectedTool == AnnotationKind.Crop;

    public int SelectedColorIndex
    {
        get => _selectedColorIndex;
        set
        {
            if (value < 0 || value >= AnnotationPalette.Colors.Count || value == _selectedColorIndex)
            {
                return;
            }

            _selectedColorIndex = value;
            _selectedBrush = CreateBrush(SelectedColor);
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedColor));
            OnPropertyChanged(nameof(SelectedColorName));
            OnPropertyChanged(nameof(SelectedColorHex));
            OnPropertyChanged(nameof(SelectedBrush));
        }
    }

    public AnnotationColor SelectedColor => AnnotationPalette.Colors[_selectedColorIndex].Color;

    public string SelectedColorName => AnnotationPalette.Colors[_selectedColorIndex].Name;

    public string SelectedColorHex => SelectedColor.ToHex();

    /// <summary>颜色预览色块。</summary>
    public SolidColorBrush SelectedBrush => _selectedBrush;

    /// <summary>线宽（源图像素），范围 2–24；马赛克/模糊也用它换算强度。</summary>
    public double LineWidth
    {
        get => _lineWidth;
        set
        {
            double clamped = Math.Clamp(
                double.IsFinite(value) ? value : DefaultLineWidth,
                ImageAnnotationGeometry.MinimumStrokeWidth,
                ImageAnnotationGeometry.MaximumStrokeWidth);
            if (SetProperty(ref _lineWidth, clamped))
            {
                OnPropertyChanged(nameof(LineWidthText));
            }
        }
    }

    public string LineWidthText => FormattableString.Invariant($"{_lineWidth:0} 像素");

    /// <summary>文字工具的单行输入内容；点击画布时使用。</summary>
    public string TextInput
    {
        get => _textInput;
        set => SetProperty(ref _textInput, value ?? string.Empty);
    }

    /// <summary>当前文档短边换算出的默认可读字号（源图像素，16–96）。</summary>
    public double DefaultFontSize => _document.HasImage
        ? ImageAnnotationGeometry.GetDefaultFontSize(_document.Width, _document.Height)
        : 24d;

    // ---------- 图片与历史摘要 ----------

    public string ImageSummary
    {
        get
        {
            if (!HasImage || _image is null)
            {
                return "尚未导入图片";
            }

            if (_image.Width != _document.Width || _image.Height != _document.Height)
            {
                return $"{_sourceLabel} · 当前 {_document.Width} × {_document.Height} 像素（原图 {_image.Width} × {_image.Height} 像素）";
            }

            return $"{_sourceLabel} · {_image.Width} × {_image.Height} 像素";
        }
    }

    public string AnnotationSummary => FormattableString.Invariant(
        $"标注 {_document.Count} 个 · 可撤销 {_document.UndoCount} 步 · 可重做 {_document.RedoCount} 步（上限 {AnnotationDocument.MaxHistorySteps} 步）");

    /// <summary>原始文件路径（剪贴板图片为 null），页面用于避免导出到与原图相同的路径。</summary>
    public string? SourcePath => _sourcePath;

    public string SourceLabel => _sourceLabel;

    /// <summary>FileSavePicker 的建议文件名：annotated-&lt;原文件名去扩展名&gt;.png。</summary>
    public string ExportSuggestedFileName => $"annotated-{_exportStem}.png";

    public string ViewportText => _viewportText;

    public Visibility NoImageVisibility => HasImage ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>裁剪确认条是否显示（仅当有待确认裁剪时可见）。</summary>
    public Visibility CropBarVisibility => _pendingCrop.HasValue ? Visibility.Visible : Visibility.Collapsed;

    // ---------- 状态条 ----------

    public string StatusMessage => _statusMessage;

    public ImageAnnotateStatusKind StatusKind => _statusKind;

    public bool HasStatus => _statusMessage.Length > 0;

    // ---------- 生命周期 / 忙碌标记 ----------

    /// <summary>页面开始异步导入/导出时调用；已有任务进行中时返回 false。</summary>
    public bool TryBeginBusy()
    {
        if (_isBusy)
        {
            return false;
        }

        IsBusy = true;
        return true;
    }

    /// <summary>页面在异步导入/导出的 finally 中调用。</summary>
    public void EndBusy() => IsBusy = false;

    /// <summary>
    /// 换入一张已经解码并通过上限检查的图片：清空标注与历史，重置待确认裁剪，更新来源与建议文件名。
    /// </summary>
    public void LoadImage(AnnotationDecodedImage image, string sourceLabel, string? originalPath, string exportStem)
    {
        if (image is null)
        {
            throw new ArgumentNullException(nameof(image));
        }

        _image = image;
        _sourceLabel = string.IsNullOrWhiteSpace(sourceLabel) ? "图片" : sourceLabel;
        _sourcePath = string.IsNullOrWhiteSpace(originalPath) ? null : originalPath;
        _exportStem = SanitizeStem(exportStem);
        _pendingCrop = null;
        _document.SetImage(image.Width, image.Height);
        RaiseActionProperties();
        ReportSuccess(
            $"已导入图片：{_sourceLabel}（{image.Width} × {image.Height} 像素）。选择工具后在画布上标注；导出只写入新 PNG，不会覆盖原图。");
    }

    // ---------- 工具选择 ----------

    /// <summary>切换当前工具；切换时取消尚未确认的裁剪（未确认的裁剪不会改动文档）。</summary>
    public void SelectTool(AnnotationKind kind)
    {
        int index = _tools.FindIndex(tool => tool.Kind == kind);
        if (index < 0 || index == _selectedToolIndex)
        {
            return;
        }

        _selectedToolIndex = index;
        bool cancelledCrop = _pendingCrop.HasValue;
        _pendingCrop = null;
        OnPropertyChanged(nameof(SelectedTool));
        OnPropertyChanged(nameof(SelectedToolName));
        OnPropertyChanged(nameof(ToolHint));
        OnPropertyChanged(nameof(IsTextTool));
        OnPropertyChanged(nameof(IsCropTool));
        if (cancelledCrop)
        {
            ReportHint("已切换工具，尚未确认的裁剪已取消。");
        }

        RaiseActionProperties();
    }

    // ---------- 标注编辑 ----------

    /// <summary>添加标注；校验失败、无图片或正在忙时返回 null 并通过 InfoBar 报告错误。</summary>
    public AnnotationItem? TryAddAnnotation(AnnotationItem item)
    {
        if (item is null || !HasImage || _isBusy || _pendingCrop.HasValue)
        {
            return null;
        }

        try
        {
            return _document.Add(item);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            ReportError($"无法添加标注：{exception.Message}");
            return null;
        }
    }

    /// <summary>一次删除多条标注（橡皮擦一次拖动只占一步撤销）。返回实际删除条数并报告提示。</summary>
    public int RemoveItems(IEnumerable<Guid> ids)
    {
        if (!HasImage || _isBusy)
        {
            return 0;
        }

        int removed = _document.RemoveRange(ids);
        if (removed > 0)
        {
            ReportHint($"已擦除 {removed} 个标注（可撤销）。");
        }

        return removed;
    }

    /// <summary>橡皮擦命中测试：返回给定点最上层命中的标注 Id；未命中返回 null。</summary>
    public Guid? HitTestTopmost(AnnotationPoint point, double tolerance)
    {
        for (int i = _document.Items.Count - 1; i >= 0; i--)
        {
            AnnotationItem item = _document.Items[i];
            if (ImageAnnotationGeometry.HitTest(item, point, tolerance))
            {
                return item.Id;
            }
        }

        return null;
    }

    /// <summary>撤销上一步；有待确认裁剪时先取消裁剪（不消耗撤销栈）。</summary>
    public void Undo()
    {
        if (_isBusy)
        {
            return;
        }

        if (_pendingCrop.HasValue)
        {
            _pendingCrop = null;
            RaiseActionProperties();
            ReportHint("已取消尚未确认的裁剪。");
            return;
        }

        if (_document.Undo())
        {
            ReportHint("已撤销上一步。");
        }
        else
        {
            ReportHint("没有可撤销的操作。");
        }
    }

    /// <summary>重做最近撤销的一步；有待确认裁剪时先取消裁剪。</summary>
    public void Redo()
    {
        if (_isBusy)
        {
            return;
        }

        if (_pendingCrop.HasValue)
        {
            _pendingCrop = null;
            RaiseActionProperties();
            ReportHint("已取消尚未确认的裁剪。");
            return;
        }

        if (_document.Redo())
        {
            ReportHint("已重做一步。");
        }
        else
        {
            ReportHint("没有可重做的操作。");
        }
    }

    /// <summary>清空全部标注（一步撤销可恢复）；不影响图片与裁剪尺寸。</summary>
    public void ClearAnnotations()
    {
        if (_isBusy)
        {
            return;
        }

        if (_pendingCrop.HasValue)
        {
            _pendingCrop = null;
            RaiseActionProperties();
        }

        if (_document.Clear())
        {
            ReportHint("已清空全部标注（可用“撤销”恢复）。");
        }
        else
        {
            ReportHint("当前没有可清空的标注。");
        }
    }

    // ---------- 裁剪确认 ----------

    /// <summary>记录拖出的裁剪框（规范化、取整并夹取到当前文档），等待用户点击“应用裁剪”。</summary>
    public bool BeginPendingCrop(AnnotationRect rect)
    {
        if (!HasImage || _isBusy)
        {
            return false;
        }

        AnnotationCropRect crop = ImageAnnotationGeometry.ClampCrop(rect, _document.Width, _document.Height);
        if (crop.IsEmpty)
        {
            ReportHint("裁剪区域无效，请重新拖动选择。");
            return false;
        }

        if (crop.X == 0 && crop.Y == 0 && crop.Width == _document.Width && crop.Height == _document.Height)
        {
            ReportHint("裁剪区域覆盖整张图片，无需裁剪。");
            return false;
        }

        _pendingCrop = crop;
        RaiseActionProperties();
        ReportHint($"已选择 {crop.Width} × {crop.Height} 像素的裁剪区域，点击“应用裁剪”确认，或“取消裁剪”。");
        return true;
    }

    /// <summary>应用待确认的裁剪：文档尺寸、可见区域与标注坐标一起更新，可撤销。</summary>
    public bool ApplyPendingCrop()
    {
        if (_isBusy || _pendingCrop is not { } crop)
        {
            return false;
        }

        _pendingCrop = null;
        bool applied = _document.Crop(crop);
        RaiseActionProperties();
        if (applied)
        {
            ReportSuccess($"已裁剪为 {_document.Width} × {_document.Height} 像素（可撤销）。");
        }
        else
        {
            ReportHint("裁剪未生效：区域为空或没有变化。");
        }

        return applied;
    }

    /// <summary>取消尚未确认的裁剪，不改动文档。</summary>
    public bool CancelPendingCrop()
    {
        if (!_pendingCrop.HasValue)
        {
            return false;
        }

        _pendingCrop = null;
        RaiseActionProperties();
        ReportHint("已取消裁剪。");
        return true;
    }

    // ---------- 文本 / 序号辅助 ----------

    /// <summary>把文字输入规范化为单行：换行替换为空格并去掉首尾空白。</summary>
    public string NormalizeTextInput() => NormalizeText(_textInput);

    /// <summary>用当前颜色/字号与输入框内容构造文字标注；输入为空时返回 null 并提示。</summary>
    public AnnotationItem? CreateTextItem(AnnotationPoint point)
    {
        string text = NormalizeTextInput();
        if (text.Length == 0)
        {
            ReportHint("请先在右侧“文字内容”输入框中输入文字，再点击画布放置。");
            return null;
        }

        return new AnnotationItem
        {
            Kind = AnnotationKind.Text,
            Color = SelectedColor,
            StrokeWidth = _lineWidth,
            FontSize = DefaultFontSize,
            Points = new[] { point },
            Text = text
        };
    }

    /// <summary>用当前颜色/字号与下一个自动序号构造序号标注（真正的 Number 由文档在添加时分配）。</summary>
    public AnnotationItem CreateNumberItem(AnnotationPoint point) => new()
    {
        Kind = AnnotationKind.Number,
        Color = SelectedColor,
        StrokeWidth = _lineWidth,
        FontSize = DefaultFontSize,
        Points = new[] { point },
        Number = _document.NextNumber
    };

    // ---------- 状态 / 视口 ----------

    public void ReportHint(string message) => SetStatus(ImageAnnotateStatusKind.Hint, message);

    public void ReportSuccess(string message) => SetStatus(ImageAnnotateStatusKind.Success, message);

    public void ReportError(string message) => SetStatus(ImageAnnotateStatusKind.Error, message);

    /// <summary>画布每次布局后由页面报告当前显示缩放（DIP / 源像素），仅用于状态文本。</summary>
    public void SetViewportScale(double scale)
    {
        string text = double.IsFinite(scale) && scale > 0d
            ? FormattableString.Invariant($"画布显示缩放：{scale * 100d:0.#}%（自动适应）")
            : "画布显示缩放：—";
        if (text == _viewportText)
        {
            return;
        }

        _viewportText = text;
        OnPropertyChanged(nameof(ViewportText));
    }

    private void Document_Changed(object? sender, EventArgs e)
    {
        RaiseActionProperties();
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseActionProperties()
    {
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(HasAnnotations));
        OnPropertyChanged(nameof(CanPickImage));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(CanClear));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanCopy));
        OnPropertyChanged(nameof(CanDraw));
        OnPropertyChanged(nameof(CanApplyCrop));
        OnPropertyChanged(nameof(HasPendingCrop));
        OnPropertyChanged(nameof(PendingCrop));
        OnPropertyChanged(nameof(PendingCropText));
        OnPropertyChanged(nameof(ImageSummary));
        OnPropertyChanged(nameof(AnnotationSummary));
        OnPropertyChanged(nameof(NoImageVisibility));
        OnPropertyChanged(nameof(CropBarVisibility));
        OnPropertyChanged(nameof(SourcePath));
        OnPropertyChanged(nameof(SourceLabel));
        OnPropertyChanged(nameof(ExportSuggestedFileName));
        OnPropertyChanged(nameof(DefaultFontSize));
    }

    private void SetStatus(ImageAnnotateStatusKind kind, string message)
    {
        _statusKind = kind;
        _statusMessage = message ?? string.Empty;
        OnPropertyChanged(nameof(StatusKind));
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(HasStatus));
    }

    private static string NormalizeText(string? text) =>
        (text ?? string.Empty).Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static string SanitizeStem(string? stem)
    {
        string value = Path.GetFileNameWithoutExtension(stem ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return "image";
        }

        char[] invalid = Path.GetInvalidFileNameChars();
        var builder = new System.Text.StringBuilder(value.Length);
        foreach (char c in value)
        {
            builder.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        }

        string sanitized = builder.ToString().Trim().TrimEnd('.');
        if (sanitized.Length == 0)
        {
            return "image";
        }

        return sanitized.Length > 60 ? sanitized[..60] : sanitized;
    }

    private static SolidColorBrush CreateBrush(AnnotationColor color) =>
        new(Windows.UI.Color.FromArgb(color.A, color.R, color.G, color.B));
}
