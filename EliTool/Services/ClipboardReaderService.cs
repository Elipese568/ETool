using System.Runtime.InteropServices.WindowsRuntime;
using EliTool.Core.Productivity;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace EliTool.Services;

/// <summary>一次手动读取剪贴板的结果：最多一个条目，附带提示（Notes）或错误（Error）。</summary>
public sealed class ClipboardReadResult
{
    /// <summary>读取到的条目（没有可读取内容时为 null）。</summary>
    public ClipboardEntry? Entry { get; set; }

    /// <summary>补充提示：例如某个格式超过上限、读取失败后已尝试其它格式等。</summary>
    public List<string> Notes { get; } = new();

    /// <summary>整体失败的原因（无法访问剪贴板等）；成功或“没有内容”时为 null。</summary>
    public string? Error { get; set; }

    /// <summary>是否有条目可加入历史。</summary>
    public bool HasContent => Entry is not null;
}

/// <summary>
/// 系统剪贴板的只读适配：只在调用 <see cref="ReadAsync"/> 的那一刻通过 DataPackageView 读取当前内容。
/// 本类不监听剪贴板变化、不轮询、不注册全局热键、不写剪贴板，也不保存任何内容。
/// 一次读取只生成一个条目，优先级：文件列表 → 图片 → HTML（带纯文本后备）→ 纯文本。
/// 颜色格式暂不支持。
/// </summary>
public sealed class ClipboardReaderService
{
    /// <summary>读取当前系统剪贴板（只调用一次 DataPackageView）。失败通过返回值报告，不向外抛异常。</summary>
    public async Task<ClipboardReadResult> ReadAsync(CancellationToken cancellationToken = default)
    {
        var result = new ClipboardReadResult();
        DataPackageView view;
        try
        {
            view = Clipboard.GetContent();
        }
        catch (Exception exception)
        {
            result.Error = $"无法访问系统剪贴板：{exception.Message}";
            return result;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 1. 文件列表（资源管理器复制的文件）。
            if (view.Contains(StandardDataFormats.StorageItems))
            {
                var fileEntry = await TryReadFilesAsync(view, result, cancellationToken);
                if (fileEntry is not null)
                {
                    result.Entry = fileEntry;
                    return result;
                }
            }

            // 2. 图片（WinRT 位图流，保留原始编码字节）。
            if (view.Contains(StandardDataFormats.Bitmap))
            {
                var imageEntry = await TryReadImageAsync(view, result, cancellationToken);
                if (imageEntry is not null)
                {
                    result.Entry = imageEntry;
                    return result;
                }
            }

            // 3. HTML（CF_HTML 载荷 → 片段 + 纯文本后备）。
            if (view.Contains(StandardDataFormats.Html))
            {
                var htmlEntry = await TryReadHtmlAsync(view, result, cancellationToken);
                if (htmlEntry is not null)
                {
                    result.Entry = htmlEntry;
                    return result;
                }
            }

            // 4. 纯文本。
            if (view.Contains(StandardDataFormats.Text))
            {
                try
                {
                    var text = await view.GetTextAsync();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        if (ClipboardLimits.Utf8ByteCount(text) > ClipboardLimits.MaxTextBytes)
                        {
                            result.Notes.Add("剪贴板文本超过 2 MiB 上限，未加入历史。");
                        }
                        else
                        {
                            result.Entry = ClipboardEntry.CreateText(text);
                        }
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    result.Notes.Add($"读取剪贴板文本失败：{exception.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            result.Error = "读取剪贴板已取消。";
        }
        catch (Exception exception)
        {
            result.Error = $"读取剪贴板失败：{exception.Message}";
        }

        return result;
    }

    private static async Task<ClipboardEntry?> TryReadFilesAsync(
        DataPackageView view,
        ClipboardReadResult result,
        CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<IStorageItem> items = await view.GetStorageItemsAsync();
            var paths = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var withoutPath = 0;
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string? path = null;
                try
                {
                    path = item?.Path;
                }
                catch (Exception)
                {
                    // 个别虚拟文件项读取路径可能抛异常：当作没有本地路径处理，不影响其它项。
                }

                if (string.IsNullOrWhiteSpace(path))
                {
                    withoutPath++;
                    continue;
                }

                if (seen.Add(path))
                {
                    paths.Add(path);
                }
            }

            if (withoutPath > 0)
            {
                result.Notes.Add($"{withoutPath} 个文件项没有本地路径（可能是虚拟项目），已忽略。");
            }

            if (paths.Count == 0)
            {
                return null;
            }

            if (paths.Count > ClipboardLimits.MaxFilePaths)
            {
                result.Notes.Add($"剪贴板文件数量（{paths.Count}）超过 {ClipboardLimits.MaxFilePaths} 个上限，未加入历史。");
                return null;
            }

            return ClipboardEntry.CreateFiles(paths);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            result.Notes.Add($"读取剪贴板文件列表失败：{exception.Message}");
            return null;
        }
    }

    private static async Task<ClipboardEntry?> TryReadImageAsync(
        DataPackageView view,
        ClipboardReadResult result,
        CancellationToken cancellationToken)
    {
        try
        {
            RandomAccessStreamReference? reference = await view.GetBitmapAsync();
            if (reference is null)
            {
                result.Notes.Add("剪贴板里没有可读取的位图数据。");
                return null;
            }

            byte[] bytes;
            using (IRandomAccessStreamWithContentType stream = await reference.OpenReadAsync())
            using (Stream netStream = stream.AsStreamForRead())
            {
                bytes = await ReadBytesWithLimitAsync(netStream, ClipboardLimits.MaxImageBytes, cancellationToken);
            }

            if (bytes.Length == 0)
            {
                result.Notes.Add("剪贴板图片数据为空。");
                return null;
            }

            (int width, int height) = await TryGetImageSizeAsync(bytes);
            if (width <= 0 || height <= 0)
            {
                result.Notes.Add("剪贴板图片无法解码（格式不受支持或数据已损坏），已跳过。");
                return null;
            }

            return ClipboardEntry.CreateImage(bytes, width, height);
        }
        catch (InvalidDataException exception)
        {
            result.Notes.Add(exception.Message);
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            result.Notes.Add($"读取剪贴板图片失败：{exception.Message}");
            return null;
        }
    }

    private static async Task<ClipboardEntry?> TryReadHtmlAsync(
        DataPackageView view,
        ClipboardReadResult result,
        CancellationToken cancellationToken)
    {
        try
        {
            var rawHtml = await view.GetHtmlFormatAsync();
            var html = ClipboardHtmlParser.ExtractFragment(rawHtml);
            if (string.IsNullOrWhiteSpace(html))
            {
                return null;
            }

            if (ClipboardLimits.Utf8ByteCount(html) > ClipboardLimits.MaxHtmlBytes)
            {
                result.Notes.Add("剪贴板 HTML 超过 2 MiB 上限，未按 HTML 保存。");
                return null;
            }

            var plainText = string.Empty;
            if (view.Contains(StandardDataFormats.Text))
            {
                try
                {
                    var text = await view.GetTextAsync();
                    if (ClipboardLimits.Utf8ByteCount(text) <= ClipboardLimits.MaxTextBytes)
                    {
                        plainText = text;
                    }
                    else
                    {
                        result.Notes.Add("剪贴板纯文本后备超过 2 MiB 上限，HTML 条目只保留 HTML 内容。");
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    result.Notes.Add($"读取纯文本后备失败：{exception.Message}");
                }
            }

            return ClipboardEntry.CreateHtml(html, plainText);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            result.Notes.Add($"读取剪贴板 HTML 失败：{exception.Message}");
            return null;
        }
    }

    /// <summary>逐块读取流并检查上限；超限时抛 InvalidDataException（不会把超限内容整体读入内存）。</summary>
    private static async Task<byte[]> ReadBytesWithLimitAsync(Stream source, int maxBytes, CancellationToken cancellationToken)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
            if (read <= 0)
            {
                break;
            }

            if (memory.Length + read > maxBytes)
            {
                throw new InvalidDataException($"剪贴板图片超过 {maxBytes / (1024 * 1024)} MiB 上限，未加入历史。");
            }

            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();
    }

    /// <summary>用 BitmapDecoder 读取图片尺寸（顺带验证能否解码）；失败返回 (0, 0)。</summary>
    private static async Task<(int Width, int Height)> TryGetImageSizeAsync(byte[] bytes)
    {
        try
        {
            using IRandomAccessStream stream = new MemoryStream(bytes, writable: false).AsRandomAccessStream();
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
            return ((int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight);
        }
        catch (Exception)
        {
            return (0, 0);
        }
    }
}
