using ChampionsOfTheSons.Core.Content;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Perks;
using ChampionsOfTheSons.Mod.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChampionsOfTheSons.Mod.ModScreen;

/// <summary>
/// The book's Perks page (COS-168): six tree chips, one tree drawn from the perks' x/y (COS-222: tiers, the root at the bottom and
/// each perk above the one that unlocks it), and free refunds of the tree or of everything (COS-170). Click a perk to see it on the
/// card; click it again (or right-click) to buy it. The perks the picked one still needs get a blue frame.
/// </summary>
internal static class ScreenPerksPage
{
    private const float Left = ScreenKit.Left, Right = ScreenKit.Right, Header = ScreenKit.Header;
    private const float ChipY = Header + 6, ChipH = 40, ChipGap = 4;
    private const float AreaX = Left, AreaY = ChipY + ChipH + 12, AreaW = ScreenKit.W - Left - Right;
    private const float FootY = ScreenKit.H - ScreenKit.Bottom - 50, FootH = 44, AreaH = FootY - 12 - AreaY;
    private const float RefundTreeX = Left, RefundTreeW = 190, RefundAllX = Left + RefundTreeW + 8, RefundAllW = 170;
    private const float ArmSeconds = 4;

    private sealed class Node
    {
        public PerkDef Def = null!;
        public float X, Y, Size;
        public Image Bg = null!, Icon = null!;
        public Image[] Frame = null!, Picked = null!;
        public TextMeshProUGUI Label = null!, Count = null!;
    }

    private sealed class Tree
    {
        public RectTransform Root = null!;
        public readonly List<Node> Nodes = new();
        public readonly List<(string From, Image[] Lines)> Edges = new();
    }

    private static RectTransform _root = null!;
    private static TextMeshProUGUI _title = null!, _points = null!, _refundTreeText = null!, _refundAllText = null!;
    private static Image _refundTreeBg = null!, _refundAllBg = null!;
    private static readonly List<(Image Bg, TextMeshProUGUI Text)> Chips = new();
    private static readonly Dictionary<PerkCategory, Tree> Trees = new();
    private static readonly Color Needed = ScreenKit.Hex("#4F7FA6");
    private static string? _armed;
    private static float _armedAt;

    public static PerkCategory Current { get; private set; } = PerkCategory.MeleeOffense;

    /// <summary>The perk clicked last (shown with a red frame; a second click buys it).</summary>
    public static string? Selected { get; private set; }

    private static PlayerCharacter Pc => PlayerState.Character;

    public static RectTransform Build(RectTransform page)
    {
        _root = ScreenKit.Fill(page, "perks");
        ScreenKit.Box(_root, "titlebar", Left - 12, 0, ScreenKit.W - Left - Right + 24, Header - 14, ScreenKit.TitleBar);
        _title = ScreenKit.Text(_root, "title", Left, 12, 300, Header - 26, UiText.T("ui.book.tab.perks", "Perks").ToUpperInvariant(), 26, ScreenKit.TitleText);
        _points = ScreenKit.Text(_root, "points", Left + 260, 12, ScreenKit.W - Left - Right - 260, Header - 26, "", 22, ScreenKit.TitleText, TextAlignmentOptions.MidlineRight);
        float chipW = (AreaW - ChipGap * (PerkInfo.Trees.Length - 1)) / PerkInfo.Trees.Length;
        for (int i = 0; i < PerkInfo.Trees.Length; i++)
        {
            float x = Left + i * (chipW + ChipGap);
            Chips.Add((ScreenKit.Box(_root, "tree-chip-" + i, x, ChipY, chipW, ChipH, ScreenKit.PaperShade),
                ScreenKit.Text(_root, "tree-chip-text-" + i, x, ChipY, chipW, ChipH, PerkInfo.CategoryName(PerkInfo.Trees[i]), 18, ScreenKit.Ink, TextAlignmentOptions.Center)));
        }
        foreach (var cat in PerkInfo.Trees) Trees[cat] = BuildTree(cat);
        _refundTreeBg = ScreenKit.Box(_root, "refund-tree-bg", RefundTreeX, FootY, RefundTreeW, FootH, ScreenKit.TitleBar);
        _refundTreeText = ScreenKit.Text(_root, "refund-tree", RefundTreeX, FootY, RefundTreeW, FootH, "", 20, ScreenKit.TitleText, TextAlignmentOptions.Center);
        _refundAllBg = ScreenKit.Box(_root, "refund-all-bg", RefundAllX, FootY, RefundAllW, FootH, ScreenKit.TitleBar);
        _refundAllText = ScreenKit.Text(_root, "refund-all", RefundAllX, FootY, RefundAllW, FootH, "", 20, ScreenKit.TitleText, TextAlignmentOptions.Center);
        ScreenKit.Text(_root, "free-note", RefundAllX + RefundAllW + 10, FootY, ScreenKit.W - Right - RefundAllX - RefundAllW - 10, FootH,
            UiText.T("ui.book.perks.free", "Refunds are free"), 17, ScreenKit.InkFaint, TextAlignmentOptions.MidlineRight);
        return _root;
    }

    private static Tree BuildTree(PerkCategory cat)
    {
        var tree = new Tree { Root = ScreenKit.Fill(_root, "tree-" + cat) };
        var perks = ModContent.Db.Perks.Values.Where(p => p.Category == cat).ToList();
        if (perks.Count == 0) return tree;
        double minX = perks.Min(p => p.X), maxX = perks.Max(p => p.X), minY = perks.Min(p => p.Y), maxY = perks.Max(p => p.Y);
        double spanX = Math.Max(1, maxX - minX), spanY = Math.Max(1, maxY - minY);
        const float pad = 34;
        float unit = (float)Math.Min(Math.Min((AreaW - 2 * pad) / spanX, (AreaH - 2 * pad) / spanY), 80);
        float size = Mathf.Clamp(unit * 0.74f, 30, 58); // leaves room between two rows for the unlock lines' crossbar
        float offX = AreaX + (float)((AreaW - spanX * unit) / 2), offY = AreaY + (float)((AreaH - spanY * unit) / 2);
        Vector2 Center(PerkDef p) => new(offX + (float)((p.X - minX) * unit), offY + (float)((p.Y - minY) * unit));

        // Lines follow the unlock path only. Extra requirements (Requires) are named on the card and framed when the perk is picked.
        foreach (var p in perks)
            foreach (var parentId in p.UnlockPath)
                if (ModContent.Db.Perks.TryGetValue(parentId, out var parent) && parent.Category == cat)
                    tree.Edges.Add((parent.Id, Elbow(tree.Root, Center(parent), Center(p))));
        foreach (var p in perks)
        {
            var c = Center(p);
            float x = c.x - size / 2, y = c.y - size / 2;
            var n = new Node { Def = p, X = x, Y = y, Size = size };
            n.Bg = ScreenKit.Box(tree.Root, "node-" + p.Id, x, y, size, size, ScreenKit.PaperShade);
            n.Icon = ScreenKit.Box(tree.Root, "node-icon-" + p.Id, x + 4, y + 4, size - 8, size - 8, Color.white);
            n.Icon.preserveAspect = true;
            var sprite = Icons.IconCache.GetSprite(p.Id);
            n.Icon.sprite = sprite;
            n.Icon.enabled = sprite != null;
            n.Label = ScreenKit.Text(tree.Root, "node-label-" + p.Id, x + 2, y + 2, size - 4, size - 4, sprite == null ? PerkInfo.Name(p.Id, p.Name) : "", 10,
                ScreenKit.Ink, TextAlignmentOptions.Center, wrap: true);
            n.Frame = ScreenKit.Frame(tree.Root, x, y, size, size, ScreenKit.InkFaint, 3);
            n.Picked = ScreenKit.Frame(tree.Root, x - 4, y - 4, size + 8, size + 8, ScreenKit.Select, 3);
            foreach (var f in n.Picked) f.enabled = false;
            n.Count = ScreenKit.Text(tree.Root, "node-count-" + p.Id, x, y + size - 18, size - 3, 18, "", 14, ScreenKit.Ink, TextAlignmentOptions.BottomRight);
            tree.Nodes.Add(n);
        }
        tree.Root.gameObject.SetActive(false);
        return tree;
    }

    /// <summary>An unlock line from a to b (page pixels): straight when they share a column, else up, across halfway and up again.</summary>
    private static Image[] Elbow(Transform parent, Vector2 a, Vector2 b)
    {
        const float t = 3;
        Image Bar(float x0, float y0, float x1, float y1) =>
            ScreenKit.Box(parent, "edge", Mathf.Min(x0, x1) - t / 2, Mathf.Min(y0, y1) - t / 2, Mathf.Abs(x1 - x0) + t, Mathf.Abs(y1 - y0) + t, ScreenKit.InkFaint);
        if (Mathf.Abs(a.x - b.x) < 1) return new[] { Bar(a.x, a.y, a.x, b.y) };
        float mid = (a.y + b.y) / 2;
        return new[] { Bar(a.x, a.y, a.x, mid), Bar(a.x, mid, b.x, mid), Bar(b.x, mid, b.x, b.y) };
    }

    private static Color StateColor(PerkState s) => s switch
    {
        PerkState.Bought => ScreenKit.Hex("#B8923A"),
        PerkState.Available => ScreenKit.Good,
        PerkState.NeedPoints => ScreenKit.Hex("#8A7A4A"),
        _ => ScreenKit.Hex("#6A5E50"), // locked: darker than faint ink so the shape still reads on a lit page
    };

    public static void Refresh(List<PageHit> hits)
    {
        if (_armed != null && Time.unscaledTime - _armedAt > ArmSeconds) _armed = null;
        int avail = Pc.Perks.AvailablePoints(Pc.Progress);
        _points.text = $"{UiText.T("ui.perks.points", "Points")}: <b>{avail}</b> / {Pc.Progress.TotalPerkPoints}";
        float chipW = (AreaW - ChipGap * (PerkInfo.Trees.Length - 1)) / PerkInfo.Trees.Length;
        for (int i = 0; i < PerkInfo.Trees.Length; i++)
        {
            bool on = PerkInfo.Trees[i] == Current;
            Chips[i].Bg.color = on ? ScreenKit.TitleBar : ScreenKit.PaperShade;
            Chips[i].Text.color = on ? ScreenKit.TitleText : ScreenKit.Ink;
            hits.Add(new PageHit("tree." + i, Left + i * (chipW + ChipGap), ChipY, chipW, ChipH));
        }
        foreach (var (cat, tree) in Trees) tree.Root.gameObject.SetActive(cat == Current);
        var t = Trees[Current];
        var needed = Selected != null && ModContent.Db.Perks.TryGetValue(Selected, out var picked)
            ? picked.UnlockPath.Concat(picked.Requires).Where(id => Pc.Perks.TimesBought(id) == 0).ToHashSet()
            : new HashSet<string>();
        foreach (var n in t.Nodes)
        {
            int times = Pc.Perks.TimesBought(n.Def.Id);
            var state = PerkInfo.StateOf(n.Def.Id);
            var frame = StateColor(state);
            foreach (var f in n.Frame) f.color = frame;
            bool need = needed.Contains(n.Def.Id);
            foreach (var f in n.Picked)
            {
                f.enabled = Selected == n.Def.Id || need;
                f.color = need ? Needed : ScreenKit.Select;
            }
            n.Bg.color = state == PerkState.Bought ? ScreenKit.Paper : ScreenKit.PaperShade;
            n.Icon.color = state == PerkState.Locked ? new Color(0.35f, 0.35f, 0.35f, 1f) : Color.white;
            n.Count.text = times > 1 || (times == 1 && n.Def.Stackable) ? "×" + times : "";
            hits.Add(new PageHit(n.Def.Id, n.X, n.Y, n.Size, n.Size)); // perk ids already start with "perk."
        }
        foreach (var (from, lines) in t.Edges)
        {
            var c = Pc.Perks.TimesBought(from) > 0 ? ScreenKit.Hex("#B8923A") : ScreenKit.Hex("#8A7E70");
            foreach (var line in lines) line.color = c;
        }

        _refundTreeText.text = _armed == "tree" ? UiText.T("ui.book.perks.confirm", "Click again to refund")
            : string.Format(UiText.T("ui.book.perks.refund_tree", "Refund {0}"), PerkInfo.CategoryName(Current));
        _refundAllText.text = _armed == "all" ? UiText.T("ui.book.perks.confirm", "Click again to refund") : UiText.T("ui.book.perks.refund_all", "Refund all perks");
        _refundTreeBg.color = _armed == "tree" ? ScreenKit.Select : ScreenKit.TitleBar;
        _refundAllBg.color = _armed == "all" ? ScreenKit.Select : ScreenKit.TitleBar;
        hits.Add(new PageHit("perks.refund_tree", RefundTreeX, FootY, RefundTreeW, FootH));
        hits.Add(new PageHit("perks.refund_all", RefundAllX, FootY, RefundAllW, FootH));
    }

    /// <summary>A click on this page; null when the key is not ours.</summary>
    public static string? Click(string key, bool right)
    {
        if (key.StartsWith("tree.", StringComparison.Ordinal) && int.TryParse(key.AsSpan(5), out int i) && i >= 0 && i < PerkInfo.Trees.Length)
        {
            Current = PerkInfo.Trees[i];
            Selected = null;
            _armed = null;
            return "tree";
        }
        if (key.StartsWith("perk.", StringComparison.Ordinal))
        {
            string id = key;
            if (right || Selected == id)
            {
                var r = Pc.BuyPerk(id);
                Selected = id;
                if (r == BuyResult.Ok) Audio.ModAudio.Play(Audio.SoundCues.PerkBought);
                return r == BuyResult.Ok ? "bought" : "refused " + r;
            }
            Selected = id;
            return "select";
        }
        switch (key)
        {
            case "perks.refund_tree": return Arm("tree", () => Pc.RespecTree(Current));
            case "perks.refund_all":
                return Arm("all", () =>
                {
                    int n = Pc.Perks.Bought.Count;
                    foreach (var cat in PerkInfo.Trees) Pc.RespecTree(cat);
                    return n;
                });
        }
        return null;
    }

    /// <summary>First click arms a refund; a second one within <see cref="ArmSeconds"/> runs it. Refunds are free (COS-170).</summary>
    private static string Arm(string which, Func<int> run)
    {
        if (_armed != which || Time.unscaledTime - _armedAt > ArmSeconds)
        {
            _armed = which;
            _armedAt = Time.unscaledTime;
            return "armed";
        }
        _armed = null;
        int n = run();
        Selected = null;
        if (n > 0) Audio.ModAudio.Play(Audio.SoundCues.Craft);
        return "refunded " + n;
    }

    /// <summary>Self-tests: picks a tree and clears the selection.</summary>
    public static void ShowTree(PerkCategory cat)
    {
        Current = cat;
        Selected = null;
        _armed = null;
    }
}
