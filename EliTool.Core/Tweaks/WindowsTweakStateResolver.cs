namespace EliTool.Core.Tweaks;

/// <summary>The registry value state as relevant to the Windows experience tweaks.</summary>
public enum WindowsRegistryValueState
{
    Missing,
    Disabled,
    Enabled,
    Other
}

/// <summary>Pure state aggregation for a tweak made of one or more registry values.</summary>
public static class WindowsTweakStateResolver
{
    public static WindowsTweakState Resolve(IEnumerable<WindowsRegistryValueState> values)
    {
        var states = values.ToArray();
        if (states.Length == 0 || states.All(state => state == WindowsRegistryValueState.Missing))
            return WindowsTweakState.NotConfigured;
        if (states.Any(state => state == WindowsRegistryValueState.Other))
            return WindowsTweakState.Custom;
        if (states.All(state => state == WindowsRegistryValueState.Disabled))
            return WindowsTweakState.AllDisabled;
        if (states.All(state => state == WindowsRegistryValueState.Enabled))
            return WindowsTweakState.AllEnabled;
        return WindowsTweakState.Mixed;
    }
}
