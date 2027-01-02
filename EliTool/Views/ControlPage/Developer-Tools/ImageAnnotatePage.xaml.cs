using System.ComponentModel;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using EliTool.Core.Imaging;
using EliTool.Services;
using EliTool.ViewModels;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 图片标注页面：负责文件/剪贴板导入、画布指针交互、待确认裁剪、导出与复制。
/// 标注数据、几何、撤销栈与像素算法都在 EliTool.Core.Imaging；Win2D 绘制在 ImageAnnotationRenderer。
/// 事件处理器保持同步 void，异步工作由返回 Task 的方法以丢弃任务的方式启动，并在方法内部捕获异常。
/// 不联网、不注册全局热键、不启动后台常驻；离开页面时释放 CanvasControl 与位图资源。
/// </summary>
public sealed partial class ImageAnnotatePage : Page
{
    private static readonly string[] ImageFileExtensions =
    {
        ".png", ".jpg", ".jpeg", ".jfif", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif"
    };

    private readonly Dictionary<Guid, CanvasBitmap> _patches = new();
    private readonly HashSet<Guid> _eraseTargets = new();

    private CanvasBitmap? _bitmap;
    private AnnotationDecodedImage? _bitmapSource;
    private InMemoryRandomAccessStream? _clipboardStream;
    private bool _isPickerOpen;
    private bool _isCanvasReleased;

    private bool _isDragging;
    private uint _activePointerId;
    private AnnotationKind _dragKind;
    private AnnotationPoint _dragStart;
    private AnnotationPoint _dragCurrent;
    private AnnotationItem? _draft;
    private List<AnnotationPoint>? _draftPoints;
    private AnnotationCropRect? _cropPreview;
    private AnnotationPoint? _eraserPoint;

    public ImageAnnotateViewModel ViewModel { get; }

    public ImageAnnotatePage()
    {
        ViewModel = App.GetService<ImageAnnotateViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.DocumentChanged += ViewModel_DocumentChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        SyncStatus();
        SyncToolButtons();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.DocumentChanged -= ViewModel_DocumentChanged;
        ReleaseCanvasResources();
    }

    /// <summary>离开页面时释放位图、贴片、剪贴板流，并按 Win2D 惯用方式把 CanvasControl 从可视树移除。</summary>
    private void ReleaseCanvasResources()
    {
        if (_isCanvasReleased)
        {
            return;
        }

        _isCanvasReleased = true;
        _isDragging = false;
        DisposePatches();
        _bitmap?.Dispose();
        _bitmap = null;
        _bitmapSource = null;
        _clipboardStream?.Dispose();
        _clipboardStream = null;
        try
        {
            AnnotationCanvas.RemoveFromVisualTree();
        }
        catch (Exception)
        {
            // 页面已在卸载，资源释放失败不影响用户操作。
        }
    }

    // ---------- ViewModel 通知 ----------

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ImageAnnotateViewModel.StatusMessage):
            case nameof(ImageAnnotateViewModel.StatusKind):
            case nameof(ImageAnnotateViewModel.HasStatus):
                SyncStatus();
                break;
            case nameof(ImageAnnotateViewModel.SelectedTool):
            case nameof(ImageAnnotateViewModel.SelectedToolName):
                SyncToolButtons();
                break;
            case nameof(ImageAnnotateViewModel.PendingCrop):
            case nameof(ImageAnnotateViewModel.HasPendingCrop):
                InvalidateCanvas();
                break;
        }
    }

    private void ViewModel_DocumentChanged(object? sender, EventArgs e)
    {
        DisposePatches();
        _draft = null;
        _draftPoints = null;
        _cropPreview = null;
        _eraseTargets.Clear();
        _eraserPoint = null;
        _isDragging = false;
        if (_bitmap is not null && !ReferenceEquals(_bitmapSource, ViewModel.Image))
        {
            _bitmap.Dispose();
            _bitmap = null;
            _bitmapSource = null;
        }

        InvalidateCanvas();
    }

    private void SyncStatus()
    {
        if (StatusBar is null)
        {
            return;
        }

        StatusBar.Severity = ViewModel.StatusKind switch
        {
            ImageAnnotateStatusKind.Error => InfoBarSeverity.Error,
            ImageAnnotateStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }

    private void SyncToolButtons()
    {
        if (ToolsPanel is null)
        {
            return;
        }

        string selected = ViewModel.SelectedTool.ToString();
        foreach (UIElement child in ToolsPanel.Children)
        {
            if (child is ToggleButton button)
            {
                button.IsChecked = string.Equals(button.Tag as string, selected, StringComparison.Ordinal);
            }
        }
    }

    private void InvalidateCanvas()
    {
        if (_isCanvasReleased)
        {
            return;
        }

        try
        {
            AnnotationCanvas?.Invalidate();
        }
        catch (Exception)
        {
            // 控件尚未就绪或正在卸载时忽略重绘请求。
        }
    }

    // ---------- 画布绘制（Win2D） ----------

    private void AnnotationCanvas_Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        try
        {
            if (_isCanvasReleased || !ViewModel.HasImage || ViewModel.Image is null)
            {
                return;
            }

            if (_bitmap is null || !ReferenceEquals(_bitmapSource, ViewModel.Image))
            {
                DisposePatches();
                _bitmap?.Dispose();
                _bitmap = null;
                _bitmap = ImageAnnotationRenderer.CreateBitmap(sender, ViewModel.Image);
                _bitmapSource = ViewModel.Image;
            }

            AnnotationViewportFit fit = ComputeFit();
            if (!fit.IsValid)
            {
                return;
            }

            ViewModel.SetViewportScale(fit.Scale);
            EnsurePatches();

            CanvasDrawingSession drawingSession = args.DrawingSession;
            drawingSession.Transform = Matrix3x2.CreateScale((float)fit.Scale)
                * Matrix3x2.CreateTranslation((float)fit.OffsetX, (float)fit.OffsetY);
            var options = new AnnotationRenderOptions
            {
                Patches = _patches,
                Draft = _draft,
                SuppressedIds = _eraseTargets.Count > 0 ? _eraseTargets : null,
                PendingCrop = ViewModel.PendingCrop ?? _cropPreview,
                EraserPoint = _eraserPoint,
                EraserRadius = CurrentEraserRadius(),
                EraserOutlineWidth = 1.5d / fit.Scale,
            };
            ImageAnnotationRenderer.DrawDocument(drawingSession, _bitmap, ViewModel.Document, options);
        }
        catch (Exception exception)
        {
            // Draw 事件中的异常不应冒到 UI 线程；通过 InfoBar 报告一次。
            ViewModel.ReportError($"画布绘制失败：{exception.Message}");
        }
    }

    private void AnnotationCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        InvalidateCanvas();
    }

    private AnnotationViewportFit ComputeFit()
    {
        if (!ViewModel.HasImage)
        {
            return default;
        }

        double width = AnnotationCanvas.ActualWidth;
        double height = AnnotationCanvas.ActualHeight;
        if (!(width > 0d) || !(height > 0d))
        {
            return default;
        }

        return ImageAnnotationGeometry.FitImageToViewport(
            ViewModel.Document.Width,
            ViewModel.Document.Height,
            width,
            height);
    }

    private void EnsurePatches()
    {
        if (_bitmap is null || ViewModel.Image is null)
        {
            return;
        }

        AnnotationDocument document = ViewModel.Document;
        foreach (AnnotationItem item in document.Items)
        {
            if (item.Kind != AnnotationKind.Mosaic && item.Kind != AnnotationKind.Blur)
            {
                continue;
            }

            if (_patches.ContainsKey(item.Id))
            {
                continue;
            }

            CanvasBitmap? patch = ImageAnnotationRenderer.CreateEffectPatch(
                _bitmap.Device, ViewModel.Image, item, document.SourceRect);
            if (patch is not null)
            {
                _patches[item.Id] = patch;
            }
        }
    }

    private void DisposePatches()
    {
        foreach (CanvasBitmap patch in _patches.Values)
        {
            patch.Dispose();
        }

        _patches.Clear();
    }

    // ---------- 画布指针交互 ----------

    private void AnnotationCanvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        try
        {
            if (!ViewModel.CanDraw || ViewModel.Image is null)
            {
                return;
            }

            var pointerPoint = e.GetCurrentPoint(AnnotationCanvas);
            if (!pointerPoint.Properties.IsLeftButtonPressed)
            {
                return;
            }

            AnnotationViewportFit fit = ComputeFit();
            if (!fit.IsValid
                || !fit.IsInside(pointerPoint.Position.X, pointerPoint.Position.Y, ViewModel.Document.Width, ViewModel.Document.Height))
            {
                return;
            }

            if (_isDragging)
            {
                return;
            }

            AnnotationPoint start = fit.ToImage(
                pointerPoint.Position.X, pointerPoint.Position.Y, ViewModel.Document.Width, ViewModel.Document.Height);
            AnnotationKind tool = ViewModel.SelectedTool;
            if (tool == AnnotationKind.Text)
            {
                AnnotationItem? textItem = ViewModel.CreateTextItem(start);
                if (textItem is not null)
                {
                    ViewModel.TryAddAnnotation(textItem);
                }

                e.Handled = true;
                return;
            }

            if (tool == AnnotationKind.Number)
            {
                AnnotationItem? added = ViewModel.TryAddAnnotation(ViewModel.CreateNumberItem(start));
                if (added is not null)
                {
                    ViewModel.ReportHint($"已添加序号 {added.Number}。");
                }

                e.Handled = true;
                return;
            }

            _isDragging = true;
            _activePointerId = e.Pointer.PointerId;
            _dragStart = start;
            _dragCurrent = start;
            _dragKind = tool;
            _draft = null;
            _draftPoints = null;
            _cropPreview = null;
            _eraseTargets.Clear();
            _eraserPoint = null;
            AnnotationCanvas.CapturePointer(e.Pointer);

            if (tool == AnnotationKind.Pen || tool == AnnotationKind.Highlight)
            {
                _draftPoints = new List<AnnotationPoint> { start };
                _draft = BuildFreehandDraft();
            }
            else if (tool == AnnotationKind.Eraser)
            {
                CollectEraseTargets(start);
                _eraserPoint = start;
            }

            e.Handled = true;
            InvalidateCanvas();
        }
        catch (Exception exception)
        {
            ReportUiError("处理指针按下失败", exception);
        }
    }

    private void AnnotationCanvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        try
        {
            if (!_isDragging || e.Pointer.PointerId != _activePointerId)
            {
                return;
            }

            AnnotationViewportFit fit = ComputeFit();
            if (!fit.IsValid)
            {
                return;
            }

            var pointerPoint = e.GetCurrentPoint(AnnotationCanvas);
            AnnotationPoint current = fit.ToImage(
                pointerPoint.Position.X, pointerPoint.Position.Y, ViewModel.Document.Width, ViewModel.Document.Height);
            _dragCurrent = current;
            switch (_dragKind)
            {
                case AnnotationKind.Rectangle:
                case AnnotationKind.Ellipse:
                case AnnotationKind.Line:
                case AnnotationKind.Arrow:
                case AnnotationKind.Mosaic:
                case AnnotationKind.Blur:
                    _draft = BuildTwoPointDraft(current);
                    break;
                case AnnotationKind.Pen:
                case AnnotationKind.Highlight:
                    if (_draftPoints is not null
                        && (_draftPoints.Count == 0 || ImageAnnotationGeometry.Distance(_draftPoints[^1], current) >= 0.75d))
                    {
                        _draftPoints.Add(current);
                        _draft = BuildFreehandDraft();
                    }

                    break;
                case AnnotationKind.Eraser:
                    _eraserPoint = current;
                    CollectEraseTargets(current);
                    break;
                case AnnotationKind.Crop:
                {
                    AnnotationCropRect crop = ImageAnnotationGeometry.ClampCrop(
                        AnnotationRect.FromPoints(_dragStart, current), ViewModel.Document.Width, ViewModel.Document.Height);
                    _cropPreview = crop.IsEmpty ? null : crop;
                    break;
                }
            }

            e.Handled = true;
            InvalidateCanvas();
        }
        catch (Exception exception)
        {
            ReportUiError("处理指针移动失败", exception);
        }
    }

    private void AnnotationCanvas_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        try
        {
            if (!_isDragging || e.Pointer.PointerId != _activePointerId)
            {
                return;
            }

            AnnotationViewportFit fit = ComputeFit();
            if (fit.IsValid)
            {
                var pointerPoint = e.GetCurrentPoint(AnnotationCanvas);
                _dragCurrent = fit.ToImage(
                    pointerPoint.Position.X, pointerPoint.Position.Y, ViewModel.Document.Width, ViewModel.Document.Height);
            }

            if (_dragKind == AnnotationKind.Pen || _dragKind == AnnotationKind.Highlight)
            {
                if (_draftPoints is not null
                    && (_draftPoints.Count == 0 || ImageAnnotationGeometry.Distance(_draftPoints[^1], _dragCurrent) >= 0.75d))
                {
                    _draftPoints.Add(_dragCurrent);
                }

                _draft = BuildFreehandDraft();
            }

            CommitDrag();
            e.Handled = true;
        }
        catch (Exception exception)
        {
            ReportUiError("提交标注失败", exception);
        }
        finally
        {
            FinishDrag(e.Pointer);
        }
    }

    private void AnnotationCanvas_PointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        CancelDrag();
    }

    private void AnnotationCanvas_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        CancelDrag();
    }

    private void CommitDrag()
    {
        if (!ViewModel.HasImage)
        {
            return;
        }

        switch (_dragKind)
        {
            case AnnotationKind.Rectangle:
            case AnnotationKind.Ellipse:
            case AnnotationKind.Line:
            case AnnotationKind.Arrow:
                if (_draft is not null && IsDraftLargeEnough(_draft))
                {
                    ViewModel.TryAddAnnotation(_draft);
                }

                break;
            case AnnotationKind.Pen:
            case AnnotationKind.Highlight:
                if (_draft is not null && _draft.Points.Count >= 2)
                {
                    ViewModel.TryAddAnnotation(_draft);
                }

                break;
            case AnnotationKind.Mosaic:
            case AnnotationKind.Blur:
            {
                AnnotationRect rect = ImageAnnotationGeometry.ClampRect(
                    AnnotationRect.FromPoints(_dragStart, _dragCurrent), ViewModel.Document.Width, ViewModel.Document.Height);
                if (rect.Width < 3d || rect.Height < 3d)
                {
                    break;
                }

                int left = Math.Clamp((int)Math.Round(rect.X), 0, ViewModel.Document.Width);
                int top = Math.Clamp((int)Math.Round(rect.Y), 0, ViewModel.Document.Height);
                int right = Math.Clamp((int)Math.Round(rect.Right), 0, ViewModel.Document.Width);
                int bottom = Math.Clamp((int)Math.Round(rect.Bottom), 0, ViewModel.Document.Height);
                if (right <= left || bottom <= top)
                {
                    break;
                }

                var item = new AnnotationItem
                {
                    Kind = _dragKind,
                    Color = ViewModel.SelectedColor,
                    StrokeWidth = ViewModel.LineWidth,
                    Points = new[] { new AnnotationPoint(left, top), new AnnotationPoint(right, bottom) },
                };
                ViewModel.TryAddAnnotation(item);
                break;
            }
            case AnnotationKind.Eraser:
                if (_eraseTargets.Count > 0)
                {
                    ViewModel.RemoveItems(_eraseTargets.ToArray());
                }

                break;
            case AnnotationKind.Crop:
                ViewModel.BeginPendingCrop(AnnotationRect.FromPoints(_dragStart, _dragCurrent));
                break;
        }
    }

    private void FinishDrag(Pointer pointer)
    {
        _isDragging = false;
        _draft = null;
        _draftPoints = null;
        _cropPreview = null;
        _eraseTargets.Clear();
        _eraserPoint = null;
        try
        {
            AnnotationCanvas.ReleasePointerCapture(pointer);
        }
        catch (Exception)
        {
            // 指针可能已释放；忽略。
        }

        InvalidateCanvas();
    }

    private void CancelDrag()
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        _draft = null;
        _draftPoints = null;
        _cropPreview = null;
        _eraseTargets.Clear();
        _eraserPoint = null;
        InvalidateCanvas();
    }

    private AnnotationItem? BuildTwoPointDraft(AnnotationPoint end)
    {
        if (!ViewModel.HasImage)
        {
            return null;
        }

        AnnotationPoint start = _dragStart;
        if (_dragKind == AnnotationKind.Line || _dragKind == AnnotationKind.Arrow)
        {
            return new AnnotationItem
            {
                Kind = _dragKind,
                Color = ViewModel.SelectedColor,
                StrokeWidth = ViewModel.LineWidth,
                Points = new[] { start, end },
            };
        }

        AnnotationRect rect = AnnotationRect.FromPoints(start, end);
        return new AnnotationItem
        {
            Kind = _dragKind,
            Color = ViewModel.SelectedColor,
            StrokeWidth = ViewModel.LineWidth,
            Points = new[] { new AnnotationPoint(rect.X, rect.Y), new AnnotationPoint(rect.Right, rect.Bottom) },
        };
    }

    private AnnotationItem? BuildFreehandDraft()
    {
        if (_draftPoints is null || _draftPoints.Count == 0)
        {
            return null;
        }

        AnnotationPoint[] points = _draftPoints.Count == 1
            ? new[] { _draftPoints[0], _draftPoints[0] }
            : _draftPoints.ToArray();
        return new AnnotationItem
        {
            Kind = _dragKind,
            Color = ViewModel.SelectedColor,
            StrokeWidth = ViewModel.LineWidth,
            Points = points,
        };
    }

    private static bool IsDraftLargeEnough(AnnotationItem draft)
    {
        if (draft.Points.Count < 2)
        {
            return false;
        }

        AnnotationPoint start = draft.Points[0];
        AnnotationPoint end = draft.Points[draft.Points.Count - 1];
        return draft.Kind switch
        {
            AnnotationKind.Line or AnnotationKind.Arrow => ImageAnnotationGeometry.Distance(start, end) >= 3d,
            AnnotationKind.Rectangle or AnnotationKind.Ellipse => Math.Abs(end.X - start.X) >= 3d && Math.Abs(end.Y - start.Y) >= 3d,
            _ => true,
        };
    }

    private double CurrentEraserRadius() => Math.Max(8d, ViewModel.LineWidth * 2d);

    private void CollectEraseTargets(AnnotationPoint point)
    {
        double radius = CurrentEraserRadius();
        IReadOnlyList<AnnotationItem> items = ViewModel.Document.Items;
        for (int i = items.Count - 1; i >= 0; i--)
        {
            if (ImageAnnotationGeometry.HitTest(items[i], point, radius))
            {
                _eraseTargets.Add(items[i].Id);
            }
        }
    }

    private void ReportUiError(string action, Exception exception)
    {
        ViewModel.ReportError($"{action}：{exception.Message}");
    }

    // ---------- 按钮事件 ----------

    private void PickImageButton_Click(object sender, RoutedEventArgs e)
    {
        _ = PickImageAsync();
    }

    private void PasteImageButton_Click(object sender, RoutedEventArgs e)
    {
        _ = PasteImageAsync();
    }

    private void ToolButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton button
            && button.Tag is string tag
            && Enum.TryParse(tag, out AnnotationKind kind))
        {
            ViewModel.SelectTool(kind);
        }

        SyncToolButtons();
    }

    private void UndoButton_Click(object sender, RoutedEventArgs e) => ViewModel.Undo();

    private void RedoButton_Click(object sender, RoutedEventArgs e) => ViewModel.Redo();

    private void ClearButton_Click(object sender, RoutedEventArgs e) => ViewModel.ClearAnnotations();

    private void ApplyCropButton_Click(object sender, RoutedEventArgs e) => ViewModel.ApplyPendingCrop();

    private void CancelCropButton_Click(object sender, RoutedEventArgs e) => ViewModel.CancelPendingCrop();

    private void CopyImageButton_Click(object sender, RoutedEventArgs e)
    {
        _ = CopyImageAsync();
    }

    private void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        _ = ExportAsync();
    }

    // ---------- 导入：文件选择器 / 剪贴板 ----------

    private async Task PickImageAsync()
    {
        if (_isPickerOpen || ViewModel.IsBusy)
        {
            return;
        }

        _isPickerOpen = true;
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                ViewMode = PickerViewMode.Thumbnail,
            };
            foreach (string extension in ImageFileExtensions)
            {
                picker.FileTypeFilter.Add(extension);
            }

            // WinUI 3 的 FileOpenPicker 必须先用主窗口 HWND 初始化。
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindow.GetWindowHandle());
            StorageFile? file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            if (!ViewModel.TryBeginBusy())
            {
                return;
            }

            try
            {
                byte[] encodedBytes;
                using (IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read))
                using (Stream netStream = stream.AsStreamForRead())
                {
                    encodedBytes = await ReadBytesWithLimitAsync(netStream, ImageAnnotationRenderer.MaxEncodedImageBytes);
                }

                AnnotationDecodedImage image = await ImageAnnotationRenderer.DecodeAsync(encodedBytes);
                ViewModel.LoadImage(image, $"文件 {file.Name}", file.Path, Path.GetFileNameWithoutExtension(file.Name));
            }
            catch (InvalidDataException exception)
            {
                ViewModel.ReportError($"无法加载图片：{exception.Message}");
            }
            catch (Exception exception)
            {
                ViewModel.ReportError($"无法打开图片：{exception.Message}");
            }
            finally
            {
                ViewModel.EndBusy();
            }
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"无法打开文件选择器：{exception.Message}");
        }
        finally
        {
            _isPickerOpen = false;
        }
    }

    private async Task PasteImageAsync()
    {
        if (ViewModel.IsBusy)
        {
            return;
        }

        if (!ViewModel.TryBeginBusy())
        {
            return;
        }

        try
        {
            DataPackageView package = Clipboard.GetContent();
            if (!package.Contains(StandardDataFormats.Bitmap))
            {
                ViewModel.ReportHint("剪贴板中没有图片。请先复制一张图片，再点击“粘贴图片”。");
                return;
            }

            RandomAccessStreamReference? reference = await package.GetBitmapAsync();
            if (reference is null)
            {
                ViewModel.ReportHint("剪贴板里没有可读取的位图数据。");
                return;
            }

            byte[] encodedBytes;
            using (IRandomAccessStreamWithContentType stream = await reference.OpenReadAsync())
            using (Stream netStream = stream.AsStreamForRead())
            {
                encodedBytes = await ReadBytesWithLimitAsync(netStream, ImageAnnotationRenderer.MaxEncodedImageBytes);
            }

            AnnotationDecodedImage image = await ImageAnnotationRenderer.DecodeAsync(encodedBytes);
            ViewModel.LoadImage(image, "剪贴板图片", null, "clipboard");
        }
        catch (InvalidDataException exception)
        {
            ViewModel.ReportError($"无法加载剪贴板图片：{exception.Message}");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"无法读取剪贴板图片：{exception.Message}");
        }
        finally
        {
            ViewModel.EndBusy();
        }
    }

    /// <summary>逐块读取流并检查上限；不会把超限内容整体读入内存。</summary>
    private static async Task<byte[]> ReadBytesWithLimitAsync(Stream source, int maxBytes)
    {
        using var memory = new MemoryStream();
        byte[] buffer = new byte[81920];
        while (true)
        {
            int read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length));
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

    // ---------- 导出 PNG / 复制图像 ----------

    private async Task ExportAsync()
    {
        if (!ViewModel.CanExport)
        {
            return;
        }

        if (_bitmap is null)
        {
            InvalidateCanvas();
            ViewModel.ReportHint("画布尚未就绪，请稍候再试。");
            return;
        }

        if (!ViewModel.TryBeginBusy())
        {
            return;
        }

        InMemoryRandomAccessStream? png = null;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                SuggestedFileName = Path.GetFileNameWithoutExtension(ViewModel.ExportSuggestedFileName),
            };
            picker.FileTypeChoices.Add("PNG 图片", new List<string> { ".png" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindow.GetWindowHandle());
            StorageFile? file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                ViewModel.ReportHint("已取消导出。");
                return;
            }

            string? originalPath = ViewModel.SourcePath;
            if (!string.IsNullOrEmpty(originalPath) && !string.IsNullOrEmpty(file.Path))
            {
                try
                {
                    if (string.Equals(Path.GetFullPath(originalPath), Path.GetFullPath(file.Path), StringComparison.OrdinalIgnoreCase))
                    {
                        ViewModel.ReportError("为保护原图，不能把标注结果导出到原图文件。请换一个文件名或位置。");
                        return;
                    }
                }
                catch (Exception)
                {
                    // 路径无法比较时交给系统文件选择器自身的覆盖确认。
                }
            }

            EnsurePatches();
            png = await ImageAnnotationRenderer.RenderPngAsync(_bitmap, ViewModel.Document, _patches);
            using (IRandomAccessStream fileStream = await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                fileStream.Size = 0;
                fileStream.Seek(0);
                using Stream source = png.AsStreamForRead();
                using Stream target = fileStream.AsStreamForWrite();
                await source.CopyToAsync(target);
                await target.FlushAsync();
            }

            ViewModel.ReportSuccess(
                $"已导出 PNG：{file.Name}（{ViewModel.Document.Width} × {ViewModel.Document.Height} 像素）。未覆盖原图。");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"导出 PNG 失败：{exception.Message}");
        }
        finally
        {
            png?.Dispose();
            ViewModel.EndBusy();
        }
    }

    private async Task CopyImageAsync()
    {
        if (!ViewModel.CanCopy || _bitmap is null)
        {
            return;
        }

        if (!ViewModel.TryBeginBusy())
        {
            return;
        }

        InMemoryRandomAccessStream? png = null;
        try
        {
            EnsurePatches();
            png = await ImageAnnotationRenderer.RenderPngAsync(_bitmap, ViewModel.Document, _patches);
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetBitmap(RandomAccessStreamReference.CreateFromStream(png));
            Clipboard.SetContent(package);
            Clipboard.Flush();
            _clipboardStream?.Dispose();
            _clipboardStream = png;
            png = null;
            ViewModel.ReportSuccess(
                $"已复制 {ViewModel.Document.Width} × {ViewModel.Document.Height} 像素的 PNG 图像到剪贴板。");
        }
        catch (Exception exception)
        {
            ViewModel.ReportError($"复制图像失败：{exception.Message}");
        }
        finally
        {
            png?.Dispose();
            ViewModel.EndBusy();
        }
    }
}
