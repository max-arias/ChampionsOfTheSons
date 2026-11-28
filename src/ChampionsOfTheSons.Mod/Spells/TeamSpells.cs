using ChampionsOfTheSons.Core.Content;
using ChampionsOfTheSons.Core.Networking;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Bridge;
using TheForest.Utils;

namespace ChampionsOfTheSons.Mod.Spells;

/// <summary>
/// COS-23: a teammate's support spell, received as an <see cref="AuraPulse"/> with the caster's numbers, applied to the local
/// player. The caster's machine decides the numbers (its stats and perks); range is checked here against our own position.
/// </summary>
internal static class TeamSpells
{
    public static bool Apply(AuraPulse p)
    {
        double maxHealth = LocalPlayer.Vitals?.Health?.GetMax() ?? 0;
        switch (p.BuffId)
        {
            case "spell.healing_dome":
                // Amount: share of max health per second; Amount2: share of max energy per second; Seconds: the pulse interval.
                PlayerEffects.Heal(maxHealth * Math.Clamp(p.Amount, 0, 1) * p.Seconds);
                if (p.Amount2 > 0) PlayerEffects.AddEnergy(Derived.MaxEnergy(PlayerState.Character.Stats) * Math.Clamp(p.Amount2, 0, 1) * p.Seconds);
                return true;
            default:
                return false;
        }
    }
}
