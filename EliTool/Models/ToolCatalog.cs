using System.Text.Json.Serialization;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace EliTool.Models;

/// <summary>Built-in tool catalog loaded from the localized ControlInfos.json.</summary>
public sealed class ToolCatalog
{
    public int Version { get; set; } = 1;
    public List<ToolGroup> ToolInfoGroups { get; set; } = new();
    public IEnumerable<ToolInfo> AllTools => ToolInfoGroups.SelectMany(group => group.ToolInfos);
}

public sealed class ToolGroup
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string HeaderImage { get; set; } = string.Empty;
    public List<ToolInfo> ToolInfos { get; set; } = new();

    [JsonIgnore]
    public ImageSource? HeaderImageSource => CreateImageSource(HeaderImage);

    internal static ImageSource? CreateImageSource(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        return new BitmapImage(new Uri(path));
    }
}

public sealed class ToolInfo
{
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string HeaderImage { get; set; } = string.Empty;
    public string? PageViewModel { get; set; }

    [JsonIgnore]
    public ImageSource? HeaderImageSource => ToolGroup.CreateImageSource(HeaderImage);
}
