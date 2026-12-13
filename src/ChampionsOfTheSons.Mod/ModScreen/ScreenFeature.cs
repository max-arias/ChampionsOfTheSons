using SonsSdk;
using RedLoader;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ChampionsOfTheSons.Mod.ModScreen;

/// <summary>
/// The mod screen (COS-224; before it, pages on the game's guide book, COS-59 and COS-168): one window with Character,
/// Inventory, Spells, Perks and Help on a tab rail, clicks and drags by window geometry, and the item detail pane on the right.
/// </summary>
public sealed class ScreenFeature : IModFeature
{
    internal static string LastAction { get; private set; } = "";

    public void Init()
    {
        // The pages and the card are built the first time the screen opens (in the world): built at the main menu, their graphics threw.
        ScreenHost.Init();
        ScreenHost.TabShown += ScreenPages.Show;
        Config.CharacterKey.Notify(() => { if (!ScreenHost.IsOpen && !UI.CotsUi.AnyPanelOpen) ScreenHost.Open(ScreenTab.None); });
        SelfTest.PhaseReset += ScreenHost.Close;
    }

    public void Update(float dt, bool inWorld)
    {
        try
        {
            Step();
        }
        catch (Exception e)
        {
            RLog.Error($"Champions of the Sons screen: {e}");
            ScreenHost.Close();
        }
    }

    private static void Step()
    {
        ScreenHost.Tick();
        if (!ScreenHost.IsOpen)
        {
            ScreenCard.Hide();
            ScreenPages.Selected = null;
            if (ScreenMerge.Active) ScreenMerge.Cancel();
            CancelDrag();
            return;
        }
        Handle(ScreenInput.FromDevices(Mouse.current, Gamepad.current, ScreenHost.CursorScreen));
    }

    // ------------------------------------------------------------------ input

    /// <summary>Screen pixels the cursor must move with the button held before a press becomes a drag.</summary>
    internal const float DragThreshold = 12;

    private static string? _pressKey;
    private static Vector2 _pressAt;
    private static bool _pressed;

    /// <summary>The slot being dragged (null when no drag is under way).</summary>
    internal static string? Dragging { get; private set; }

    private static void CancelDrag()
    {
        _pressed = false;
        _pressKey = null;
        Dragging = null;
        ScreenPages.SetDragGhost(null, default);
    }

    /// <summary>
    /// One frame of book input, from the mouse or the pad (<see cref="ScreenInput.FromDevices"/>) or from a self-test.
    /// Press and release on the same slot is a click (select, or equip into the slot with a bag item selected);
    /// press, move and release on another slot drags the item there. Alt (right-click, pad West) equips or unequips.
    /// </summary>
    internal static void Handle(ScreenInput input)
    {
        var screen = input.Screen;
        if (!ScreenHost.ModPageActive) { CancelDrag(); ScreenCard.Hide(); return; }
        var current = ScreenHost.Tab;

        if (input.Page != 0) ScreenPages.Page(current, input.Page);

        bool onPage = ScreenHost.CursorOnPage(screen, out var px);
        string? key = onPage ? ScreenPages.HitAt(px) : null;
        if (input.Press)
        {
            var action = ScreenCard.ActionAt(screen);
            if (action != null && ScreenPages.Selected != null) LastAction = action + ": " + ScreenCard.Act(action, ScreenPages.Selected);
            else { _pressed = true; _pressKey = key; _pressAt = screen; }
        }
        if (_pressed && input.Held && Dragging == null && !ScreenMerge.Active && _pressKey != null && (IsItemSlot(_pressKey) || ScreenPages.CellIndex(_pressKey) >= 0)
            && ScreenPages.ItemAt(_pressKey) != null && (screen - _pressAt).magnitude >= DragThreshold)
            Dragging = _pressKey;
        if (Dragging != null) ScreenPages.SetDragGhost(ScreenPages.ItemAt(Dragging), px);
        if (input.Release && _pressed)
        {
            // COS-46: an item dragged off the window drops into the world; a quickbar cell only comes off its key.
            if (Dragging != null && !onPage && ScreenCard.ActionAt(screen) == null && IsItemSlot(Dragging))
            {
                ScreenPages.Selected = null;
                LastAction = Dragging + " -> world: " + (UI.InventoryActions.Drop(Dragging) ? "dropped" : "failed");
                ScreenPages.MarkDirty();
            }
            else if (Dragging != null) LastAction = Dragging + " -> " + (key ?? "nothing") + ": " + ScreenPages.Drop(Dragging, key);
            else if (key != null && key == _pressKey) LastAction = key + ": " + ScreenPages.Click(current, key, false);
            CancelDrag();
        }
        else if (input.Alt && key != null) LastAction = key + ": " + ScreenPages.Click(current, key, true);
        // COS-192: a number key over a weapon puts it on the weapon bar (the key's own weapon comes off it).
        if (input.Number >= 0 && key != null && IsItemSlot(key)) LastAction = key + ": " + BindToBar(input.Number, key);
        else if (input.Number >= 0 && key != null && ScreenPages.SlotOf(key) is { } boundSlot && boundSlot != key) LastAction = key + ": " + BindToBar(input.Number, boundSlot);

        ScreenPages.Tick(current);
        UpdateCard(Dragging != null ? null : key);
    }

    private static string BindToBar(int index, string key)
    {
        var pc = PlayerState.Character;
        if (!ActionBar.ActionBarConfig.WeaponHotkeys.Contains(index)) return $"key {Bridge.HotkeyBridge.KeyLabel(index)} is not a weapon bar key";
        if (!UI.InventoryActions.BindToKey(key, index)) return "not a weapon";
        ScreenPages.MarkDirty();
        return "bound to key " + Bridge.HotkeyBridge.KeyLabel(index);
    }

    private static bool IsItemSlot(string key) => key.StartsWith("bag.", StringComparison.Ordinal) || key.StartsWith("equip.", StringComparison.Ordinal);

    private static void UpdateCard(string? hover)
    {
        var inv = PlayerState.Character.Inventory;
        // A quickbar cell shows its weapon's card (COS-212).
        if (hover != null && ScreenPages.CellIndex(hover) >= 0) hover = ScreenPages.SlotOf(hover);
        bool hoverShows = hover != null && (hover.StartsWith("row.", StringComparison.Ordinal) || ScreenCard.ShowsText(hover) || inv.Get(hover) != null);
        if (hoverShows && hover != ScreenPages.Selected) ScreenCard.Show(hover!, pinned: false);
        else if (ScreenPages.Selected != null && inv.Get(ScreenPages.Selected) != null) ScreenCard.Show(ScreenPages.Selected, pinned: true);
        else ScreenCard.Hide();
    }

    public void RegisterSelfTests() => ScreenSelfTest.Register();
}

/// <summary>
/// One frame of screen input. Mouse: left press/hold/release, right press, wheel pages. Pad (the left stick moves the
/// pointer): South = left button, West = right-click, shoulders page the bag or character pages.
/// </summary>
internal readonly record struct ScreenInput(Vector2 Screen, bool Press, bool Held, bool Release, bool Alt, int Page)
{
    /// <summary>The hotkey index of a number key pressed this frame (-1 none): binds a hovered weapon to the weapon bar (COS-192).</summary>
    public int Number { get; init; } = -1;

    public static ScreenInput FromDevices(Mouse? mouse, Gamepad? pad, Vector2 screen)
    {
        float wheel = mouse != null ? mouse.scroll.ReadValue().y : 0;
        return From(screen,
            mouse != null && mouse.leftButton.wasPressedThisFrame, mouse != null && mouse.leftButton.isPressed, mouse != null && mouse.leftButton.wasReleasedThisFrame,
            mouse != null && mouse.rightButton.wasPressedThisFrame, wheel,
            pad != null && pad.buttonSouth.wasPressedThisFrame, pad != null && pad.buttonSouth.isPressed, pad != null && pad.buttonSouth.wasReleasedThisFrame,
            pad != null && pad.buttonWest.wasPressedThisFrame, pad != null && pad.leftShoulder.wasPressedThisFrame, pad != null && pad.rightShoulder.wasPressedThisFrame)
            with { Number = Weapons.WeaponBarKeys.PressedNumber() };
    }

    /// <summary>The mapping from raw buttons, so self-tests can drive the pad path without a pad.</summary>
    public static ScreenInput From(Vector2 screen, bool leftDown, bool leftHeld, bool leftUp, bool rightDown, float wheel,
        bool southDown, bool southHeld, bool southUp, bool westDown, bool lb, bool rb)
    {
        int page = wheel > 0.1f ? -1 : wheel < -0.1f ? 1 : 0;
        if (lb) page = -1;
        if (rb) page = 1;
        return new ScreenInput(screen, leftDown || southDown, leftHeld || southHeld, leftUp || southUp, rightDown || westDown, page);
    }

    public static ScreenInput Pad(Vector2 screen, bool southDown = false, bool southHeld = false, bool southUp = false, bool west = false, bool lb = false, bool rb = false) =>
        From(screen, false, false, false, false, 0, southDown, southHeld, southUp, west, lb, rb);

    public static ScreenInput MouseAt(Vector2 screen, bool down = false, bool held = false, bool up = false, bool right = false) =>
        From(screen, down, held, up, right, 0, false, false, false, false, false, false);
}
