using System.Globalization;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Helpers;
using EliTool.Models;
using Windows.ApplicationModel;
using Windows.Globalization;

namespace EliTool.ViewModels;

/// <summary>Provides the built-in tool catalog. All tools ship with ETool.</summary>
public partial class MainViewModel : ObservableRecipient
{
    private static ToolCatalog? _catalog;
    private static string? _catalogLanguage;

    public string VersionLabel => $"ETool {typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.1.0"}";

    public ToolCatalog GetCatalog()
    {
        var language = CurrentCatalogLanguage();
        if (_catalog is not null && _catalogLanguage == language) return _catalog;

        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Control", "Info", language, "ControlInfos.json");
        if (!File.Exists(path) && RuntimeHelper.IsMSIX)
        {
            path = Path.Combine(Package.Current.InstalledLocation.Path, "Assets", "Control", "Info", language, "ControlInfos.json");
        }

        if (!File.Exists(path))
        {
            path = Path.Combine(AppContext.BaseDirectory, "Assets", "Control", "Info", "zh-CN", "ControlInfos.json");
        }

        _catalog = JsonSerializer.Deserialize<ToolCatalog>(File.ReadAllText(path), new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? new ToolCatalog();
        _catalogLanguage = language;
        return _catalog;
    }

    private static string CurrentCatalogLanguage()
    {
        var requested = ApplicationLanguages.PrimaryLanguageOverride;
        if (string.IsNullOrWhiteSpace(requested)) requested = CultureInfo.CurrentUICulture.Name;
        return requested.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-US" : "zh-CN";
    }
}
