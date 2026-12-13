namespace ChampionsOfTheSons.Mod.UI;

/// <summary>Shared panel state. <see cref="Init"/> is called once from <c>OnSdkInitialized</c> (SUI is ready by then).</summary>
internal static class CotsUi
{
    /// <summary>True while any of the mod's full panels (perks, host settings, mod settings) is open.
    /// HUD bars hide meanwhile so they never draw over a panel (COS-58).</summary>
    public static bool AnyPanelOpen => ChampionsOfTheSons.Mod.Pad.GamepadFeature.OpenPanel != null;

    /// <summary>Nothing to wire: the mod screen (ModScreen/) registers its own key (COS-224).</summary>
    public static void Init() { }
}
