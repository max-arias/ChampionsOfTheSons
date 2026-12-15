using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChampionsOfTheSons.Mod.ModScreen;

/// <summary>One item slot drawn on the page.</summary>
internal sealed class PageSlot
{
    public string Key = "";
    public float X, Y, Size, W, H;
    public Image Bg = null!, Icon = null!, Tape = null!;
    public Image[] Frame = null!, SelectFrame = null!;
    public TextMeshProUGUI Level = null!, Amount = null!, Fallback = null!;
    /// <summary>Merge mode (COS-144): a paper veil over items that cannot join, a tick on picked ones, a NEW tag on merge results.</summary>
    public Image Dim = null!, TickBg = null!, NewBg = null!;
    public Image[] TickMarks = null!;
    public TextMeshProUGUI NewText = null!;
    /// <summary>The quickbar key number (COS-212): on a bag weapon that is bound, and always on a quickbar cell.</summary>
    public Image BadgeBg = null!;
    public TextMeshProUGUI Badge = null!;
    public ItemInstance? Shown;
    public bool Rendered, WasSelected;
}

/// <summary>
/// The mod screen's pages (COS-59, COS-168, COS-224): Inventory (paper doll and bag), Character (attributes, level, XP, stat sheet),
/// Spells and Perks (their own classes) and Help, each opened from the tab rail on the left. Built once in the window; refreshed
/// when the inventory or stats change. Clicks and hover come in as window pixels from <see cref="ScreenFeature"/>.
/// </summary>
internal static class ScreenPages
{
    public const int BagCols = 7, BagRows = 6, BagPerPage = BagCols * BagRows;
    /// <summary>Bag pages for the current filter (All shows every slot; a filter the matching items, then the empty slots).</summary>
    public static int BagPages => Math.Max(1, (BagKeys().Count + BagPerPage - 1) / BagPerPage);
    private const float Header = ScreenKit.Header, Left = ScreenKit.Left, Right = ScreenKit.Right, Bottom = ScreenKit.Bottom;
    private const float PagerY = ScreenKit.H - Bottom - 50, PagerH = 44;
    private const float NextX = ScreenKit.W - Right - 56, PrevX = NextX - 56 - 90, SortX = PrevX - 124;
    private const float XpW = ScreenKit.W - Left - Right;

    /// <summary>The mod page the book tab opens (the last one shown).</summary>
    public static ScreenTab LastTab { get; private set; } = ScreenTab.Gear;

    /// <summary>Page titles (COS-168: the sub-tabs beside the book replace the tabs that were drawn in the title bar).</summary>
    private static string TitleOf(ScreenTab tab) => tab switch
    {
        ScreenTab.Gear or ScreenTab.Bag => UiText.T("ui.book.tab.inventory", "Inventory"),
        ScreenTab.Character => UiText.T("ui.book.tab.character", "Character"),
        _ => UiText.T("ui.book.tab.help", "Help"),
    };

    /// <summary>Equip slots in a body shape, page pixels (x, y from the top-left, width, height).</summary>
    private const float DollX = Left + 68, DollY = Header + 40;
    private static readonly (string Key, float X, float Y, float W, float H)[] BodyLayout =
    {
        ("equip.helmet", DollX + 104, DollY, 72, 72),
        ("equip.chest", DollX + 90, DollY + 80, 100, 112),
        ("equip.pants", DollX + 90, DollY + 200, 100, 104),
        ("equip.boots", DollX + 104, DollY + 312, 72, 64),
        ("equip.shoulders", DollX, DollY + 80, 72, 72),
        ("equip.gloves", DollX, DollY + 160, 72, 72),
        ("equip.ring1", DollX + 12, DollY + 240, 56, 56),
        ("equip.amulet", DollX + 208, DollY + 80, 72, 72),
        ("equip.bracer", DollX + 208, DollY + 160, 72, 72),
        ("equip.ring2", DollX + 220, DollY + 240, 56, 56),
        ("equip.offhand", DollX + 290, DollY + 92, 70, 170),
    };

    /// <summary>The quickbar strip (COS-212): one cell per weapon key, down the left of the doll where the weapon slot was.</summary>
    private const float QbX = Left, QbTop = DollY + 20, QbCell = 52, QbGap = 7;
    private static readonly List<(int Index, PageSlot Slot)> QuickbarCells = new();

    /// <summary>A quickbar cell's page key ("qb.N", N the game hotkey index) and back.</summary>
    public static string CellKey(int index) => "qb." + index;
    public static int CellIndex(string key) => key.StartsWith("qb.", StringComparison.Ordinal) && int.TryParse(key.AsSpan(3), out var i) ? i : -1;

    /// <summary>The inventory slot a page key stands for: a bag or equip slot itself, a quickbar cell's bound bag slot, or null.</summary>
    public static string? SlotOf(string? key)
    {
        if (key == null) return null;
        int i = CellIndex(key);
        return i >= 0 ? Pc.WeaponBar.SlotOf(i) : key;
    }

    /// <summary>The item under a page key (quickbar cells resolve to their bound weapon).</summary>
    public static ItemInstance? ItemAt(string? key) => SlotOf(key) is { } slot ? Pc.Inventory.Get(slot) : null;

    private static TextMeshProUGUI _gearStats = null!;
    private static Image _ghost = null!;

    /// <summary>Bag filters (layout D, Max's pick): All, Weapons (weapons and off-hands), Armor, Jewelry.</summary>
    private static readonly (string Key, string Fallback, float W)[] Filters =
    {
        ("ui.book.filter.all", "All", 70), ("ui.book.filter.weapons", "Weapons", 120), ("ui.book.filter.armor", "Armor", 120), ("ui.book.filter.jewelry", "Jewelry", 120),
    };
    private static readonly List<(Image Bg, TextMeshProUGUI Text, float X)> FilterChips = new();
    private const float BagX = Left + 452, ChipY = Header + 14, ChipH = 36, BagY = ChipY + ChipH + 12, BagCell = 72, BagGap = 8;
    public static int Filter { get; private set; }
    private static RectTransform _charStats = null!;

    private static bool Matches(ItemInstance item, int filter)
    {
        if (filter == 0) return true;
        if (!ModContent.Db.Items.TryGetValue(item.BaseId, out var def)) return false;
        return filter switch
        {
            1 => def.Type is "weapon" or "shield" or "quiver" or "spell_scroll",
            2 => def.Type is "helmet" or "chest_armor" or "pants" or "boot" or "shoulder_armor" or "glove" or "bracer",
            3 => def.Type is "ring" or "amulet",
            _ => true,
        };
    }

    /// <summary>The bag slot keys the grid shows, in order. All: every slot in its real place. A filter: the matching items in
    /// slot order, then every empty slot, so items not in the filter are hidden while items can still be dropped on an empty
    /// cell or swapped with each other (COS-233, COS-246).</summary>
    private static List<string> BagKeys()
    {
        var keys = new List<string>(LootRoller.BagSlots);
        if (Filter == 0)
        {
            for (int i = 0; i < LootRoller.BagSlots; i++) keys.Add(Inventory.Bag(i));
            return keys;
        }
        var empty = new List<string>();
        for (int i = 0; i < LootRoller.BagSlots; i++)
        {
            var key = Inventory.Bag(i);
            var item = Pc.Inventory.Get(key);
            if (item == null) empty.Add(key);
            else if (Matches(item, Filter)) keys.Add(key);
        }
        keys.AddRange(empty);
        return keys;
    }

    private static RectTransform _gear = null!, _char = null!, _help = null!, _spells = null!, _perksPage = null!;
    private static TextMeshProUGUI _helpTitle = null!, _helpBody = null!, _helpPager = null!;
    private static readonly List<(TextMeshProUGUI Name, TextMeshProUGUI Key)> HelpRows = new();
    private const float HelpRowH = 30;
    public static int HelpPage { get; private set; }
    private static readonly List<PageSlot> GearSlots = new(), BagSlots = new();
    private static readonly List<PageHit> Hits = new();
    private static TextMeshProUGUI _sets = null!, _gearCount = null!, _bagPager = null!, _charPager = null!;
    private static TextMeshProUGUI _level = null!, _xpText = null!, _perks = null!;
    private static RectTransform _xpFill = null!;
    private static readonly List<(TextMeshProUGUI Name, TextMeshProUGUI Value, Image Shade)> Rows = new();
    private static List<SheetRow> _sheet = new();
    private static bool _dirty = true;

    public static int BagPage { get; private set; }
    public static int CharPage { get; private set; }

    /// <summary>Character pages: the stat pages plus the stat box page (set when the sheet is built).</summary>
    public static int CharPages { get; private set; } = 3;

    /// <summary>Stat rows per page: two columns of <see cref="RowsPerColumn"/> on the wide window (COS-224).</summary>
    private const int RowsPerColumn = 17, RowsPerPage = RowsPerColumn * 2;
    private const float ColGap = 28, ColW = (XpW - ColGap) / 2;

    /// <summary>The selected slot key (equip.* or bag.N), shown with a red frame.</summary>
    public static string? Selected { get; set; }

    /// <summary>The quickbar cells on the Gear page (self-tests).</summary>
    public static IEnumerable<PageSlot> QuickbarSlots => QuickbarCells.Select(c => c.Slot).Where(s => s.Key.Length > 0);

    public static IReadOnlyList<PageSlot> Slots(ScreenTab tab) => tab == ScreenTab.Gear ? GearSlots : tab == ScreenTab.Bag ? BagSlots : Array.Empty<PageSlot>();

    public static IReadOnlyList<PageHit> CurrentHits => Hits;

    private static PlayerCharacter Pc => PlayerState.Character;

    public static void MarkDirty() => _dirty = true;

    // ------------------------------------------------------------------ build

    public static void Build(RectTransform page)
    {
        BuildRail(page);
        _gear = ScreenKit.Fill(page, "gear");
        _char = ScreenKit.Fill(page, "character");
        _help = ScreenKit.Fill(page, "help");
        BuildGear();
        BuildCharacter();
        BuildHelp();
        _spells = ScreenSpellsPage.Build(page);
        _perksPage = ScreenPerksPage.Build(page);
        Pc.Inventory.Changed += MarkDirty;
        Pc.Stats.Changed += MarkDirty;
        Pc.WeaponBar.Changed += MarkDirty;
        Pc.SelectionChanged += MarkDirty;
        Show(ScreenTab.None);
    }

    // The tab rail (COS-224): the five pages down the left edge of the window, always shown.
    private static readonly ScreenTab[] RailTabs = { ScreenTab.Character, ScreenTab.Gear, ScreenTab.Spells, ScreenTab.Perks, ScreenTab.Help };
    private static readonly List<(ScreenTab Tab, Image Bg, TextMeshProUGUI Text)> RailChips = new();
    private const float RailX = 16, RailY = Header, RailH = 56, RailGap = 8, RailChipW = ScreenKit.RailW - 2 * RailX;

    /// <summary>The tabs the rail shows, top to bottom (self-tests).</summary>
    public static IReadOnlyList<ScreenTab> Tabs => RailTabs;

    /// <summary>A rail tab's rectangle in window pixels.</summary>
    public static PageHit TabHit(ScreenTab tab)
    {
        int i = Math.Max(0, Array.IndexOf(RailTabs, tab == ScreenTab.Bag ? ScreenTab.Gear : tab));
        return new PageHit("tab." + RailTabs[i], RailX, RailY + i * (RailH + RailGap), RailChipW, RailH);
    }

    private static string RailName(ScreenTab tab) => tab switch
    {
        ScreenTab.Spells => UiText.T("ui.book.tab.spells", "Spells"),
        ScreenTab.Perks => UiText.T("ui.book.tab.perks", "Perks"),
        _ => TitleOf(tab),
    };

    private static void BuildRail(RectTransform page)
    {
        var rail = ScreenKit.Fill(page, "rail");
        ScreenKit.Box(rail, "rail-rule", ScreenKit.RailW, 12, 2, ScreenKit.H - 24, ScreenKit.TitleBar);
        ScreenKit.Box(rail, "detail-rule", ScreenKit.W - ScreenKit.DetailW - 12, 12, 2, ScreenKit.H - 24, ScreenKit.TitleBar);
        foreach (var tab in RailTabs)
        {
            var h = TabHit(tab);
            RailChips.Add((tab, ScreenKit.Box(rail, "rail-" + tab, h.X, h.Y, h.W, h.H, ScreenKit.PaperShade),
                ScreenKit.Text(rail, "rail-text-" + tab, h.X + 14, h.Y, h.W - 20, h.H, RailName(tab), 22, ScreenKit.Ink)));
        }
    }

    private static void RefreshRail(ScreenTab tab)
    {
        if (tab == ScreenTab.Bag) tab = ScreenTab.Gear;
        foreach (var (own, bg, text) in RailChips)
        {
            bool on = own == tab;
            bg.color = on ? ScreenKit.TitleBar : ScreenKit.PaperShade;
            text.color = on ? ScreenKit.Accent : ScreenKit.Ink;
            text.text = RailName(own);
            Hits.Add(TabHit(own));
        }
    }

    /// <summary>The title bar: the page's name on the left, a short note on the right (returned).</summary>
    private static TextMeshProUGUI TitleBar(RectTransform root, ScreenTab own)
    {
        ScreenKit.Box(root, "titlebar", Left - 12, 0, ScreenKit.W - Left - Right + 24, Header - 14, ScreenKit.TitleBar);
        ScreenKit.Text(root, "title", Left, 12, 320, Header - 26, TitleOf(own).ToUpperInvariant(), 26, ScreenKit.TitleText);
        return ScreenKit.Text(root, "title-right", ScreenKit.W - Right - 230, 12, 224, Header - 26, "", 20, ScreenKit.TitleText, TextAlignmentOptions.MidlineRight);
    }

    private static PageSlot Slot(RectTransform root, string key, float x, float y, float size, string? emptyLabel) =>
        Slot(root, key, x, y, size, size, emptyLabel);

    /// <summary>A slot of any shape (weapons and armor pieces are taller); the icon stays square in the middle.</summary>
    private static PageSlot Slot(RectTransform root, string key, float x, float y, float w, float h, string? emptyLabel)
    {
        float size = Mathf.Min(w, h), icon = size * 0.76f;
        var s = new PageSlot { Key = key, X = x, Y = y, Size = size, W = w, H = h };
        s.Bg = ScreenKit.Box(root, key, x, y, w, h, ScreenKit.PaperShade);
        s.Frame = ScreenKit.Frame(root, x, y, w, h, ScreenKit.InkFaint, 2);
        s.Tape = ScreenKit.Box(root, key + "-tape", x - 6, y - 4, size * 0.42f, 14, Color.clear);
        s.Tape.rectTransform.localRotation = Quaternion.Euler(0, 0, 18);
        s.Icon = ScreenKit.Box(root, key + "-icon", x + (w - icon) / 2, y + (h - icon) / 2, icon, icon, Color.white);
        s.Icon.preserveAspect = true;
        s.Icon.enabled = false;
        s.Fallback = ScreenKit.Text(root, key + "-label", x + 4, y + 4, w - 8, h - 8, emptyLabel ?? "", Mathf.Max(15, size * 0.17f), ScreenKit.InkFaint, TextAlignmentOptions.Center, wrap: true);
        // Empty-slot labels shrink to fit narrow slots ("Shoulders" wrapped in 72 px).
        s.Fallback.enableAutoSizing = true;
        s.Fallback.fontSizeMin = 10;
        s.Fallback.fontSizeMax = Mathf.Max(15, size * 0.17f);
        s.Fallback.enableWordWrapping = false;
        s.Level = ScreenKit.Text(root, key + "-lvl", x + 4, y + 2, w - 8, 22, "", 18, ScreenKit.Ink, TextAlignmentOptions.TopRight);
        s.Amount = ScreenKit.Text(root, key + "-amt", x + 4, y + h - 24, w - 8, 22, "", 18, ScreenKit.Ink, TextAlignmentOptions.BottomRight);
        s.SelectFrame = ScreenKit.Frame(root, x - 5, y - 5, w + 10, h + 10, ScreenKit.Select, 4);
        foreach (var f in s.SelectFrame) f.enabled = false;
        s.Dim = ScreenKit.Box(root, key + "-dim", x, y, w, h, new Color(ScreenKit.Paper.r, ScreenKit.Paper.g, ScreenKit.Paper.b, 0.72f));
        s.Dim.enabled = false;
        // A tick drawn from two bars on a red square, bottom right (the font may not have a check glyph).
        float tx = x + w - 28, ty = y + h - 28;
        s.TickBg = ScreenKit.Box(root, key + "-tick", tx, ty, 24, 24, ScreenKit.Select);
        var shortBar = ScreenKit.Box(root, key + "-tick-a", tx + 5, ty + 11, 8, 3, ScreenKit.TitleText);
        shortBar.rectTransform.localRotation = Quaternion.Euler(0, 0, -45);
        var longBar = ScreenKit.Box(root, key + "-tick-b", tx + 9, ty + 16, 13, 3, ScreenKit.TitleText);
        longBar.rectTransform.localRotation = Quaternion.Euler(0, 0, 50);
        s.TickMarks = new[] { s.TickBg, shortBar, longBar };
        foreach (var m in s.TickMarks) m.enabled = false;
        s.NewBg = ScreenKit.Box(root, key + "-new", x + 3, y + h - 21, 42, 18, ScreenKit.Good);
        s.NewText = ScreenKit.Text(root, key + "-new-text", x + 3, y + h - 21, 42, 18, UiText.T("ui.merge.new", "NEW"), 14, ScreenKit.TitleText, TextAlignmentOptions.Center);
        s.NewBg.enabled = false;
        s.NewText.enabled = false;
        s.BadgeBg = ScreenKit.Box(root, key + "-badge", x + 2, y + h - 22, 20, 20, ScreenKit.TitleBar);
        s.Badge = ScreenKit.Text(root, key + "-badge-text", x + 2, y + h - 22, 20, 20, "", 15, ScreenKit.TitleText, TextAlignmentOptions.Center);
        s.BadgeBg.enabled = false;
        s.Badge.enabled = false;
        return s;
    }

    private static void BuildGear()
    {
        _gearCount = TitleBar(_gear, ScreenTab.Gear);
        // Slots in the shape of a body (COS-59, Max's reference): head, chest, legs and feet down the middle,
        // shoulders/gloves/ring on one side, neck/bracer/ring on the other, weapon and off-hand as tall slots outside.
        foreach (var (key, x, y, w, h) in BodyLayout)
            GearSlots.Add(Slot(_gear, key, x, y, w, h, UiText.SlotName(key)));
        ScreenKit.Text(_gear, "qb-title", QbX - 10, QbTop - 26, QbCell + 20, 22, UiText.T("ui.quickbar.title", "Quickbar"), 16, ScreenKit.InkFaint, TextAlignmentOptions.Center);
        // The bag beside the doll (COS-224): a rule between them, the filter chips, the grid, then Sort and the pager.
        ScreenKit.Box(_gear, "bag-rule", BagX - 16, Header, 2, PagerY - Header - 12, ScreenKit.InkFaint);
        float cx = BagX;
        foreach (var (key, fallback, w) in Filters)
        {
            var bg = ScreenKit.Box(_gear, "chip-" + key, cx, ChipY, w, ChipH, ScreenKit.PaperShade);
            var text = ScreenKit.Text(_gear, "chip-text-" + key, cx, ChipY, w, ChipH, UiText.T(key, fallback), 18, ScreenKit.Ink, TextAlignmentOptions.Center);
            FilterChips.Add((bg, text, cx));
            cx += w + 8;
        }
        for (int i = 0; i < BagPerPage; i++)
            BagSlots.Add(Slot(_gear, "page-bag-" + i, BagX + (i % BagCols) * (BagCell + BagGap), BagY + (i / BagCols) * (BagCell + BagGap), BagCell, null));
        _bagPager = Pager(_gear);
        _sortBg = ScreenKit.Box(_gear, "sort-bg", SortX, PagerY, 110, PagerH, ScreenKit.TitleBar);
        ScreenKit.Text(_gear, "sort", SortX, PagerY, 110, PagerH, UiText.T("ui.book.sort", "Sort"), 24, ScreenKit.TitleText, TextAlignmentOptions.Center);
        BuildMerge();
        // The dragged item's icon follows the cursor, drawn last so it sits over the slots.
        _ghost = ScreenKit.Box(_gear, "drag-ghost", 0, 0, BagCell * 0.8f, BagCell * 0.8f, new Color(1, 1, 1, 0.85f));
        _ghost.preserveAspect = true;
        _ghost.enabled = false;
    }

    // Merge mode (COS-144, layout E): the Merge button left of Sort; in merge mode a strip replaces the filter chips and the
    // pager row holds Cancel and "Merge n/N".
    private const float MergeX = SortX - 118, MergeW = 110, CancelX = BagX, CancelW = 100, GoX = CancelX + CancelW + 6, GoW = SortX - 6 - GoX;
    private const float StripX = BagX, StripW = ScreenKit.W - Right - BagX;
    private static Image _sortBg = null!, _mergeBg = null!, _cancelBg = null!, _goBg = null!, _stripBg = null!, _stripTape = null!;
    private static TextMeshProUGUI _mergeText = null!, _cancelText = null!, _goText = null!, _stripTitle = null!, _stripRule = null!, _stripPicked = null!;

    private static void BuildMerge()
    {
        _mergeBg = ScreenKit.Box(_gear, "merge-bg", MergeX, PagerY, MergeW, PagerH, ScreenKit.PaperShade);
        _mergeText = ScreenKit.Text(_gear, "merge", MergeX, PagerY, MergeW, PagerH, UiText.T("ui.merge.button", "Merge"), 24, ScreenKit.InkFaint, TextAlignmentOptions.Center);
        _cancelBg = ScreenKit.Box(_gear, "merge-cancel-bg", CancelX, PagerY, CancelW, PagerH, ScreenKit.PaperShade);
        _cancelText = ScreenKit.Text(_gear, "merge-cancel", CancelX, PagerY, CancelW, PagerH, UiText.T("ui.merge.cancel", "Cancel"), 22, ScreenKit.Ink, TextAlignmentOptions.Center);
        _goBg = ScreenKit.Box(_gear, "merge-go-bg", GoX, PagerY, GoW, PagerH, ScreenKit.Select);
        _goText = ScreenKit.Text(_gear, "merge-go", GoX, PagerY, GoW, PagerH, "", 22, ScreenKit.TitleText, TextAlignmentOptions.Center);
        float w = StripW;
        _stripBg = ScreenKit.Box(_gear, "merge-strip", StripX, ChipY - 4, w, ChipH + 8, ScreenKit.TitleBar);
        _stripTitle = ScreenKit.Text(_gear, "merge-strip-title", StripX + 10, ChipY - 4, 90, ChipH + 8, UiText.T("ui.merge.title", "MERGE"), 20, ScreenKit.TitleText);
        _stripTape = ScreenKit.Box(_gear, "merge-strip-tape", StripX + 100, ChipY + 4, 10, ChipH - 8, Color.clear);
        _stripRule = ScreenKit.Text(_gear, "merge-strip-rule", StripX + 118, ChipY - 4, 250, ChipH + 8, "", 17, ScreenKit.TitleText);
        _stripRule.enableAutoSizing = true;
        _stripRule.fontSizeMin = 12;
        _stripRule.fontSizeMax = 17;
        _stripPicked = ScreenKit.Text(_gear, "merge-strip-picked", StripX + 370, ChipY - 4, w - 380, ChipH + 8, "", 16, ScreenKit.TitleText, TextAlignmentOptions.MidlineRight);
        _stripPicked.enableAutoSizing = true;
        _stripPicked.fontSizeMin = 11;
        _stripPicked.fontSizeMax = 16;
    }

    private static void RefreshMerge()
    {
        bool on = ScreenMerge.Active;
        foreach (var (bg, text, _) in FilterChips) { bg.enabled = !on; text.enabled = !on; }
        _stripBg.enabled = _stripTitle.enabled = _stripRule.enabled = _stripPicked.enabled = _stripTape.enabled = on;
        _mergeBg.enabled = _mergeText.enabled = !on;
        _cancelBg.enabled = _cancelText.enabled = _goBg.enabled = _goText.enabled = on;
        _sortBg.color = on ? ScreenKit.PaperShade : ScreenKit.TitleBar;
        if (on)
        {
            _stripTape.color = ScreenKit.RarityColor((int)ScreenMerge.Kind.Rarity);
            _stripRule.text = ScreenMerge.RuleText();
            _stripPicked.text = ScreenMerge.PickedText();
            _goText.text = string.Format(UiText.T("ui.merge.go", "Merge {0}/{1}"), ScreenMerge.Picks.Count, ScreenMerge.Need);
            _goBg.color = ScreenMerge.Ready ? ScreenKit.Select : ScreenKit.PaperShade;
            _goText.color = ScreenMerge.Ready ? ScreenKit.TitleText : ScreenKit.InkFaint;
            Hits.Add(new PageHit("merge.cancel", CancelX, PagerY, CancelW, PagerH));
            Hits.Add(new PageHit("merge.go", GoX, PagerY, GoW, PagerH));
        }
        else
        {
            bool can = ScreenMerge.CanStart(Selected);
            _mergeBg.color = can ? ScreenKit.Select : ScreenKit.PaperShade;
            _mergeText.color = can ? ScreenKit.TitleText : ScreenKit.InkFaint;
            Hits.Add(new PageHit("merge.start", MergeX, PagerY, MergeW, PagerH));
        }
    }

    private static TextMeshProUGUI Pager(RectTransform root)
    {
        ScreenKit.Box(root, "prev-bg", PrevX, PagerY, 56, PagerH, ScreenKit.TitleBar);
        ScreenKit.Text(root, "prev", PrevX, PagerY, 56, PagerH, "<", 30, ScreenKit.TitleText, TextAlignmentOptions.Center);
        ScreenKit.Box(root, "next-bg", NextX, PagerY, 56, PagerH, ScreenKit.TitleBar);
        ScreenKit.Text(root, "next", NextX, PagerY, 56, PagerH, ">", 30, ScreenKit.TitleText, TextAlignmentOptions.Center);
        return ScreenKit.Text(root, "pager", PrevX + 56, PagerY, 90, PagerH, "", 26, ScreenKit.Ink, TextAlignmentOptions.Center);
    }

    private static void BuildCharacter()
    {
        TitleBar(_char, ScreenTab.Character);
        _level = ScreenKit.Text(_char, "level", Left, Header + 8, 320, 48, "", 40, ScreenKit.Ink);
        _perks = ScreenKit.Text(_char, "perks", Left + 300, Header + 14, XpW - 300, 40, "", 22, ScreenKit.Good, TextAlignmentOptions.MidlineRight);
        ScreenKit.Box(_char, "xp-back", Left, Header + 62, XpW, 16, ScreenKit.PaperShade);
        _xpFill = ScreenKit.Box(_char, "xp-fill", Left, Header + 62, XpW, 16, ScreenKit.RarityColor(3)).rectTransform;
        _xpText = ScreenKit.Text(_char, "xp-text", Left, Header + 80, XpW, 28, "", 20, ScreenKit.InkFaint, TextAlignmentOptions.Center);
        _charPager = Pager(_char);
        BuildAttributes();
        // Page 3: the stat box and set bonuses (moved off the Gear page to make room for the bag).
        _charStats = ScreenKit.Fill(_char, "char-stats");
        float boxY = Header + 124;
        ScreenKit.Box(_charStats, "stats-box", Left, boxY, XpW, 70, ScreenKit.TitleBar);
        _gearStats = ScreenKit.Text(_charStats, "stats", Left + 16, boxY, XpW - 32, 70, "", 24, ScreenKit.TitleText, TextAlignmentOptions.Center);
        float setsY = boxY + 86;
        ScreenKit.Text(_charStats, "sets-title", Left, setsY, 560, 30, UiText.T("ui.book.sets", "Set bonuses"), 24, ScreenKit.Ink);
        _sets = ScreenKit.Text(_charStats, "sets", Left, setsY + 34, XpW, PagerY - setsY - 44, "", 20, ScreenKit.Ink, TextAlignmentOptions.TopLeft, wrap: true);
    }

    // Attributes (COS-174): the first character page. One row each: name and value, what a point gives, - and +.
    private static RectTransform _attr = null!;
    private static TextMeshProUGUI _attrLeft = null!, _attrResetText = null!;
    private static Image _attrResetBg = null!;
    private static readonly List<(string Id, TextMeshProUGUI Name, TextMeshProUGUI Value, TextMeshProUGUI Per, Image MinusBg, Image PlusBg)> AttrRows = new();
    private const float AttrTop = Header + 156, AttrRowH = 104, AttrBtn = 52, PlusX = ScreenKit.W - Right - AttrBtn, MinusX = PlusX - AttrBtn - 10;
    private const float ResetX = Left, ResetW = 230, ResetY = AttrTop + 4 * AttrRowH + 8, ResetH = 44;
    private static bool _attrArmed;
    private static float _attrArmedAt;

    private static void BuildAttributes()
    {
        _attr = ScreenKit.Fill(_char, "attributes");
        _attrLeft = ScreenKit.Text(_attr, "attr-left", Left, AttrTop - 34, XpW, 30, "", 22, ScreenKit.Good);
        for (int i = 0; i < AttributePoints.Ids.Length; i++)
        {
            var id = AttributePoints.Ids[i];
            float y = AttrTop + i * AttrRowH;
            ScreenKit.Box(_attr, "attr-shade-" + id, Left - 6, y, XpW + 12, AttrRowH - 10, i % 2 == 0 ? ScreenKit.RowShade : Color.clear);
            var name = ScreenKit.Text(_attr, "attr-name-" + id, Left, y + 6, 300, 38, "", 30, ScreenKit.Ink);
            var value = ScreenKit.Text(_attr, "attr-value-" + id, Left + 300, y + 6, MinusX - Left - 310, 38, "", 30, ScreenKit.Accent, TextAlignmentOptions.MidlineRight);
            var per = ScreenKit.Text(_attr, "attr-per-" + id, Left, y + 46, MinusX - Left - 10, AttrRowH - 60, "", 17, ScreenKit.Ink, TextAlignmentOptions.TopLeft, wrap: true);
            var minus = ScreenKit.Box(_attr, "attr-minus-bg-" + id, MinusX, y + 20, AttrBtn, AttrBtn, ScreenKit.PaperShade);
            ScreenKit.Text(_attr, "attr-minus-" + id, MinusX, y + 20, AttrBtn, AttrBtn, "-", 34, ScreenKit.Ink, TextAlignmentOptions.Center);
            var plus = ScreenKit.Box(_attr, "attr-plus-bg-" + id, PlusX, y + 20, AttrBtn, AttrBtn, ScreenKit.PaperShade);
            ScreenKit.Text(_attr, "attr-plus-" + id, PlusX, y + 20, AttrBtn, AttrBtn, "+", 34, ScreenKit.Ink, TextAlignmentOptions.Center);
            AttrRows.Add((id, name, value, per, minus, plus));
        }
        _attrResetBg = ScreenKit.Box(_attr, "attr-reset-bg", ResetX, ResetY, ResetW, ResetH, ScreenKit.TitleBar);
        _attrResetText = ScreenKit.Text(_attr, "attr-reset", ResetX, ResetY, ResetW, ResetH, "", 20, ScreenKit.TitleText, TextAlignmentOptions.Center);
        ScreenKit.Text(_attr, "attr-hint", ResetX + ResetW + 10, ResetY, XpW - ResetW - 10, ResetH,
            UiText.T("ui.book.attr.hint", "Right-click + or - for 10. Free to change."), 16, ScreenKit.Ink, TextAlignmentOptions.MidlineRight);
    }

    private static void RefreshAttributes()
    {
        if (_attrArmed && Time.unscaledTime - _attrArmedAt > 4) _attrArmed = false;
        int left = Pc.AttributePointsLeft;
        _attrLeft.text = string.Format(UiText.T("ui.book.attr.left", "{0} attribute points to spend"), left);
        _attrLeft.color = left > 0 ? ScreenKit.Good : ScreenKit.InkFaint;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var (id, name, value, per, minusBg, plusBg) in AttrRows)
        {
            float y = AttrTop + AttributePoints.Ids.ToList().IndexOf(id) * AttrRowH;
            int spent = Pc.Attributes.Get(id);
            name.text = Perks.PerkInfo.AttributeName(id);
            value.text = $"{Pc.Stats.Get(id).ToString("0", inv)}  <size=18><color={ScreenKit.HexOf(ScreenKit.InkFaint)}>({spent})</color></size>";
            per.text = Perks.PerkInfo.AttributePerPoint(id);
            minusBg.color = spent > 0 ? ScreenKit.PaperShade : new Color(ScreenKit.PaperShade.r, ScreenKit.PaperShade.g, ScreenKit.PaperShade.b, 0.4f);
            plusBg.color = left > 0 ? ScreenKit.Good : new Color(ScreenKit.PaperShade.r, ScreenKit.PaperShade.g, ScreenKit.PaperShade.b, 0.4f);
            Hits.Add(new PageHit("attr.minus." + id, MinusX, y + 20, AttrBtn, AttrBtn));
            Hits.Add(new PageHit("attr.plus." + id, PlusX, y + 20, AttrBtn, AttrBtn));
            Hits.Add(new PageHit("attr." + id, Left, y, MinusX - Left - 10, AttrRowH - 10));
        }
        _attrResetText.text = _attrArmed ? UiText.T("ui.book.perks.confirm", "Click again to refund") : UiText.T("ui.book.attr.reset", "Reset attributes");
        _attrResetBg.color = _attrArmed ? ScreenKit.Select : ScreenKit.TitleBar;
        Hits.Add(new PageHit("attr.reset", ResetX, ResetY, ResetW, ResetH));
    }

    private static string? ClickAttribute(string key, bool right)
    {
        int n = right ? 10 : 1;
        if (key.StartsWith("attr.plus.", StringComparison.Ordinal)) return "spent " + Pc.SpendAttribute(key.Substring("attr.plus.".Length), n);
        if (key.StartsWith("attr.minus.", StringComparison.Ordinal)) return "refunded " + Pc.RefundAttribute(key.Substring("attr.minus.".Length), n);
        if (key == "attr.reset")
        {
            if (!_attrArmed || Time.unscaledTime - _attrArmedAt > 4) { _attrArmed = true; _attrArmedAt = Time.unscaledTime; return "armed"; }
            _attrArmed = false;
            Pc.ResetAttributes();
            return "reset";
        }
        return key.StartsWith("attr.", StringComparison.Ordinal) ? "row" : null;
    }

    private static void BuildHelp()
    {
        TitleBar(_help, ScreenTab.Help);
        _helpTitle = ScreenKit.Text(_help, "help-title", Left, Header + 12, XpW, 48, "", 34, ScreenKit.Accent);
        ScreenKit.Box(_help, "help-rule", Left, Header + 64, XpW, 2, ScreenKit.InkFaint);
        _helpBody = ScreenKit.Text(_help, "help-body", Left, Header + 80, XpW, PagerY - Header - 96, "", 23, ScreenKit.Ink, TextAlignmentOptions.TopLeft, wrap: true);
        _helpPager = Pager(_help);
    }

    // ------------------------------------------------------------------ show / refresh

    public static void Show(ScreenTab tab)
    {
        _gear.gameObject.SetActive(tab is ScreenTab.Gear or ScreenTab.Bag);
        _char.gameObject.SetActive(tab == ScreenTab.Character);
        _help.gameObject.SetActive(tab == ScreenTab.Help);
        _spells.gameObject.SetActive(tab == ScreenTab.Spells);
        _perksPage.gameObject.SetActive(tab == ScreenTab.Perks);
        _dirty = true;
        Refresh(tab);
    }

    public static void Tick(ScreenTab tab)
    {
        if (_dirty) Refresh(tab);
    }

    public static void Refresh(ScreenTab tab)
    {
        _dirty = false;
        Hits.Clear();
        if (tab != ScreenTab.None) LastTab = tab;
        RefreshRail(tab);
        switch (tab)
        {
            case ScreenTab.Gear:
            case ScreenTab.Bag:
                RefreshGear();
                RefreshBag();
                break;
            case ScreenTab.Character: RefreshCharacter(); break;
            case ScreenTab.Help: RefreshHelp(); break;
            case ScreenTab.Spells: ScreenSpellsPage.Refresh(Hits); break;
            case ScreenTab.Perks: ScreenPerksPage.Refresh(Hits); break;
        }
    }

    private static void RefreshGear()
    {
        foreach (var s in GearSlots)
        {
            RenderSlot(s, Pc.Inventory.Get(s.Key));
            Hits.Add(new PageHit(s.Key, s.X, s.Y, s.W, s.H));
        }
        RefreshQuickbar();
        _gearCount.text = $"{UiText.T("ui.book.tab.bag", "Bag")} {InventoryActions.BagCount()}/{LootRoller.BagSlots}";
    }

    /// <summary>The quickbar cells follow the configured weapon keys (built on first use, one per key, up to six).</summary>
    private static void RefreshQuickbar()
    {
        var keys = ActionBar.ActionBarConfig.WeaponHotkeys;
        Pc.WeaponBar.WeaponKeys = keys;
        while (QuickbarCells.Count < Math.Min(keys.Count, 6))
        {
            int n = QuickbarCells.Count;
            float y = QbTop + n * (QbCell + QbGap);
            QuickbarCells.Add((-1, Slot(_gear, "qb-cell-" + n, QbX, y, QbCell, QbCell, "")));
        }
        for (int n = 0; n < QuickbarCells.Count; n++)
        {
            var s = QuickbarCells[n].Slot;
            if (n >= keys.Count) { s.Key = ""; RenderSlot(s, null, force: true); s.Fallback.text = ""; continue; }
            int index = keys[n];
            QuickbarCells[n] = (index, s);
            s.Key = CellKey(index);
            var slot = Pc.WeaponBar.SlotOf(index);
            RenderSlot(s, slot != null ? Pc.Inventory.Get(slot) : null, force: true);
            if (slot == null) s.Fallback.text = Bridge.HotkeyBridge.KeyLabel(index);
            s.BadgeBg.enabled = s.Badge.enabled = slot != null;
            s.Badge.text = Bridge.HotkeyBridge.KeyLabel(index);
            bool drawn = slot != null && slot == Pc.SelectedSlot && Pc.Drawn;
            foreach (var f in s.Frame) f.color = drawn ? ScreenKit.Good : ScreenKit.InkFaint;
            Hits.Add(new PageHit(s.Key, s.X, s.Y, s.W, s.H));
        }
    }

    private static void RefreshBag()
    {
        ScreenMerge.Validate();
        var keys = BagKeys();
        int pages = Math.Max(1, (keys.Count + BagPerPage - 1) / BagPerPage);
        BagPage = Math.Clamp(BagPage, 0, pages - 1);
        for (int i = 0; i < BagSlots.Count; i++)
        {
            var s = BagSlots[i];
            int index = BagPage * BagPerPage + i;
            bool exists = index < keys.Count;
            s.Key = exists ? keys[index] : "";
            RenderSlot(s, exists ? Pc.Inventory.Get(s.Key) : null, force: true);
            if (exists) Hits.Add(new PageHit(s.Key, s.X, s.Y, s.W, s.H));
        }
        for (int i = 0; i < FilterChips.Count; i++)
        {
            var (bg, text, x) = FilterChips[i];
            bool on = i == Filter;
            bg.color = on ? ScreenKit.TitleBar : ScreenKit.PaperShade;
            text.color = on ? ScreenKit.TitleText : ScreenKit.Ink;
            if (!ScreenMerge.Active) Hits.Add(new PageHit("filter." + i, x, ChipY, Filters[i].W, ChipH));
        }
        _bagPager.text = $"{BagPage + 1}/{pages}";
        AddPagerHits();
        Hits.Add(new PageHit("sort", SortX, PagerY, 110, PagerH));
        RefreshMerge();
    }

    private static void AddPagerHits()
    {
        Hits.Add(new PageHit("prev", PrevX, PagerY, 56, PagerH));
        Hits.Add(new PageHit("next", NextX, PagerY, 56, PagerH));
    }

    private static void RefreshCharacter()
    {
        var sum = SheetData.Summary(Pc);
        _level.text = $"{UiText.T("ui.sheet.level", "Level")} {sum.Level}";
        _perks.text = sum.PerkPoints > 0 ? $"{sum.PerkPoints} {UiText.T("ui.book.perk_points", "perk points")}" : "";
        _xpFill.sizeDelta = new Vector2(XpW * (float)sum.Fraction, 16);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        _xpText.text = $"{Math.Floor(sum.Xp).ToString("N0", inv)} / {sum.Goal.ToString("N0", inv)} XP";

        _sheet = SheetData.Build(Pc);
        // Page 1: attributes (COS-174). Then stat pages of whole sections, up to RowsPerPage rows each (COS-97); the last page is
        // the stat box and set bonuses.
        var pages = SheetData.Paginate(_sheet, RowsPerPage);
        CharPages = pages.Count + 2;
        if (CharPage >= CharPages) CharPage = CharPages - 1;
        bool attributes = CharPage == 0;
        bool statBox = CharPage == CharPages - 1;
        var rows = statBox || attributes ? new List<SheetRow>() : pages[CharPage - 1];
        _attr.gameObject.SetActive(attributes);
        if (attributes) RefreshAttributes();
        _charStats.gameObject.SetActive(statBox);
        if (statBox)
        {
            var st = Pc.Stats;
            _gearStats.text = $"{UiText.T("ui.sheet.armor", "Armor")} <b>{st.Get(StatIds.Armor).ToString("N0", inv)}</b>    "
                + $"{UiText.T("ui.sheet.max_health", "Max health")} <b>{Derived.MaxHealth(st).ToString("N0", inv)}</b>    "
                + $"{UiText.T("ui.sheet.melee_damage", "Melee damage")} <b>x{Derived.MeleeMultiplier(st).ToString("0.00", inv)}</b>";
            var sets = InventoryActions.SetBonusText(ScreenKit.HexOf(ScreenKit.Accent), ScreenKit.HexOf(ScreenKit.Good), ScreenKit.HexOf(ScreenKit.InkFaint));
            _sets.text = (sets.Length == 0 ? $"<color={ScreenKit.HexOf(ScreenKit.InkFaint)}>{UiText.T("ui.sets.none", "No set pieces equipped.")}</color>" : sets)
                + SheetData.PartyText(ScreenKit.HexOf(ScreenKit.Accent), ScreenKit.HexOf(ScreenKit.InkFaint));
        }
        const float rowH = 36, top = Header + 116;
        while (Rows.Count < rows.Count)
        {
            int i = Rows.Count;
            // Alternate rows are shaded so label and value read as one line on the tilted page.
            var shade = ScreenKit.Box(_char, "row-shade-" + i, Left - 6, 0, ColW + 12, rowH, i % 2 == 0 ? ScreenKit.RowShade : Color.clear);
            shade.transform.SetAsFirstSibling();
            Rows.Add((ScreenKit.Text(_char, "row-name-" + i, Left, 0, ColW - 150, rowH, "", 22, ScreenKit.Ink),
                ScreenKit.Text(_char, "row-value-" + i, Left + ColW - 150, 0, 150, rowH, "", 22, ScreenKit.Ink, TextAlignmentOptions.MidlineRight), shade));
        }
        for (int i = 0; i < Rows.Count; i++)
        {
            var (name, value, shadeImg) = Rows[i];
            bool on = i < rows.Count;
            name.gameObject.SetActive(on);
            value.gameObject.SetActive(on);
            shadeImg.gameObject.SetActive(on);
            if (!on) continue;
            var row = rows[i];
            float y = top + (i % RowsPerColumn) * rowH;
            float x = Left + (i / RowsPerColumn) * (ColW + ColGap);
            name.rectTransform.anchoredPosition = new Vector2(x, -y);
            shadeImg.rectTransform.anchoredPosition = new Vector2(x - 6, -y);
            value.rectTransform.anchoredPosition = new Vector2(x + ColW - 150, -y);
            name.text = row.Header ? $"<b>{row.Label.ToUpperInvariant()}</b>" : row.Label;
            name.color = row.Header ? ScreenKit.Accent : ScreenKit.Ink;
            value.text = row.Value;
            if (!row.Header) Hits.Add(new PageHit("row." + row.Id, x, y, ColW, rowH));
        }
        _charPager.text = $"{CharPage + 1}/{CharPages}";
        AddPagerHits();
    }

    private static void RefreshHelp()
    {
        int pages = ScreenGuide.Pages;
        HelpPage = Math.Clamp(HelpPage, 0, pages - 1);
        var (title, body) = ScreenGuide.Page(HelpPage, ScreenKit.HexOf(ScreenKit.Accent), ScreenKit.HexOf(ScreenKit.InkFaint));
        _helpTitle.text = title;
        // The Keys page: one fixed row per action (name left, key right) so each key sits on its line on the tilted page;
        // the body then holds only the footer, below the rows.
        var keys = HelpPage == 1 ? ScreenGuide.KeyRows() : new List<(string Name, string Key)>();
        float top = Header + 80;
        while (HelpRows.Count < keys.Count)
        {
            int n = HelpRows.Count;
            // Keys sit right after the names: the book is tilted, so a key at the far right edge reads as one row higher.
            HelpRows.Add((ScreenKit.Text(_help, "help-row-name-" + n, Left, top + n * HelpRowH, 230, HelpRowH, "", 23, ScreenKit.Ink, TextAlignmentOptions.MidlineLeft),
                ScreenKit.Text(_help, "help-row-key-" + n, Left + 240, top + n * HelpRowH, 160, HelpRowH, "", 23, ScreenKit.Accent, TextAlignmentOptions.MidlineLeft)));
        }
        for (int n = 0; n < HelpRows.Count; n++)
        {
            bool on = n < keys.Count;
            HelpRows[n].Name.gameObject.SetActive(on);
            HelpRows[n].Key.gameObject.SetActive(on);
            if (!on) continue;
            HelpRows[n].Name.text = keys[n].Name;
            HelpRows[n].Key.text = keys[n].Key;
        }
        float bodyTop = keys.Count > 0 ? top + keys.Count * HelpRowH + 16 : top;
        _helpBody.rectTransform.anchoredPosition = new Vector2(Left, -bodyTop);
        _helpBody.text = HelpPage == 1 ? ScreenGuide.KeysFooter(ScreenKit.HexOf(ScreenKit.InkFaint)) : body;
        _helpPager.text = $"{HelpPage + 1}/{pages}";
        AddPagerHits();
    }

    private static void RenderSlot(PageSlot s, ItemInstance? item, bool force = false)
    {
        bool selected = s.Key.Length > 0 && s.Key == Selected;
        if (selected != s.WasSelected)
        {
            foreach (var f in s.SelectFrame) f.enabled = selected;
            s.WasSelected = selected;
        }
        bool merging = ScreenMerge.Active && item != null;
        bool dim = merging && !ScreenMerge.Matches(s.Key);
        bool picked = merging && ScreenMerge.Picks.Contains(s.Key);
        bool isNew = ScreenMerge.IsNew(item);
        s.Dim.enabled = dim;
        foreach (var m in s.TickMarks) m.enabled = picked;
        s.NewBg.enabled = s.NewText.enabled = isNew;
        s.Bg.color = merging && !dim ? ScreenKit.Paper : ScreenKit.PaperShade;
        // A bound bag weapon shows its quickbar key; the drawn one is framed in green (COS-212).
        if (s.Key.StartsWith("bag.", StringComparison.Ordinal) || s.Key.Length == 0)
        {
            int qk = item != null && s.Key.Length > 0 ? Pc.WeaponBar.KeyOf(s.Key) : -1;
            s.BadgeBg.enabled = s.Badge.enabled = qk >= 0;
            if (qk >= 0) s.Badge.text = Bridge.HotkeyBridge.KeyLabel(qk);
            bool drawn = item != null && s.Key == Pc.SelectedSlot && Pc.Drawn;
            foreach (var f in s.Frame) f.color = drawn ? ScreenKit.Good : ScreenKit.InkFaint;
        }
        if (!force && s.Rendered && Equals(item, s.Shown)) return;
        s.Rendered = true;
        s.Shown = item;
        if (item == null)
        {
            s.Icon.enabled = false;
            s.Tape.color = Color.clear;
            s.Level.text = s.Amount.text = "";
            s.Fallback.text = s.Key.StartsWith("equip.", StringComparison.Ordinal) ? UiText.SlotName(s.Key) : "";
            s.Fallback.color = ScreenKit.InkFaint;
            return;
        }
        var sprite = Icons.IconCache.GetSprite(item.BaseId);
        s.Icon.sprite = sprite;
        s.Icon.enabled = sprite != null;
        s.Fallback.text = sprite == null ? UiText.ItemName(item) : "";
        s.Fallback.color = ScreenKit.Ink;
        s.Tape.color = ScreenKit.RarityColor((int)item.Rarity);
        bool leveled = ModContent.Db.Items.TryGetValue(item.BaseId, out var def) && !LootRoller.IsMaterialOrOther(def);
        s.Level.text = leveled ? item.Level.ToString() : "";
        s.Amount.text = item.Amount > 1 ? "x" + item.Amount : "";
    }

    // ------------------------------------------------------------------ input

    public static string? HitAt(Vector2 px)
    {
        foreach (var h in Hits)
            if (h.Contains(px)) return h.Key;
        return null;
    }

    public static void Page(ScreenTab tab, int delta)
    {
        if (tab is ScreenTab.Bag or ScreenTab.Gear) BagPage = (BagPage + delta + BagPages) % BagPages;
        else if (tab == ScreenTab.Character) CharPage = (CharPage + delta + CharPages) % CharPages;
        else if (tab == ScreenTab.Help) HelpPage = (HelpPage + delta + ScreenGuide.Pages) % ScreenGuide.Pages;
        else if (tab == ScreenTab.Spells) ScreenSpellsPage.Page = (ScreenSpellsPage.Page + delta + ScreenSpellsPage.Pages) % ScreenSpellsPage.Pages;
        else if (tab == ScreenTab.Perks)
        {
            // Shoulders and the wheel step through the trees.
            int i = Array.IndexOf(Perks.PerkInfo.Trees, ScreenPerksPage.Current);
            ScreenPerksPage.ShowTree(Perks.PerkInfo.Trees[(i + delta + Perks.PerkInfo.Trees.Length) % Perks.PerkInfo.Trees.Length]);
        }
        _dirty = true;
    }

    /// <summary>Shows the dragged item's icon centred on a page point; null hides it.</summary>
    public static void SetDragGhost(ItemInstance? item, Vector2 px)
    {
        if (_ghost == null) return;
        var sprite = item != null ? Icons.IconCache.GetSprite(item.BaseId) : null;
        _ghost.enabled = sprite != null;
        if (sprite == null) return;
        _ghost.sprite = sprite;
        float half = _ghost.rectTransform.sizeDelta.x / 2;
        _ghost.rectTransform.anchoredPosition = new Vector2(px.x - half, -(px.y - half));
        _ghost.transform.SetAsLastSibling();
    }

    /// <summary>
    /// A drag released on <paramref name="to"/>: bag to equip slot (equip, swapping out what was there), equip slot to
    /// bag (unequip into that slot, or swap with a fitting item), bag to bag (move or swap). Returns what happened.
    /// </summary>
    public static string Drop(string from, string? to)
    {
        _dirty = true;
        Selected = null;
        if (ScreenMerge.Active) return "cancel";
        // The quickbar (COS-212): a bag weapon dropped on a cell takes that key; cell to cell swaps keys; a cell dropped
        // anywhere else comes off the bar (the weapon stays in the bag).
        int fromCell = CellIndex(from), toCell = to != null ? CellIndex(to) : -1;
        if (fromCell >= 0)
        {
            if (toCell >= 0) return Pc.WeaponBar.SwapKeys(fromCell, toCell) ? "swapped keys" : "cancel";
            return Pc.WeaponBar.Unbind(fromCell) ? "unbound" : "cancel";
        }
        if (toCell >= 0) return InventoryActions.BindToKey(from, toCell) ? "bound" : "not a weapon";
        if (to == null || to == from) return "cancel";
        bool fromItem = from.StartsWith("bag.", StringComparison.Ordinal) || from.StartsWith("equip.", StringComparison.Ordinal);
        bool toItem = to.StartsWith("bag.", StringComparison.Ordinal) || to.StartsWith("equip.", StringComparison.Ordinal);
        if (!fromItem || !toItem || Pc.Inventory.Get(from) == null) return "cancel";
        return InventoryActions.MoveTo(from, to) ? "moved" : "no-fit";
    }

    /// <summary>
    /// A click on the page. Left: select a slot; with a bag item selected, a click on an equip slot equips it there.
    /// Right: equip or unequip right away. Returns what happened, for the log and tests.
    /// </summary>
    public static string Click(ScreenTab tab, string key, bool right)
    {
        switch (key)
        {
            case "tab.Gear": ScreenHost.ShowModPage(ScreenTab.Gear); return "tab";
            case "tab.None": return "none";
            case "tab.Bag": ScreenHost.ShowModPage(ScreenTab.Bag); return "tab";
            case "tab.Character": ScreenHost.ShowModPage(ScreenTab.Character); return "tab";
            case "tab.Help": ScreenHost.ShowModPage(ScreenTab.Help); return "tab";
            case "tab.Spells": ScreenHost.ShowModPage(ScreenTab.Spells); return "tab";
            case "tab.Perks": ScreenHost.ShowModPage(ScreenTab.Perks); return "tab";
            case "prev": Page(tab, -1); return "page";
            case "next": Page(tab, +1); return "page";
            case "sort":
                if (ScreenMerge.Active) return "merge-busy";
                InventoryActions.SortBag(); Selected = null; return "sort";
            case "merge.start":
                if (Selected == null || !ScreenMerge.Start(Selected)) return "merge-off";
                Selected = null;
                _dirty = true;
                return "merge-start";
            case "merge.cancel":
                Selected = ScreenMerge.Cancel();
                _dirty = true;
                return "merge-cancel";
            case "merge.go":
                var merged = ScreenMerge.Go();
                _dirty = true;
                if (merged is not { Ok: true }) return merged == null ? "merge-not-ready" : "merge-error " + merged.Error;
                if (!ScreenMerge.Active) Selected = merged.Slot;
                return "merged";
            case "filter.0": case "filter.1": case "filter.2": case "filter.3":
                Filter = key[^1] - '0';
                BagPage = 0;
                _dirty = true;
                return "filter";
        }
        if (key.StartsWith("row.", StringComparison.Ordinal)) return "row";
        _dirty = true;
        if (tab == ScreenTab.Character && ClickAttribute(key, right) is string attr) return attr;
        if (tab == ScreenTab.Spells) return ScreenSpellsPage.Click(key) ?? "none";
        if (tab == ScreenTab.Perks) return ScreenPerksPage.Click(key, right) ?? "none";
        int cell = CellIndex(key);
        if (cell >= 0)
        {
            // Right-click (pad West) takes the weapon off the key; a click with a bag weapon selected puts it on (pad: South on
            // the weapon, then South on the cell).
            _dirty = true;
            if (right) { Selected = null; return Pc.WeaponBar.Unbind(cell) ? "unbound" : "none"; }
            if (Selected != null && InventoryActions.IsBagWeapon(Selected))
            {
                bool ok = InventoryActions.BindToKey(Selected, cell);
                Selected = null;
                return ok ? "bound" : "not a weapon";
            }
            Selected = null;
            return "cell";
        }
        var item = Pc.Inventory.Get(key);
        _dirty = true;
        ScreenMerge.ClearNew(item);
        if (ScreenMerge.Active) return right ? "merge-busy" : "merge-" + ScreenMerge.Toggle(key);
        if (right)
        {
            Selected = null;
            // Hearts say "right-click to consume": a usable item is used, not equipped (Max 2026-12-13).
            if (InventoryActions.IsUsable(key)) return InventoryActions.Use(key) ? "used" : "none";
            if (InventoryActions.IsBagWeapon(key)) return "quickbar " + InventoryActions.ToggleQuickbar(key);
            return item != null && InventoryActions.ToggleEquip(key) ? "toggle" : "none";
        }
        if (Selected != null && Selected.StartsWith("bag.", StringComparison.Ordinal) && key.StartsWith("equip.", StringComparison.Ordinal))
        {
            bool ok = InventoryActions.EquipInto(Selected, key);
            Selected = null;
            return ok ? "equip-into" : "no-fit";
        }
        Selected = item == null || Selected == key ? null : key;
        return Selected == null ? "deselect" : "select";
    }
}
