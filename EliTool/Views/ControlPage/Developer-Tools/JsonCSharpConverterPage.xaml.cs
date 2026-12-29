using CommunityToolkit.WinUI.Controls;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace EliTool.Views.ControlPage.DeveloperTools;

public sealed partial class JsonCSharpConverterPage : Page
{
    public JsonCSharpConverterViewModel ViewModel
    {
        get;
    }

    public JsonCSharpConverterPage()
    {
        ViewModel = App.GetService<JsonCSharpConverterViewModel>();
        ViewModel.Page = this;
        InitializeComponent();
        CodeTextBox.DataContext = ViewModel;
    }

    private void Segmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Segmented.OnApplyTemplate() updates SelectedIndex before the page is loaded;
        // at that point SelectionChanged's AddedItems vector is not safe to read.
        if (!IsLoaded || sender is not Segmented segmented)
            return;

        ApplyViewMode(segmented.SelectedIndex == 1);
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (ViewModeSegmented.SelectedIndex < 0)
            ViewModeSegmented.SelectedIndex = 0;

        ApplyViewMode(ViewModeSegmented.SelectedIndex == 1);
    }

    private void ApplyViewMode(bool showCSharp)
    {
        if (CodeTextBox is null)
            return;

        CodeTextBox.IsReadOnly = showCSharp;
        if (showCSharp)
            ViewModel.ToCS();
        else
            ViewModel.ToJson();
    }

    private void CopyCS_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
    }
}
