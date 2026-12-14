using ChampionsOfTheSons.Core.Content;

namespace ChampionsOfTheSons.Core.Rules;

/// <summary>Drops, rarity rolls and item generation.</summary>
public sealed class LootRoller
{
    /// <summary>Roll multiplier per rarity 0..3 (COS-109: the old eight averaged per tier, Legendary the middle of its three).</summary>
    public static readonly double[] RarityMultiplier = { 0.6, 1.0, 1.8, 4.5 };

    /// <summary>COTF's common stat IDs, used for "*" slots.</summary>
    private static readonly HashSet<int> CommonLegacyStatIds = new(
        Enumerable.Range(1, 18).Concat(Enumerable.Range(21, 6)).Append(31).Concat(Enumerable.Range(34, 14))
            .Concat(Enumerable.Range(49, 9)).Concat(Enumerable.Range(59, 9)));

    public const string EmptySocketStat = "stat.emptysocket";

    private readonly ContentDb _content;
    private readonly ItemStatDef[] _commonStats;
    private readonly Dictionary<int, ItemBaseDef[]> _byRarity;
    private readonly Dictionary<(string, int), IReadOnlyList<string?>> _expanded = new();

    public LootRoller(ContentDb content)
    {
        _content = content;
        // Gear gives no attributes (COS-174): "*" never expands to an attribute stat.
        _commonStats = content.ItemStats.Values.Where(s => CommonLegacyStatIds.Contains(s.LegacyId) && !s.Effects.Any(e => AttributePoints.Ids.Contains(e.Stat)))
            .OrderBy(s => s.LegacyId).ToArray();
        _byRarity = content.Items.Values.GroupBy(i => i.Rarity).ToDictionary(g => g.Key, g => g.OrderBy(i => i.LegacyIndex).ToArray());
    }

    /// <summary>The XP heart (Deadspite Heart): its Use grants 30 × level³ × rarity multiplier XP.</summary>
    public const string XpHeart = "item.lesser_mutated_heart";

    /// <summary>COS-123 (Max 2026-11-20): bosses always drop an XP heart, minibosses one time in four; other enemies never.</summary>
    public static bool DropsXpHeart(EnemyTier tier, Rng rng) =>
        tier == EnemyTier.Boss || (tier == EnemyTier.Miniboss && rng.NextDouble() < 0.25);

    /// <summary>A plain enemy's chance to drop, before the host's drop chance and magic find (Max 2026-11-21: about 50 items an hour
    /// on Normal, the rate at which the gear found keeps up with the COS-60 pace; COTF's 10% with 3+ items per drop gave 65-100+).</summary>
    public const double PlainDropChance = 0.08;

    /// <summary>Does this kill drop anything? Elites, minibosses and bosses always drop.</summary>
    public static bool ShouldDrop(EnemyProfile enemy, WorldRules rules, double magicFind, Rng rng) =>
        enemy.Tier != EnemyTier.Normal || rng.NextDouble() <= PlainDropChance * rules.DropChance * magicFind;

    /// <summary>Items in a drop by tier (Max 2026-11-21): plain 1-3, elite 2-4, miniboss 6, boss 10 (its XP heart comes on top),
    /// times the host's drop quantity. No longer grows with level.</summary>
    public static int DropCount(EnemyProfile enemy, WorldRules rules, Rng rng)
    {
        int count = enemy.BossKind ? BossKindDrops : enemy.Tier switch
        {
            EnemyTier.Boss => 10,
            EnemyTier.Miniboss => 6,
            EnemyTier.Elite => rng.RangeInclusive(2, 4),
            _ => rng.RangeInclusive(1, 3),
        };
        return Math.Max(0, (int)Math.Round(count * rules.DropQuantity, MidpointRounding.AwayFromZero));
    }

    /// <summary>Items a story boss kind drops (COS-91; COTF: +100, scaled to this mod's drop rate), before the per-player ones.</summary>
    public const int BossKindDrops = 20;

    /// <summary>Items of at least <see cref="BossKindMinRarity"/> a story boss adds per player in the game (COTF: one fixed amulet per player).</summary>
    public static int BossKindPerPlayerDrops(EnemyProfile enemy, int players) => enemy.BossKind ? Math.Max(1, players) : 0;

    public const int BossKindMinRarity = (int)Rarity.Rare;

    /// <summary>Whether <paramref name="kindId"/>'s kills can drop <paramref name="d"/>: items with <see cref="ItemBaseDef.DropsFrom"/> drop
    /// only from those kinds (COS-91); the rest from any enemy. A null kind (not an enemy kill) drops only unrestricted items.</summary>
    public static bool DropsFromKind(ItemBaseDef d, string? kindId) => d.DropsFrom.Count == 0 || (kindId != null && d.DropsFrom.Contains(kindId));

    /// <summary>The drop's rarity: the original's eight-step climb (<see cref="RollStep"/>, so drop pacing stays as tuned)
    /// mapped onto the four tiers.</summary>
    public static int RollRarity(double worth, int itemLevel, double magicFind, int difficulty, Rng rng) =>
        (int)Rarities.FromLegacy(RollStep(worth, itemLevel, magicFind, difficulty, rng));

    /// <summary>Climbing roll 0..7: each step must pass to try the next. <paramref name="worth"/> is the enemy bounty.</summary>
    public static int RollStep(double worth, int itemLevel, double magicFind, int difficulty, Rng rng)
    {
        double w = worth / Math.Max(1, itemLevel) * magicFind;
        double mf = Math.Sqrt(Math.Max(0, magicFind)) - 1;
        int d = difficulty;
        double U() => rng.NextDouble();

        if (!((w > 20 && U() < 0.70 + 0.45 * mf + 0.075 * d) || (d > 5 && w > 2000))) return 0;
        if (!(w > 80 && (U() < 0.50 + 0.4 * mf + 0.07 * d || (w > 2200 && d > 6)))) return 1;
        if (!((w > 180 && U() < 0.5 + 0.35 * mf + 0.05 * d) || (w > 5000 && d > 7 && U() < 0.9))) return 2;
        if (!(d > 0 || U() < 0.05)) return 2;
        if (!((w > 360 && U() < 0.5 + 0.22 * mf + 0.034 * d) || (d > 8 && U() < 0.7))) return 3;
        if (!(d > 1 || U() < 0.02)) return 3;
        if (!(w > 720 && U() < 0.26 + 0.085 * mf + 0.02 * d)) return 4;
        if (!(d > 2 || U() < 0.01)) return 4;
        if (!(w > 1440 && U() < 0.18 + 0.033 * mf + 0.003 * d)) return 5;
        if (!(d > 3 || U() < 0.05)) return 5;
        if (!(w > 5000 && U() < 0.04 + 0.01 * mf)) return 6;
        if (!(d > 4 || U() < 0.001)) return 6;
        return 7;
    }

    /// <summary>Uniform base item of that rarity with minLevel ≤ level; falls back one rarity at a time.</summary>
    public ItemBaseDef? PickBase(int rarity, int level, Rng rng, Func<ItemBaseDef, bool>? filter = null)
    {
        for (int r = Rarities.Clamp(rarity); r >= 0; r--)
        {
            if (!_byRarity.TryGetValue(r, out var items)) continue;
            var pool = items.Where(i => i.MinLevel <= level && (filter == null || filter(i))).ToList();
            if (pool.Count > 0) return rng.Pick(pool);
        }
        return null;
    }

    /// <summary>Rolls everything a drop needs: rarity, base, stats and sockets.</summary>
    /// <param name="minRarity">Host's loot floor: a drop below it is discarded.</param>
    /// <param name="atLeast">The rarity is raised to at least this before the base is picked (boss-kind drops, COS-91).</param>
    /// <param name="kindId">The killed enemy's kind, for kind-only items.</param>
    public ItemInstance? RollDrop(double worth, int itemLevel, double magicFind, int difficulty, Rng rng, int minRarity = 0, int atLeast = 0, string? kindId = null)
    {
        int rarity = Math.Max(atLeast, RollRarity(worth, itemLevel, magicFind, difficulty, rng));
        var baseDef = PickBase(rarity, itemLevel, rng, d => IsDroppable(d) && DropsFromKind(d, kindId));
        if (baseDef == null || baseDef.Rarity < minRarity) return null;
        return RollItem(baseDef, itemLevel, rng);
    }

    public static bool IsMaterialOrOther(ItemBaseDef d) => d.Type is "material" or "other";

    /// <summary>Rolled at level 1 whatever the drop level: materials, and "other" items whose stats do not grow with level
    /// (COTF: materials and the two hearts). The XP heart keeps its level, since its XP is 30 × level³.</summary>
    public bool IsLevelOne(ItemBaseDef d) =>
        d.Type == "material" || (d.Type == "other" && !d.StatPools.SelectMany(p => p).Any(o => o != null && _content.ItemStats.TryGetValue(o, out var s) && s.LevelPow > 0));

    /// <summary>What enemies can drop: equipment only (COS-59). Materials are gone (COS-145); the hearts come from level rewards.</summary>
    public static bool IsDroppable(ItemBaseDef d) => IsEquippable(d);

    /// <summary>A fresh instance of <paramref name="baseDef"/> at <paramref name="level"/>.</summary>
    public ItemInstance RollItem(ItemBaseDef baseDef, int level, Rng rng)
    {
        if (IsLevelOne(baseDef)) level = 1;
        var stats = new List<RolledStat>();
        for (int slot = 0; slot < baseDef.StatPools.Count; slot++)
        {
            var options = SlotOptions(baseDef, slot);
            var option = options.Count == 0 ? null : rng.Pick(options);
            if (option == null || !_content.ItemStats.TryGetValue(option, out var def)) continue;
            stats.Add(RollStat(baseDef, slot, def, level, baseDef.Rarity, rng));
        }
        return new ItemInstance { BaseId = baseDef.Id, Level = level, Rarity = (Rarity)baseDef.Rarity, Stats = stats };
    }

    /// <summary>
    /// The options of one stat slot as COTF rolls them: "*" is replaced by every common stat, so each common stat weighs as
    /// much as a named option (in [named, *] the named stat is one pick in 1 + common-stat count). null = the slot may stay empty.
    /// </summary>
    public IReadOnlyList<string?> SlotOptions(ItemBaseDef baseDef, int slot)
    {
        if (slot < 0 || slot >= baseDef.StatPools.Count) return Array.Empty<string?>();
        if (_expanded.TryGetValue((baseDef.Id, slot), out var cached)) return cached;
        var list = new List<string?>();
        foreach (var option in baseDef.StatPools[slot])
        {
            if (option == ItemBaseDef.AnyStat) list.AddRange(_commonStats.Select(s => (string?)s.Id));
            else list.Add(option);
        }
        _expanded[(baseDef.Id, slot)] = list;
        return list;
    }

    /// <summary>A fresh value for <paramref name="def"/> rolled in slot <paramref name="slot"/> of <paramref name="baseDef"/> (its slot multiplier applies).</summary>
    public static RolledStat RollStat(ItemBaseDef baseDef, int slot, ItemStatDef def, int level, int rarity, Rng rng) =>
        new(def.Id, (float)RollValue(def, level, rarity, rng, baseDef.MultiplierFor(slot, def.Id)), slot);

    /// <summary>The lowest and highest value <see cref="RollValue"/> can give for a stat at a level and rarity (item card ranges).
    /// <paramref name="multiplier"/> replaces the stat's own multiplier (slot multipliers).</summary>
    public static (double Min, double Max) ValueRange(ItemStatDef stat, int level, int rarity, double? multiplier = null)
    {
        double a = Scale(stat, stat.Min, level, rarity, multiplier), b = Scale(stat, stat.Max, level, rarity, multiplier);
        return (Math.Min(a, b), Math.Max(a, b));
    }

    /// <summary>v = U(min,max) × level^pow, capped, × multiplier (the slot's, else the stat's) × rarity multiplier, capped again;
    /// a whole-number stat is at least 1.</summary>
    public static double RollValue(ItemStatDef stat, int level, int rarity, Rng rng, double? multiplier = null) =>
        Scale(stat, rng.Range((float)stat.Min, (float)stat.Max), level, rarity, multiplier);

    private static double Scale(ItemStatDef stat, double u, int level, int rarity, double? multiplier)
    {
        double v = u * Math.Pow(Math.Max(1, level), stat.LevelPow);
        if (stat.Cap is double cap) v = Math.Min(v, cap);
        v *= multiplier ?? stat.Multiplier;
        v *= RarityMultiplier[Rarities.Clamp(rarity)];
        if (stat.Cap is double cap2) v = Math.Min(v, cap2);
        // A whole-number stat never rolls a dead 0 (a low-level Common "+0 Strength"): at least 1 (Max 2026-12-13, COS-242).
        if (v != 0 && Math.Abs(v) < 1 && RoundsToWhole(stat)) v = Math.Sign(v);
        return v;
    }

    /// <summary>Every effect of the stat rounds the rolled amount to a whole number (attributes, armor, armor piercing).</summary>
    public static bool RoundsToWhole(ItemStatDef stat) =>
        stat.Effects.Count > 0 && stat.Effects.All(e => e.Value == null && e.Transform == EffectTransform.Round && e.Scale == 1);

    /// <summary>
    /// Gives every pool stat without a known slot (old saves, slot -1) the first free slot that offers it. Sockets keep -1.
    /// Stats no slot offers keep -1 (they can still be polished, not individually rerolled).
    /// </summary>
    public ItemInstance InferSlots(ItemInstance item)
    {
        if (item.Stats.All(s => s.Slot >= 0 || IsSocketStat(s.StatId))) return item;
        if (!_content.Items.TryGetValue(item.BaseId, out var baseDef)) return item;
        var used = new HashSet<int>(item.Stats.Where(s => s.Slot >= 0).Select(s => s.Slot));
        var stats = item.Stats.ToList();
        for (int i = 0; i < stats.Count; i++)
        {
            var s = stats[i];
            if (s.Slot >= 0 || IsSocketStat(s.StatId)) continue;
            for (int slot = 0; slot < baseDef.StatPools.Count; slot++)
            {
                if (used.Contains(slot) || !SlotOptions(baseDef, slot).Contains(s.StatId)) continue;
                stats[i] = s with { Slot = slot };
                used.Add(slot);
                break;
            }
        }
        return item with { Stats = stats };
    }

    /// <summary>Socket stats are gone with crafting (COS-145); old saves still carry them until the 4 → 5 migration strips them.</summary>
    public static bool IsSocketStat(string statId) => statId.StartsWith("stat.socket", StringComparison.Ordinal) || statId == EmptySocketStat;

    /// <summary>Gear: an item that goes in an equipment slot, or a weapon (which stays in the bag on the quickbar, COS-212).</summary>
    public static bool IsEquippable(ItemBaseDef d) => SlotsFor(d.Type).Count > 0 || d.Type == WeaponTypes.WeaponType;


    /// <summary>Equipment slot names an item type can go in.</summary>
    public static IReadOnlyList<string> SlotsFor(string type) => type switch
    {
        "helmet" => new[] { "equip.helmet" },
        "chest_armor" => new[] { "equip.chest" },
        "pants" => new[] { "equip.pants" },
        "boot" => new[] { "equip.boots" },
        "shoulder_armor" => new[] { "equip.shoulders" },
        "glove" => new[] { "equip.gloves" },
        "amulet" => new[] { "equip.amulet" },
        "bracer" => new[] { "equip.bracer" },
        "ring" => new[] { "equip.ring1", "equip.ring2" },
        "shield" or "quiver" or "spell_scroll" => new[] { "equip.offhand" },
        _ => Array.Empty<string>(),
    };

    public static readonly IReadOnlyList<string> EquipSlots = new[]
    {
        "equip.helmet", "equip.chest", "equip.pants", "equip.boots", "equip.shoulders", "equip.gloves",
        "equip.amulet", "equip.bracer", "equip.ring1", "equip.ring2", "equip.offhand",
    };

    public const int BagSlots = 120;
}

/// <summary>Turns items into stat-sheet modifiers.</summary>
public static class ItemEffects
{
    /// <summary>All modifiers an equipped item applies: each rolled stat's effects plus the base item's unique effects.</summary>
    public static List<StatModifier> For(ItemInstance item, ContentDb content)
    {
        var mods = new List<StatModifier>();
        foreach (var rolled in item.Stats)
        {
            if (!content.ItemStats.TryGetValue(rolled.StatId, out var def)) continue;
            foreach (var e in def.Effects) mods.Add(ToModifier(e, rolled.Value));
        }
        if (content.Items.TryGetValue(item.BaseId, out var baseDef))
            foreach (var e in baseDef.UniqueEffects) mods.Add(ToModifier(e, 0));
        return mods;
    }

    public static StatModifier ToModifier(StatEffect e, double rolled) => new(e.Stat, e.Op, e.Resolve(rolled));

    /// <summary>Pieces equipped per set id.</summary>
    public static Dictionary<string, int> SetCounts(IEnumerable<ItemInstance> equipped, ContentDb content)
    {
        var counts = new Dictionary<string, int>();
        foreach (var item in equipped)
            if (content.Items.TryGetValue(item.BaseId, out var def) && def.Set != null)
                counts[def.Set] = counts.GetValueOrDefault(def.Set) + 1;
        return counts;
    }

    /// <summary>Modifiers from every set bonus whose piece count is reached; a per-piece bonus applies once per equipped piece.</summary>
    public static List<StatModifier> SetBonuses(IEnumerable<ItemInstance> equipped, ContentDb content)
    {
        var mods = new List<StatModifier>();
        foreach (var (setId, count) in SetCounts(equipped, content))
        {
            if (!content.Sets.TryGetValue(setId, out var set)) continue;
            foreach (var bonus in set.Bonuses)
                if (count >= bonus.Pieces)
                    for (int i = 0, times = bonus.PerPiece ? count : 1; i < times; i++)
                        foreach (var e in bonus.Effects) mods.Add(ToModifier(e, 0));
        }
        return mods;
    }
}
