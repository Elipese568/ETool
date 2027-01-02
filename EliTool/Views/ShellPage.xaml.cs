using System.Collections.ObjectModel;

using EliTool.Contracts.Services;
using EliTool.Helpers;
using EliTool.Models;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Storage;
using Windows.System;

namespace EliTool.Views;

// TODO: Update NavigationViewItem titles and icons in ShellPage.xaml.
public sealed partial class ShellPage : Page
{
    public ShellViewModel ViewModel { get; }

    public NavigationView NavigationControlProperty => NavigationViewControl;

    public static ShellPage Instance { get; private set; } = null!;

    public const string DarkBackgroundGradientSettingKey = "AuroraDarkBackgroundGradient";

    private bool _catalogMenuInitialized;
    private bool _darkBackgroundGradientEnabled;

    public ShellPage()
    {
        ViewModel = App.GetService<ShellViewModel>();
        InitializeComponent();

        ViewModel.NavigationService.Frame = NavigationFrame;
        ViewModel.NavigationViewService.Initialize(NavigationViewControl);

        // A custom title bar is required for full window theme and Mica support.
        // https://docs.microsoft.com/windows/apps/develop/title-bar?tabs=winui3#full-customization
        App.MainWindow.ExtendsContentIntoTitleBar = true;
        App.MainWindow.SetTitleBar(AppTitleBar);
        App.MainWindow.Activated += MainWindow_Activated;
        AppTitleBarText.Text = "AppDisplayName".GetLocalized();
        ActualThemeChanged += ShellPage_ActualThemeChanged;
        Instance = this;
        _darkBackgroundGradientEnabled = ReadDarkBackgroundGradientSetting();
        UpdateAuroraGlowVisibility();
    }

    private void ShellPage_ActualThemeChanged(FrameworkElement sender, object args) => UpdateAuroraGlowVisibility();

    /// <summary>从设置页即时应用深色背景光晕开关；只有深色主题且开关开启才显示。</summary>
    public void SetDarkBackgroundGradientEnabled(bool enabled)
    {
        _darkBackgroundGradientEnabled = enabled;
        UpdateAuroraGlowVisibility();
    }

    private static bool ReadDarkBackgroundGradientSetting()
    {
        try
        {
            return ApplicationData.Current.LocalSettings.Values.TryGetValue(DarkBackgroundGradientSettingKey, out var value)
                   && value is bool enabled && enabled;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void UpdateAuroraGlowVisibility()
    {
        var visible = _darkBackgroundGradientEnabled && ActualTheme == ElementTheme.Dark;
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (AuroraGlowPrimary is not null) AuroraGlowPrimary.Visibility = visibility;
        if (AuroraGlowSecondary is not null) AuroraGlowSecondary.Visibility = visibility;
    }

    private void OnLoaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        TitleBarHelper.UpdateTitleBar(RequestedTheme);

        KeyboardAccelerators.Add(BuildKeyboardAccelerator(VirtualKey.Left, VirtualKeyModifiers.Menu));
        KeyboardAccelerators.Add(BuildKeyboardAccelerator(VirtualKey.GoBack));

        NavigationViewControl.Header = null;
        AddCatalogToNavigation();
        _darkBackgroundGradientEnabled = ReadDarkBackgroundGradientSetting();
        UpdateAuroraGlowVisibility();
    }

    private void AddCatalogToNavigation()
    {
        if (_catalogMenuInitialized) return;
        _catalogMenuInitialized = true;

        var catalog = App.GetService<MainViewModel>().GetCatalog();
        foreach (var group in catalog.ToolInfoGroups)
        {
            var groupItem = new NavigationViewItem
            {
                Content = group.Title,
                Name = group.Id
            };

            var groupImage = group.HeaderImageSource;
            if (groupImage is not null) groupItem.Icon = new ImageIcon { Source = groupImage };

            foreach (var tool in group.ToolInfos)
            {
                if (string.IsNullOrWhiteSpace(tool.PageViewModel)) continue;

                var childItem = new NavigationViewItem
                {
                    Content = tool.Title,
                    Tag = group.Id
                };
                var toolImage = tool.HeaderImageSource;
                if (toolImage is not null) childItem.Icon = new ImageIcon { Source = toolImage };

                NavigationHelper.SetNavigateTo(childItem, tool.PageViewModel);
                groupItem.MenuItems.Add(childItem);
            }

            if (groupItem.MenuItems.Count > 0)
            {
                groupItem.IsExpanded = true;
                NavigationViewControl.MenuItems.Add(groupItem);
            }
        }
    }

    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        var resource = args.WindowActivationState == WindowActivationState.Deactivated ? "WindowCaptionForegroundDisabled" : "WindowCaptionForeground";

        AppTitleBarText.Foreground = (SolidColorBrush)App.Current.Resources[resource];
        App.AppTitlebar = AppTitleBarText as UIElement;
    }

    private void NavigationViewControl_DisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args)
    {
        AppTitleBar.Margin = new Thickness()
        {
            Left = sender.CompactPaneLength * (sender.DisplayMode == NavigationViewDisplayMode.Minimal ? 2 : 1),
            Top = AppTitleBar.Margin.Top,
            Right = AppTitleBar.Margin.Right,
            Bottom = AppTitleBar.Margin.Bottom
        };
    }

    private static KeyboardAccelerator BuildKeyboardAccelerator(VirtualKey key, VirtualKeyModifiers? modifiers = null)
    {
        var keyboardAccelerator = new KeyboardAccelerator() { Key = key };

        if (modifiers.HasValue)
        {
            keyboardAccelerator.Modifiers = modifiers.Value;
        }

        keyboardAccelerator.Invoked += OnKeyboardAcceleratorInvoked;

        return keyboardAccelerator;
    }

    private static void OnKeyboardAcceleratorInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        var navigationService = App.GetService<INavigationService>();
        var result = navigationService.GoBack();
        args.Handled = result;
    }

    private void NavigationViewControl_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag &&
            sender.FindName(tag) is NavigationViewItem groupItem)
        {
            groupItem.IsExpanded = true;
        }
    }

    private void AutoSuggestBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is null)
        {
            var groups = new ObservableCollection<SearchGroup>();
            var query = args.QueryText.Trim();

            foreach (var group in App.GetService<MainViewModel>().GetCatalog().ToolInfoGroups)
            {
                var items = group.ToolInfos.Where(item => Matches(item, query)).ToList();
                if (items.Count == 0) continue;

                groups.Add(new SearchGroup
                {
                    Id = group.Id,
                    Title = group.Title,
                    Items = new ObservableCollection<ToolInfo>(items)
                });
            }

            App.GetService<INavigationService>().NavigateTo("EliTool.ViewModels.SearchResultViewViewModel", groups);
        }
        else if (args.ChosenSuggestion is ToolInfo item && !string.IsNullOrWhiteSpace(item.PageViewModel))
        {
            App.GetService<INavigationService>().NavigateTo(item.PageViewModel);
        }
    }

    private void AutoSuggestBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;

        var query = sender.Text.Trim();
        var result = App.GetService<MainViewModel>().GetCatalog().AllTools
            .Where(item => Matches(item, query))
            .ToList();

        if (result.Count == 0)
        {
            result.Add(new ToolInfo
            {
                Title = "没有结果",
                HeaderImage = "ms-appx:///Assets/NoDark.png",
                PageViewModel = null
            });
        }

        sender.ItemsSource = result;
    }

    private static bool Matches(ToolInfo tool, string query)
    {
        return tool.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               tool.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private DataTemplate GetItemTemplate()
    {
        return (DataTemplate)CommunityToolkit.WinUI.FrameworkElementExtensions.FindResource(this, Enum.GetName(typeof(Core.Common.SearchItemType), ApplicationData.Current.LocalSettings.Values["SearchItem"] ?? 0) + "-SearchItem");
    }
}
