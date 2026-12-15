using UnityEngine;
using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Bridge;
using TheForest.Utils;
using UnityEngine.InputSystem;

namespace ChampionsOfTheSons.Mod.Weapons;

/// <summary>
/// The weapon bar keys through real key presses (the game's own input, not <see cref="WeaponBarKeys.Press"/>): one press of
/// another weapon's key puts that weapon in the hand within a second. The machete-based weapons used to play the game's
/// first-look inspection on every draw, and a swap away waited ~2 s for it, so one press looked like none.
/// </summary>
internal static class WeaponBarKeysSelfTest
{
    private static PlayerCharacter Pc => PlayerState.Character;
    private static int _swordId, _hammerId;

    public static void Register()
    {
        SelfTest.Add(1f, "barkeys: two weapons on keys 1 and 6", () =>
        {
            TestKit.Unpause();
            SelfTest.Check("barkeys: a keyboard", TestKit.EnsureKeyboard() != null);
            TestKit.Unwield();
            TestKit.FreeHands();
            foreach (int k in Pc.WeaponBar.Bindings.Keys.ToList()) Pc.WeaponBar.Unbind(k);
            Pc.WeaponBar.WeaponKeys = ActionBar.ActionBarConfig.WeaponHotkeys;
            SelfTest.Check("barkeys: sword on key 1", Bind("item.dull_longsword", 0));
            SelfTest.Check("barkeys: hammer on key 6", Bind("item.relic_hammer", 5));
            _swordId = RealWeapons.ByType("long_sword")!.Id;
            _hammerId = RealWeapons.ByType("hammer")!.Id;
            WeaponsSelfTest.GiveArrows();
        });
        float t = 2f;
        Press(t, Key.Digit6, "hammer from empty hands", () => _hammerId);
        Press(t += 2f, Key.Digit1, "hammer to sword", () => _swordId);
        Press(t += 2f, Key.Digit6, "sword to hammer", () => _hammerId);
        Press(t += 2f, Key.Digit1, "hammer to sword again", () => _swordId);

        // Every other weapon type on key 2: one press from the sword draws it, one press of 1 brings the sword back.
        foreach (var (itemId, typeId) in WeaponsSelfTest.Typed)
        {
            if (typeId is "long_sword" or "hammer") continue;
            string item = itemId, type = typeId;
            SelfTest.Add(t += 2f, $"barkeys: {type} on key 2", () =>
            {
                Pc.WeaponBar.Unbind(1);
                SelfTest.Check($"barkeys: {type} bound to key 2", Bind(item, 1));
            });
            Press(t += 0.5f, Key.Digit2, "sword to " + type, () => RealWeapons.ByType(type)?.Id ?? -1);
            Press(t += 2f, Key.Digit1, type + " to sword", () => _swordId);
        }

        SelfTest.Add(t += 2f, "barkeys: key 1 holsters", () => TestKit.TapKey(Key.Digit1));
        SelfTest.Add(t += 1.5f, "barkeys: holstered", () =>
        {
            SelfTest.Check("barkeys: one press of the held weapon's key holsters it", Right() <= 0, State());
            // COS-249: swaps run the animator fast only until the weapon is in hand.
            SelfTest.Check("barkeys: the animator is back to normal speed after the swaps", !WeaponBarKeys.Boosting && LocalPlayer.Animator?.speed == 1f,
                $"boosting {WeaponBarKeys.Boosting}, speed {LocalPlayer.Animator?.speed}");
        });
    }

    /// <summary>A real tap of <paramref name="key"/>, then the wanted weapon in hand within a second. COS-249: the hand is also
    /// sampled every 0.1 s, and the time it took is logged, to find which swaps still feel slow.</summary>
    private static void Press(float at, Key key, string name, Func<int> want)
    {
        float pressed = 0, arrived = -1;
        string before = "";
        SelfTest.Add(at, "barkeys: " + name, () =>
        {
            var inv = TheForest.Utils.LocalPlayer.Inventory;
            before = $"right {inv?.RightHandItem?._itemID.ToString() ?? "-"}, left {inv?.LeftHandItem?._itemID.ToString() ?? "-"}, state {inv?._currentEquipState}";
            TestKit.TapKey(key);
            pressed = Time.realtimeSinceStartup;
            arrived = -1;
        });
        for (int i = 1; i < 10; i++)
            SelfTest.Add(at + i * 0.1f, "barkeys: " + name + " sample", () =>
            {
                if (arrived < 0 && Right() == want()) arrived = Time.realtimeSinceStartup;
            });
        SelfTest.Add(at + 1f, "barkeys: " + name + " in hand", () =>
        {
            if (arrived < 0 && Right() == want()) arrived = Time.realtimeSinceStartup;
            SelfTest.Log($"barkeys: {name}: in hand after {(arrived < 0 ? "more than 1" : (arrived - pressed).ToString("0.00"))} s (before: {before}; {WeaponBarKeys.LastAction})");
            SelfTest.Check($"barkeys: {name}: one press, in hand within a second", Right() == want(), State());
        });
    }

    private static bool Bind(string baseId, int key)
    {
        var item = new ItemInstance { BaseId = baseId, Level = 10, Rarity = Rarity.Rare, Stats = Array.Empty<RolledStat>() };
        Pc.Inventory.AddToBag(item);
        var slot = Pc.Inventory.Slots.First(kv => kv.Key.StartsWith("bag.", StringComparison.Ordinal) && kv.Value == item).Key;
        return Pc.WeaponBar.Bind(key, slot, Pc.Inventory, ModContent.Db);
    }

    private static int Right()
    {
        try { return LocalPlayer.Inventory?.RightHandItem?._itemID ?? 0; } catch { return 0; }
    }

    /// <summary>The hand, the equip state and the held controllers (a first look that blocks the swap shows here).</summary>
    private static string State()
    {
        var sb = new System.Text.StringBuilder();
        try
        {
            sb.Append($"right {Right()}, equip state {LocalPlayer.Inventory?._currentEquipState}, selected key {TestKit.SelectedKey()}, "
                + $"last '{WeaponBarKeys.LastAction}'; ");
            foreach (var c in LocalPlayer.Transform.GetComponentsInChildren<Sons.Weapon.HeldControllerBase>(false))
                sb.Append($"[{c.GetIl2CppType().Name} idle {c.IsItemIdle()} first look {c.IsFirstLookRunning}] ");
            sb.Append(HotkeyBridge.Describe());
        }
        catch (Exception e) { sb.Append("state failed: " + e.Message); }
        return sb.ToString();
    }
}
