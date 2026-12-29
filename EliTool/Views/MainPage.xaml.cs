using System.Collections.ObjectModel;
using EliTool.Contracts.Services;
using EliTool.Models;
using EliTool.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace EliTool.Views;

public sealed partial class MainPage : Page
{
    public MainViewModel ViewModel { get; }

    public ObservableCollection<ToolInfo> ControlInfos { get; } = new();

    public MainPage()
    {
        ViewModel = App.GetService<MainViewModel>();
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ShellPage.Instance.NavigationViewControl.Header = null;
        ControlInfos.Clear();
        foreach (var group in ViewModel.GetCatalog().ToolInfoGroups)
        foreach (var tool in group.ToolInfos)
            ControlInfos.Add(tool);

        base.OnNavigatedTo(e);
    }

    private void GridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ToolInfo tool && !string.IsNullOrWhiteSpace(tool.PageViewModel))
        {
            App.GetService<INavigationService>().NavigateTo(tool.PageViewModel);
        }
    }
}
