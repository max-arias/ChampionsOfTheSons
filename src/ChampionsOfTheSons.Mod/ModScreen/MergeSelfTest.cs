using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Loot;
using ChampionsOfTheSons.Mod.UI;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.ModScreen;

/// <summary>Merge (COS-144) has no wiring of its own: it lives on the book's Gear page. This feature only owns its self-test.</summary>
public sealed class MergeFeature : IModFeature
{
    public void RegisterSelfTests() => MergeSelfTest.Register();
}

/// <summary>
/// COS-144 in game: merge mode on the book's Gear page (Merge beside Sort, start item stays picked, non-matching items dim,
/// Merge n/N, Cancel, NEW tag) and every row once. Items come from TestKit, never from the test save.
/// </summary>
internal static class MergeSelfTest
{
    private static PlayerCharacter Pc => PlayerState.Character;
    private static string _anchor = "", _other = "";
    private static readonly List<string> _boots = new();

    /// <summary>A fixed equippable base of the type and rarity that can roll at the level.</summary>
    private static string Base(string? type, int rarity, int level) =>
        ModContent.Db.Items.Values.Where(d => LootRoller.IsEquippable(d) && d.Rarity == rarity && d.MinLevel <= level && (type == null || d.Type == type))
            .OrderBy(d => d.Id, StringComparer.Ordinal).First().Id;

    private static string SlotOf(ItemInstance item) =>
        Pc.Inventory.Slots.First(kv => ReferenceEquals(kv.Value, item)).Key;

    private static PageSlot? Cell(string key) => ScreenPages.Slots(ScreenTab.Gear).Concat(ScreenPages.Slots(ScreenTab.Bag)).FirstOrDefault(s => s.Key == key);

    public static void Register()
    {
        SelfTest.Add(0.5f, "merge: setup", Setup);
        SelfTest.Add(1f, "merge: open the book", () => ScreenHost.Open(ScreenTab.Gear));
        SelfTest.Add(4f, "merge: start mode", StartMode);
        SelfTest.Add(4.3f, "merge: shot merge mode", () => TestKit.Screenshot("merge-mode"));
        SelfTest.Add(4.6f, "merge: pick and merge", PickAndMerge);
        SelfTest.Add(4.9f, "merge: shot after merge", () => TestKit.Screenshot("merge-after"));
        SelfTest.Add(5.2f, "merge: cancel and NEW tag", CancelAndNew);
        SelfTest.Add(5.5f, "merge: every row", EveryRow);
        SelfTest.Add(5.8f, "merge: by pad across bag pages", () => ByInput(pad: true));
        SelfTest.Add(6.1f, "merge: by mouse", () => ByInput(pad: false));
        SelfTest.Add(6.4f, "merge: close", () => ScreenHost.Close());
        SelfTest.Add(10.5f, "merge: cleanup", Cleanup);
    }

    private static void Setup()
    {
        LootFeature.ClearAll();
        Pc.Inventory.Restore(Array.Empty<KeyValuePair<string, ItemInstance>>());
        _boots.Clear();
        string boot = Base("boot", 0, 5);
        foreach (int level in new[] { 5, 12, 8, 3 })
            _boots.Add(SlotOf(TestKit.Give(boot, 0, level)));
        _other = SlotOf(TestKit.Give(Base("ring", 0, 5), 0, 9));
        _anchor = _boots[0];
        SelfTest.Check("merge: four Common boots and a Common ring in the bag", Pc.Inventory.Slots.Count == 5, Pc.Inventory.Slots.Count.ToString());
    }

    private static void StartMode()
    {
        ScreenHost.ShowModPage(ScreenTab.Gear);
        ScreenPages.Selected = null;
        SelfTest.Check("merge: Merge does nothing with no item selected", ScreenPages.Click(ScreenTab.Gear, "merge.start", false) == "merge-off" && !ScreenMerge.Active);
        ScreenPages.Click(ScreenTab.Gear, _anchor, false);
        string started = ScreenPages.Click(ScreenTab.Gear, "merge.start", false);
        ScreenPages.Refresh(ScreenTab.Gear);
        SelfTest.Check("merge: Merge starts merge mode from the selected item", started == "merge-start" && ScreenMerge.Active && ScreenMerge.Picks.SequenceEqual(new[] { _anchor }), started);
        SelfTest.Check("merge: an item of another type dims", Cell(_other)?.Dim.enabled == true);
        SelfTest.Check("merge: matching items stay lit", Cell(_boots[1])?.Dim.enabled == false && Cell(_anchor)?.TickBg.enabled == true);
    }

    private static void PickAndMerge()
    {
        SelfTest.Check("merge: a dimmed item ignores clicks", ScreenPages.Click(ScreenTab.Gear, _other, false) == "merge-no-match");
        SelfTest.Check("merge: the start item cannot be unpicked", ScreenPages.Click(ScreenTab.Gear, _anchor, false) == "merge-anchor" && ScreenMerge.Picks.Contains(_anchor));
        int before = Pc.Inventory.Slots.Count;
        SelfTest.Check("merge: Merge is refused before the batch is full", ScreenPages.Click(ScreenTab.Gear, "merge.go", false) == "merge-not-ready" && Pc.Inventory.Slots.Count == before);
        ScreenPages.Click(ScreenTab.Gear, _boots[1], false);
        ScreenPages.Click(ScreenTab.Gear, _boots[2], false);
        SelfTest.Check("merge: a fourth pick is refused when the row needs three", ScreenPages.Click(ScreenTab.Gear, _boots[3], false) == "merge-full");
        string merged = ScreenPages.Click(ScreenTab.Gear, "merge.go", false);
        ScreenPages.Refresh(ScreenTab.Gear);
        var result = Pc.Inventory.Get(_anchor);
        SelfTest.Check("merge: three Commons became a Magic of their type in the start item's slot", merged == "merged" && result != null && result.Rarity == Rarity.Magic
            && ModContent.Db.Items[result.BaseId].Type == "boot", $"{merged}: {result?.BaseId} r{(int?)result?.Rarity}");
        SelfTest.Check("merge: the result has the lowest input level", result?.Level == 5, result?.Level.ToString());
        SelfTest.Check("merge: the result shows NEW", ScreenMerge.IsNew(result) && Cell(_anchor)?.NewBg.enabled == true);
        SelfTest.Check("merge: one boot left becomes the next start item", ScreenMerge.Active && ScreenMerge.Anchor == _boots[3], ScreenMerge.Anchor ?? "none");
    }

    private static void CancelAndNew()
    {
        string cancelled = ScreenPages.Click(ScreenTab.Gear, "merge.cancel", false);
        SelfTest.Check("merge: Cancel leaves merge mode with the start item selected", cancelled == "merge-cancel" && !ScreenMerge.Active && ScreenPages.Selected == _boots[3]);
        var result = Pc.Inventory.Get(_anchor);
        ScreenPages.Click(ScreenTab.Gear, _anchor, false);
        ScreenPages.Refresh(ScreenTab.Gear);
        SelfTest.Check("merge: clicking the result clears NEW", !ScreenMerge.IsNew(result) && Cell(_anchor)?.NewBg.enabled == false);
    }

    /// <summary>Each row once through the one-click merge.</summary>
    private static void EveryRow()
    {
        foreach (var (rarity, type) in new[] { (1, "ring"), (2, "helmet"), (3, (string?)null) })
        {
            Pc.Inventory.Restore(Array.Empty<KeyValuePair<string, ItemInstance>>());
            int need = Merger.Need((Rarity)rarity);
            var given = new List<ItemInstance>();
            for (int i = 0; i < need; i++)
                given.Add(TestKit.Give(type == null ? Base(null, 3, 30 + i) : Base(type, rarity, 30), rarity, 30 + i));
            string slot = SlotOf(given[0]);
            var result = ScreenMerge.QuickMerge(slot);
            var item = result?.Item;
            bool typeOk = type == null ? !given.Any(g => g.BaseId == item?.BaseId) : item != null && ModContent.Db.Items[item.BaseId].Type == type;
            SelfTest.Check($"merge: {need} x {(Rarity)rarity} give one {(Rarity)Math.Min(rarity + 1, 3)}", result is { Ok: true } && item!.Rarity == (Rarity)Math.Min(rarity + 1, 3)
                && typeOk && item.Level == 30 && Pc.Inventory.Slots.Count == 1 && Pc.Inventory.Get(slot) == item, $"{result?.Error} {item?.BaseId} lvl {item?.Level}");
        }
    }

    // ---- COS-146: the same flow through ScreenFeature.Handle with pad (cursor + South, RB pages) and mouse input.

    private static Vector2 ScreenOfHit(string key)
    {
        var h = ScreenPages.CurrentHits.FirstOrDefault(x => x.Key == key);
        return h.Key == null ? new Vector2(-1, -1) : ScreenHost.ScreenOfPagePx(new Vector2(h.X + h.W / 2, h.Y + h.H / 2));
    }

    private static void Press(Vector2 at, bool pad)
    {
        if (pad)
        {
            ScreenFeature.Handle(ScreenInput.Pad(at, southDown: true, southHeld: true));
            ScreenFeature.Handle(ScreenInput.Pad(at, southUp: true));
        }
        else
        {
            ScreenFeature.Handle(ScreenInput.MouseAt(at, down: true, held: true));
            ScreenFeature.Handle(ScreenInput.MouseAt(at, up: true));
        }
        ScreenPages.Refresh(ScreenTab.Gear);
    }

    private static void PressSlot(string key, bool pad) =>
        Press(Cell(key) is { } c ? ScreenHost.ScreenOfPagePx(new Vector2(c.X + c.W / 2, c.Y + c.H / 2)) : new Vector2(-1, -1), pad);

    /// <summary>Three Common gloves; by pad the third sits on bag page 2, so the pick crosses pages with RB.</summary>
    private static void ByInput(bool pad)
    {
        string label = pad ? "pad" : "mouse";
        if (ScreenMerge.Active) ScreenMerge.Cancel();
        Pc.Inventory.Restore(Array.Empty<KeyValuePair<string, ItemInstance>>());
        string glove = Base("glove", 0, 5);
        var slots = new List<string>();
        for (int i = 0; i < 3; i++) slots.Add(SlotOf(TestKit.Give(glove, 0, 6 + i)));
        if (pad)
        {
            string far = Inventory.Bag(ScreenPages.BagPerPage + 2);
            Pc.Inventory.Move(slots[2], far, ModContent.Db);
            slots[2] = far;
        }
        ScreenHost.ShowModPage(ScreenTab.Gear);
        ScreenPages.Click(ScreenTab.Gear, "filter.0", false);
        ScreenPages.Selected = null;
        ScreenPages.Refresh(ScreenTab.Gear);

        PressSlot(slots[0], pad);
        SelfTest.Check($"merge: {label} selects the start item", ScreenPages.Selected == slots[0], $"selected {ScreenPages.Selected}");
        Press(ScreenOfHit("merge.start"), pad);
        SelfTest.Check($"merge: {label} Merge starts merge mode", ScreenMerge.Active && ScreenMerge.Picks.SequenceEqual(new[] { slots[0] }), ScreenFeature.LastAction);
        PressSlot(slots[1], pad);
        if (pad)
        {
            ScreenFeature.Handle(ScreenInput.Pad(new Vector2(5, 5), rb: true));
            ScreenPages.Refresh(ScreenTab.Gear);
            SelfTest.Check("merge: pad RB pages the bag during merge mode", ScreenPages.BagPage == 1 && ScreenMerge.Active, $"page {ScreenPages.BagPage}");
        }
        PressSlot(slots[2], pad);
        SelfTest.Check($"merge: {label} picks fill the batch", ScreenMerge.Picks.Count == 3, string.Join(",", ScreenMerge.Picks));
        Press(ScreenOfHit("merge.go"), pad);
        var result = Pc.Inventory.Get(slots[0]);
        SelfTest.Check($"merge: {label} Merge n/N merges", result != null && result.Rarity == Rarity.Magic && Pc.Inventory.Slots.Count == 1,
            $"{ScreenFeature.LastAction}: {result?.BaseId} r{(int?)result?.Rarity}, {Pc.Inventory.Slots.Count} items");
        if (ScreenMerge.Active) Press(ScreenOfHit("merge.cancel"), pad);
        SelfTest.Check($"merge: {label} leaves merge mode", !ScreenMerge.Active);
        if (pad) { ScreenFeature.Handle(ScreenInput.Pad(new Vector2(5, 5), lb: true)); ScreenPages.Refresh(ScreenTab.Gear); }
    }

    private static void Cleanup()
    {
        if (ScreenMerge.Active) ScreenMerge.Cancel();
        ScreenCard.Hide();
        Pc.Inventory.Restore(Array.Empty<KeyValuePair<string, ItemInstance>>());
        LootFeature.ClearAll();
    }
}
