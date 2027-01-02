using EliTool.Core.Productivity;
using Microsoft.UI.Xaml;

namespace EliTool.ViewModels;

/// <summary>
/// 历史列表里的一行：包装 Core 的 <see cref="ClipboardEntry"/> 并提供 XAML 可直接绑定的展示属性。
/// 每次刷新都会重建（置顶/编辑后展示随之更新），本身不持有任何剪贴板或文件状态。
/// </summary>
public sealed class ClipboardEntryItem
{
    public ClipboardEntryItem(ClipboardEntry entry)
    {
        Entry = entry;
    }

    /// <summary>被包装的 Core 条目。</summary>
    public ClipboardEntry Entry { get; }

    /// <summary>条目 Id。</summary>
    public string Id => Entry.Id;

    /// <summary>类型短标签：文本 / HTML / 图片 / 文件。</summary>
    public string KindLabel => ClipboardEntryDisplay.GetKindLabel(Entry.Kind);

    /// <summary>单行预览（折叠空白、截断到 200 字符）。</summary>
    public string PreviewText => ClipboardEntryDisplay.GetPreview(Entry);

    /// <summary>内容大小文本（B / KiB / MiB）。</summary>
    public string SizeText => ClipboardEntryDisplay.GetSizeText(Entry);

    /// <summary>读取时间的本地格式文本。</summary>
    public string CreatedAtText => ClipboardEntryDisplay.FormatCreatedAt(Entry.CreatedAt);

    /// <summary>置顶标记的可见性。</summary>
    public Visibility PinnedVisibility => Entry.IsPinned ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>“已编辑”标记的可见性。</summary>
    public Visibility EditedVisibility => Entry.IsEdited ? Visibility.Visible : Visibility.Collapsed;
}
