using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace EliTool.Services;

public enum PictureOutputFormat
{
    Png,
    Jpeg,
    Bmp,
    Tiff
}

public sealed class PictureOutputFormatDefinition
{
    public PictureOutputFormatDefinition(
        PictureOutputFormat format,
        string displayName,
        string fileTypeDisplayName,
        string fileExtension,
        Guid encoderId,
        bool supportsTransparency)
    {
        Format = format;
        DisplayName = displayName;
        FileTypeDisplayName = fileTypeDisplayName;
        FileExtension = fileExtension;
        EncoderId = encoderId;
        SupportsTransparency = supportsTransparency;
    }

    public PictureOutputFormat Format { get; }

    public string DisplayName { get; }

    public string FileTypeDisplayName { get; }

    public string FileExtension { get; }

    public Guid EncoderId { get; }

    public bool SupportsTransparency { get; }
}

public static class PictureOutputFormatCatalog
{
    public static IReadOnlyList<PictureOutputFormatDefinition> All { get; } = new[]
    {
        new PictureOutputFormatDefinition(PictureOutputFormat.Png, "PNG", "PNG 图片", ".png", BitmapEncoder.PngEncoderId, true),
        new PictureOutputFormatDefinition(PictureOutputFormat.Jpeg, "JPEG", "JPEG 图片", ".jpg", BitmapEncoder.JpegEncoderId, false),
        new PictureOutputFormatDefinition(PictureOutputFormat.Bmp, "BMP", "BMP 图片", ".bmp", BitmapEncoder.BmpEncoderId, false),
        new PictureOutputFormatDefinition(PictureOutputFormat.Tiff, "TIFF", "TIFF 图片", ".tiff", BitmapEncoder.TiffEncoderId, true),
    };

    public static PictureOutputFormatDefinition GetByIndex(int index)
        => All[Math.Clamp(index, 0, All.Count - 1)];

    public static PictureOutputFormatDefinition Get(PictureOutputFormat format)
        => format switch
        {
            PictureOutputFormat.Png => All[0],
            PictureOutputFormat.Jpeg => All[1],
            PictureOutputFormat.Bmp => All[2],
            PictureOutputFormat.Tiff => All[3],
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "不支持的图片输出格式。")
        };
}

public sealed class PictureConversionResult
{
    public PictureConversionResult(
        PictureOutputFormatDefinition format,
        uint pixelWidth,
        uint pixelHeight,
        ulong outputBytes)
    {
        Format = format;
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        OutputBytes = outputBytes;
    }

    public PictureOutputFormatDefinition Format { get; }

    public uint PixelWidth { get; }

    public uint PixelHeight { get; }

    public ulong OutputBytes { get; }
}

public static class PictureConversionService
{
    /// <summary>
    /// 解码 <paramref name="sourceStream"/> 中的源图片，并重新编码为 <paramref name="format"/>，
    /// 写入 <paramref name="destinationFile"/>。返回输出尺寸与字节数。
    /// </summary>
    public static async Task<PictureConversionResult> ConvertAsync(
        IRandomAccessStream sourceStream,
        PictureOutputFormat format,
        StorageFile destinationFile)
    {
        ArgumentNullException.ThrowIfNull(sourceStream);
        ArgumentNullException.ThrowIfNull(destinationFile);

        PictureOutputFormatDefinition definition = PictureOutputFormatCatalog.Get(format);

        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(sourceStream);
        uint pixelWidth = decoder.OrientedPixelWidth;
        uint pixelHeight = decoder.OrientedPixelHeight;
        if (pixelWidth == 0 || pixelHeight == 0)
            throw new InvalidDataException("源图片的像素尺寸为 0，无法转换。");

        // 统一解码为 8 位 BGRA、非预乘 alpha；应用 EXIF 方向并转换到 sRGB。
        // 这样后续编码不再依赖源文件的实际编码格式。
        PixelDataProvider pixelDataProvider = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Straight,
            new BitmapTransform(),
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.ColorManageToSRgb);
        byte[] pixels = pixelDataProvider.DetachPixelData();

        ulong expectedByteCount = (ulong)pixelWidth * pixelHeight * 4UL;
        if ((ulong)pixels.Length != expectedByteCount)
            throw new InvalidDataException("解码得到的像素数据长度与图片尺寸不一致。");

        if (!definition.SupportsTransparency)
            FlattenTransparencyOnWhite(pixels);

        double dpiX = double.IsFinite(decoder.DpiX) && decoder.DpiX > 0 ? decoder.DpiX : 96d;
        double dpiY = double.IsFinite(decoder.DpiY) && decoder.DpiY > 0 ? decoder.DpiY : 96d;

        // 先编码到内存：即使编码失败，用户选定的目标文件也尚未被截断。
        using var encodedStream = new InMemoryRandomAccessStream();
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(definition.EncoderId, encodedStream);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            definition.SupportsTransparency ? BitmapAlphaMode.Straight : BitmapAlphaMode.Ignore,
            pixelWidth,
            pixelHeight,
            dpiX,
            dpiY,
            pixels);
        await encoder.FlushAsync();

        ulong outputBytes = encodedStream.Size;
        if (outputBytes == 0)
            throw new InvalidDataException("编码器没有写入任何数据。");

        using (IRandomAccessStream destinationStream = await destinationFile.OpenAsync(FileAccessMode.ReadWrite))
        {
            destinationStream.Size = 0;
            destinationStream.Seek(0);

            using (IInputStream encodedInput = encodedStream.GetInputStreamAt(0))
            {
                await RandomAccessStream.CopyAsync(encodedInput, destinationStream);
            }

            await destinationStream.FlushAsync();
        }

        return new PictureConversionResult(definition, pixelWidth, pixelHeight, outputBytes);
    }

    private static void FlattenTransparencyOnWhite(byte[] bgraPixels)
    {
        // 像素缓冲区为 BGRA8，alpha 为 straight（非预乘）。
        for (int i = 0; i + 3 < bgraPixels.Length; i += 4)
        {
            int alpha = bgraPixels[i + 3];
            if (alpha == 255)
                continue;

            int inverseAlpha = 255 - alpha;
            bgraPixels[i] = (byte)((bgraPixels[i] * alpha + 255 * inverseAlpha + 127) / 255);
            bgraPixels[i + 1] = (byte)((bgraPixels[i + 1] * alpha + 255 * inverseAlpha + 127) / 255);
            bgraPixels[i + 2] = (byte)((bgraPixels[i + 2] * alpha + 255 * inverseAlpha + 127) / 255);
            bgraPixels[i + 3] = 255;
        }
    }
}
