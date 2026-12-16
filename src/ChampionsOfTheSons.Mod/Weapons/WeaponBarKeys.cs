using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.ActionBar;
using ChampionsOfTheSons.Mod.Bridge;
using ChampionsOfTheSons.Mod.ModScreen;
using RedLoader;
using SonsSdk;
using TheForest.Utils;
using UnityEngine.InputSystem;

namespace ChampionsOfTheSons.Mod.Weapons;

/// <summary>
/// The weapon bar's keys (COS-192, COS-212). A number key with a bound bag weapon is the mod's, never the game's hotkey: pressed in
/// the world it selects that weapon and draws it, or holsters it when it is in hand. While the mod screen
/// shows, every weapon bar key is the mod's (hovering a weapon and pressing one binds it, <see cref="ScreenFeature"/>).
/// </summary>
internal static class WeaponBarKeys
{
    /// <summary>What the last press did (self-test).</summary>
    public static string LastAction { get; private set; } = "";

    private static PlayerCharacter Pc => PlayerState.Character;

    /// <summary>The weapon bound to hotkey <paramref name="index"/>: its inventory slot, the item and whether it is in hand.</summary>
    public static (string Slot, ItemInstance Item, bool Held)? Bound(int index)
    {
        var slot = Pc.WeaponBar.SlotOf(index);
        var item = slot != null ? Pc.Inventory.Get(slot) : null;
        if (slot == null || item == null) return null;
        return (slot, item, slot == Pc.SelectedSlot && WeaponInHand());
    }

    /// <summary>Whether one of the mod's weapon items is in the right hand.</summary>
    public static bool WeaponInHand()
    {
        try
        {
            var right = LocalPlayer.Inventory?.RightHandItem;
            return right != null && RealWeapons.IsReal(right._itemID);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>The keys ("1".."0") the game's hotkey actions must not see now (<see cref="Settings.ModKeys.Tick"/>).</summary>
    public static IEnumerable<string> HeldBackKeys()
    {
        var keys = new List<string>();
        try
        {
            if (!LocalPlayer.IsInWorld) return keys;
            foreach (int index in Pc.WeaponBar.Bindings.Keys) keys.Add(HotkeyBridge.KeyLabel(index));
            if (ScreenHost.ModPageActive)
                foreach (int index in ActionBarConfig.WeaponHotkeys) keys.Add(HotkeyBridge.KeyLabel(index));
        }
        catch { /* not in a world */ }
        return keys;
    }

    /// <summary>The hotkey index of a number key pressed this frame (-1 none). Index 9 is the 0 key.</summary>
    public static int PressedNumber()
    {
        var kb = Keyboard.current;
        // Alt+1..6 are the spell keys (and Ctrl/Shift combos other mod keys): only a plain number counts.
        if (kb == null || kb.altKey.isPressed || kb.ctrlKey.isPressed || kb.shiftKey.isPressed) return -1;
        if (Settings.TextEntry.Typing) return -1; // COS-259: digits typed into the chat
        for (int i = 0; i < WeaponBar.Keys; i++)
        {
            var key = kb[Key.Digit1 + i]; // Digit1..Digit9, then Digit0
            if (key != null && key.wasPressedThisFrame) return i;
        }
        return -1;
    }

    /// <summary>Every frame in the world: a bound key pressed while the player plays.</summary>
    /// <summary>COS-249: how much faster the player's animator runs while a bar swap waits for the next weapon.</summary>
    public const float SwapAnimSpeed = 3f;
    private const float SwapBoostMax = 0.6f;
    private static float _boostUntil = -1;
    private static int _boostFor;

    /// <summary>Whether a swap is running the animator fast right now (self-test).</summary>
    public static bool Boosting => _boostUntil >= 0;

    public static void Tick()
    {
        EndBoost(false);
        if (ScreenHost.IsOpen) return;
        bool controllable;
        try { controllable = GameState.IsPlayerControllable; } catch { return; }
        if (!controllable) return;
        int index = PressedNumber();
        if (index >= 0) Press(index);
    }

    /// <summary>
    /// What pressing hotkey <paramref name="index"/> does when a weapon is bound to it: another weapon is selected and drawn; the
    /// selected one is drawn, or holstered when in hand. False when nothing is bound (the game's hotkey).
    /// </summary>
    public static bool Press(int index)
    {
        var bound = Bound(index);
        if (bound == null) return false;
        var (slot, item, held) = bound.Value;
        try
        {
            if (slot != Pc.SelectedSlot)
            {
                if (!Pc.Select(slot))
                {
                    LastAction = $"key {index}: {item.BaseId} is not a weapon";
                    return true;
                }
                // COS-249: the game waits for the held item's put-away animation before it draws the next one (polearm,
                // greatbow: ~0.5 s with empty hands). A bar swap puts the old weapon away at once instead.
                // Bows sit in the left hand: a mod bow there goes away at once too (a torch or lighter stays).
                var inv = LocalPlayer.Inventory;
                if (inv.RightHandItem != null) inv.StashRightHandItem(false, false, true);
                if (inv.LeftHandItem is { } left && RealWeapons.IsReal(left._itemID)) inv.StashLeftHandItem(false, true);
                // Even with empty hands, the player's animator takes ~0.5 s to leave a polearm or bow pose before the game
                // draws the next weapon; running it fast until the weapon is in hand cuts that wait.
                if (inv.RightHandItem == null && LocalPlayer.Animator is { } anim && RealWeapons.ByType(WeaponTypes.TypeOf(item, ModContent.Db)?.Id) is { } next)
                {
                    anim.speed = SwapAnimSpeed;
                    _boostFor = next.Id;
                    _boostUntil = UnityEngine.Time.unscaledTime + SwapBoostMax;
                }
                LastAction = $"key {index}: {item.BaseId} selected, drawn: {WeaponSlotSync.Draw()}";
            }
            else if (held)
            {
                LocalPlayer.Inventory.StashRightHandItem(false, false, false);
                LastAction = $"key {index}: holstered";
            }
            else LastAction = $"key {index}: drawn: {WeaponSlotSync.Draw()}";
        }
        catch (Exception e)
        {
            LastAction = $"key {index}: failed: {e.Message}";
            RLog.Error($"Champions of the Sons: weapon bar key failed: {e}");
        }
        ActionBarFeature.Bar.Dirty();
        return true;
    }

    /// <summary>Puts the animator back to normal speed once the swapped-to weapon is in hand, the boost ran out, or always
    /// (<paramref name="now"/>: game start).</summary>
    public static void EndBoost(bool now)
    {
        if (_boostUntil < 0) return;
        var inv = LocalPlayer.Inventory;
        bool arrived = inv != null && inv.RightHandItem?._itemID == _boostFor;
        if (!now && !arrived && UnityEngine.Time.unscaledTime < _boostUntil) return;
        _boostUntil = -1;
        if (LocalPlayer.Animator is { } anim) anim.speed = 1f;
    }
}
