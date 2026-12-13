using ChampionsOfTheSons.Mod.ModScreen;
using SonsSdk;

namespace ChampionsOfTheSons.Mod.Perks;

/// <summary>The perk key (Config.PerksKey, U) opens the mod screen on its Perks page (COS-224).</summary>
internal sealed class PerksFeature : IModFeature
{
    public void Init() => Config.PerksKey.Notify(TogglePerksPage);

    /// <summary>Opens the screen on the Perks page, or closes it when that page is already showing.</summary>
    public static void TogglePerksPage()
    {
        ScreenHost.Toggle(ScreenTab.Perks);
    }

    public void Update(float dt, bool inWorld) { }

    public void RegisterSelfTests() => PerksSelfTest.Register();
}
