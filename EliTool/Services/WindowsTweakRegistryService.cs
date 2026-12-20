using EliTool.Core.Tweaks;
using Microsoft.Win32;

namespace EliTool.Services;

/// <summary>Reads and writes the per-user (HKCU) registry values backing ETool's built-in Windows tweaks.</summary>
public sealed class WindowsTweakRegistryService
{
    private enum ValueState { Missing, Disabled, Enabled, Other }

    public WindowsTweakState GetState(WindowsTweakDefinition definition)
    {
        var states = definition.Values.Select(ReadValue).ToArray();
        if (states.All(state => state == ValueState.Missing)) return WindowsTweakState.NotConfigured;
        if (states.Any(state => state == ValueState.Other)) return WindowsTweakState.Custom;
        if (states.All(state => state == ValueState.Disabled)) return WindowsTweakState.AllDisabled;
        if (states.All(state => state == ValueState.Enabled)) return WindowsTweakState.AllEnabled;
        return WindowsTweakState.Mixed;
    }

    public void SetDisabled(WindowsTweakDefinition definition, bool disabled)
    {
        foreach (var target in definition.Values)
        {
            using var key = Registry.CurrentUser.CreateSubKey(GetFullPath(target), writable: true)
                ?? throw new InvalidOperationException($"Unable to open HKCU\\{GetFullPath(target)}");
            key.SetValue(target.ValueName, disabled ? 0 : 1, RegistryValueKind.DWord);
        }
    }

    private static ValueState ReadValue(WindowsRegistryValue target)
    {
        using var key = Registry.CurrentUser.OpenSubKey(GetFullPath(target), writable: false);
        if (key is null) return ValueState.Missing;

        var value = key.GetValue(target.ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return value switch
        {
            null => ValueState.Missing,
            int number when number == 0 => ValueState.Disabled,
            int number when number == 1 => ValueState.Enabled,
            _ => ValueState.Other
        };
    }

    private static string GetFullPath(WindowsRegistryValue target) =>
        WindowsTweakCatalog.BaseKeyPath + "\\" + target.SubKey;
}
