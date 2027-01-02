using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Imaging;
using EliTool.Services;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Streams;

namespace EliTool.ViewModels;

/// <summary>拼图页 InfoBar 状态类型。</summary>
public enum CollageStatusKind
{
    None,
    Hint,
    Success,
    Error
}

/// <summary>
/// 拼图工作台的交互状态：1–9 张图片列表、布局/背景/间距/内边距/圆角/阴影选项、
/// 由 <see cref="CollageLayoutEngine"/> 计算的布局结果与 InfoBar 状态。
/// 预览绘制由页面订阅 <see cref="LayoutChanged"/> 后调用 <see cref="CollageRenderer.Draw"/>；
/// 另存/复制在本类中通过 <see cref="CollageRenderer"/> 异步完成（导出时才按原文件重新解码）。
/// 任何公开的异步方法都会自行捕获异常并写入状态，不向 UI 线程抛出。
/// </summary>
public partial class CollageViewModel : ObservableRecipient
{
    private const string InitialHint = "先添加 1–9 张图片，再选择布局与样式；预览会随选项即时更新。";

    private int _selectedLayoutIndex;
    private int _selectedBackgroundIndex;
    private int _selectedGapIndex;
    private int _selectedPaddingIndex;
    private int _selectedCornerRadiusIndex;
    private bool _dropShadow;
    private bool _isBusy;
    private CollageLayoutResult? _layout;
    private string _statusMessage = InitialHint;
    private CollageStatusKind _statusKind = CollageStatusKind.Hint;
    private InMemoryRandomAccessStream? _clipboardStream;

    public CollageViewModel()
    {
        LayoutOptions = CollageLayoutEngine.AllLayouts.Select(CollageLayoutEngine.GetLayoutDisplayName).ToList();
        BackgroundOptions = CollageLayoutEngine.AllBackgrounds.Select(CollageLayoutEngine.GetBackgroundDisplayName).ToList();
        GapOptions = CollageLayoutEngine.GapPresets.Select(FormatPixels).ToList();
        PaddingOptions = CollageLayoutEngine.PaddingPresets.Select(FormatPixels).ToList();
        CornerRadiusOptions = CollageLayoutEngine.CornerRadiusPresets.Select(FormatPixels).ToList();

        _selectedLayoutIndex = IndexOfLayout(CollageLayoutMode.Grid2);
        _selectedBackgroundIndex = IndexOfBackground(CollageBackgroundKind.White);
        _selectedGapIndex = IndexOfValue(CollageLayoutEngine.GapPresets, 12);
        _selectedPaddingIndex = IndexOfValue(CollageLayoutEngine.PaddingPresets, 20);
        _selectedCornerRadiusIndex = IndexOfValue(CollageLayoutEngine.CornerRadiusPresets, 12);
    }

    /// <summary>布局结果或选项发生变化，预览画布应重新绘制。</summary>
    public event EventHandler? LayoutChanged;

    // ------------------------------------------------------------ 页面文案

    public string PageTitle => "拼图工作台";

    public string PageSubtitle => "把 1–9 张本地图片按垂直、水平或网格布局拼成一张 PNG · 实时预览 · 另存不覆盖原图";

    public string LimitText => string.Create(
        CultureInfo.InvariantCulture,
        $"首版上限：最多 {CollageLayoutEngine.MaxImages} 张图片 · 画布最长边 {CollageLayoutEngine.MaxCanvasEdge} 像素 · 画布总像素 ≤ {CollageLayoutEngine.MaxCanvasPixels / 1_000_000} MP；单张图片 ≤ {CollageLayoutEngine.MaxImagePixels / 1_000_000} MP、文件 ≤ {CollageRenderer.MaxEncodedBytes / (1024 * 1024)} MB。超出上限时会拒绝并说明原因，不会分配超大画布。");

    public string EmptyImagesText => "还没有图片。点击“添加图片…”选择 1–9 张本地图片（可多选）；添加后可旋转 90°、上移、下移或移除。";

    public string EmptyPreviewText => "添加图片后，这里会显示拼图的实时预览。";

    // ------------------------------------------------------------ 图片列表

    /// <summary>当前图片（顺序即拼图顺序）。</summary>
    public ObservableCollection<CollageImageItem> Images { get; } = new();

    public bool HasImages => Images.Count > 0;

    public Visibility ImagesVisibility => HasImages ? Visibility.Visible : Visibility.Collapsed;

    public Visibility EmptyImagesVisibility => HasImages ? Visibility.Collapsed : Visibility.Visible;

    public Visibility EmptyPreviewVisibility => HasImages ? Visibility.Collapsed : Visibility.Visible;

    public string ImageCountText => string.Create(CultureInfo.InvariantCulture, $"{Images.Count} / {CollageLayoutEngine.MaxImages} 张");

    /// <summary>是否正在添加、导出、复制或重新载入图片；期间禁止修改列表与选项。</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsNotBusy));
                OnPropertyChanged(nameof(CanAddImages));
                OnPropertyChanged(nameof(CanClearImages));
                OnPropertyChanged(nameof(CanExport));
            }
        }
    }

    public bool IsNotBusy => !_isBusy;

    public bool CanAddImages => Images.Count < CollageLayoutEngine.MaxImages && !_isBusy;

    public bool CanClearImages => Images.Count > 0 && !_isBusy;

    /// <summary>有图片、有有效布局且当前不忙时可以另存/复制。</summary>
    public bool CanExport => Images.Count > 0 && _layout is not null && !_isBusy;

    // ------------------------------------------------------------ 选项（下拉框用 OneWay SelectedIndex + SelectionChanged 回写）

    public IReadOnlyList<string> LayoutOptions { get; }

    public IReadOnlyList<string> BackgroundOptions { get; }

    public IReadOnlyList<string> GapOptions { get; }

    public IReadOnlyList<string> PaddingOptions { get; }

    public IReadOnlyList<string> CornerRadiusOptions { get; }

    public int SelectedLayoutIndex => _selectedLayoutIndex;

    public int SelectedBackgroundIndex => _selectedBackgroundIndex;

    public int SelectedGapIndex => _selectedGapIndex;

    public int SelectedPaddingIndex => _selectedPaddingIndex;

    public int SelectedCornerRadiusIndex => _selectedCornerRadiusIndex;

    /// <summary>是否启用投影（不影响布局，只影响绘制）。</summary>
    public bool DropShadow
    {
        get => _dropShadow;
        set
        {
            if (_isBusy)
            {
                return;
            }

            if (SetProperty(ref _dropShadow, value))
            {
                OnOptionsChanged();
            }
        }
    }

    public void SetLayoutIndex(int index)
    {
        if (ChangeIndex(ref _selectedLayoutIndex, index, CollageLayoutEngine.AllLayouts.Count, nameof(SelectedLayoutIndex)))
        {
            OnOptionsChanged();
        }
    }

    public void SetBackgroundIndex(int index)
    {
        if (ChangeIndex(ref _selectedBackgroundIndex, index, CollageLayoutEngine.AllBackgrounds.Count, nameof(SelectedBackgroundIndex)))
        {
            OnOptionsChanged();
        }
    }

    public void SetGapIndex(int index)
    {
        if (ChangeIndex(ref _selectedGapIndex, index, CollageLayoutEngine.GapPresets.Count, nameof(SelectedGapIndex)))
        {
            OnOptionsChanged();
        }
    }

    public void SetPaddingIndex(int index)
    {
        if (ChangeIndex(ref _selectedPaddingIndex, index, CollageLayoutEngine.PaddingPresets.Count, nameof(SelectedPaddingIndex)))
        {
            OnOptionsChanged();
        }
    }

    public void SetCornerRadiusIndex(int index)
    {
        if (ChangeIndex(ref _selectedCornerRadiusIndex, index, CollageLayoutEngine.CornerRadiusPresets.Count, nameof(SelectedCornerRadiusIndex)))
        {
            OnOptionsChanged();
        }
    }

    private bool ChangeIndex(ref int field, int index, int count, string propertyName)
    {
        if (_isBusy || index < 0 || index >= count || field == index)
        {
            return false;
        }

        field = index;
        OnPropertyChanged(propertyName);
        return true;
    }

    // ------------------------------------------------------------ 布局结果

    /// <summary>当前布局结果；没有图片或计算失败时为 null。</summary>
    public CollageLayoutResult? Layout => _layout;

    public string CanvasSummaryText
    {
        get
        {
            if (_layout is null)
            {
                return "画布尺寸：添加图片后计算";
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"画布 {_layout.CanvasWidth} × {_layout.CanvasHeight} 像素 · {_layout.PixelCount / 1_000_000.0:0.0} MP");
        }
    }

    public string LayoutSummaryText
    {
        get
        {
            if (_layout is null)
            {
                return "布局：—";
            }

            (int columns, int rows) = CollageLayoutEngine.GetGridShape(_layout.Options.Layout, _layout.Slots.Count);
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{columns} 列 × {rows} 行 · 间距 {_layout.Options.Gap} px · 内边距 {_layout.Options.Padding} px · 圆角 {_layout.Options.CornerRadius} px · 阴影{(_layout.Options.DropShadow ? "开" : "关")}");
        }
    }

    /// <summary>按当前图片顺序取预览位图快照（与 Layout.Slots 一一对应）；供页面绘制预览。</summary>
    public IReadOnlyList<CanvasBitmap> GetPreviewBitmaps() => Images.Select(item => item.Bitmap).ToList();

    // ------------------------------------------------------------ InfoBar 状态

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

    public CollageStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    public void ReportHint(string message) => SetStatus(message, CollageStatusKind.Hint);

    public void ReportSuccess(string message) => SetStatus(message, CollageStatusKind.Success);

    public void ReportError(string message) => SetStatus(message, CollageStatusKind.Error);

    private void SetStatus(string message, CollageStatusKind kind)
    {
        StatusKind = kind;
        StatusMessage = message ?? string.Empty;
    }

    // ------------------------------------------------------------ 添加图片

    /// <summary>
    /// 依次解码并添加图片（最多 9 张）：每张先检查 32 MB 文件上限、16 MP / 单边 16384 像素上限，
    /// 再按 EXIF 方向归一化并生成预览位图；无法解码或超过上限的文件会被跳过并在 InfoBar 中说明。
    /// 超过 9 张时忽略多余文件。本方法不会抛出异常（OutOfMemoryException 之外的意外已在内部转为错误状态）。
    /// </summary>
    public async Task AddFilesAsync(IReadOnlyList<StorageFile> files)
    {
        if (files is null || files.Count == 0 || _isBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            CanvasDevice device = CanvasDevice.GetSharedDevice();
            var added = new List<string>();
            var failures = new List<string>();
            int skippedForLimit = 0;

            foreach (StorageFile file in files)
            {
                if (Images.Count >= CollageLayoutEngine.MaxImages)
                {
                    skippedForLimit++;
                    continue;
                }

                try
                {
                    CollagePreviewImage preview = await CollageRenderer.LoadPreviewAsync(file, device);
                    var candidate = Images.Select(item => item.ToSpec())
                        .Append(new CollageImageSpec(preview.PixelWidth, preview.PixelHeight))
                        .ToList();
                    if (!CollageLayoutEngine.TryComputeLayout(candidate, BuildOptions(), out _, out string layoutError))
                    {
                        preview.Bitmap.Dispose();
                        failures.Add($"{file.Name}：{layoutError}");
                        continue;
                    }

                    Images.Add(new CollageImageItem(file, preview.PixelWidth, preview.PixelHeight, preview.Bitmap, preview.Thumbnail));
                    added.Add(file.Name);
                }
                catch (InvalidDataException exception)
                {
                    failures.Add($"{file.Name}：{exception.Message}");
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    failures.Add($"{file.Name}：无法读取或解码该文件（{exception.Message}）");
                }
            }

            RenumberImages();
            RebuildLayout();
            NotifyImageDerivedProperties();
            LayoutChanged?.Invoke(this, EventArgs.Empty);

            var parts = new List<string>();
            if (added.Count > 0)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"已添加 {added.Count} 张图片（当前共 {Images.Count} 张）"));
            }

            if (skippedForLimit > 0)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"超过 {CollageLayoutEngine.MaxImages} 张上限，忽略了 {skippedForLimit} 张"));
            }

            if (failures.Count > 0)
            {
                IEnumerable<string> shown = failures.Take(3);
                string suffix = failures.Count > 3 ? $"；另有 {failures.Count - 3} 个文件未添加" : string.Empty;
                parts.Add("未添加：" + string.Join("；", shown) + suffix);
            }

            if (parts.Count == 0)
            {
                return;
            }

            string message = string.Join("。", parts) + "。";
            if (failures.Count > 0 || skippedForLimit > 0)
            {
                ReportError(message);
            }
            else
            {
                ReportSuccess(message);
            }
        }
        catch (OutOfMemoryException)
        {
            ReportError("添加图片失败：内存不足。请减少图片数量或先缩小图片后再试。");
        }
        catch (Exception exception)
        {
            ReportError($"添加图片失败：{DescribeFailure(exception)}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ------------------------------------------------------------ 编辑图片列表

    /// <summary>顺时针旋转指定图片 90° 并重算布局（旋转后宽高互换）。</summary>
    public void RotateImage(CollageImageItem? item)
    {
        if (_isBusy || item is null || !Images.Contains(item))
        {
            return;
        }

        item.RotateClockwise();
        RebuildLayout();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
        ReportHint(string.Create(
            CultureInfo.InvariantCulture,
            $"已将“{item.Name}”顺时针旋转 90°，当前 {item.RotationDegrees}°（有效尺寸 {item.EffectiveWidth} × {item.EffectiveHeight}）。"));
    }

    /// <summary>移除指定图片并释放其预览位图；不删除源文件。</summary>
    public void RemoveImage(CollageImageItem? item)
    {
        if (_isBusy || item is null || !Images.Remove(item))
        {
            return;
        }

        item.Dispose();
        RenumberImages();
        RebuildLayout();
        NotifyImageDerivedProperties();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
        ReportHint(Images.Count == 0
            ? "已移除图片；当前没有图片。"
            : string.Create(CultureInfo.InvariantCulture, $"已移除“{item.Name}”，当前 {Images.Count} 张。"));
    }

    public void MoveImageUp(CollageImageItem? item) => MoveImage(item, -1);

    public void MoveImageDown(CollageImageItem? item) => MoveImage(item, 1);

    private void MoveImage(CollageImageItem? item, int delta)
    {
        if (_isBusy || item is null)
        {
            return;
        }

        int index = Images.IndexOf(item);
        int target = index + delta;
        if (index < 0 || target < 0 || target >= Images.Count)
        {
            return;
        }

        Images.Move(index, target);
        RenumberImages();
        RebuildLayout();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
        ReportHint(string.Create(CultureInfo.InvariantCulture, $"已将“{item.Name}”移到第 {target + 1} 张。"));
    }

    /// <summary>清空图片列表并释放所有预览位图；不删除任何源文件。</summary>
    public void ClearImages()
    {
        if (_isBusy || Images.Count == 0)
        {
            return;
        }

        foreach (CollageImageItem item in Images)
        {
            item.Dispose();
        }

        Images.Clear();
        RenumberImages();
        RebuildLayout();
        NotifyImageDerivedProperties();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
        ReportHint("已清空图片列表；原图文件未被修改。");
    }

    private void RenumberImages()
    {
        for (int i = 0; i < Images.Count; i++)
        {
            Images[i].Order = i;
        }
    }

    // ------------------------------------------------------------ 导出 / 复制

    /// <summary>
    /// 另存为 PNG：用当前布局重新校验画布上限，按原文件逐张重新解码并合成，写入用户选定的文件。
    /// 若目标文件就是已添加的原图路径则拒绝覆盖；失败写入 InfoBar 并返回 false，不抛出异常。
    /// </summary>
    public async Task<bool> ExportPngAsync(StorageFile file)
    {
        if (file is null || _isBusy)
        {
            return false;
        }

        if (Images.Count == 0 || _layout is null)
        {
            ReportHint("请先添加图片并选择布局，再另存 PNG。");
            return false;
        }

        if (IsOriginalFile(file))
        {
            ReportError("不能把拼图保存为已添加的原图文件；请换一个文件名，避免覆盖原图。");
            return false;
        }

        IsBusy = true;
        try
        {
            if (!TryBuildExportLayout(out CollageLayoutResult layout, out string error))
            {
                ReportError(error);
                return false;
            }

            List<StorageFile> files = Images.Select(item => item.File).ToList();
            CanvasDevice device = CanvasDevice.GetSharedDevice();
            using CanvasRenderTarget target = await CollageRenderer.RenderToTargetAsync(device, layout, files);
            await CollageRenderer.SavePngAsync(target, file);
            ReportSuccess(string.Create(
                CultureInfo.InvariantCulture,
                $"已另存 PNG：{file.Name}（{layout.CanvasWidth} × {layout.CanvasHeight} 像素，{layout.PixelCount / 1_000_000.0:0.0} MP）。原图未被修改。"));
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ReportError($"导出 PNG 失败：{DescribeFailure(exception)}");
            return false;
        }
        catch (OutOfMemoryException)
        {
            ReportError("导出 PNG 失败：内存不足。请减少图片数量、改用网格布局或先缩小图片后再试。");
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// 把当前拼图合成并写入剪贴板位图（PNG 数据，保持内存流存活到下一次复制/页面结束）。
    /// 失败写入 InfoBar 并返回 false，不抛出异常。
    /// </summary>
    public async Task<bool> CopyImageAsync()
    {
        if (_isBusy)
        {
            return false;
        }

        if (Images.Count == 0 || _layout is null)
        {
            ReportHint("请先添加图片并选择布局，再复制图像。");
            return false;
        }

        IsBusy = true;
        try
        {
            if (!TryBuildExportLayout(out CollageLayoutResult layout, out string error))
            {
                ReportError(error);
                return false;
            }

            List<StorageFile> files = Images.Select(item => item.File).ToList();
            CanvasDevice device = CanvasDevice.GetSharedDevice();
            using CanvasRenderTarget target = await CollageRenderer.RenderToTargetAsync(device, layout, files);
            InMemoryRandomAccessStream stream = await CollageRenderer.EncodePngAsync(target);
            try
            {
                var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
                package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
                Clipboard.SetContent(package);
                Clipboard.Flush();
            }
            catch
            {
                stream.Dispose();
                throw;
            }

            InMemoryRandomAccessStream? previous = _clipboardStream;
            _clipboardStream = stream;
            try
            {
                previous?.Dispose();
            }
            catch
            {
                // 旧剪贴板流释放失败不影响本次结果。
            }

            ReportSuccess(string.Create(
                CultureInfo.InvariantCulture,
                $"已复制拼图图像（{layout.CanvasWidth} × {layout.CanvasHeight} 像素）到剪贴板，可粘贴到其它应用。"));
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ReportError($"复制图像失败：{DescribeFailure(exception)}");
            return false;
        }
        catch (OutOfMemoryException)
        {
            ReportError("复制图像失败：内存不足。请减少图片数量、改用网格布局或先缩小图片后再试。");
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// 图形设备丢失（CanvasControl.CreateResources 的 NewDevice）后，从原文件重新解码所有预览位图。
    /// 尺寸变化或读取失败的条目会被移除并报告；不会抛出异常（OutOfMemoryException 除外）。
    /// </summary>
    public async Task ReloadPreviewsForDeviceAsync(CanvasDevice device)
    {
        if (device is null || _isBusy || Images.Count == 0)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var failures = new List<string>();
            foreach (CollageImageItem item in Images.ToList())
            {
                try
                {
                    CollagePreviewImage preview = await CollageRenderer.LoadPreviewAsync(item.File, device);
                    if (preview.PixelWidth != item.PixelWidth || preview.PixelHeight != item.PixelHeight)
                    {
                        preview.Bitmap.Dispose();
                        failures.Add(item.Name);
                        Images.Remove(item);
                        item.Dispose();
                        continue;
                    }

                    item.ReplacePreview(preview.Bitmap, preview.PixelWidth, preview.PixelHeight);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    failures.Add(item.Name);
                    Images.Remove(item);
                    item.Dispose();
                }
            }

            RenumberImages();
            RebuildLayout();
            NotifyImageDerivedProperties();
            LayoutChanged?.Invoke(this, EventArgs.Empty);
            if (failures.Count > 0)
            {
                ReportError("图形设备已重置，以下图片未能重新载入并已移除：" + string.Join("、", failures) + "。请重新添加。");
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool TryBuildExportLayout(out CollageLayoutResult layout, out string error)
    {
        layout = null!;
        error = string.Empty;
        var specs = Images.Select(item => item.ToSpec()).ToList();
        if (!CollageLayoutEngine.TryComputeLayout(specs, BuildOptions(), out CollageLayoutResult computed, out error))
        {
            return false;
        }

        if (computed.CanvasWidth > CollageLayoutEngine.MaxCanvasEdge
            || computed.CanvasHeight > CollageLayoutEngine.MaxCanvasEdge
            || computed.PixelCount > CollageLayoutEngine.MaxCanvasPixels)
        {
            error = $"画布 {computed.CanvasWidth} × {computed.CanvasHeight} 像素超出上限（最长边 {CollageLayoutEngine.MaxCanvasEdge} 像素、总像素 {CollageLayoutEngine.MaxCanvasPixels / 1_000_000} MP），已拒绝导出。";
            return false;
        }

        layout = computed;
        return true;
    }

    /// <summary>目标文件是否与任意已添加原图是同一路径（用于阻止覆盖原图）。</summary>
    private bool IsOriginalFile(StorageFile file)
    {
        string targetPath;
        try
        {
            targetPath = file.Path;
        }
        catch (Exception)
        {
            return false;
        }

        if (string.IsNullOrEmpty(targetPath))
        {
            return false;
        }

        foreach (CollageImageItem item in Images)
        {
            try
            {
                string sourcePath = item.File.Path;
                if (!string.IsNullOrEmpty(sourcePath)
                    && string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch (Exception)
            {
                // 路径不可比较时跳过该条目。
            }
        }

        return false;
    }

    // ------------------------------------------------------------ 选项与布局重算

    private CollageOptions BuildOptions() => new()
    {
        Layout = CollageLayoutEngine.AllLayouts[Math.Clamp(_selectedLayoutIndex, 0, CollageLayoutEngine.AllLayouts.Count - 1)],
        Background = CollageLayoutEngine.AllBackgrounds[Math.Clamp(_selectedBackgroundIndex, 0, CollageLayoutEngine.AllBackgrounds.Count - 1)],
        Gap = CollageLayoutEngine.GapPresets[Math.Clamp(_selectedGapIndex, 0, CollageLayoutEngine.GapPresets.Count - 1)],
        Padding = CollageLayoutEngine.PaddingPresets[Math.Clamp(_selectedPaddingIndex, 0, CollageLayoutEngine.PaddingPresets.Count - 1)],
        CornerRadius = CollageLayoutEngine.CornerRadiusPresets[Math.Clamp(_selectedCornerRadiusIndex, 0, CollageLayoutEngine.CornerRadiusPresets.Count - 1)],
        DropShadow = _dropShadow
    };

    private void OnOptionsChanged()
    {
        RebuildLayout();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildLayout()
    {
        CollageLayoutResult? result = null;
        if (Images.Count > 0)
        {
            var specs = Images.Select(item => item.ToSpec()).ToList();
            if (CollageLayoutEngine.TryComputeLayout(specs, BuildOptions(), out CollageLayoutResult computed, out string error))
            {
                result = computed;
            }
            else
            {
                ReportError(error);
            }
        }

        _layout = result;
        OnPropertyChanged(nameof(Layout));
        OnPropertyChanged(nameof(CanvasSummaryText));
        OnPropertyChanged(nameof(LayoutSummaryText));
        OnPropertyChanged(nameof(CanExport));
    }

    private void NotifyImageDerivedProperties()
    {
        OnPropertyChanged(nameof(HasImages));
        OnPropertyChanged(nameof(ImagesVisibility));
        OnPropertyChanged(nameof(EmptyImagesVisibility));
        OnPropertyChanged(nameof(EmptyPreviewVisibility));
        OnPropertyChanged(nameof(ImageCountText));
        OnPropertyChanged(nameof(CanAddImages));
        OnPropertyChanged(nameof(CanClearImages));
        OnPropertyChanged(nameof(CanExport));
    }

    private static string DescribeFailure(Exception exception)
    {
        if (exception is OutOfMemoryException)
        {
            return "内存不足，请减少图片数量或先缩小图片后再试。";
        }

        if (exception is COMException comException && (uint)comException.HResult == 0x8007000E)
        {
            return "内存不足，请减少图片数量或先缩小图片后再试。";
        }

        return exception.Message;
    }

    private static string FormatPixels(int value) => string.Create(CultureInfo.InvariantCulture, $"{value} px");

    private static int IndexOfLayout(CollageLayoutMode layout)
    {
        for (int i = 0; i < CollageLayoutEngine.AllLayouts.Count; i++)
        {
            if (CollageLayoutEngine.AllLayouts[i] == layout)
            {
                return i;
            }
        }

        return 0;
    }

    private static int IndexOfBackground(CollageBackgroundKind background)
    {
        for (int i = 0; i < CollageLayoutEngine.AllBackgrounds.Count; i++)
        {
            if (CollageLayoutEngine.AllBackgrounds[i] == background)
            {
                return i;
            }
        }

        return 0;
    }

    private static int IndexOfValue(IReadOnlyList<int> values, int value)
    {
        for (int i = 0; i < values.Count; i++)
        {
            if (values[i] == value)
            {
                return i;
            }
        }

        return 0;
    }
}
