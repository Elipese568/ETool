using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Imaging;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;

namespace EliTool.ViewModels;

/// <summary>
/// 拼图列表中的一张图片：源文件、按 EXIF 方向归一化后的原始像素尺寸、用户旋转角度、
/// 预览位图（最长边 ≤ 1280，导出时会按原文件重新解码）与列表缩略图。
/// 实现 ObservableObject 以便 x:Bind 在旋转/重排后刷新文案。
/// </summary>
public partial class CollageImageItem : ObservableObject
{
    private int _rotationDegrees;
    private int _order;
    private int _pixelWidth;
    private int _pixelHeight;
    private CanvasBitmap _bitmap;

    public CollageImageItem(
        StorageFile file,
        int pixelWidth,
        int pixelHeight,
        CanvasBitmap bitmap,
        BitmapImage thumbnail)
    {
        File = file;
        _pixelWidth = pixelWidth;
        _pixelHeight = pixelHeight;
        _bitmap = bitmap;
        Thumbnail = thumbnail;
    }

    /// <summary>源文件；导出/设备重置后重新解码时使用，不修改该文件。</summary>
    public StorageFile File { get; }

    /// <summary>文件名（含扩展名）。</summary>
    public string Name => File.Name;

    /// <summary>按 EXIF 方向归一化后的原始宽（像素，不含用户旋转）。</summary>
    public int PixelWidth => _pixelWidth;

    /// <summary>按 EXIF 方向归一化后的原始高（像素，不含用户旋转）。</summary>
    public int PixelHeight => _pixelHeight;

    /// <summary>预览位图（由 <see cref="EliTool.Services.CollageRenderer"/> 创建，随条目一起释放）。</summary>
    public CanvasBitmap Bitmap => _bitmap;

    /// <summary>列表缩略图（解码宽度 ≤ 160 像素）。</summary>
    public BitmapImage Thumbnail { get; }

    /// <summary>用户旋转角度：0 / 90 / 180 / 270，顺时针。</summary>
    public int RotationDegrees
    {
        get => _rotationDegrees;
        set
        {
            int normalized = ((value % 360) + 360) % 360;
            normalized -= normalized % 90;
            if (SetProperty(ref _rotationDegrees, normalized))
            {
                OnPropertyChanged(nameof(RotationText));
                OnPropertyChanged(nameof(DetailText));
            }
        }
    }

    /// <summary>从 0 开始的顺序号；由 ViewModel 在添加/移除/重排后统一刷新。</summary>
    public int Order
    {
        get => _order;
        set
        {
            if (SetProperty(ref _order, value))
            {
                OnPropertyChanged(nameof(OrderText));
            }
        }
    }

    /// <summary>面向界面的顺序号（从 1 开始）。</summary>
    public string OrderText => (Order + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>原始尺寸说明。</summary>
    public string SizeText => string.Create(CultureInfo.InvariantCulture, $"{PixelWidth} × {PixelHeight} 像素");

    /// <summary>旋转状态说明。</summary>
    public string RotationText => RotationDegrees == 0 ? "未旋转" : string.Create(CultureInfo.InvariantCulture, $"旋转 {RotationDegrees}°");

    /// <summary>列表第二行：原始尺寸 + 旋转状态（旋转后有效尺寸会变，提示“旋转后 w × h”）。</summary>
    public string DetailText => RotationDegrees == 0
        ? SizeText + " · 未旋转"
        : string.Create(CultureInfo.InvariantCulture, $"{PixelWidth} × {PixelHeight} 像素 · 旋转 {RotationDegrees}°（有效 {EffectiveWidth} × {EffectiveHeight}）");

    /// <summary>旋转后的有效宽（90°/270° 时与高互换）。</summary>
    public int EffectiveWidth => RotationDegrees is 90 or 270 ? PixelHeight : PixelWidth;

    /// <summary>旋转后的有效高。</summary>
    public int EffectiveHeight => RotationDegrees is 90 or 270 ? PixelWidth : PixelHeight;

    /// <summary>转成布局引擎使用的纯数据规格。</summary>
    public CollageImageSpec ToSpec() => new(PixelWidth, PixelHeight, RotationDegrees);

    /// <summary>顺时针旋转 90°（0 → 90 → 180 → 270 → 0）。</summary>
    public void RotateClockwise() => RotationDegrees = (RotationDegrees + 90) % 360;

    /// <summary>图形设备重置后换入重新解码的预览位图并释放旧位图；尺寸变化会一并刷新。</summary>
    public void ReplacePreview(CanvasBitmap bitmap, int pixelWidth, int pixelHeight)
    {
        CanvasBitmap old = _bitmap;
        _bitmap = bitmap;
        _pixelWidth = pixelWidth;
        _pixelHeight = pixelHeight;
        OnPropertyChanged(nameof(Bitmap));
        OnPropertyChanged(nameof(PixelWidth));
        OnPropertyChanged(nameof(PixelHeight));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(DetailText));
        try
        {
            old.Dispose();
        }
        catch
        {
            // 设备已丢失时旧位图可能无法释放，忽略即可。
        }
    }

    /// <summary>释放预览位图（移除条目/清空/页面关闭时调用）；不删除也不修改源文件。</summary>
    public void Dispose()
    {
        CanvasBitmap old = _bitmap;
        try
        {
            old.Dispose();
        }
        catch
        {
            // 设备已丢失时忽略释放异常。
        }
    }
}
