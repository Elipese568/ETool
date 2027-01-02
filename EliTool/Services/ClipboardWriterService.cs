using System.Runtime.InteropServices.WindowsRuntime;
using EliTool.Core.Productivity;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

namespace EliTool.Services;

/// <summary>写剪贴板的结果；失败不抛异常，由调用方显示 Message。</summary>
public sealed record ClipboardWriteResult(bool Success, string Message);

/// <summary>
/// 系统剪贴板的写入适配：只在用户点击“复制”/“合并并复制”时把给定内容写回剪贴板。
/// 不读取剪贴板、不监听变化、不注册热键。图片条目需要保留位图流，实例随页面存活。
/// </summary>
public sealed class ClipboardWriterService
{
    private IRandomAccessStream? _retainedBitmapStream;

    /// <summary>把纯文本（可选同时写入 HTML 格式）复制到剪贴板。</summary>
    public ClipboardWriteResult CopyText(string? text, string? html = null)
    {
        try
        {
            var hasText = !string.IsNullOrEmpty(text);
            var hasHtml = !string.IsNullOrEmpty(html);
            if (!hasText && !hasHtml)
            {
                return new ClipboardWriteResult(false, "没有可复制的文本。");
            }

            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            if (hasText)
            {
                package.SetText(text!);
            }

            if (hasHtml)
            {
                package.SetHtmlFormat(HtmlFormatHelper.CreateHtmlFormat(html!));
            }

            Clipboard.SetContent(package);
            TryFlush();
            return new ClipboardWriteResult(
                true,
                hasHtml ? "已复制到剪贴板（同时写入 HTML 与纯文本格式）。" : "已复制文本到剪贴板。");
        }
        catch (Exception exception)
        {
            return new ClipboardWriteResult(false, $"复制到剪贴板失败：{exception.Message}");
        }
    }

    /// <summary>把一个历史条目复制回剪贴板（文本 / HTML / 图片 / 文件路径文本）。失败不抛异常。</summary>
    public async Task<ClipboardWriteResult> CopyEntryAsync(ClipboardEntry? entry)
    {
        if (entry is null)
        {
            return new ClipboardWriteResult(false, "没有选中可复制的条目。");
        }

        try
        {
            switch (entry.Kind)
            {
                case ClipboardEntryKind.Text:
                    if (string.IsNullOrEmpty(entry.Text))
                    {
                        return new ClipboardWriteResult(false, "这条文本条目没有内容可复制。");
                    }

                    return CopyText(entry.Text);
                case ClipboardEntryKind.Html:
                    if (string.IsNullOrEmpty(entry.Html) && string.IsNullOrEmpty(entry.Text))
                    {
                        return new ClipboardWriteResult(false, "这条 HTML 条目没有内容可复制。");
                    }

                    return CopyText(entry.Text, string.IsNullOrEmpty(entry.Html) ? null : entry.Html);
                case ClipboardEntryKind.Files:
                    var paths = entry.FilePaths ?? new List<string>();
                    if (paths.Count == 0)
                    {
                        return new ClipboardWriteResult(false, "这条文件条目没有路径可复制。");
                    }

                    var copied = CopyText(string.Join(Environment.NewLine, paths));
                    return copied.Success
                        ? new ClipboardWriteResult(true, $"已将 {paths.Count} 个文件路径作为文本复制（每行一个路径）。")
                        : copied;
                case ClipboardEntryKind.Image:
                    return await CopyImageAsync(entry);
                default:
                    return new ClipboardWriteResult(false, "不支持复制这种类型的条目。");
            }
        }
        catch (Exception exception)
        {
            return new ClipboardWriteResult(false, $"复制到剪贴板失败：{exception.Message}");
        }
    }

    private async Task<ClipboardWriteResult> CopyImageAsync(ClipboardEntry entry)
    {
        var bytes = entry.ImageBytes;
        if (bytes is null || bytes.Length == 0)
        {
            return new ClipboardWriteResult(false, "这条图片条目没有图片数据可复制。");
        }

        var stream = new InMemoryRandomAccessStream();
        try
        {
            await stream.WriteAsync(bytes.AsBuffer());
            await stream.FlushAsync();
            stream.Seek(0);

            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
            Clipboard.SetContent(package);
            TryFlush();
        }
        catch
        {
            stream.Dispose();
            throw;
        }

        var previous = _retainedBitmapStream;
        _retainedBitmapStream = stream;
        try
        {
            previous?.Dispose();
        }
        catch (Exception)
        {
            // 旧剪贴板流释放失败不影响本次结果。
        }

        var size = entry.ImageWidth > 0 && entry.ImageHeight > 0
            ? $"（{entry.ImageWidth} × {entry.ImageHeight} 像素）"
            : string.Empty;
        return new ClipboardWriteResult(true, $"已复制图片{size}到剪贴板。");
    }

    /// <summary>让剪贴板内容在本应用退出后仍可粘贴；失败不影响已经写入的内容。</summary>
    private static void TryFlush()
    {
        try
        {
            Clipboard.Flush();
        }
        catch (Exception)
        {
        }
    }
}
