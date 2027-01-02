using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Text;

namespace EliTool.ViewModels;

/// <summary>状态条提示类型，页面据此选择 InfoBar 的 Severity。</summary>
public enum SnippetStatusKind
{
    /// <summary>不显示提示。</summary>
    None,

    /// <summary>温和提示（空模板、没有可复制结果等），不是错误。</summary>
    Hint,

    /// <summary>操作成功（展开、复制、读取剪贴板等）。</summary>
    Success,

    /// <summary>可以继续但需要注意（未知占位符原样保留）。</summary>
    Warning,

    /// <summary>模板过长、日期偏移/格式非法、剪贴板过长、展开结果过长等错误。</summary>
    Error
}

/// <summary>本页内存中的一条样本规则；修改不会写回任何文件。</summary>
public sealed class SnippetSampleItem : ObservableObject
{
    private string _triggerText;
    private string _templateText;

    public SnippetSampleItem(string name, string originalTrigger, string originalTemplate)
    {
        Name = name;
        OriginalTrigger = originalTrigger;
        OriginalTemplate = originalTemplate;
        _triggerText = originalTrigger;
        _templateText = originalTemplate;
    }

    /// <summary>样本名称（仅用于列表展示）。</summary>
    public string Name { get; }

    /// <summary>内置的默认触发词；“恢复当前样本”会回到这个值。</summary>
    public string OriginalTrigger { get; }

    /// <summary>内置的默认模板；“恢复当前样本”会回到这个值。</summary>
    public string OriginalTemplate { get; }

    /// <summary>当前触发词（只作展示，不参与任何匹配）。</summary>
    public string TriggerText
    {
        get => _triggerText;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _triggerText, text))
            {
                OnPropertyChanged(nameof(TriggerDisplayText));
            }
        }
    }

    /// <summary>当前模板；修改后由页面 ViewModel 刷新预览。</summary>
    public string TemplateText
    {
        get => _templateText;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _templateText, text))
            {
                OnPropertyChanged(nameof(TemplatePreviewText));
            }
        }
    }

    /// <summary>列表中显示的触发词；为空时给出占位文字。</summary>
    public string TriggerDisplayText => _triggerText.Length == 0 ? "（空触发词）" : _triggerText;

    /// <summary>列表中显示的模板摘要（折叠为单行并截断到 64 个字符）。</summary>
    public string TemplatePreviewText
    {
        get
        {
            if (_templateText.Length == 0)
            {
                return "（空模板）";
            }

            var singleLine = _templateText.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
            return singleLine.Length > 64 ? singleLine[..64] + "…" : singleLine;
        }
    }
}

/// <summary>
/// 短语模板沙盒页面的交互状态：3 条内置样本、触发词/模板编辑、实时预览、光标位置说明与
/// 手动读取的剪贴板文本。全部展开委托给 <see cref="SnippetTemplateEngine"/>；
/// 本类不读取系统剪贴板（页面只在用户点击按钮时读取并调用 <see cref="SetClipboardText"/>），
/// 不注册热键/键盘监听，不向其它程序输入，也不持久化任何规则。
/// </summary>
public partial class SnippetSandboxViewModel : ObservableRecipient
{
    /// <summary>触发词的最大长度（仅本页编辑框限制，不参与匹配）。</summary>
    public const int MaxTriggerLength = 100;

    private const string ClipboardEmptyInfo =
        "尚未读取剪贴板。点击“读取剪贴板”后，{{clipboard}} 与 {{clipboard_trim}} 才会使用当前内容。";

    private readonly TimeProvider _timeProvider = TimeProvider.System;
    private string _triggerText = string.Empty;
    private string _templateText = string.Empty;
    private int _selectedSampleIndex;
    private string _previewText = string.Empty;
    private string _previewDisplayText = "—";
    private string _cursorInfoText = "—";
    private string _statusMessage = string.Empty;
    private SnippetStatusKind _statusKind = SnippetStatusKind.None;
    private string _clipboardText = string.Empty;
    private int _clipboardByteCount;
    private string _clipboardInfoText = ClipboardEmptyInfo;
    private SnippetExpansionResult? _lastResult;
    private bool _canCopyPreview;

    public SnippetSandboxViewModel()
    {
        Samples = new ObservableCollection<SnippetSampleItem>
        {
            new("日期", ";date", "{{date}}"),
            new("日期时间", ";now", "{{datetime}}"),
            new("致谢", ";thx", "Thanks for your help!")
        };

        LoadSample(0, announce: false);
    }

    /// <summary>3 条内置样本；只保存在本页内存，可编辑触发词与模板。</summary>
    public ObservableCollection<SnippetSampleItem> Samples { get; }

    public string PageTitle => "短语模板沙盒";

    public string PageSubtitle => "手动展开日期、时间、UUID 与剪贴板占位符的模板预览 · 不注册全局热键，不自动输入";

    public string SafetyTitle => "仅在本页手动预览，不监听键盘";

    public string SafetyNote =>
        "这里不安装键盘钩子、不注册全局热键、不监听键入，也不会向其它程序自动输入、粘贴或回删。所有展开都由你在本页编辑或点击触发，只改变本页的预览文本。";

    public string TriggerPlaceholder => "例如 ;date";

    public string TemplatePlaceholder => "例如：今天是 {{date}}，{{cursor}}";

    public string TriggerNote => "触发词只用于标识样本（最多 100 个字符）；本页不会用它拦截键入，也不做触发匹配。";

    public string EditorNote => "修改模板会立即刷新下方预览；点击“展开”可重新取当前时间并生成新的 UUID。";

    public string ClipboardHelpText =>
        "只有点击“读取剪贴板”时才会读取当前剪贴板中的文本（不监听剪贴板变化，也不读取图片或文件）；读取后显示字符数与 UTF-8 字节数。内容可能含敏感信息，仅保存在本页内存。";

    public string DateTimeHelpText =>
        "日期与时间：{{date}} → yyyy-MM-dd；{{date_compact}} → yyyyMMdd；{{date_slash}} → yyyy/MM/dd；{{time}} → HH:mm；{{time_sec}} → HH:mm:ss；{{datetime}} → yyyy-MM-dd HH:mm；{{weekday}} → 中文星期（星期日…星期六）；{{year}} / {{year2}} → 四位 / 两位年份；{{month}} / {{day}} → 两位补零的月 / 日；{{month_num}} / {{day_num}} → 不补零的月 / 日；{{timestamp}} → Unix 秒。";

    public string ContextHelpText =>
        "上下文：{{user}} → 当前 Windows 用户名；{{uuid}} → 每次生成一个新的 UUID v4（小写）；{{clipboard}} / {{clipboard_trim}} → 本页已读取的剪贴板文本 / 去掉首尾空白后的文本（未读取时为空）。";

    public string CursorHelpText =>
        "光标：{{cursor}} → 从结果中移除，并报告 UTF-16 码元偏移（0 起始）；可写多个，全部移除，主光标取第一个。它不会移动系统光标。";

    public string OffsetHelpText =>
        "日期偏移与自定义格式：{{date+7}}、{{date+7d}}、{{date-1d}}，范围 ±36500 天，跨月、跨年、闰年按日历计算；日期类 token 都可加偏移，如 {{weekday+7}}、{{month-30}}。{{date:yyyy年M月d日}}、{{datetime:yyyy-MM-dd HH:mm:ss}}、{{date+7d:yyyy/MM/dd}} 可用 .NET 日期格式字符串自定义（仅 date 与 datetime，最多 64 个字符）。";

    public string RuleHelpText =>
        "规则：token 大小写敏感、花括号内不能有空格（{{ date }} 不识别）；未知占位符（如 {{name}}）与未闭合的 {{ 会原样保留，未知占位符同时给出提示。占位符不会递归展开，剪贴板文本里的 {{date}} 等不会被再次解析。上限：模板 "
        + SnippetTemplateEngine.MaxTemplateLength.ToString("N0", CultureInfo.CurrentCulture)
        + " 字符、展开结果 " + SnippetTemplateEngine.MaxOutputLength.ToString("N0", CultureInfo.CurrentCulture)
        + " 字符、剪贴板文本 " + SnippetTemplateEngine.MaxClipboardLength.ToString("N0", CultureInfo.CurrentCulture)
        + " 字符；超限时给出错误、不产生结果。";

    /// <summary>当前选中的样本下标（0..2）。只读；切换请调用 <see cref="SelectSample"/>。</summary>
    public int SelectedSampleIndex => _selectedSampleIndex;

    /// <summary>当前样本的触发词（可编辑；仅作展示，不参与匹配）。</summary>
    public string TriggerText
    {
        get => _triggerText;
        set
        {
            var text = value ?? string.Empty;
            if (text.Length > MaxTriggerLength)
            {
                text = text[..MaxTriggerLength];
            }

            if (!SetProperty(ref _triggerText, text))
            {
                return;
            }

            OnPropertyChanged(nameof(TriggerLengthText));
            if (CurrentSample is { } sample)
            {
                sample.TriggerText = text;
            }
        }
    }

    /// <summary>当前样本的模板（可编辑；修改后立即刷新预览）。</summary>
    public string TemplateText
    {
        get => _templateText;
        set
        {
            var text = value ?? string.Empty;
            if (!SetProperty(ref _templateText, text))
            {
                return;
            }

            OnPropertyChanged(nameof(TemplateLengthText));
            if (CurrentSample is { } sample)
            {
                sample.TemplateText = text;
            }

            RefreshPreview(announce: false);
        }
    }

    public string TriggerLengthText =>
        _triggerText.Length.ToString("N0", CultureInfo.CurrentCulture) + " / "
        + MaxTriggerLength.ToString("N0", CultureInfo.CurrentCulture) + " 字符";

    /// <summary>模板长度提示；超过引擎上限时明确提示未展开。</summary>
    public string TemplateLengthText
    {
        get
        {
            var current = _templateText.Length.ToString("N0", CultureInfo.CurrentCulture);
            var max = SnippetTemplateEngine.MaxTemplateLength.ToString("N0", CultureInfo.CurrentCulture);
            return _templateText.Length > SnippetTemplateEngine.MaxTemplateLength
                ? current + " / " + max + " 字符 · 超过上限，未展开"
                : current + " / " + max + " 字符";
        }
    }

    /// <summary>展开后的原始文本（已移除 {{cursor}} 标记）；失败或空模板时为空串。</summary>
    public string PreviewText
    {
        get => _previewText;
        private set => SetProperty(ref _previewText, value);
    }

    /// <summary>预览区显示用文本：空文本、仅空白字符与失败状态给出可读的占位文字。</summary>
    public string PreviewDisplayText
    {
        get => _previewDisplayText;
        private set => SetProperty(ref _previewDisplayText, value);
    }

    /// <summary>光标位置说明（UTF-16 偏移，0 起始）；无光标或失败时给出对应说明。</summary>
    public string CursorInfoText
    {
        get => _cursorInfoText;
        private set => SetProperty(ref _cursorInfoText, value);
    }

    /// <summary>当前是否存在可复制的非空展开结果。</summary>
    public bool CanCopyPreview
    {
        get => _canCopyPreview;
        private set => SetProperty(ref _canCopyPreview, value);
    }

    /// <summary>剪贴板读取状态说明；读取后包含字符数、UTF-8 字节数与敏感信息提示。</summary>
    public string ClipboardInfoText
    {
        get => _clipboardInfoText;
        private set => SetProperty(ref _clipboardInfoText, value);
    }

    /// <summary>本页是否保存有已读取的剪贴板文本。</summary>
    public bool HasClipboard => _clipboardText.Length > 0;

    /// <summary>最近一次读取的剪贴板文本的 UTF-8 字节数；未读取时为 0。</summary>
    public int ClipboardByteCount => _clipboardByteCount;

    /// <summary>状态条文案；为空表示不显示状态条。</summary>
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

    public SnippetStatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public bool HasStatus => _statusMessage.Length != 0;

    private SnippetSampleItem? CurrentSample =>
        _selectedSampleIndex >= 0 && _selectedSampleIndex < Samples.Count ? Samples[_selectedSampleIndex] : null;

    /// <summary>选中一条内置样本（越界忽略），把它的触发词/模板载入编辑区并刷新预览。</summary>
    public void SelectSample(int index)
    {
        if (index < 0 || index >= Samples.Count)
        {
            return;
        }

        LoadSample(index, announce: false);
    }

    /// <summary>用户显式点击“展开”：重新取当前本地时间与新的 UUID 并展开。</summary>
    public void Expand()
    {
        RefreshPreview(announce: true);
    }

    /// <summary>清空当前样本的模板（触发词保留）；空模板会给出温和提示。</summary>
    public void ClearTemplate()
    {
        if (_templateText.Length == 0)
        {
            RefreshPreview(announce: false);
            return;
        }

        TemplateText = string.Empty;
    }

    /// <summary>把当前样本的触发词与模板恢复为内置默认值。</summary>
    public void ResetSelectedSample()
    {
        if (CurrentSample is not { } sample)
        {
            return;
        }

        if (string.Equals(_triggerText, sample.OriginalTrigger, StringComparison.Ordinal)
            && string.Equals(_templateText, sample.OriginalTemplate, StringComparison.Ordinal))
        {
            ReportHint("当前样本已经是内置默认值。");
            return;
        }

        _triggerText = sample.OriginalTrigger;
        _templateText = sample.OriginalTemplate;
        sample.TriggerText = _triggerText;
        sample.TemplateText = _templateText;

        OnPropertyChanged(nameof(TriggerText));
        OnPropertyChanged(nameof(TemplateText));
        OnPropertyChanged(nameof(TriggerLengthText));
        OnPropertyChanged(nameof(TemplateLengthText));

        RefreshPreview(announce: false);
        if (_lastResult is { Success: true, HasUnknownTokens: false })
        {
            ReportSuccess("已恢复当前样本的内置默认值。");
        }
    }

    /// <summary>
    /// 由页面在用户点击“读取剪贴板”后调用：只接受传入的文本，不自行访问系统剪贴板。
    /// 超过引擎上限、空文本都会被拒绝并给出提示；已读取的文本只保存在本实例内存中。
    /// </summary>
    public void SetClipboardText(string? text)
    {
        var value = text ?? string.Empty;
        if (value.Length == 0)
        {
            ReportHint("剪贴板中没有文本内容，未更新已读取的文本。");
            return;
        }

        if (value.Length > SnippetTemplateEngine.MaxClipboardLength)
        {
            ReportError(
                "剪贴板文本过长：当前 " + value.Length.ToString("N0", CultureInfo.CurrentCulture)
                + " 个字符，最多支持 " + SnippetTemplateEngine.MaxClipboardLength.ToString("N0", CultureInfo.CurrentCulture)
                + " 个字符，未读取。");
            return;
        }

        _clipboardText = value;
        _clipboardByteCount = Encoding.UTF8.GetByteCount(value);
        OnPropertyChanged(nameof(HasClipboard));
        OnPropertyChanged(nameof(ClipboardByteCount));

        var chars = value.Length.ToString("N0", CultureInfo.CurrentCulture);
        var bytes = _clipboardByteCount.ToString("N0", CultureInfo.CurrentCulture);
        ClipboardInfoText = "已读取剪贴板：" + chars + " 个字符 / " + bytes
            + " 字节（UTF-8）。内容可能含敏感信息，只保存在本页内存，直到点击“清除剪贴板”或离开页面。";

        RefreshPreview(announce: false);

        if (_lastResult is { Success: false, Status: not SnippetExpansionStatus.EmptyTemplate })
        {
            return;
        }

        var summary = "已读取剪贴板：" + chars + " 个字符 / " + bytes + " 字节（UTF-8）。内容可能含敏感信息，仅保存在本页内存。";
        if (_lastResult is { HasUnknownTokens: true })
        {
            ReportWarning(summary + "模板中还有未知占位符 " + string.Join("、", _lastResult.UnknownTokens) + " 将原样保留。");
            return;
        }

        ReportSuccess(summary);
    }

    /// <summary>丢弃本页内存中已读取的剪贴板文本，并刷新预览（模板里的剪贴板占位符随之变为空）。</summary>
    public void ClearClipboard()
    {
        if (_clipboardText.Length == 0)
        {
            ReportHint("本页没有已读取的剪贴板文本。");
            return;
        }

        _clipboardText = string.Empty;
        _clipboardByteCount = 0;
        OnPropertyChanged(nameof(HasClipboard));
        OnPropertyChanged(nameof(ClipboardByteCount));
        ClipboardInfoText = ClipboardEmptyInfo;

        RefreshPreview(announce: false);

        if (_lastResult is { Success: false, Status: not SnippetExpansionStatus.EmptyTemplate })
        {
            return;
        }

        if (_lastResult is { HasUnknownTokens: true })
        {
            ReportWarning("已清除本页保存的剪贴板文本；模板中仍有未知占位符将原样保留。");
            return;
        }

        ReportHint("已清除本页保存的剪贴板文本；{{clipboard}} 与 {{clipboard_trim}} 现在展开为空。");
    }

    /// <summary>取当前可复制的展开文本（不含 {{cursor}} 标记）；失败或空模板时返回空串。</summary>
    public string GetPreviewText() => _lastResult is { Success: true } ? _lastResult.Text : string.Empty;

    public void ReportHint(string message)
    {
        StatusKind = SnippetStatusKind.Hint;
        StatusMessage = message;
    }

    public void ReportSuccess(string message)
    {
        StatusKind = SnippetStatusKind.Success;
        StatusMessage = message;
    }

    public void ReportWarning(string message)
    {
        StatusKind = SnippetStatusKind.Warning;
        StatusMessage = message;
    }

    public void ReportError(string message)
    {
        StatusKind = SnippetStatusKind.Error;
        StatusMessage = message;
    }

    public void DismissStatus()
    {
        StatusKind = SnippetStatusKind.None;
        StatusMessage = string.Empty;
    }

    private void LoadSample(int index, bool announce)
    {
        if (index < 0 || index >= Samples.Count)
        {
            return;
        }

        _selectedSampleIndex = index;
        OnPropertyChanged(nameof(SelectedSampleIndex));

        var sample = Samples[index];
        if (!string.Equals(_triggerText, sample.TriggerText, StringComparison.Ordinal))
        {
            _triggerText = sample.TriggerText;
            OnPropertyChanged(nameof(TriggerText));
            OnPropertyChanged(nameof(TriggerLengthText));
        }

        if (!string.Equals(_templateText, sample.TemplateText, StringComparison.Ordinal))
        {
            _templateText = sample.TemplateText;
            OnPropertyChanged(nameof(TemplateText));
            OnPropertyChanged(nameof(TemplateLengthText));
        }

        RefreshPreview(announce);
    }

    private void RefreshPreview(bool announce)
    {
        var context = SnippetExpansionContext.FromTimeProvider(_timeProvider, Environment.UserName, _clipboardText);
        var result = SnippetTemplateEngine.Expand(_templateText, context);
        _lastResult = result;

        PreviewText = result.Success ? result.Text : string.Empty;
        PreviewDisplayText = result.Success
            ? (result.Text.Length == 0 ? "（空文本）" : (string.IsNullOrWhiteSpace(result.Text) ? "（仅空白字符）" : result.Text))
            : "—";
        CursorInfoText = BuildCursorInfo(result);
        CanCopyPreview = result.Success && result.Text.Length > 0;

        if (result.Status == SnippetExpansionStatus.EmptyTemplate)
        {
            ReportHint("模板为空。输入文字或 {{date}} 等占位符后，这里会自动显示展开预览。");
            return;
        }

        if (!result.Success)
        {
            ReportError(result.ErrorMessage.Length > 0 ? result.ErrorMessage : "无法展开该模板。");
            return;
        }

        if (result.HasUnknownTokens)
        {
            ReportWarning("未知占位符将原样保留：" + string.Join("、", result.UnknownTokens) + "。请检查拼写，或查看下方“可用占位符”。");
            return;
        }

        if (announce)
        {
            ReportSuccess("已展开模板：" + result.Text.Length.ToString("N0", CultureInfo.CurrentCulture) + " 个字符。");
            return;
        }

        DismissStatus();
    }

    private static string BuildCursorInfo(SnippetExpansionResult result)
    {
        if (!result.Success)
        {
            return "—";
        }

        if (!result.HasCursor)
        {
            return "没有 {{cursor}} 占位；展开结果中不含光标标记。";
        }

        var offsets = string.Join("、", result.CursorPositions.Select(position => position.ToString(CultureInfo.InvariantCulture)));
        if (result.CursorPositions.Count == 1)
        {
            return "光标偏移：" + offsets + "（UTF-16 码元，0 起始；即第 "
                + (result.CursorPositions[0] + 1).ToString(CultureInfo.InvariantCulture)
                + " 个位置）。{{cursor}} 占位已从结果中移除；这里只显示位置，不会移动系统光标。";
        }

        return "光标偏移：" + offsets + "（UTF-16 码元，0 起始）；共 "
            + result.CursorPositions.Count.ToString(CultureInfo.InvariantCulture)
            + " 个 {{cursor}} 占位，均已从结果中移除，主光标取第一个。这里只显示位置，不会移动系统光标。";
    }
}
