using System.ComponentModel;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace EliTool.Views.ControlPage.DeveloperTools;

public sealed partial class TodoPage : Page
{
    public TodoViewModel ViewModel { get; }

    public TodoPage()
    {
        ViewModel = App.GetService<TodoViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = ViewModel.InitializeAsync();
    }

    private void Page_Loaded(object sender, RoutedEventArgs e) => SyncStatus();

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TodoViewModel.StatusMessage) or nameof(TodoViewModel.StatusKind) or nameof(TodoViewModel.HasStatus))
            SyncStatus();
    }

    private void SyncStatus()
    {
        if (StatusBar is null) return;
        StatusBar.Severity = ViewModel.StatusKind switch
        {
            TodoStatusKind.Error => InfoBarSeverity.Error,
            TodoStatusKind.Success => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };
        StatusBar.Message = ViewModel.StatusMessage;
        StatusBar.IsOpen = ViewModel.HasStatus;
    }

    private void StatusBar_Closed(InfoBar sender, InfoBarClosedEventArgs args) => ViewModel.DismissStatus();

    private void AddList_Click(object sender, RoutedEventArgs e) => _ = ViewModel.AddListAsync();
    private void DeleteList_Click(object sender, RoutedEventArgs e) => _ = ViewModel.DeleteCurrentListAsync();
    private void AddQuick_Click(object sender, RoutedEventArgs e) => _ = ViewModel.AddQuickAsync();
    private void SaveTask_Click(object sender, RoutedEventArgs e) => _ = ViewModel.SaveSelectedTaskAsync();
    private void AddStep_Click(object sender, RoutedEventArgs e) => _ = ViewModel.AddStepAsync();

    private void TaskCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox box && box.DataContext is TodoTaskItem item)
            _ = ViewModel.SetTaskCompletedAsync(item, box.IsChecked == true);
    }

    private void TaskImportant_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is TodoTaskItem item)
            _ = ViewModel.ToggleTaskImportantAsync(item);
    }

    private void TaskDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is TodoTaskItem item)
            _ = ViewModel.DeleteTaskAsync(item);
    }

    private void StepCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox box && box.DataContext is TodoStepItem item)
            _ = ViewModel.SetStepCompletedAsync(item, box.IsChecked == true);
    }

    private void StepDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is TodoStepItem item)
            _ = ViewModel.DeleteStepAsync(item);
    }
}
