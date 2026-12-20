using EliTool.Helpers;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace EliTool.Views.ControlPage.SystemTools;

public sealed partial class WindowsExperiencePage : Page
{
    public WindowsExperienceViewModel ViewModel { get; }

    public WindowsExperiencePage()
    {
        ViewModel = App.GetService<WindowsExperienceViewModel>();
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.Refresh();
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Refresh();
        FeedbackBar.IsOpen = false;
    }

    private async void DisableButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WindowsExperienceItemViewModel item })
        {
            await ChangeAsync(item, disable: true);
        }
    }

    private async void EnableButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WindowsExperienceItemViewModel item })
        {
            await ChangeAsync(item, disable: false);
        }
    }

    private async Task ChangeAsync(WindowsExperienceItemViewModel item, bool disable)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = ViewModel.GetConfirmTitle(disable),
            Content = ViewModel.GetConfirmBody(item, disable),
            PrimaryButtonText = "WindowsExperience_ConfirmContinue".GetLocalized(),
            CloseButtonText = "WindowsExperience_ConfirmCancel".GetLocalized(),
            DefaultButton = ContentDialogButton.Close
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        try
        {
            ViewModel.SetDisabled(item, disable);
            FeedbackBar.Title = "WindowsExperience_OperationSucceeded".GetLocalized();
            FeedbackBar.Message = "WindowsExperience_OperationSucceededMessage".GetLocalized();
            FeedbackBar.Severity = InfoBarSeverity.Success;
            FeedbackBar.IsOpen = true;
        }
        catch (Exception exception)
        {
            FeedbackBar.Title = "WindowsExperience_OperationFailed".GetLocalized();
            FeedbackBar.Message = exception.Message;
            FeedbackBar.Severity = InfoBarSeverity.Error;
            FeedbackBar.IsOpen = true;
        }
    }
}
