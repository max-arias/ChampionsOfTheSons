using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Loot;
using ChampionsOfTheSons.Mod.UI;
using Sons.Ai.Vail;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.ModScreen;

/// <summary>
/// End to end (COS-59): enemies die and drop random gear, the player walks over the drops, the items show on the
/// guide book's Bag page, and can be selected, equipped, unequipped, sorted, dropped and destroyed from the book.
/// Screenshots of each tab go to %TEMP%\cots-ui\ (windowed run).
/// </summary>
internal static class ScreenSelfTest
{
    private static PlayerCharacter Pc => PlayerState.Character;
    private static GroundLoot Ground => LootFeature.Ground;
    private static WorldRules? _savedRules;
    private static Vector3 _home;
    private static readonly List<VailActor> Victims = new();
    private static int _dropped, _picked;
    private static ItemInstance? _equippedItem;
    private static string? _equippedSlot;
    private static double _statBefore;

    public static void Register()
    {
        SelfTest.Add(0.5f, "book: unpause", TestKit.Unpause);
        SelfTest.Add(1f, "book: setup", Setup);
        SelfTest.Add(1.5f, "book: kill for drops", Kill);
        SelfTest.Add(5f, "book: drops are gear", CheckDrops);
        for (int i = 0; i < 14; i++) SelfTest.Add(5.5f + i * 0.35f, "book: walk over drops", WalkToNextDrop);
        SelfTest.Add(10.6f, "book: picked up", CheckPickedUp);
        SelfTest.Add(11f, "book: open on Gear", () => ScreenHost.Open(ScreenTab.Gear));
        SelfTest.Add(14f, "book: gear tab", GearTab);
        SelfTest.Add(14.2f, "book: shot gear", () => TestKit.Screenshot("book-gear"));
        SelfTest.Add(14.5f, "book: bag tab", BagTab);
        SelfTest.Add(15.2f, "book: shot bag", () => TestKit.Screenshot("book-bag-1"));
        SelfTest.Add(15.3f, "book: filters", Filters);
        SelfTest.Add(15.5f, "book: cursor maps onto slots", CursorMapping);
        SelfTest.Add(16f, "book: select shows the card", Select);
        SelfTest.Add(16.8f, "book: card pinned", CardPinned);
        SelfTest.Add(17f, "book: shot card", () => TestKit.Screenshot("book-card"));
        SelfTest.Add(17.5f, "book: equip from the card", EquipFromCard);
        SelfTest.Add(18.2f, "book: shot gear equipped", () => TestKit.Screenshot("book-gear-equipped"));
        SelfTest.Add(18.5f, "book: right-click unequips", Unequip);
        SelfTest.Add(19f, "book: drag bag to doll", DragBagToDoll);
        SelfTest.Add(19.3f, "book: drag doll to bag", DragDollToBag);
        SelfTest.Add(19.6f, "book: drag bag to bag", DragBagToBag);
        SelfTest.Add(19.9f, "book: pad South selects, West equips and unequips", PadButtons);
        SelfTest.Add(20.2f, "book: pad shoulders page the bag", PadShoulders);
        SelfTest.Add(20.5f, "book: empty-slot labels fit", LabelsFit);
        SelfTest.Add(20.6f, "book: quickbar strip (COS-212)", Quickbar);
        SelfTest.Add(20.7f, "book: shot quickbar", () => TestKit.Screenshot("book-quickbar"));
        SelfTest.Add(20.75f, "book: drag off the page drops (COS-46)", DragOffPage);
        for (int f = 1; f <= 3; f++)
        {
            int filter = f;
            SelfTest.Add(20.8f + (f - 1) * 0.7f, $"book: filter {f} for the shot", () => { ScreenPages.Click(ScreenTab.Gear, "filter." + filter, false); ScreenPages.Refresh(ScreenTab.Gear); });
            SelfTest.Add(21.2f + (f - 1) * 0.7f, $"book: shot filter {f}", () => TestKit.Screenshot("book-gear-filter-" + filter));
        }
        SelfTest.Add(22.9f, "book: filter All again", () => { ScreenPages.Click(ScreenTab.Gear, "filter.0", false); ScreenPages.Refresh(ScreenTab.Gear); });
        SelfTest.Add(23f, "book: sort", Sort);
        SelfTest.Add(23.5f, "book: drop and destroy", DropAndDestroy);
        SelfTest.Add(24.5f, "book: character tab", () => ScreenHost.ShowModPage(ScreenTab.Character));
        SelfTest.Add(25.2f, "book: character rows", CharacterRows);
        SelfTest.Add(25.3f, "book: shot character 1", () => TestKit.Screenshot("book-character-1"));
        SelfTest.Add(25.6f, "book: character page 2", () => ScreenPages.Page(ScreenTab.Character, 1));
        SelfTest.Add(26.2f, "book: shot character 2", () => TestKit.Screenshot("book-character-2"));
        SelfTest.Add(26.4f, "book: character page 3", () => ScreenPages.Page(ScreenTab.Character, 1));
        SelfTest.Add(27f, "book: shot character 3", () => TestKit.Screenshot("book-character-3"));
        // Help tab (COS-97): a third sub-tab after Character; its Keys page lists the live bindings.
        SelfTest.Add(27.05f, "book: help tab", () => ScreenHost.ShowModPage(ScreenTab.Help));
        SelfTest.Add(27.12f, "book: help tab shows the guide", () =>
        {
            SelfTest.Check("book: the Help tab opens on its first page", ScreenHost.Tab == ScreenTab.Help && ScreenPages.HelpPage == 0 && ScreenGuide.Pages >= 7,
                $"tab {ScreenHost.Tab}, page {ScreenPages.HelpPage}, pages {ScreenGuide.Pages}");
            ScreenPages.Page(ScreenTab.Help, 1);
            var keys = string.Join(" ", ScreenGuide.KeyRows().Select(r => r.Key));
            string spell1 = Settings.KeyNames.Short(Settings.ModKeys.Value("spell_slot_1"));
            SelfTest.Check("book: the Keys page lists the current spell key", keys.Contains(spell1), spell1);
        });
        SelfTest.Add(27.2f, "book: shot help keys", () => TestKit.Screenshot("book-help-keys"));
        SelfTest.Add(27.3f, "book: rail tabs open their pages", RailTabs);
        SelfTest.Add(32.3f, "book: close", () => ScreenHost.Close());
        SelfTest.Add(33.8f, "book: closed and cleanup", Cleanup);
    }

    private static void SetCursor(Vector2 screen)
    {
        ScreenHost.CursorScreen = screen;
    }

    // COS-224: the tab rail on the left of the window; a click on a tab's middle opens its page.
    private static void RailTabs()
    {
        var window = ScreenHost.PageScreenRect();
        SelfTest.Check("book: the window is on screen", window.width > 100 && window.xMin >= 0 && window.yMin >= 0 && window.xMax <= Screen.width && window.yMax <= Screen.height, window.ToString());
        foreach (var tab in ScreenPages.Tabs)
        {
            var hit = ScreenPages.TabHit(tab);
            var at = ScreenHost.ScreenOfPagePx(new Vector2(hit.X + hit.W / 2, hit.Y + hit.H / 2));
            SetCursor(at);
            ScreenFeature.Handle(ScreenInput.MouseAt(at, down: true));
            ScreenFeature.Handle(ScreenInput.MouseAt(at, up: true));
            SelfTest.Check($"book: clicking the {tab} tab opens its page", ScreenHost.Tab == tab || (tab == ScreenTab.Gear && ScreenHost.Tab == ScreenTab.Bag), ScreenHost.Tab.ToString());
        }
        TestKit.Screenshot("book-rail");
    }

    private static void Setup()
    {
        Pc.Inventory.Restore(Array.Empty<KeyValuePair<string, ItemInstance>>());
        LootFeature.ClearAll();
        var save = PlayerState.ToSave();
        save.Level = 30;
        PlayerState.FromSave(save);
        _home = LocalPlayer.Transform.position;
        _savedRules = WorldState.Rules;
        SelfTest.Check("book: start with an empty bag and ground", Pc.Inventory.Slots.Count == 0 && Ground.Count == 0);
    }

    private static void Kill()
    {
        WorldState.SetRulesForTest(_savedRules! with { DropChance = 1000, DropQuantity = 3, AllowElites = false });
        Victims.Clear();
        for (int i = 0; i < 3; i++)
        {
            var v = TestKit.Spawn(distance: 7 + i, sideways: (i - 1) * 2.5f);
            if (v != null) Victims.Add(v);
        }
        foreach (var v in Victims) TestKit.Kill(v);
        SelfTest.Check("book: three enemies spawned and killed", Victims.Count == 3, Victims.Count.ToString());
    }

    private static void CheckDrops()
    {
        WorldState.SetRulesForTest(_savedRules!);
        _dropped = Ground.Count;
        var notGear = Ground.All.Where(d => !ModContent.Db.Items.TryGetValue(d.Item.BaseId, out var def) || !LootRoller.IsEquippable(def)).ToList();
        SelfTest.Log("book: drops " + string.Join(", ", Ground.All.Select(d => $"{d.Item.BaseId}/{d.Item.Rarity}/L{d.Item.Level}")));
        SelfTest.Check("book: kills dropped items", _dropped >= 6, $"{_dropped} drops");
        SelfTest.Check("book: every drop is equipment", notGear.Count == 0, string.Join(",", notGear.Select(d => d.Item.BaseId)));
    }

    private static void WalkToNextDrop()
    {
        var d = Ground.All.OrderBy(x => x.Id).FirstOrDefault();
        if (d == null) return;
        LocalPlayer.Transform.position = new Vector3(d.X, d.Y, d.Z);
        Physics.SyncTransforms();
    }

    private static void CheckPickedUp()
    {
        LocalPlayer.Transform.position = _home;
        Physics.SyncTransforms();
        _picked = InventoryActions.BagCount();
        SelfTest.Check("book: every drop was picked up into the bag", Ground.Count == 0 && _picked == _dropped, $"bag {_picked}, dropped {_dropped}, left {Ground.Count}");
    }

    private static void GearTab()
    {
        SelfTest.Check("book: the book opened on Gear", ScreenHost.IsOpen && ScreenHost.Tab == ScreenTab.Gear, $"open {ScreenHost.IsOpen}, tab {ScreenHost.Tab}");
        SelfTest.Check("book: the screen counts as an open mod panel (COS-224)", UI.CotsUi.AnyPanelOpen);
    }

    private static void BagTab()
    {
        ScreenHost.ShowModPage(ScreenTab.Bag);
        ScreenPages.Refresh(ScreenTab.Bag);
        int shown = ScreenPages.Slots(ScreenTab.Bag).Count(s => s.Shown != null);
        SelfTest.Check("book: the bag page shows the picked-up items", shown == Math.Min(_picked, ScreenPages.BagPerPage), $"{shown} of {_picked}");
    }

    private static void Filters()
    {
        foreach (int f in new[] { 1, 2, 3 })
        {
            ScreenPages.Click(ScreenTab.Gear, "filter." + f, right: false);
            ScreenPages.Refresh(ScreenTab.Gear);
            // COS-246: a filter shows only its kind (the rest is hidden, not dimmed), followed by the empty slots.
            var cells = ScreenPages.Slots(ScreenTab.Bag).Where(s => s.Key.Length > 0).ToList();
            var shown = cells.Where(s => s.Shown != null).Select(s => ModContent.Db.Items[s.Shown!.BaseId].Type).ToList();
            bool ok = f switch
            {
                1 => shown.All(t => t is "weapon" or "shield" or "quiver" or "spell_scroll"),
                2 => shown.All(t => t is "helmet" or "chest_armor" or "pants" or "boot" or "shoulder_armor" or "glove" or "bracer"),
                _ => shown.All(t => t is "ring" or "amulet"),
            };
            SelfTest.Check($"book: filter {f} shows only its kind", ok, string.Join(",", shown));
            int firstEmpty = cells.FindIndex(s => s.Shown == null);
            SelfTest.Check($"book: filter {f} packs its items before the empty cells",
                firstEmpty < 0 || cells.Skip(firstEmpty).All(s => s.Shown == null), $"first empty at {firstEmpty}");
        }
        FilteredDrag();
        ScreenPages.Click(ScreenTab.Gear, "filter.0", right: false);
        ScreenPages.Refresh(ScreenTab.Gear);
    }

    /// <summary>COS-246: under a filter an item can be dropped on an empty cell (moving it to that real slot) and swapped with
    /// another shown item.</summary>
    private static void FilteredDrag()
    {
        for (int f = 1; f <= 3; f++)
        {
            ScreenPages.Click(ScreenTab.Gear, "filter." + f, right: false);
            ScreenPages.Refresh(ScreenTab.Gear);
            var cells = ScreenPages.Slots(ScreenTab.Bag).Where(s => s.Key.Length > 0).ToList();
            var items = cells.Where(s => s.Shown != null).ToList();
            var empty = cells.FirstOrDefault(s => s.Shown == null);
            if (items.Count == 0 || empty == null) continue;
            string from = items[0].Key, to = empty.Key;
            var item = Pc.Inventory.Get(from);
            string r = ScreenPages.Drop(from, to);
            ScreenPages.Refresh(ScreenTab.Gear);
            bool moved = r == "moved" && Equals(Pc.Inventory.Get(to), item) && Pc.Inventory.Get(from) == null
                && ScreenPages.Slots(ScreenTab.Bag).Any(s => s.Key == to && Equals(s.Shown, item));
            SelfTest.Check($"book: filter {f} drag to an empty cell moves the item", moved, $"{r}: {from} -> {to}");
            if (items.Count >= 2)
            {
                string a = to, b = items[1].Key;
                var ia = Pc.Inventory.Get(a);
                var ib = Pc.Inventory.Get(b);
                r = ScreenPages.Drop(a, b);
                ScreenPages.Refresh(ScreenTab.Gear);
                SelfTest.Check($"book: filter {f} drag onto another item swaps them",
                    Equals(Pc.Inventory.Get(a), ib) && Equals(Pc.Inventory.Get(b), ia), $"{r}: {a} <-> {b}");
            }
            return;
        }
        SelfTest.Log("book: filtered drag skipped, no filter had both an item and an empty cell");
    }

    private static void CursorMapping()
    {
        var slot = ScreenPages.Slots(ScreenTab.Bag)[7];
        var center = new Vector2(slot.X + slot.Size / 2, slot.Y + slot.Size / 2);
        var screen = ScreenHost.ScreenOfPagePx(center);
        ScreenHost.CursorScreen = screen;
        bool on = ScreenHost.CursorOnPage(out var px);
        var hit = on ? ScreenPages.HitAt(px) : null;
        SelfTest.Check("book: a cursor over a slot hits that slot", hit == slot.Key, $"screen {screen} -> page {px} -> {hit ?? "nothing"}, wanted {slot.Key}");
    }

    private static void Select()
    {
        ScreenPages.Selected = null;
        string r = ScreenPages.Click(ScreenTab.Bag, Inventory.Bag(0), right: false);
        SelfTest.Check("book: clicking a bag item selects it", r == "select" && ScreenPages.Selected == Inventory.Bag(0), r);
        // Park the cursor off the page so the card shows the selection, not a hover.
        ScreenHost.CursorScreen = new Vector2(5, 5);
    }

    private static void CardPinned()
    {
        SelfTest.Check("book: the card shows the selected item with actions", ScreenCard.ShownKey == Inventory.Bag(0) && ScreenCard.ActionsVisible,
            $"shown {ScreenCard.ShownKey}, actions {ScreenCard.ActionsVisible}");
        bool hasSprite = Icons.IconCache.GetSprite(Pc.Inventory.Get(Inventory.Bag(0))?.BaseId ?? "") != null;
        SelfTest.Check("book: the card shows the item icon", !hasSprite || ScreenCard.IconShown, $"sprite {hasSprite}, shown {ScreenCard.IconShown}");
        var page = ScreenHost.PageScreenRect();
        SelfTest.Log($"book: page on screen {page}, card text {ScreenCard.Text.Length} chars, {ScreenCard.Debug}");
    }

    private static void EquipFromCard()
    {
        var item = Pc.Inventory.Get(Inventory.Bag(0));
        _statBefore = Derived.MeleeMultiplier(Pc.Stats) + Derived.MaxHealth(Pc.Stats) + Pc.Stats.Get(StatIds.Armor);
        string r = ScreenCard.Act("equip", Inventory.Bag(0));
        _equippedItem = item;
        _equippedSlot = Pc.Inventory.Equipped.FirstOrDefault(kv => Equals(kv.Value, item)).Key;
        double after = Derived.MeleeMultiplier(Pc.Stats) + Derived.MaxHealth(Pc.Stats) + Pc.Stats.Get(StatIds.Armor);
        SelfTest.Check("book: Equip in the card puts the item on", r == "equipped" && _equippedSlot != null, $"{r}, slot {_equippedSlot}");
        SelfTest.Log($"book: equipped {item?.BaseId} into {_equippedSlot}; melee+health+armor {_statBefore:0.##} -> {after:0.##}");
        ScreenHost.ShowModPage(ScreenTab.Gear);
    }

    private static void Unequip()
    {
        if (_equippedSlot == null) return;
        ScreenPages.Refresh(ScreenTab.Gear);
        string r = ScreenPages.Click(ScreenTab.Gear, _equippedSlot, right: true);
        bool back = Pc.Inventory.Get(_equippedSlot) == null && Pc.Inventory.Slots.Any(kv => kv.Key.StartsWith("bag.") && Equals(kv.Value, _equippedItem));
        SelfTest.Check("book: right-click on an equipped item puts it back in the bag", r == "toggle" && back, r);
    }

    // ------------------------------------------------------------------ drag and drop, pad (driven through ScreenFeature.Handle)

    private static Vector2 ScreenOf(PageSlot s) => ScreenHost.ScreenOfPagePx(new Vector2(s.X + s.W / 2, s.Y + s.H / 2));

    private static PageSlot? GearSlot(string key) => ScreenPages.Slots(ScreenTab.Gear).FirstOrDefault(s => s.Key == key);

    /// <summary>Mouse press on one screen point, two moves, release on another: one frame each.</summary>
    private static void Drag(Vector2 from, Vector2 to)
    {
        ScreenFeature.Handle(ScreenInput.MouseAt(from, down: true, held: true));
        ScreenFeature.Handle(ScreenInput.MouseAt(Vector2.Lerp(from, to, 0.5f), held: true));
        ScreenFeature.Handle(ScreenInput.MouseAt(to, held: true));
        ScreenFeature.Handle(ScreenInput.MouseAt(to, up: true));
        ScreenPages.Refresh(ScreenTab.Gear);
    }

    /// <summary>COS-212: weapons stay in the bag and go on the quickbar strip by drag, swap, right-click and pickup; a weapon's
    /// stats count only while drawn.</summary>
    private static void Quickbar()
    {
        foreach (int k in Pc.WeaponBar.Bindings.Keys.ToList()) Pc.WeaponBar.Unbind(k);
        Pc.Select(null);
        var def = ModContent.Db.Items["item.rusty_polearm"];
        var weapon = new LootRoller(ModContent.Db).RollItem(def, 10, new Rng(7));
        Pc.Inventory.AddToBag(weapon);
        ScreenHost.ShowModPage(ScreenTab.Gear);
        ScreenPages.Click(ScreenTab.Gear, "filter.1", false); // weapons first page
        ScreenPages.Selected = null;
        ScreenPages.Refresh(ScreenTab.Gear);
        var cells = ScreenPages.QuickbarSlots.ToList();
        var src = ScreenPages.Slots(ScreenTab.Bag).FirstOrDefault(s => ReferenceEquals(s.Shown, weapon));
        SelfTest.Check("book: quickbar: no weapon slot on the doll", GearSlot(WeaponTypes.LegacyWeaponSlot) == null);
        SelfTest.Check("book: quickbar: a cell per weapon key", cells.Count == Math.Min(6, ActionBar.ActionBarConfig.WeaponHotkeys.Count), $"{cells.Count} cells");
        if (src == null || cells.Count < 2) { SelfTest.Check("book: quickbar: the weapon shows in the bag", false); return; }
        string bag = src.Key;
        int k0 = ScreenPages.CellIndex(cells[0].Key), k1 = ScreenPages.CellIndex(cells[1].Key);

        Drag(ScreenOf(src), ScreenOf(cells[0]));
        SelfTest.Check("book: quickbar: dragging a bag weapon onto a cell binds it", Pc.WeaponBar.SlotOf(k0) == bag, ScreenFeature.LastAction);
        var badged = ScreenPages.Slots(ScreenTab.Bag).First(s => s.Key == bag);
        SelfTest.Check("book: quickbar: the bound bag weapon shows its key", badged.Badge.enabled && badged.Badge.text == Bridge.HotkeyBridge.KeyLabel(k0), badged.Badge.text);

        Drag(ScreenOf(cells[0]), ScreenOf(cells[1]));
        SelfTest.Check("book: quickbar: cell onto cell swaps keys", Pc.WeaponBar.SlotOf(k1) == bag && Pc.WeaponBar.SlotOf(k0) == null, ScreenFeature.LastAction);

        string r = ScreenPages.Click(ScreenTab.Gear, cells[1].Key, right: true);
        SelfTest.Check("book: quickbar: right-click on a cell unbinds", Pc.WeaponBar.KeyOf(bag) < 0 && Pc.Inventory.Get(bag) != null, r);

        ScreenPages.Refresh(ScreenTab.Gear);
        ScreenFeature.Handle(ScreenInput.Pad(ScreenOf(ScreenPages.Slots(ScreenTab.Bag).First(s => s.Key == bag)), west: true));
        SelfTest.Check("book: quickbar: pad West on a bag weapon binds it to the first free key", Pc.WeaponBar.KeyOf(bag) == k0, ScreenFeature.LastAction);

        var text = ItemDescriber.Describe(weapon, Pc, bag).Body;
        SelfTest.Check("book: quickbar: the card heads the weapon's stats 'While drawn'", weapon.Stats.Count == 0 || text.Contains(UiText.T("ui.quickbar.while_drawn", "While drawn")), text);

        Pc.Select(bag);
        Pc.SetDrawn(false);
        bool holstered = !Pc.Stats.Sources.Contains("equip.drawn");
        Pc.SetDrawn(true);
        bool drawn = Pc.Stats.Sources.Contains("equip.drawn");
        Pc.SetDrawn(false);
        SelfTest.Check("book: quickbar: a weapon's stats count only while drawn", holstered && drawn, $"holstered {holstered}, drawn {drawn}");

        // Picking a weapon up puts it on the first free key.
        var second = new LootRoller(ModContent.Db).RollItem(def, 10, new Rng(8));
        var drop = LootFeature.SpawnAt(second, LocalPlayer.Transform.position + LocalPlayer.Transform.forward * 1.5f);
        var picked = LootFeature.Pickup(drop.Id);
        var where = Pc.Inventory.Slots.FirstOrDefault(kv => ReferenceEquals(kv.Value, second)).Key;
        SelfTest.Check("book: quickbar: a picked-up weapon goes on the first free key", picked == PickupResult.Ok && where != null && Pc.WeaponBar.KeyOf(where) == k1,
            $"{picked}, in {where}, key {(where == null ? -1 : Pc.WeaponBar.KeyOf(where))}");

        ScreenPages.Click(ScreenTab.Gear, "filter.0", false);
        ScreenPages.Refresh(ScreenTab.Gear);
    }

    /// <summary>COS-46: an item dragged off the page lands in the world as a ground drop.</summary>
    private static void DragOffPage()
    {
        ShowBagFirstPage();
        var src = ScreenPages.Slots(ScreenTab.Bag).FirstOrDefault(s => s.Shown != null);
        if (src == null) { SelfTest.Check("book: drag off the page: a bag item", false); return; }
        var item = src.Shown!;
        string key = src.Key;
        var page = ScreenHost.PageScreenRect();
        var outside = new Vector2(Mathf.Min(Screen.width - 5, page.xMax + 0.6f * (Screen.width - page.xMax)), page.yMin + 10);
        Drag(ScreenOf(src), outside);
        bool gone = Pc.Inventory.Get(key) == null || !ReferenceEquals(Pc.Inventory.Get(key), item);
        bool lies = LootFeature.Ground.All.Any(d => ReferenceEquals(d.Item, item) || Equals(d.Item, item));
        SelfTest.Check("book: dragging an item off the page drops it into the world", gone && lies, ScreenFeature.LastAction);
    }

    private static void ShowBagFirstPage()
    {
        ScreenHost.ShowModPage(ScreenTab.Gear);
        ScreenPages.Click(ScreenTab.Gear, "filter.0", false);
        ScreenPages.Selected = null;
        ScreenPages.Refresh(ScreenTab.Gear);
    }

    private static string? _dragEquip;

    private static void DragBagToDoll()
    {
        ShowBagFirstPage();
        var src = ScreenPages.Slots(ScreenTab.Bag).FirstOrDefault(s => s.Shown != null && ModContent.Db.Items.TryGetValue(s.Shown.BaseId, out var d)
            && LootRoller.SlotsFor(d.Type).Any(k => Pc.Inventory.Get(k) == null && GearSlot(k) != null));
        if (src == null) { SelfTest.Check("book: drag bag to doll: a bag item with a free slot", false); return; }
        var item = src.Shown!;
        var target = LootRoller.SlotsFor(ModContent.Db.Items[item.BaseId].Type).First(k => Pc.Inventory.Get(k) == null && GearSlot(k) != null);
        Drag(ScreenOf(src), ScreenOf(GearSlot(target)!));
        _dragEquip = target;
        SelfTest.Check("book: dragging a bag item onto its doll slot equips it", Equals(Pc.Inventory.Get(target), item), $"{src.Key} -> {target}: {ScreenFeature.LastAction}");
    }

    private static void DragDollToBag()
    {
        if (_dragEquip == null) return;
        var item = Pc.Inventory.Get(_dragEquip);
        var empty = ScreenPages.Slots(ScreenTab.Bag).LastOrDefault(s => s.Key.Length > 0 && s.Shown == null);
        if (item == null || empty == null) { SelfTest.Check("book: drag doll to bag: an equipped item and an empty bag slot", false); return; }
        string to = empty.Key;
        Drag(ScreenOf(GearSlot(_dragEquip)!), ScreenOf(empty));
        SelfTest.Check("book: dragging an equipped item onto an empty bag slot unequips it there",
            Pc.Inventory.Get(_dragEquip) == null && Equals(Pc.Inventory.Get(to), item), $"{_dragEquip} -> {to}: {ScreenFeature.LastAction}");
    }

    private static void DragBagToBag()
    {
        var slots = ScreenPages.Slots(ScreenTab.Bag);
        var full = slots.Where(s => s.Shown != null).ToList();
        var empty = slots.FirstOrDefault(s => s.Key.Length > 0 && s.Shown == null);
        if (empty == null && full.Count > 2)
        {
            // The kills can fill the whole page: free its last slot for the move.
            Pc.Inventory.Remove(full[^1].Key);
            ScreenPages.Refresh(ScreenTab.Bag);
            slots = ScreenPages.Slots(ScreenTab.Bag);
            full = slots.Where(s => s.Shown != null).ToList();
            empty = slots.FirstOrDefault(s => s.Key.Length > 0 && s.Shown == null);
        }
        if (full.Count < 2 || empty == null) { SelfTest.Check("book: drag bag to bag: two items and an empty slot", false); return; }
        var a = full[0];
        var item = a.Shown!;
        string from = a.Key, to = empty.Key;
        Drag(ScreenOf(a), ScreenOf(empty));
        SelfTest.Check("book: dragging a bag item onto an empty bag slot moves it", Pc.Inventory.Get(from) == null && Equals(Pc.Inventory.Get(to), item), $"{from} -> {to}");
        // Swap two occupied slots.
        var x = slots.First(s => s.Key == to);
        var y = slots.First(s => s.Shown != null && s.Key != to);
        var itemX = x.Shown!;
        var itemY = y.Shown!;
        string kx = x.Key, ky = y.Key;
        Drag(ScreenOf(x), ScreenOf(y));
        SelfTest.Check("book: dragging onto another bag item swaps them", Equals(Pc.Inventory.Get(ky), itemX) && Equals(Pc.Inventory.Get(kx), itemY), $"{kx} <-> {ky}");
        // A short press without moving far is still a click (select).
        var at = ScreenOf(x);
        ScreenFeature.Handle(ScreenInput.MouseAt(at, down: true, held: true));
        ScreenFeature.Handle(ScreenInput.MouseAt(at + new Vector2(ScreenFeature.DragThreshold / 3, 0), up: true));
        SelfTest.Check("book: a click without moving still selects", ScreenPages.Selected == kx && ScreenFeature.Dragging == null, $"selected {ScreenPages.Selected}");
        ScreenPages.Selected = null;
    }

    private static void PadButtons()
    {
        ShowBagFirstPage();
        var src = ScreenPages.Slots(ScreenTab.Bag).FirstOrDefault(s => s.Shown != null && ModContent.Db.Items.TryGetValue(s.Shown.BaseId, out var d) && LootRoller.SlotsFor(d.Type).Count > 0);
        if (src == null) { SelfTest.Check("book: pad: an equippable bag item", false); return; }
        var item = src.Shown!;
        string key = src.Key;
        var at = ScreenOf(src);
        ScreenFeature.Handle(ScreenInput.Pad(at, southDown: true, southHeld: true));
        ScreenFeature.Handle(ScreenInput.Pad(at, southUp: true));
        SelfTest.Check("book: pad South on a bag item selects it", ScreenPages.Selected == key, $"selected {ScreenPages.Selected}");
        ScreenFeature.Handle(ScreenInput.Pad(at, west: true));
        var equipped = Pc.Inventory.Equipped.FirstOrDefault(kv => Equals(kv.Value, item)).Key;
        SelfTest.Check("book: pad West on a bag item equips it", equipped != null && Pc.Inventory.Get(key) == null, $"slot {equipped}");
        if (equipped == null) return;
        ScreenPages.Refresh(ScreenTab.Gear);
        var gear = GearSlot(equipped);
        if (gear == null) return;
        ScreenFeature.Handle(ScreenInput.Pad(ScreenOf(gear), west: true));
        bool back = Pc.Inventory.Get(equipped) == null && Pc.Inventory.Slots.Any(kv => kv.Key.StartsWith("bag.", StringComparison.Ordinal) && Equals(kv.Value, item));
        SelfTest.Check("book: pad West on an equipped item unequips it", back, ScreenFeature.LastAction);
    }

    private static void PadShoulders()
    {
        ShowBagFirstPage();
        int pages = ScreenPages.BagPages;
        var off = new Vector2(5, 5);
        ScreenFeature.Handle(ScreenInput.Pad(off, rb: true));
        int afterRb = ScreenPages.BagPage;
        ScreenFeature.Handle(ScreenInput.Pad(off, lb: true));
        int afterLb = ScreenPages.BagPage;
        SelfTest.Check("book: pad RB pages the bag forward and LB back", pages > 1 && afterRb == 1 && afterLb == 0, $"pages {pages}, RB {afterRb}, LB {afterLb}");
        ScreenHost.ShowModPage(ScreenTab.Character);
        int c0 = ScreenPages.CharPage;
        ScreenFeature.Handle(ScreenInput.Pad(off, rb: true));
        SelfTest.Check("book: pad RB pages the character sheet", ScreenPages.CharPage == (c0 + 1) % ScreenPages.CharPages, $"{c0} -> {ScreenPages.CharPage}");
        ScreenFeature.Handle(ScreenInput.Pad(off, lb: true));
        ScreenHost.ShowModPage(ScreenTab.Gear);
    }

    /// <summary>Empty doll slots show their slot name; with autosize it must fit inside the slot (current language).</summary>
    private static void LabelsFit()
    {
        ShowBagFirstPage();
        var bad = new List<string>();
        foreach (var s in ScreenPages.Slots(ScreenTab.Gear))
        {
            if (s.Shown != null || string.IsNullOrEmpty(s.Fallback.text)) continue;
            s.Fallback.ForceMeshUpdate();
            SelfTest.Log($"book: label {s.Key} '{s.Fallback.text}' font {s.Fallback.fontSize:0.#} in {s.W - 8}x{s.H - 8}, overflow {s.Fallback.isTextOverflowing}");
            if (s.Fallback.isTextOverflowing) bad.Add($"{s.Key} ({s.Fallback.text})");
        }
        SelfTest.Check("book: empty-slot labels fit their slots", bad.Count == 0, string.Join(", ", bad));
    }

    private static void Sort()
    {
        int before = InventoryActions.BagCount();
        ScreenHost.ShowModPage(ScreenTab.Bag);
        string r = ScreenPages.Click(ScreenTab.Bag, "sort", right: false);
        bool packed = Enumerable.Range(0, before).All(i => Pc.Inventory.Get(Inventory.Bag(i)) != null);
        SelfTest.Check("book: Sort packs the bag", r == "sort" && packed && InventoryActions.BagCount() == before, $"{r}, {before} items");
    }

    private static void DropAndDestroy()
    {
        int bag = InventoryActions.BagCount(), ground = Ground.Count;
        ScreenPages.Click(ScreenTab.Bag, Inventory.Bag(0), right: false);
        string drop = ScreenCard.Act("drop", Inventory.Bag(0));
        SelfTest.Check("book: Drop puts the item on the ground", drop == "dropped" && Ground.Count == ground + 1 && InventoryActions.BagCount() == bag - 1, drop);
        string first = ScreenCard.Act("destroy", Inventory.Bag(1));
        string second = ScreenCard.Act("destroy", Inventory.Bag(1));
        SelfTest.Check("book: Destroy needs a second click", first == "armed" && second == "destroyed" && InventoryActions.BagCount() == bag - 2, $"{first}, {second}");
    }

    private static void CharacterRows()
    {
        // COS-174: the first character page holds the attributes; stat rows start on the next one.
        if (ScreenPages.CharPage == 0) { ScreenPages.Page(ScreenTab.Character, 1); ScreenPages.Refresh(ScreenTab.Character); }
        var rows = ScreenPages.CurrentHits.Count(h => h.Key.StartsWith("row.", StringComparison.Ordinal));
        SelfTest.Check("book: the character page lists stat rows", ScreenHost.Tab == ScreenTab.Character && rows >= 8, $"{rows} rows");
    }

    private static void Cleanup()
    {
        SelfTest.Check("book: closed", !ScreenHost.IsOpen && !UI.CotsUi.AnyPanelOpen);
        ScreenCard.Hide();
        WorldState.SetRulesForTest(_savedRules ?? WorldState.Rules);
        Pc.Inventory.Restore(Array.Empty<KeyValuePair<string, ItemInstance>>());
        LootFeature.ClearAll();
        LocalPlayer.Transform.position = _home;
        Physics.SyncTransforms();
    }
}
