using System.Collections.Generic;
using System.Linq;

namespace EliTool.Core.Tweaks;

public enum WindowsTweakState
{
    AllDisabled,
    AllEnabled,
    Mixed,
    NotConfigured,
    Custom
}

/// <summary>A single per-user registry value controlling one Windows experience.</summary>
public sealed record WindowsRegistryValue(string SubKey, string ValueName);

public sealed record WindowsTweakDefinition(string Id, string GroupId, IReadOnlyList<WindowsRegistryValue> Values);

public sealed record WindowsTweakGroup(string Id, IReadOnlyList<WindowsTweakDefinition> Items);

/// <summary>
/// Built-in Windows experience tweaks, ported from Workaround-Daemon's Windows Ad Killer
/// (MIT, Copyright (c) 2024 Dynesshely) and regrouped for ETool.
/// </summary>
public static class WindowsTweakCatalog
{
    public const string BaseKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion";

    public static IReadOnlyList<WindowsTweakGroup> Groups { get; } = new[]
    {
        new WindowsTweakGroup("shell", new[]
        {
            new WindowsTweakDefinition("ExplorerSyncNotifications", "shell", new[]
            {
                new WindowsRegistryValue(@"Explorer\Advanced", "ShowSyncProviderNotifications")
            }),
            new WindowsTweakDefinition("StartRecommendations", "shell", new[]
            {
                new WindowsRegistryValue(@"Explorer\Advanced", "Start_IrisRecommendations")
            })
        }),
        new WindowsTweakGroup("system", new[]
        {
            new WindowsTweakDefinition("LockScreenSuggestions", "system", new[]
            {
                new WindowsRegistryValue("ContentDeliveryManager", "RotatingLockScreenOverlayEnabled"),
                new WindowsRegistryValue("ContentDeliveryManager", "SubscribedContent-338387Enabled")
            }),
            new WindowsTweakDefinition("SettingsRecommendations", "system", new[]
            {
                new WindowsRegistryValue("ContentDeliveryManager", "SubscribedContent-338393Enabled"),
                new WindowsRegistryValue("ContentDeliveryManager", "SubscribedContent-353694Enabled"),
                new WindowsRegistryValue("ContentDeliveryManager", "SubscribedContent-353696Enabled")
            }),
            new WindowsTweakDefinition("GeneralTips", "system", new[]
            {
                new WindowsRegistryValue("ContentDeliveryManager", "SubscribedContent-338389Enabled")
            }),
            new WindowsTweakDefinition("FinishSetupSuggestions", "system", new[]
            {
                new WindowsRegistryValue("UserProfileEngagement", "ScoobeSystemSettingEnabled")
            }),
            new WindowsTweakDefinition("WelcomeExperience", "system", new[]
            {
                new WindowsRegistryValue("ContentDeliveryManager", "SubscribedContent-310093Enabled")
            })
        }),
        new WindowsTweakGroup("privacy", new[]
        {
            new WindowsTweakDefinition("PersonalizedAds", "privacy", new[]
            {
                new WindowsRegistryValue("AdvertisingInfo", "Enabled")
            }),
            new WindowsTweakDefinition("TailoredExperiences", "privacy", new[]
            {
                new WindowsRegistryValue("Privacy", "TailoredExperiencesWithDiagnosticDataEnabled")
            })
        })
    };

    public static IEnumerable<WindowsTweakDefinition> All => Groups.SelectMany(group => group.Items);
}
