using DocumentViews = EliTool.Views.Document;

using EliTool.Activation;
using EliTool.BasePackage.Contracts.Services;
using EliTool.BasePackage.Services;
using EliTool.Contracts.Services;
using EliTool.Controls;
using EliTool.Core.Contracts.Services;
using EliTool.Core.Services;
using EliTool.Core.Tweaks;
using EliTool.Helpers;
using EliTool.Models;
using EliTool.Services;
using EliTool.ViewModels;
using EliTool.Views;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;


namespace EliTool;

// To learn more about WinUI 3, see https://docs.microsoft.com/windows/apps/winui/winui3/.
public partial class App : Application
{
    // The .NET Generic Host provides dependency injection, configuration, logging, and other services.
    // https://docs.microsoft.com/dotnet/core/extensions/generic-host
    // https://docs.microsoft.com/dotnet/core/extensions/dependency-injection
    // https://docs.microsoft.com/dotnet/core/extensions/configuration
    // https://docs.microsoft.com/dotnet/core/extensions/logging
    public IHost Host
    {
        get;
    }

    public static T GetService<T>()
        where T : class
    {
        if ((App.Current as App)!.Host.Services.GetService(typeof(T)) is not T service)
        {
            throw new ArgumentException($"{typeof(T)} needs to be registered in ConfigureServices within App.xaml.cs.");
        }

        return service;
    }

    public static WindowEx MainWindow { get; } = new MainWindow();

    public static UIElement? AppTitlebar { get; set; }

    public App()
    {
        InitializeComponent();

        Host = Microsoft.Extensions.Hosting.Host.
        CreateDefaultBuilder().
        UseContentRoot(AppContext.BaseDirectory).
        ConfigureServices((context, services) =>
        {
            // Default Activation Handler
            services.AddTransient<ActivationHandler<LaunchActivatedEventArgs>, DefaultActivationHandler>();

            // Other Activation Handlers

            // Services
            services.AddSingleton<ILocalSettingsService, LocalSettingsService>();
            services.AddSingleton<IThemeSelectorService, ThemeSelectorService>();
            services.AddTransient<INavigationViewService, NavigationViewService>();

            services.AddSingleton<IActivationService, ActivationService>();
            services.AddSingleton<IPageService, PageService>();
            services.AddSingleton<INavigationService, NavigationService>();


            // Core Services
            services.AddSingleton<Core.Contracts.Services.IFileService, Core.Services.FileService>();
            services.AddSingleton<IWindowsTweakRegistry, WindowsTweakRegistryService>();

            // Views and ViewModels
            services.AddTransient<WindowsExperienceViewModel>();
            services.AddTransient<Views.ControlPage.SystemTools.WindowsExperiencePage>();
            services.AddTransient<LoadingViewModel>();
            services.AddTransient<LoadingPage>();
            services.AddTransient<SearchResultViewViewModel>();
            services.AddTransient<SearchResultViewPage>();
            services.AddTransient<PictureConverterViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.PictureConverterPage>();
            services.AddTransient<OnOffLineToolsDocumentViewModel>();
            services.AddTransient<DocumentViews.OnOffLineToolsDocumentPage>();
            services.AddTransient<OnlineToolsDocumentViewModel>();
            services.AddTransient<DocumentViews.OnlineToolsDocumentPage>();
            services.AddTransient<OfflineToolsDocumentViewModel>();
            services.AddTransient<DocumentViews.OfflineToolsDocumentPage>();
            services.AddTransient<DocumentOverviewViewModel>();
            services.AddTransient<DocumentOverviewPage>();
            services.AddTransient<NumberConverterViewModel>();
            services.AddTransient<NumberConverterPage>();
            services.AddTransient<TextCleanupViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.TextCleanupPage>();
            services.AddTransient<LineTransformViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.LineTransformPage>();
            services.AddTransient<EncodingJsonViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.EncodingJsonPage>();
            services.AddTransient<TimestampConverterViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.TimestampConverterPage>();
            services.AddTransient<CalculatorViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.CalculatorPage>();
            services.AddTransient<ColorPickerViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.ColorPickerPage>();
            services.AddTransient<ImageToTextViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.ImageToTextPage>();
            services.AddTransient<ImageViewerViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.ImageViewerPage>();
            services.AddTransient<FilePreviewViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.FilePreviewPage>();
            services.AddTransient<FileLockViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.FileLockPage>();
            services.AddTransient<ClipboardWorkbenchViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.ClipboardWorkbenchPage>();
            services.AddTransient<TodoViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.TodoPage>();
            services.AddTransient<CollageViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.CollagePage>();
            services.AddTransient<ImageAnnotateViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.ImageAnnotatePage>();
            services.AddTransient<TranslationLibraryViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.TranslationLibraryPage>();
            services.AddTransient<TranslationCompareViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.TranslationComparePage>();
            services.AddTransient<SnippetSandboxViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.SnippetSandboxPage>();
            services.AddTransient<ChineseScriptViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.ChineseScriptPage>();
            services.AddTransient<FileHashViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.FileHashPage>();
            services.AddTransient<RegexTemplateViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.RegexTemplatePage>();
            services.AddTransient<JsonCSharpConverterViewModel>();
            services.AddTransient<Views.ControlPage.DeveloperTools.JsonCSharpConverterPage> ();
            services.AddTransient<SettingsViewModel>();
            services.AddTransient<SettingsPage>();
            services.AddTransient<MainViewModel>();
            services.AddTransient<MainPage>();
            services.AddTransient<ShellPage>();
            services.AddTransient<ShellViewModel>();
            services.AddTransient<ControlItemTemplate_>();

            // Configuration
            services.Configure<LocalSettingsOptions>(context.Configuration.GetSection(nameof(LocalSettingsOptions)));
        }).
        Build();

        UnhandledException += App_UnhandledException;
    }

    private void RegisteryPages()
    {
        var ser = (PageService)App.GetService<IPageService>();
        ser.AddDependence<MainViewModel, MainPage>();
        ser.AddDependence<SettingsViewModel, SettingsPage>();
        ser.AddDependence<JsonCSharpConverterViewModel, Views.ControlPage.DeveloperTools.JsonCSharpConverterPage>();
        ser.AddDependence<NumberConverterViewModel, NumberConverterPage>();
        ser.AddDependence<TextCleanupViewModel, Views.ControlPage.DeveloperTools.TextCleanupPage>();
        ser.AddDependence<LineTransformViewModel, Views.ControlPage.DeveloperTools.LineTransformPage>();
        ser.AddDependence<EncodingJsonViewModel, Views.ControlPage.DeveloperTools.EncodingJsonPage>();
        ser.AddDependence<TimestampConverterViewModel, Views.ControlPage.DeveloperTools.TimestampConverterPage>();
        ser.AddDependence<CalculatorViewModel, Views.ControlPage.DeveloperTools.CalculatorPage>();
        ser.AddDependence<ColorPickerViewModel, Views.ControlPage.DeveloperTools.ColorPickerPage>();
        ser.AddDependence<ImageToTextViewModel, Views.ControlPage.DeveloperTools.ImageToTextPage>();
        ser.AddDependence<ImageViewerViewModel, Views.ControlPage.DeveloperTools.ImageViewerPage>();
        ser.AddDependence<FilePreviewViewModel, Views.ControlPage.DeveloperTools.FilePreviewPage>();
        ser.AddDependence<FileLockViewModel, Views.ControlPage.DeveloperTools.FileLockPage>();
        ser.AddDependence<ClipboardWorkbenchViewModel, Views.ControlPage.DeveloperTools.ClipboardWorkbenchPage>();
        ser.AddDependence<TodoViewModel, Views.ControlPage.DeveloperTools.TodoPage>();
        ser.AddDependence<CollageViewModel, Views.ControlPage.DeveloperTools.CollagePage>();
        ser.AddDependence<ImageAnnotateViewModel, Views.ControlPage.DeveloperTools.ImageAnnotatePage>();
        ser.AddDependence<TranslationLibraryViewModel, Views.ControlPage.DeveloperTools.TranslationLibraryPage>();
        ser.AddDependence<TranslationCompareViewModel, Views.ControlPage.DeveloperTools.TranslationComparePage>();
        ser.AddDependence<SnippetSandboxViewModel, Views.ControlPage.DeveloperTools.SnippetSandboxPage>();
        ser.AddDependence<ChineseScriptViewModel, Views.ControlPage.DeveloperTools.ChineseScriptPage>();
        ser.AddDependence<FileHashViewModel, Views.ControlPage.DeveloperTools.FileHashPage>();
        ser.AddDependence<RegexTemplateViewModel, Views.ControlPage.DeveloperTools.RegexTemplatePage>();
        ser.AddDependence<DocumentOverviewViewModel, DocumentOverviewPage>();
        ser.AddDependence<OfflineToolsDocumentViewModel, Views.Document.OfflineToolsDocumentPage>();
        ser.AddDependence<OnlineToolsDocumentViewModel, Views.Document.OnlineToolsDocumentPage>();
        ser.AddDependence<OnOffLineToolsDocumentViewModel, Views.Document.OnOffLineToolsDocumentPage>();
        ser.AddDependence<PictureConverterViewModel, Views.ControlPage.DeveloperTools.PictureConverterPage>();
        ser.AddDependence<SearchResultViewViewModel, SearchResultViewPage>();
        ser.AddDependence<LoadingViewModel, LoadingPage>();
        ser.AddDependence<WindowsExperienceViewModel, Views.ControlPage.SystemTools.WindowsExperiencePage>();
    }

    private static void ValidateBuiltInRoutes()
    {
        var pageService = GetService<IPageService>();
        foreach (var tool in GetService<MainViewModel>().GetCatalog().AllTools)
        {
            if (string.IsNullOrWhiteSpace(tool.PageViewModel) || !pageService.HasPage(tool.PageViewModel))
            {
                System.Diagnostics.Debug.WriteLine($"Built-in catalog route is not registered: {tool.Title} -> {tool.PageViewModel ?? "(null)"}");
            }
        }
    }

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "unhandled.log"),
                $"[{DateTimeOffset.Now:O}] {e.Exception}\n");
        }
        catch
        {
            // Logging must never replace the original exception path.
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        base.OnLaunched(args);

        RegisteryPages();
        _ = App.GetService<IActivationService>().ActivateAsync(args);
    }
}
