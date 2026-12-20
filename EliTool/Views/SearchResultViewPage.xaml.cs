using System.Collections.ObjectModel;
using EliTool.Contracts.Services;
using EliTool.Helpers;
using EliTool.Models;
using EliTool.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace EliTool.Views;

public sealed class SearchGroup
{
    public ObservableCollection<ToolInfo> Items { get; set; } = new();
    public string Title { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;

    public ObservableCollection<ToolInfo> GetItems() => Items;
}

public sealed partial class SearchResultViewPage : Page
{
    public SearchResultViewViewModel ViewModel { get; }

    public static SearchResultViewPage Instance { get; private set; } = null!;

    public SearchResultViewPage()
    {
        ViewModel = App.GetService<SearchResultViewViewModel>();
        InitializeComponent();
        Instance = this;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ShellPage.Instance.NavigationViewControl.Header = null;
        ViewModel.Groups = (ObservableCollection<SearchGroup>)e.Parameter;
        base.OnNavigatedTo(e);
    }

    public ObservableCollection<ToolInfo> GetControlInfo(string id)
    {
        var result = new ObservableCollection<ToolInfo>();
        if (id == "all")
        {
            foreach (var group in ViewModel.Groups)
            foreach (var item in group.GetItems())
                result.Add(item);
        }
        else
        {
            foreach (var group in ViewModel.Groups.Where(group => group.Id == id))
            foreach (var item in group.GetItems())
                result.Add(item);
        }

        return result;
    }

    private void GridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ToolInfo item && !string.IsNullOrWhiteSpace(item.PageViewModel))
        {
            App.GetService<INavigationService>().NavigateTo(item.PageViewModel);
        }
    }

    private void GridViewControl_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (NavigationControl.SelectedItem is SearchGroup group)
        {
            GridViewControl.ItemsSource = GetControlInfo(group.Id);
        }
    }

    public void ReAddAllItem()
    {
        if (ViewModel.Groups.Count > 0 && ViewModel.Groups[0].Id != "all")
        {
            ViewModel.Groups.Insert(0, new()
            {
                Id = "all",
                Title = "All".GetLocalized("SearchResultViewPage")
            });
        }
    }

    private void Page_Loaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        ReAddAllItem();
    }
}
