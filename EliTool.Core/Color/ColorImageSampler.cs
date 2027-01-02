namespace EliTool.Core.Color;

/// <summary>
/// 图片取色的纯逻辑：从解码后的 BGRA8 像素缓冲区采样，并在显示坐标（DIP）与源像素坐标之间换算。
/// 页面预览使用 Stretch=Uniform；显示缩放/DPI 已包含在控件的显示宽高里，因此这里只需按显示宽高与像素尺寸做映射。
/// </summary>
public static class ColorImageSampler
{
    public const int BytesPerPixel = 4;

    /// <summary>
    /// 从 BGRA8 缓冲区取一个源像素，返回直通道（非预乘）的 <see cref="RgbaColor"/>。
    /// 像素布局为 B、G、R、A 各一字节，逐行排列，无行填充。
    /// 当 <paramref name="premultipliedAlpha"/> 为 true 时，会按 alpha 反预乘（alpha=0 的颜色记为透明黑）。
    /// 尺寸、索引或缓冲区长度非法时抛 <see cref="ArgumentException"/>。
    /// </summary>
    public static RgbaColor SamplePixel(
        ReadOnlySpan<byte> bgraPixels,
        int width,
        int height,
        int x,
        int y,
        bool premultipliedAlpha = false)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "图片宽度必须大于 0。");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "图片高度必须大于 0。");
        }

        long requiredBytes = (long)width * height * BytesPerPixel;
        if (bgraPixels.Length < requiredBytes)
        {
            throw new ArgumentException("BGRA 像素缓冲区长度不足以容纳指定尺寸的图片。", nameof(bgraPixels));
        }

        if ((uint)x >= (uint)width)
        {
            throw new ArgumentOutOfRangeException(nameof(x), x, "源像素 X 坐标超出图片范围。");
        }

        if ((uint)y >= (uint)height)
        {
            throw new ArgumentOutOfRangeException(nameof(y), y, "源像素 Y 坐标超出图片范围。");
        }

        int offset = (int)(((long)y * width + x) * BytesPerPixel);
        int blue = bgraPixels[offset];
        int green = bgraPixels[offset + 1];
        int red = bgraPixels[offset + 2];
        int alpha = bgraPixels[offset + 3];

        if (premultipliedAlpha && alpha != 255)
        {
            if (alpha == 0)
            {
                return new RgbaColor(0, 0, 0, 0);
            }

            red = Unpremultiply(red, alpha);
            green = Unpremultiply(green, alpha);
            blue = Unpremultiply(blue, alpha);
        }

        return new RgbaColor((byte)red, (byte)green, (byte)blue, (byte)alpha);
    }

    /// <summary>
    /// 把 Stretch=Uniform 预览中的点击位置（相对预览控件的显示坐标）映射为源像素坐标。
    /// 预览左右/上下可能有留边（letterbox），落在留边或显示区域外的点击返回 false；
    /// 右下边界上的点归入最后一个像素，结果始终在 [0, pixelWidth-1] × [0, pixelHeight-1]。
    /// </summary>
    public static bool TryMapDisplayPointToPixel(
        double pointerX,
        double pointerY,
        double displayWidth,
        double displayHeight,
        int pixelWidth,
        int pixelHeight,
        out int pixelX,
        out int pixelY)
    {
        pixelX = 0;
        pixelY = 0;
        if (!TryGetUniformLayout(displayWidth, displayHeight, pixelWidth, pixelHeight,
                out double left, out double top, out double renderedWidth, out double renderedHeight))
        {
            return false;
        }

        if (!double.IsFinite(pointerX) || !double.IsFinite(pointerY))
        {
            return false;
        }

        double localX = pointerX - left;
        double localY = pointerY - top;
        if (localX < 0d || localY < 0d || localX > renderedWidth || localY > renderedHeight)
        {
            return false;
        }

        int x = (int)Math.Floor(localX / renderedWidth * pixelWidth);
        int y = (int)Math.Floor(localY / renderedHeight * pixelHeight);
        pixelX = Math.Clamp(x, 0, pixelWidth - 1);
        pixelY = Math.Clamp(y, 0, pixelHeight - 1);
        return true;
    }

    /// <summary>
    /// 把源像素中心映射回 Stretch=Uniform 预览中的显示坐标（用于放置取色标记）。
    /// 尺寸非法或像素索引越界时返回 false。
    /// </summary>
    public static bool TryMapPixelToDisplay(
        int pixelX,
        int pixelY,
        double displayWidth,
        double displayHeight,
        int pixelWidth,
        int pixelHeight,
        out double centerX,
        out double centerY)
    {
        centerX = 0d;
        centerY = 0d;
        if ((uint)pixelX >= (uint)pixelWidth || (uint)pixelY >= (uint)pixelHeight)
        {
            return false;
        }

        if (!TryGetUniformLayout(displayWidth, displayHeight, pixelWidth, pixelHeight,
                out double left, out double top, out double renderedWidth, out double renderedHeight))
        {
            return false;
        }

        double scaleX = renderedWidth / pixelWidth;
        double scaleY = renderedHeight / pixelHeight;
        centerX = left + (pixelX + 0.5d) * scaleX;
        centerY = top + (pixelY + 0.5d) * scaleY;
        return true;
    }

    private static bool TryGetUniformLayout(
        double displayWidth,
        double displayHeight,
        int pixelWidth,
        int pixelHeight,
        out double left,
        out double top,
        out double renderedWidth,
        out double renderedHeight)
    {
        left = 0d;
        top = 0d;
        renderedWidth = 0d;
        renderedHeight = 0d;
        if (!double.IsFinite(displayWidth) || !double.IsFinite(displayHeight)
            || displayWidth <= 0d || displayHeight <= 0d || pixelWidth <= 0 || pixelHeight <= 0)
        {
            return false;
        }

        double scale = Math.Min(displayWidth / pixelWidth, displayHeight / pixelHeight);
        renderedWidth = pixelWidth * scale;
        renderedHeight = pixelHeight * scale;
        if (!(renderedWidth > 0d) || !(renderedHeight > 0d))
        {
            return false;
        }

        left = (displayWidth - renderedWidth) / 2d;
        top = (displayHeight - renderedHeight) / 2d;
        return true;
    }

    private static int Unpremultiply(int channel, int alpha)
    {
        double straight = Math.Round(channel * 255d / alpha, MidpointRounding.AwayFromZero);
        return (int)Math.Clamp(straight, 0d, 255d);
    }
}
