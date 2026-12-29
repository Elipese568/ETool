namespace EliTool.Core.Tweaks;

/// <summary>Per-user storage for the built-in Windows experience tweaks. Swappable for tests.</summary>
public interface IWindowsTweakRegistry
{
    WindowsTweakState GetState(WindowsTweakDefinition definition);
    void SetDisabled(WindowsTweakDefinition definition, bool disabled);
}
