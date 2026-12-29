using System.Runtime.CompilerServices;
using System.Text.Json;

namespace EliTool.Tests;

public class BuiltInCatalogTests
{
    private static string RepositoryRoot =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, ".."));

    private static string ThisFile([CallerFilePath] string path = "") => path;

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public void LocalizedCatalog_DescribesTheFourBuiltInTools(string culture)
    {
        var catalog = ReadCatalog(culture);
        var tools = catalog.EnumerateArray()
            .SelectMany(group => group.GetProperty("ToolInfos").EnumerateArray())
            .ToArray();

        Assert.Equal(4, tools.Length);
        Assert.All(tools, tool =>
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.GetProperty("Title").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(tool.GetProperty("Subtitle").GetString()));
            Assert.StartsWith("ms-appx:///Assets/", tool.GetProperty("HeaderImage").GetString());
            Assert.StartsWith("EliTool.ViewModels.", tool.GetProperty("PageViewModel").GetString());
        });
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public void EveryCatalogPageKey_HasAPageRegistrationInAppXaml(string culture)
    {
        var routes = ReadCatalog(culture).EnumerateArray()
            .SelectMany(group => group.GetProperty("ToolInfos").EnumerateArray())
            .Select(tool => tool.GetProperty("PageViewModel").GetString()!)
            .ToArray();
        var appCode = File.ReadAllText(Path.Combine(RepositoryRoot, "EliTool", "App.xaml.cs"));

        Assert.Equal(routes.Length, routes.Distinct().Count());
        foreach (var route in routes)
        {
            var viewModelName = route.Split('.').Last();
            Assert.Contains($"AddDependence<{viewModelName},", appCode);
        }
    }

    private static JsonElement ReadCatalog(string culture)
    {
        var path = Path.Combine(RepositoryRoot, "EliTool", "Assets", "Control", "Info", culture, "ControlInfos.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("ToolInfoGroups").Clone();
    }
}
