using System.Runtime.InteropServices.WindowsRuntime;
using EliTool.Core.Text;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace EliTool.Services;

/// <summary>OCR 语言下拉项：LanguageTag 为空串表示“自动（跟随 Windows 用户语言配置）”。</summary>
public sealed class OcrLanguageOption
{
    public static OcrLanguageOption Automatic { get; } = new(string.Empty, "自动（跟随 Windows 语言设置）");

    public OcrLanguageOption(string languageTag, string displayName)
    {
        LanguageTag = languageTag ?? string.Empty;
        DisplayName = displayName ?? string.Empty;
    }

    /// <summary>BCP-47 语言标记；空串表示自动。</summary>
    public string LanguageTag { get; }

    public string DisplayName { get; }

    public bool IsAutomatic => LanguageTag.Length == 0;

    public override string ToString() => DisplayName;
}

/// <summary>一次 Windows OCR 调用的结果：成功时的逐行文本与位置，失败时的中文错误，或已取消。</summary>
public sealed class OcrRecognitionResult
{
    private OcrRecognitionResult()
    {
    }

    public bool Succeeded { get; private init; }

    public bool WasCancelled { get; private init; }

    /// <summary>失败时的中文错误文案；成功或取消时为空串。</summary>
    public string ErrorMessage { get; private init; } = string.Empty;

    /// <summary>识别出的行（保持引擎顺序），每行带文字与像素位置（相对传给引擎的图片）。</summary>
    public IReadOnlyList<OcrLineSource> Lines { get; private init; } = Array.Empty<OcrLineSource>();

    /// <summary>实际使用的识别语言标记（“自动”解析后的真实语言）。</summary>
    public string LanguageTag { get; private init; } = string.Empty;

    public string LanguageDisplayName { get; private init; } = string.Empty;

    /// <summary>原图像素尺寸（已按 EXIF 方向校正）。</summary>
    public int SourceWidth { get; private init; }

    public int SourceHeight { get; private init; }

    /// <summary>实际送入 OCR 引擎的位图像素尺寸。</summary>
    public int RecognizedWidth { get; private init; }

    public int RecognizedHeight { get; private init; }

    /// <summary>是否为了满足尺寸上限或帮助识别而对图片做了缩放。</summary>
    public bool WasScaled =>
        Succeeded
        && (RecognizedWidth != SourceWidth || RecognizedHeight != SourceHeight);

    public static OcrRecognitionResult Success(
        IReadOnlyList<OcrLineSource> lines,
        string languageTag,
        string languageDisplayName,
        int sourceWidth,
        int sourceHeight,
        int recognizedWidth,
        int recognizedHeight)
    {
        return new OcrRecognitionResult
        {
            Succeeded = true,
            Lines = lines ?? Array.Empty<OcrLineSource>(),
            LanguageTag = languageTag ?? string.Empty,
            LanguageDisplayName = languageDisplayName ?? string.Empty,
            SourceWidth = sourceWidth,
            SourceHeight = sourceHeight,
            RecognizedWidth = recognizedWidth,
            RecognizedHeight = recognizedHeight
        };
    }

    public static OcrRecognitionResult Failure(string errorMessage)
    {
        return new OcrRecognitionResult
        {
            Succeeded = false,
            ErrorMessage = string.IsNullOrWhiteSpace(errorMessage) ? "识别失败，请稍后重试。" : errorMessage
        };
    }

    public static OcrRecognitionResult Cancelled()
    {
        return new OcrRecognitionResult
        {
            Succeeded = false,
            WasCancelled = true
        };
    }
}

/// <summary>
/// 本地 OCR 服务的抽象：列出本机已安装的 Windows OCR 语言，并对图片字节做识别。
/// 实现不联网；ViewModel 通过它调用平台能力，便于替换与隔离 WinRT 依赖。
/// </summary>
public interface IWindowsOcrService
{
    /// <summary>返回下拉项：第一项固定为“自动”，其后是 OcrEngine.AvailableRecognizerLanguages 中的语言。</summary>
    Task<IReadOnlyList<OcrLanguageOption>> GetAvailableLanguagesAsync();

    /// <summary>
    /// 用 Windows.Media.Ocr 识别一张编码图片（PNG/JPG/BMP/GIF/TIFF 等，取决于系统 WIC 解码器）。
    /// 本方法不抛异常：失败返回 <see cref="OcrRecognitionResult.Failure"/>，取消返回
    /// <see cref="OcrRecognitionResult.Cancelled"/>。取消是协作式的（在解码前后与 OCR 完成后检查），
    /// 因为 WinRT OCR 本身没有可取消的接口。
    /// </summary>
    /// <param name="encodedImage">完整的图片文件字节。</param>
    /// <param name="languageTag">BCP-47 标记；null 或空串表示自动（TryCreateFromUserProfileLanguages）。</param>
    Task<OcrRecognitionResult> RecognizeAsync(byte[] encodedImage, string? languageTag, CancellationToken cancellationToken = default);
}

/// <summary>
/// Windows.Media.Ocr 平台服务：负责 WinRT 解码、EXIF 方向校正、尺寸缩放（最长边 4096、小图放大）、
/// OCR 引擎创建与识别，以及本地 OCR 语言列表。只读取传入的图片字节，不写文件、不联网。
/// </summary>
public sealed class WindowsOcrService : IWindowsOcrService
{
    /// <summary>编码图片的字节数上限（64 MB），超过时直接返回中文错误，避免解码大文件占满内存。</summary>
    public const int MaxEncodedImageBytes = 64 * 1024 * 1024;

    /// <summary>原图像素数上限（1 亿像素）。超过时先由用户缩小图片，而不是尝试解码。</summary>
    public const long MaxSourcePixels = 100_000_000;

    public async Task<IReadOnlyList<OcrLanguageOption>> GetAvailableLanguagesAsync()
    {
        return await Task.Run(() =>
        {
            var options = new List<OcrLanguageOption> { OcrLanguageOption.Automatic };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var language in OcrEngine.AvailableRecognizerLanguages)
            {
                var tag = language.LanguageTag;
                if (string.IsNullOrWhiteSpace(tag) || !seen.Add(tag))
                {
                    continue;
                }

                var name = language.DisplayName;
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = language.NativeName;
                }

                if (string.IsNullOrWhiteSpace(name))
                {
                    name = tag;
                }

                options.Add(new OcrLanguageOption(tag, $"{name}（{tag}）"));
            }

            return (IReadOnlyList<OcrLanguageOption>)options;
        }).ConfigureAwait(true);
    }

    public async Task<OcrRecognitionResult> RecognizeAsync(byte[] encodedImage, string? languageTag, CancellationToken cancellationToken = default)
    {
        if (encodedImage is null || encodedImage.Length == 0)
        {
            return OcrRecognitionResult.Failure("图片数据为空，请重新选择或粘贴图片。");
        }

        if (encodedImage.Length > MaxEncodedImageBytes)
        {
            return OcrRecognitionResult.Failure(
                $"图片数据超过 {MaxEncodedImageBytes / (1024 * 1024)} MB 上限，请先缩小或压缩图片。");
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var engine = CreateEngine(languageTag, out var resolvedTag, out var resolvedName, out var engineError);
            if (engine is null)
            {
                return OcrRecognitionResult.Failure(engineError);
            }

            using var randomAccessStream = new MemoryStream(encodedImage, writable: false).AsRandomAccessStream();

            BitmapDecoder decoder;
            try
            {
                decoder = await BitmapDecoder.CreateAsync(randomAccessStream);
            }
            catch (Exception exception)
            {
                return OcrRecognitionResult.Failure(
                    $"无法解码图片：格式不受支持、文件已损坏或缺少系统解码器（{exception.Message}）");
            }

            var orientedWidth = decoder.OrientedPixelWidth;
            var orientedHeight = decoder.OrientedPixelHeight;
            if (orientedWidth == 0 || orientedHeight == 0 || orientedWidth > int.MaxValue || orientedHeight > int.MaxValue)
            {
                return OcrRecognitionResult.Failure("图片的像素尺寸无效，无法识别。");
            }

            var sourceWidth = (int)orientedWidth;
            var sourceHeight = (int)orientedHeight;
            if ((ulong)sourceWidth * (ulong)sourceHeight > (ulong)MaxSourcePixels)
            {
                return OcrRecognitionResult.Failure(
                    $"图片像素过大（{sourceWidth} × {sourceHeight}），超过 {MaxSourcePixels / 1_000_000} 百万像素上限；请先缩小图片后再试。");
            }

            var plan = OcrImageScaler.Plan(sourceWidth, sourceHeight, GetMaxEdge());
            if (!plan.IsValid)
            {
                return OcrRecognitionResult.Failure("图片尺寸无效，无法识别。");
            }

            if (Math.Min(plan.TargetWidth, plan.TargetHeight) < OcrImageScaler.MinimumEngineEdge)
            {
                return OcrRecognitionResult.Failure(
                    $"图片太小（{sourceWidth} × {sourceHeight} 像素），Windows OCR 无法可靠识别。请换用更清晰的图片。");
            }

            SoftwareBitmap softwareBitmap;
            try
            {
                var transform = new BitmapTransform
                {
                    InterpolationMode = BitmapInterpolationMode.Fant,
                    ScaledWidth = (uint)plan.TargetWidth,
                    ScaledHeight = (uint)plan.TargetHeight
                };

                if (plan.NeedsScaling)
                {
                    // Windows 的 BitmapTransform 按未旋转的像素坐标缩放，之后再应用 EXIF 方向：
                    // 90° / 270° 旋转的图片需要交换缩放后的宽高，才能得到计划中的朝向尺寸。
                    if (decoder.OrientedPixelWidth != decoder.PixelWidth)
                    {
                        transform.ScaledWidth = (uint)plan.TargetHeight;
                        transform.ScaledHeight = (uint)plan.TargetWidth;
                    }
                }
                else
                {
                    transform.ScaledWidth = decoder.PixelWidth;
                    transform.ScaledHeight = decoder.PixelHeight;
                }

                softwareBitmap = await decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,
                    transform,
                    ExifOrientationMode.RespectExifOrientation,
                    ColorManagementMode.DoNotColorManage);
            }
            catch (Exception exception)
            {
                return OcrRecognitionResult.Failure(
                    $"无法解码图片：格式不受支持、文件已损坏或缺少系统解码器（{exception.Message}）");
            }

            using (softwareBitmap)
            {
                cancellationToken.ThrowIfCancellationRequested();

                OcrResult ocrResult;
                try
                {
                    ocrResult = await engine.RecognizeAsync(softwareBitmap);
                }
                catch (Exception exception)
                {
                    return OcrRecognitionResult.Failure($"Windows OCR 识别失败：{exception.Message}");
                }

                // WinRT 的 RecognizeAsync 不能中途取消：若用户在识别期间取消，这里丢弃结果。
                cancellationToken.ThrowIfCancellationRequested();

                var lines = new List<OcrLineSource>(ocrResult.Lines.Count);
                foreach (var line in ocrResult.Lines)
                {
                    var bounds = GetLineBounds(line);
                    lines.Add(new OcrLineSource(line.Text, bounds.X, bounds.Y, bounds.Width, bounds.Height));
                }

                return OcrRecognitionResult.Success(
                    lines,
                    resolvedTag,
                    resolvedName,
                    sourceWidth,
                    sourceHeight,
                    (int)softwareBitmap.PixelWidth,
                    (int)softwareBitmap.PixelHeight);
            }
        }
        catch (OperationCanceledException)
        {
            return OcrRecognitionResult.Cancelled();
        }
        catch (Exception exception)
        {
            return OcrRecognitionResult.Failure($"识别失败：{exception.Message}");
        }
    }

    private static OcrEngine? CreateEngine(string? languageTag, out string resolvedTag, out string resolvedName, out string error)
    {
        resolvedTag = string.Empty;
        resolvedName = "自动（跟随 Windows 语言设置）";
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(languageTag))
        {
            OcrEngine? automatic = null;
            try
            {
                automatic = OcrEngine.TryCreateFromUserProfileLanguages();
            }
            catch (Exception exception)
            {
                error = $"无法创建 Windows OCR 引擎：{exception.Message}";
                return null;
            }

            if (automatic is null)
            {
                error = "当前 Windows 用户语言配置中没有可用的 OCR 语言包。请在“设置 → 时间和语言 → 语言和区域”中为目标语言安装“光学字符识别”可选功能，或在下方手动选择已安装的 OCR 语言。";
                return null;
            }

            resolvedTag = automatic.RecognizerLanguage.LanguageTag;
            resolvedName = automatic.RecognizerLanguage.DisplayName;
            return automatic;
        }

        try
        {
            var language = new Language(languageTag.Trim());
            var engine = OcrEngine.TryCreateFromLanguage(language);
            if (engine is null)
            {
                error = $"无法为“{languageTag.Trim()}”创建 OCR 引擎：该语言可能未安装 Windows OCR 语言包。请在“设置 → 时间和语言 → 语言和区域”中安装对应的“光学字符识别”可选功能。";
                return null;
            }

            resolvedTag = engine.RecognizerLanguage.LanguageTag;
            resolvedName = engine.RecognizerLanguage.DisplayName;
            return engine;
        }
        catch (Exception exception)
        {
            error = $"无法为“{languageTag.Trim()}”创建 OCR 引擎：{exception.Message}";
            return null;
        }
    }

    private static int GetMaxEdge()
    {
        try
        {
            var limit = OcrEngine.MaxImageDimension;
            if (limit > 0)
            {
                return (int)Math.Min((uint)OcrImageScaler.DefaultMaxEdge, limit);
            }
        }
        catch (Exception)
        {
            // 读取引擎上限失败时退回文档化的默认上限。
        }

        return OcrImageScaler.DefaultMaxEdge;
    }

    private static Rect GetLineBounds(OcrLine line)
    {
        var left = double.MaxValue;
        var top = double.MaxValue;
        var right = double.MinValue;
        var bottom = double.MinValue;
        var hasBounds = false;

        foreach (var word in line.Words)
        {
            var rect = word.BoundingRect;
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                continue;
            }

            hasBounds = true;
            left = Math.Min(left, rect.X);
            top = Math.Min(top, rect.Y);
            right = Math.Max(right, rect.X + rect.Width);
            bottom = Math.Max(bottom, rect.Y + rect.Height);
        }

        if (!hasBounds)
        {
            return new Rect(0, 0, 0, 0);
        }

        return new Rect(left, top, right - left, bottom - top);
    }
}
