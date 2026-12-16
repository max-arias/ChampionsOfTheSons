using System.Runtime.CompilerServices;
using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Bridge;
using RedLoader;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Loot;

/// <summary>
/// Loot drops and pickup (COS-9, COS-31). Kills roll drops with <see cref="LootRoller"/>; <see cref="Ground"/> holds the
/// authoritative drop list (a network layer drives it later, COS-14); <see cref="LootVisuals"/> renders it.
/// Pickup: walk within <see cref="PickupRadius"/> m of a drop and it jumps into the bag. A drop the player threw away
/// stays put until they have walked <see cref="RearmDistance"/> m away, so it is not grabbed again at once.
/// A full bag leaves the drop on the ground with a message.
/// </summary>
public sealed class LootFeature : IModFeature
{
    public const float PickupRadius = 1.5f;
    public const float RearmDistance = 3f;
    public const float ThrowDistance = 2.5f;

    public static GroundLoot Ground { get; } = new();

    private static readonly Rng Rng = Rng.FromTime();
    private static LootRoller? _roller;
    private static readonly ConditionalWeakTable<EnemyRuntime, object> LastPos = new();
    internal static readonly HashSet<int> NoAutoPickup = new();
    private static readonly Dictionary<int, float> FullBagMessageAt = new();

    private static LootRoller Roller => _roller ??= new LootRoller(ModContent.Db);

    public void Init()
    {
        // Personal loot (COS-234): a drop owned by a peer is the host's bookkeeping only; it is not drawn and not picked up here.
        Ground.Added += d => { if (!IsForeign(d)) LootVisuals.Create(d); };
        Ground.Removed += (d, _) =>
        {
            LootVisuals.Destroy(d.Id);
            NoAutoPickup.Remove(d.Id);
            FullBagMessageAt.Remove(d.Id);
        };
        EnemyPatches.EnemyHit += (actor, runtime, _, _) =>
        {
            try { LastPos.AddOrUpdate(runtime, actor.transform.position); } catch { /* actor gone */ }
        };
        EnemyPatches.EnemyKilled += OnKilled;
        PlayerState.Character.LeveledUp += OnLeveledUp;
    }

    // ---------------------------------------------------------------- level-up rewards (COS-43)

    private static void OnLeveledUp(LevelUpResult r)
    {
        try { foreach (var id in r.RewardItemIds) GiveReward(id); }
        catch (Exception e) { RLog.Error($"Champions of the Sons: level-up reward failed: {e}"); }
    }

    /// <summary>Creates a reward item and puts it in the bag; what does not fit lands at the player's feet.</summary>
    public static void GiveReward(string baseId)
    {
        if (!ModContent.Db.Items.TryGetValue(baseId, out var def)) return;
        GiveOrDrop(Roller.RollItem(def, PlayerState.Character.Progress.Level, Rng), def.StackSize);
    }

    /// <summary>Bag first; a full bag drops the rest next to the player (not auto-picked until they step away) with a message.</summary>
    public static void GiveOrDrop(ItemInstance item, int stackSize)
    {
        if (PlayerState.Character.Inventory.AddToBag(item, stackSize, out var rest) || rest == null) return;
        if (LocalPlayer.IsInWorld)
        {
            if (Net.CoopLoot.RequestDrop(rest, PlayerPosition() + Vector3.forward * 1.2f, DropSource.Overflow)) { }
            else
            {
                var drop = SpawnScattered(rest, PlayerPosition(), 0.8f, 1.5f, DropSource.Overflow);
                NoAutoPickup.Add(drop.Id);
            }
        }
        else PendingGround.Add(rest); // no place to put it yet (the guide book is open, loading): at the player's feet later (COS-263)
        Message(UI.UiText.T("ui.loot.bag_full", "Your bag is full."));
    }

    /// <summary>Host with personal loot on: a drop that belongs to a peer (not the host, not shared).</summary>
    public static bool IsForeign(GroundDrop d) => d.Owner is { } o && o != Net.CoopSession.HostId;

    /// <summary>True when this host rolls a separate set per player: the option is on and there are verified peers (COS-234).</summary>
    public static bool PersonalLootActive => WorldState.Rules.PersonalLoot && Net.CoopSession.IsHost && Net.CoopFeature.Verified.Count > 0;

    public void OnGameStart() => ClearAll();

    /// <summary>Items a load could not put in the bag (COS-212: a weapon from the old weapon slot with the bag full). They go to the
    /// bag or the ground once the player is in the world.</summary>
    internal static readonly List<ItemInstance> PendingGround = new();

    /// <summary>A weapon that just came into the bag goes on the first free quickbar key (COS-212).</summary>
    public static void AutoBind(ItemInstance item)
    {
        var inv = PlayerState.Character.Inventory;
        var slot = inv.Slots.FirstOrDefault(kv => kv.Key.StartsWith("bag.", StringComparison.Ordinal) && ReferenceEquals(kv.Value, item)).Key;
        if (slot != null) Weapons.WeaponSlotSync.BindPickup(slot);
    }

    public void RegisterSelfTests() => LootSelfTest.Register();

    public void Update(float dt, bool inWorld)
    {
        // Drops age even without a local player in the world: a dedicated server has none (its drops never expired before,
        // found 2026-11-21 by the co-op test), and a host holding the guide book is not "in world" either.
        Ground.Tick(dt);
        if (!inWorld) return;
        if (PendingGround.Count > 0)
        {
            var items = PendingGround.ToList();
            PendingGround.Clear();
            foreach (var item in items) GiveOrDrop(item, 1);
        }
        LootVisuals.Animate(Ground);
        TryPickups();
    }

    public static void ClearAll()
    {
        foreach (var id in Ground.All.Select(d => d.Id).ToList()) Ground.Remove(id);
    }

    // ---------------------------------------------------------------- drops

    private static void OnKilled(EnemyRuntime runtime, double xp)
    {
        try
        {
            var pos = LastPos.TryGetValue(runtime, out var o) ? (Vector3)o : PlayerPosition() + LocalPlayer.Transform.forward * 4;
            if (PersonalLootActive)
            {
                // COS-234: every player in kill-XP range rolls their own set, at their own level and magic find.
                foreach (var id in Net.CoopLoot.EligiblePlayers(pos))
                {
                    var set = RollForKill(runtime.Profile, WorldState.Rules, Net.CoopParty.LevelOf(id), Net.CoopParty.MagicFindOf(id), 1);
                    if (SelfTest.Enabled) SelfTest.Log($"loot: personal set for player {id}: {set.Count} drops");
                    foreach (var item in set) SpawnScattered(item, pos, owner: id);
                }
                return;
            }
            var drops = RollForKill(runtime.Profile, WorldState.Rules);
            if (SelfTest.Enabled) SelfTest.Log($"loot: kill of level {runtime.Profile.Level} {runtime.Profile.Tier} rolled {drops.Count} drops");
            foreach (var item in drops) SpawnScattered(item, pos);
        }
        catch (Exception e)
        {
            RLog.Error($"Champions of the Sons: loot drop failed: {e}");
        }
    }

    /// <summary>Rolls the items one kill drops (empty when the kill drops nothing). Item level = player level.</summary>
    public static List<ItemInstance> RollForKill(EnemyProfile enemy, WorldRules rules) => RollForKill(enemy, rules, null, null, null);

    /// <summary>With <paramref name="levelOverride"/>, <paramref name="mfOverride"/> and <paramref name="players"/> the set is one player's
    /// (personal loot, COS-234): their own level, magic find, and one player's share of a boss's extra drops.</summary>
    public static List<ItemInstance> RollForKill(EnemyProfile enemy, WorldRules rules, int? levelOverride, double? mfOverride, int? players)
    {
        var result = new List<ItemInstance>();
        // Co-op: the sum of every player's magic find (COS-81); alone: the player's own.
        double mf = mfOverride ?? Net.CoopParty.TeamMagicFind();
        int level = PlayerState.Character.Progress.Level;
        if (levelOverride is { } lvl) level = lvl;
        else if (Net.CoopSession.IsHost && Net.CoopFeature.Verified.Count > 0) level = Net.CoopSession.LootLevel(level); // co-op: the host's loot-level policy over all players
        if (LootRoller.DropsXpHeart(enemy.Tier, Rng) && ModContent.Db.Items.TryGetValue(LootRoller.XpHeart, out var heart))
            result.Add(Roller.RollItem(heart, level, Rng));
        if (!LootRoller.ShouldDrop(enemy, rules, mf, Rng)) return result;
        int count = LootRoller.DropCount(enemy, rules, Rng);
        int difficulty = Difficulties.ForLevel(enemy.Level).Index;
        for (int i = 0; i < count; i++)
        {
            var item = Roller.RollDrop(enemy.Bounty, level, mf, difficulty, Rng, rules.MinLootRarity, kindId: enemy.KindId);
            if (item != null) result.Add(item);
        }
        // COS-91: a story boss adds one Rare-or-better item per player in the game (host-authoritative: drops are the host's).
        int playerCount = players ?? 1 + (Net.CoopSession.IsHost ? Net.CoopFeature.Verified.Count : 0);
        for (int i = 0; i < LootRoller.BossKindPerPlayerDrops(enemy, playerCount); i++)
        {
            var item = Roller.RollDrop(enemy.Bounty, level, mf, difficulty, Rng, rules.MinLootRarity, LootRoller.BossKindMinRarity, enemy.KindId);
            if (item != null) result.Add(item);
        }
        return result;
    }

    /// <summary>One item rolled at a worth (an animal's drop, COS-75), at the loot level and magic find a kill would use.</summary>
    public static ItemInstance? RollAtWorth(double worth, int? levelOverride = null, double? mfOverride = null)
    {
        double mf = mfOverride ?? Net.CoopParty.TeamMagicFind();
        int level = PlayerState.Character.Progress.Level;
        if (levelOverride is { } lvl) level = lvl;
        else if (Net.CoopSession.IsHost && Net.CoopFeature.Verified.Count > 0) level = Net.CoopSession.LootLevel(level);
        return Roller.RollDrop(worth, level, mf, Difficulties.ForLevel(level).Index, Rng, WorldState.Rules.MinLootRarity);
    }

    /// <summary>An animal's drops (COS-75): shared, or one personal roll per player in range when personal loot is on (COS-234).</summary>
    public static void DropAtWorth(double worth, Vector3 at)
    {
        if (PersonalLootActive)
        {
            foreach (var id in Net.CoopLoot.EligiblePlayers(at))
                if (RollAtWorth(worth, Net.CoopParty.LevelOf(id), Net.CoopParty.MagicFindOf(id)) is { } own) SpawnScattered(own, at, source: DropSource.Enemy, owner: id);
        }
        else if (RollAtWorth(worth) is { } item) SpawnScattered(item, at, source: DropSource.Enemy);
    }

    public static GroundDrop SpawnScattered(ItemInstance item, Vector3 around, float minRadius = 0.6f, float maxRadius = 1.8f, DropSource source = DropSource.Enemy, uint? owner = null)
    {
        float angle = (float)(Rng.NextDouble() * Math.PI * 2);
        float r = minRadius + (float)Rng.NextDouble() * (maxRadius - minRadius);
        return SpawnAt(item, around + new Vector3(Mathf.Cos(angle) * r, 0, Mathf.Sin(angle) * r), source, owner);
    }

    public static GroundDrop SpawnAt(ItemInstance item, Vector3 pos, DropSource source = DropSource.Enemy, uint? owner = null)
    {
        pos = SnapToGround(pos);
        int stack = ModContent.Db.Items.TryGetValue(item.BaseId, out var def) ? def.StackSize : 1;
        return Ground.Add(item, pos.x, pos.y, pos.z, stack, source, owner);
    }

    internal static Vector3 SnapToGround(Vector3 pos)
    {
        // The lowest surface just around pos: the first hit from above can be a player or corpse collider.
        var hits = Physics.RaycastAll(pos + Vector3.up * 2f, Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore);
        bool found = false;
        float y = 0;
        foreach (var h in hits)
        {
            if (h.point.y > pos.y + 1f) continue;
            if (!found || h.point.y < y) { y = h.point.y; found = true; }
        }
        return found ? new Vector3(pos.x, y + 0.05f, pos.z) : pos;
    }

    /// <summary>Inventory "drop to world": the item lands ahead of the player and is not auto-picked until they step away.</summary>
    /// <param name="amount">How many of a stack to drop (COS-96: Drop 1); the whole stack by default.</param>
    public static GroundDrop? DropFromInventory(string slot, int amount = int.MaxValue)
    {
        var inv = PlayerState.Character.Inventory;
        // Not IsInWorld: holding the guide book clears it, and the book inventory drops from there (COS-59).
        if (inv.Get(slot) == null || LocalPlayer.Transform == null) return null;
        var item = inv.Take(slot, amount)!;
        var t = LocalPlayer.Transform;
        // Co-op client: the host makes the drop, so everyone sees it (COS-14); it arrives as a mirror.
        if (Net.CoopLoot.RequestDrop(item, t.position + t.forward * ThrowDistance, DropSource.Thrown)) return null;
        var drop = SpawnAt(item, t.position + t.forward * ThrowDistance, DropSource.Thrown);
        NoAutoPickup.Add(drop.Id);
        return drop;
    }

    /// <summary>Inventory "destroy": the item is gone for good.</summary>
    public static bool Destroy(string slot) => PlayerState.Character.Inventory.Remove(slot) != null;

    // ---------------------------------------------------------------- pickup

    private static Vector3 PlayerPosition() => LocalPlayer.Transform.position;

    private static void TryPickups()
    {
        if (Ground.Count == 0) return;
        var p = PlayerPosition();
        foreach (var d in Ground.All.ToList())
        {
            // The player transform sits well above the feet, so only the horizontal distance counts (plus a loose height limit).
            float dist = Mathf.Abs(p.y - d.Y) > 5f ? float.MaxValue : Mathf.Sqrt((p.x - d.X) * (p.x - d.X) + (p.z - d.Z) * (p.z - d.Z));
            if (IsForeign(d)) continue; // a peer's personal drop (COS-234)
            if (NoAutoPickup.Contains(d.Id))
            {
                if (dist > RearmDistance) NoAutoPickup.Remove(d.Id);
                continue;
            }
            if (dist <= PickupRadius) Pickup(d.Id);
        }
    }

    public static PickupResult Pickup(int id)
    {
        var item = Ground.Get(id)?.Item;
        var result = Ground.TryPickup(id, PlayerState.Character.Inventory);
        if (result == PickupResult.Ok && item != null)
        {
            AutoBind(item);
            Weapons.PolearmThrow.OnPickedUp(id, item);
            if (SelfTest.Enabled) SelfTest.Log($"loot: picked up {item.BaseId}");
            Message(string.Format(UI.UiText.T("ui.followups.picked_up", "Picked up {0}"), UI.UiText.ItemName(item)));
        }
        else if (result == PickupResult.BagFull && item != null)
        {
            // Throttled: the player may stand on the drop for a while.
            float now = Time.realtimeSinceStartup;
            if (!FullBagMessageAt.TryGetValue(id, out var last) || now - last > 4f)
            {
                FullBagMessageAt[id] = now;
                Message(UI.UiText.T("ui.loot.bag_full", "Your bag is full."));
            }
        }
        return result;
    }

    public static void Message(string text)
    {
        LastMessage = text;
        try { SonsTools.ShowMessage(text); } catch (Exception e) { RLog.Warning($"Champions of the Sons: message failed: {e.Message}"); }
    }

    /// <summary>Last message shown, for self-tests.</summary>
    public static string? LastMessage { get; private set; }
}
