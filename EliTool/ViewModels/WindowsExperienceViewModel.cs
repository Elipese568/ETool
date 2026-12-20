using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EliTool.Core.Tweaks;
using EliTool.Helpers;
using EliTool.Services;

namespace EliTool.ViewModels;

public sealed class WindowsExperienceGroupViewModel
{
    public string Title { get; }
    public ObservableCollection<WindowsExperienceItemViewModel> Items { get; } = new();

    public WindowsExperienceGroupViewModel(string id)
    {
        Title = $"WindowsExperience_Group_{id}_Title".GetLocalized();
    }
}

public partial class WindowsExperienceItemViewModel : ObservableObject
{
    private readonly WindowsTweakRegistryService _registry;
    private readonly WindowsTweakDefinition _definition;

    public WindowsExperienceItemViewModel(WindowsTweakRegistryService registry, WindowsTweakDefinition definition)
    {
        _registry = registry;
        _definition = definition;

        Title = $"WindowsExperience_Item_{definition.Id}_Title".GetLocalized();
        Description = $"WindowsExperience_Item_{definition.Id}_Description".GetLocalized();
        ValueSummary = string.Format(CultureInfo.CurrentCulture, "WindowsExperience_ValuesCount".GetLocalized(), definition.Values.Count);
        Refresh();
    }

    public string Title { get; }
    public string Description { get; }
    public string ValueSummary { get; }
    public int ValueCount => _definition.Values.Count;
    public string DisableText => "WindowsExperience_Action_Disable".GetLocalized();
    public string EnableText => "WindowsExperience_Action_Enable".GetLocalized();

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private bool _canDisable = true;

    [ObservableProperty]
    private bool _canEnable = true;

    public void Refresh()
    {
        try
        {
            var state = _registry.GetState(_definition);
            StatusText = $"WindowsExperience_Status_{state}".GetLocalized();
            CanDisable = state != WindowsTweakState.AllDisabled;
            CanEnable = state != WindowsTweakState.AllEnabled;
        }
        catch
        {
            StatusText = "WindowsExperience_Status_Error".GetLocalized();
            CanDisable = false;
            CanEnable = false;
        }
    }

    public void SetDisabled(bool disabled)
    {
        _registry.SetDisabled(_definition, disabled);
        Refresh();
    }
}

public partial class WindowsExperienceViewModel : ObservableRecipient
{
    public WindowsExperienceViewModel(WindowsTweakRegistryService registry)
    {
        foreach (var group in WindowsTweakCatalog.Groups)
        {
            var groupViewModel = new WindowsExperienceGroupViewModel(group.Id);
            foreach (var item in group.Items)
            {
                groupViewModel.Items.Add(new WindowsExperienceItemViewModel(registry, item));
            }
            Groups.Add(groupViewModel);
        }
    }

    public ObservableCollection<WindowsExperienceGroupViewModel> Groups { get; } = new();

    public string PageTitle => "WindowsExperience_PageTitle".GetLocalized();
    public string PageSubtitle => "WindowsExperience_PageSubtitle".GetLocalized();
    public string LocalOnlyNote => "WindowsExperience_LocalOnlyNote".GetLocalized();
    public string RestartNote => "WindowsExperience_RestartNote".GetLocalized();
    public string RestoreNote => "WindowsExperience_RestoreNote".GetLocalized();
    public string RefreshText => "WindowsExperience_Refresh".GetLocalized();

    public void Refresh()
    {
        foreach (var item in Groups.SelectMany(group => group.Items))
        {
            item.Refresh();
        }
    }

    public void SetDisabled(WindowsExperienceItemViewModel item, bool disabled)
    {
        item.SetDisabled(disabled);
    }

    public string GetConfirmTitle(bool disable) =>
        (disable ? "WindowsExperience_ConfirmDisableTitle" : "WindowsExperience_ConfirmEnableTitle").GetLocalized();

    public string GetConfirmBody(WindowsExperienceItemViewModel item, bool disable) =>
        string.Format(CultureInfo.CurrentCulture,
            (disable ? "WindowsExperience_ConfirmDisableBody" : "WindowsExperience_ConfirmEnableBody").GetLocalized(),
            item.Title, item.ValueCount);
}
