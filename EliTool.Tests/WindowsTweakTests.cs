using EliTool.Core.Tweaks;

namespace EliTool.Tests;

public class WindowsTweakCatalogTests
{
    [Fact]
    public void Catalog_HasNineUniqueTweaksAndTwelveValues()
    {
        var all = WindowsTweakCatalog.All.ToArray();

        Assert.Equal(3, WindowsTweakCatalog.Groups.Count);
        Assert.Equal(9, all.Length);
        Assert.Equal(9, all.Select(item => item.Id).Distinct().Count());
        Assert.Equal(12, all.Sum(item => item.Values.Count));
        Assert.All(all, item => Assert.NotEmpty(item.Values));
        Assert.All(all, item => Assert.All(item.Values, value => Assert.False(string.IsNullOrWhiteSpace(value.SubKey))));
        Assert.All(all, item => Assert.All(item.Values, value => Assert.False(string.IsNullOrWhiteSpace(value.ValueName))));
    }

    [Fact]
    public void Catalog_KeepsTheExactWorkaroundDaemonRegistryTargets()
    {
        var actual = WindowsTweakCatalog.All
            .SelectMany(item => item.Values.Select(value => $"{item.Id}|{value.SubKey}|{value.ValueName}"))
            .OrderBy(value => value)
            .ToArray();

        string[] expected =
        {
            "ExplorerSyncNotifications|Explorer\\Advanced|ShowSyncProviderNotifications",
            "StartRecommendations|Explorer\\Advanced|Start_IrisRecommendations",
            "LockScreenSuggestions|ContentDeliveryManager|RotatingLockScreenOverlayEnabled",
            "LockScreenSuggestions|ContentDeliveryManager|SubscribedContent-338387Enabled",
            "SettingsRecommendations|ContentDeliveryManager|SubscribedContent-338393Enabled",
            "SettingsRecommendations|ContentDeliveryManager|SubscribedContent-353694Enabled",
            "SettingsRecommendations|ContentDeliveryManager|SubscribedContent-353696Enabled",
            "GeneralTips|ContentDeliveryManager|SubscribedContent-338389Enabled",
            "FinishSetupSuggestions|UserProfileEngagement|ScoobeSystemSettingEnabled",
            "WelcomeExperience|ContentDeliveryManager|SubscribedContent-310093Enabled",
            "PersonalizedAds|AdvertisingInfo|Enabled",
            "TailoredExperiences|Privacy|TailoredExperiencesWithDiagnosticDataEnabled"
        };

        Assert.Equal(expected.OrderBy(value => value), actual);
    }
}

public class WindowsTweakStateResolverTests
{
    [Fact]
    public void AllZero_IsAllDisabled() =>
        Assert.Equal(WindowsTweakState.AllDisabled, WindowsTweakStateResolver.Resolve(new[] { WindowsRegistryValueState.Disabled, WindowsRegistryValueState.Disabled }));

    [Fact]
    public void AllOne_IsAllEnabled() =>
        Assert.Equal(WindowsTweakState.AllEnabled, WindowsTweakStateResolver.Resolve(new[] { WindowsRegistryValueState.Enabled, WindowsRegistryValueState.Enabled }));

    [Fact]
    public void MixedZeroesAndOnes_IsMixed() =>
        Assert.Equal(WindowsTweakState.Mixed, WindowsTweakStateResolver.Resolve(new[] { WindowsRegistryValueState.Disabled, WindowsRegistryValueState.Enabled }));

    [Fact]
    public void MissingAndDisabled_IsMixed() =>
        Assert.Equal(WindowsTweakState.Mixed, WindowsTweakStateResolver.Resolve(new[] { WindowsRegistryValueState.Missing, WindowsRegistryValueState.Disabled }));

    [Fact]
    public void AllMissing_IsNotConfigured() =>
        Assert.Equal(WindowsTweakState.NotConfigured, WindowsTweakStateResolver.Resolve(new[] { WindowsRegistryValueState.Missing, WindowsRegistryValueState.Missing }));

    [Fact]
    public void OtherValue_IsCustom() =>
        Assert.Equal(WindowsTweakState.Custom, WindowsTweakStateResolver.Resolve(new[] { WindowsRegistryValueState.Enabled, WindowsRegistryValueState.Other }));

    [Fact]
    public void NoValues_IsNotConfigured() =>
        Assert.Equal(WindowsTweakState.NotConfigured, WindowsTweakStateResolver.Resolve(Array.Empty<WindowsRegistryValueState>()));
}
