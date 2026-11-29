using ChampionsOfTheSons.Core.Content;
using ChampionsOfTheSons.Core.Rules;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Spells;

/// <summary>COS-82 in-game checks through the key path: Blink aims while held and casts on release, silence blocks.</summary>
internal static class SpellControlSelfTest
{
    // Well after Spells2's sweep over every spell (it starts at 65 and blocks for 6 to 8 s): the runner fires every overdue
    // step in one frame, and "hold" and "is aiming" in the same frame fail (COS-220: one more spell made the sweep that long).
    // COS-221: and well after Spells2's scene check at 80, which walks every object in the scene (about 2 s) and is followed by
    // a pause of a few seconds (measured: the steps at 82 to 85 all ran in one frame at 85.1).
    private const float T0 = 92;
    private static Vector3 _start;
    private static PlayerCharacter Pc => PlayerState.Character;

    private static void Ready(int slot, string id)
    {
        Pc.Spells.Equip(slot, id);
        Pc.Spells.Tick(1e6, Pc.Stats);
        var st = LocalPlayer.Vitals.Stamina;
        st.SetCurrentValue(st.GetMax());
    }

    public static void Register()
    {
        SelfTest.Add(T0, "cast keys: hold Blink", () =>
        {
            TestKit.Unpause();
            Pc.Stats.SetSource("test.energy", new[] { new StatModifier(StatIds.MaxEnergy, EffectOp.Add, 3000) });
            Ready(0, "spell.blink");
            _start = LocalPlayer.Transform.position;
            SpellControl.TestHeld[0] = true;
        });
        SelfTest.Add(T0 + 1, "cast keys: Blink aims while held", () =>
        {
            SelfTest.Check("cast keys: Blink is aiming, not cast", SpellControl.Input.IsAiming(0) && Pc.Spells.IsReady(0), $"aiming {SpellControl.Input.IsAiming(0)}, ready {Pc.Spells.IsReady(0)}");
            SelfTest.Check("cast keys: aim aid shown", SpellControl.Shown != null, SpellControl.Shown?.ToString() ?? "none");
            SelfTest.Check("cast keys: player has not moved yet", Vector3.Distance(_start, LocalPlayer.Transform.position) < 0.5f);
            TestKit.Screenshot("cast-keys-01-blink-aim");
            SpellControl.TestHeld[0] = false;
        });
        SelfTest.Add(T0 + 2, "cast keys: Blink casts on release", () =>
        {
            SelfTest.Check("cast keys: release cast Blink", SpellControl.LastOutcome == SpellCastOutcome.Cast && !Pc.Spells.IsReady(0), SpellControl.LastOutcome.ToString());
            SelfTest.Check("cast keys: aim aid gone after the cast", SpellControl.Shown == null);
            Ready(2, "spell.golden_skin");
            Pc.Stats.SetSource("test.silence", new[] { new StatModifier(StatIds.Silenced, EffectOp.Enable, 1) });
            SpellControl.TestHeld[2] = true;
        });
        SelfTest.Add(T0 + 3, "cast keys: silence", () =>
        {
            SelfTest.Check("cast keys: silence blocks the cast", SpellControl.LastOutcome == SpellCastOutcome.Silenced && Pc.Spells.IsReady(2), SpellControl.LastOutcome.ToString());
            SpellControl.TestHeld[2] = false;
            Pc.Stats.RemoveSource("test.silence");
            Pc.Stats.RemoveSource("test.energy");
        });
    }
}
