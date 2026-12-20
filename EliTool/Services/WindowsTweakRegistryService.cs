using EliTool.Core.Tweaks;
using Microsoft.Win32;

namespace EliTool.Services;

/// <summary>Reads and writes the per-user (HKCU) registry values backing ETool's built-in Windows tweaks.</summary>
public sealed class WindowsTweakRegistryService : IWindowsTweakRegistry
{
    public WindowsTweakState GetState(WindowsTweakDefinition definition)
    {
        return WindowsTweakStateResolver.Resolve(definition.Values.Select(ReadValue));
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

    private static WindowsRegistryValueState ReadValue(WindowsRegistryValue target)
    {
        using var key = Registry.CurrentUser.OpenSubKey(GetFullPath(target), writable: false);
        if (key is null) return WindowsRegistryValueState.Missing;

        var value = key.GetValue(target.ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return value switch
        {
            null => WindowsRegistryValueState.Missing,
            int number when number == 0 => WindowsRegistryValueState.Disabled,
            int number when number == 1 => WindowsRegistryValueState.Enabled,
            _ => WindowsRegistryValueState.Other
        };
    }

    private static string GetFullPath(WindowsRegistryValue target) =>
        WindowsTweakCatalog.BaseKeyPath + "\\" + target.SubKey;
}
