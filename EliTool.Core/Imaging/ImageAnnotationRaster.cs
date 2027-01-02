namespace EliTool.Core.Imaging;

/// <summary>
/// 马赛克与盒式模糊的纯像素算法。输入是预乘 alpha 的 BGRA8 缓冲区（逐行、无行填充），
/// 输出是所请求区域对应的贴片（宽 = region.Width、高 = region.Height）。
/// 处理只读取区域内与模糊窗口内的源像素，不会修改输入缓冲区。
/// </summary>
public static class ImageAnnotationRaster
{
    public const int BytesPerPixel = 4;

    /// <summary>
    /// 对 <paramref name="region"/> 内的像素做块平均马赛克：每个 blockSize × blockSize 块
    /// （边缘块可能更小）的所有通道取平均（四舍五入），再用该平均色填满整块。
    /// </summary>
    public static byte[] CreateMosaicPatch(
        ReadOnlySpan<byte> sourceBgra,
        int sourceWidth,
        int sourceHeight,
        AnnotationCropRect region,
        int blockSize)
    {
        ValidateSource(sourceBgra, sourceWidth, sourceHeight);
        ValidateRegion(region, sourceWidth, sourceHeight);
        if (blockSize < 1)
        {
            blockSize = 1;
        }

        int width = region.Width;
        int height = region.Height;
        byte[] patch = new byte[checked(width * height * BytesPerPixel)];
        for (int blockY = 0; blockY < height; blockY += blockSize)
        {
            int yEnd = Math.Min(height, blockY + blockSize);
            for (int blockX = 0; blockX < width; blockX += blockSize)
            {
                int xEnd = Math.Min(width, blockX + blockSize);
                long sumB = 0;
                long sumG = 0;
                long sumR = 0;
                long sumA = 0;
                long count = 0;
                for (int y = blockY; y < yEnd; y++)
                {
                    int sourceRow = ((region.Y + y) * sourceWidth) + region.X;
                    for (int x = blockX; x < xEnd; x++)
                    {
                        int offset = (sourceRow + x) * BytesPerPixel;
                        sumB += sourceBgra[offset];
                        sumG += sourceBgra[offset + 1];
                        sumR += sourceBgra[offset + 2];
                        sumA += sourceBgra[offset + 3];
                        count++;
                    }
                }

                byte blue = (byte)((sumB + (count / 2)) / count);
                byte green = (byte)((sumG + (count / 2)) / count);
                byte red = (byte)((sumR + (count / 2)) / count);
                byte alpha = (byte)((sumA + (count / 2)) / count);
                for (int y = blockY; y < yEnd; y++)
                {
                    for (int x = blockX; x < xEnd; x++)
                    {
                        int offset = ((y * width) + x) * BytesPerPixel;
                        patch[offset] = blue;
                        patch[offset + 1] = green;
                        patch[offset + 2] = red;
                        patch[offset + 3] = alpha;
                    }
                }
            }
        }

        return patch;
    }

    /// <summary>
    /// 对 <paramref name="region"/> 内的像素做盒式模糊（半径 radius 像素，窗口在区域边缘处夹取），
    /// 横、纵两个方向各做一次滑动窗口平均（四舍五入）。radius ≤ 0 时返回区域原样副本。
    /// </summary>
    public static byte[] CreateBlurPatch(
        ReadOnlySpan<byte> sourceBgra,
        int sourceWidth,
        int sourceHeight,
        AnnotationCropRect region,
        int radius)
    {
        ValidateSource(sourceBgra, sourceWidth, sourceHeight);
        ValidateRegion(region, sourceWidth, sourceHeight);
        int width = region.Width;
        int height = region.Height;
        byte[] patch = new byte[checked(width * height * BytesPerPixel)];
        if (radius <= 0)
        {
            for (int y = 0; y < height; y++)
            {
                int sourceStart = (((region.Y + y) * sourceWidth) + region.X) * BytesPerPixel;
                sourceBgra.Slice(sourceStart, width * BytesPerPixel).CopyTo(patch.AsSpan(y * width * BytesPerPixel, width * BytesPerPixel));
            }

            return patch;
        }

        radius = Math.Min(radius, 64);
        byte[] horizontal = new byte[width * height * BytesPerPixel];
        int window = (radius * 2) + 1;

        // 横向滑动窗口：窗口在 [0, width-1] 内夹取（边缘像素被重复计入），与直接求和的盒式模糊等价。
        for (int channel = 0; channel < BytesPerPixel; channel++)
        {
            for (int y = 0; y < height; y++)
            {
                int sourceRow = (((region.Y + y) * sourceWidth) + region.X) * BytesPerPixel;
                int horizontalRow = y * width * BytesPerPixel;
                int sum = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int index = Math.Clamp(k, 0, width - 1);
                    sum += sourceBgra[sourceRow + (index * BytesPerPixel) + channel];
                }

                for (int x = 0; x < width; x++)
                {
                    horizontal[horizontalRow + (x * BytesPerPixel) + channel] = (byte)((sum + (window / 2)) / window);
                    int removeIndex = Math.Max(0, x - radius);
                    int addIndex = Math.Min(width - 1, x + radius + 1);
                    sum += sourceBgra[sourceRow + (addIndex * BytesPerPixel) + channel]
                        - sourceBgra[sourceRow + (removeIndex * BytesPerPixel) + channel];
                }
            }
        }

        // 纵向滑动窗口：在横向结果上再做一次，边缘同样夹取。
        for (int channel = 0; channel < BytesPerPixel; channel++)
        {
            for (int x = 0; x < width; x++)
            {
                int sum = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int index = Math.Clamp(k, 0, height - 1);
                    sum += horizontal[((index * width) + x) * BytesPerPixel + channel];
                }

                for (int y = 0; y < height; y++)
                {
                    patch[((y * width) + x) * BytesPerPixel + channel] = (byte)((sum + (window / 2)) / window);
                    int removeIndex = Math.Max(0, y - radius);
                    int addIndex = Math.Min(height - 1, y + radius + 1);
                    sum += horizontal[((addIndex * width) + x) * BytesPerPixel + channel]
                        - horizontal[((removeIndex * width) + x) * BytesPerPixel + channel];
                }
            }
        }

        return patch;
    }

    private static void ValidateSource(ReadOnlySpan<byte> sourceBgra, int sourceWidth, int sourceHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceWidth), "源图片宽高必须大于 0。");
        }

        long required = (long)sourceWidth * sourceHeight * BytesPerPixel;
        if (sourceBgra.Length < required)
        {
            throw new ArgumentException("BGRA 像素缓冲区长度不足以容纳指定尺寸的图片。", nameof(sourceBgra));
        }
    }

    private static void ValidateRegion(AnnotationCropRect region, int sourceWidth, int sourceHeight)
    {
        if (region.IsEmpty)
        {
            throw new ArgumentException("像素处理区域不能为空。", nameof(region));
        }

        if (region.X < 0 || region.Y < 0 || (long)region.X + region.Width > sourceWidth || (long)region.Y + region.Height > sourceHeight)
        {
            throw new ArgumentOutOfRangeException(nameof(region), "像素处理区域超出了源图片范围。");
        }
    }
}
