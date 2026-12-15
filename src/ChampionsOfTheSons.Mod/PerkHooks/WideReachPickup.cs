using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Loot;
using RedLoader;
using Sons.Gameplay;
using Sons.Items.Core;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.PerkHooks;

/// <summary>Wide Reach's area pickup (COS-85). Rules in <see cref="WideReachRules"/>.</summary>
internal static class WideReachPickup
{
    /// <summary>What the last cast collected (self-test).</summary>
    public static int LastDrops { get; private set; }
    public static int LastGamePickups { get; private set; }

    public static float Radius => (float)WideReachRules.Radius;

    public static void Cast()
    {
        LastDrops = LastGamePickups = 0;
        if (PushingSled()) return;
        var p = LocalPlayer.Transform.position;
        float radius = Radius;
        var pc = PlayerState.Character;
        int lowest = WideReachRules.LowestEquippedRarity(pc.Inventory);
        foreach (var id in LootFeature.Ground.Near(p.x, p.y, p.z, radius))
        {
            var drop = LootFeature.Ground.Get(id);
            if (drop == null || LootFeature.IsForeign(drop) || !WideReachRules.Takes(drop.Item, lowest)) continue;
            if (LootFeature.Pickup(id) == Core.Rules.PickupResult.Ok) LastDrops++;
        }
        CollectGamePickups(p, radius);
    }

    // COS-247: a 25 m all-layer overlap in a busy area returns thousands of colliders (terrain, trees, buildings), and collecting
    // every loose pickup in one frame, each with the game's fly-to-player "woosh", lagged hard. Now: one reused buffer, a
    // collider -> pickup cache (static world colliders are looked up once), an item-id cache for the list check, pickups the
    // player has no room for are left alone, and the rest are collected a few per frame with the woosh skipped.
    private const int MaxColliders = 8192, CollectPerFrame = 4;
    // A native array: a managed Collider[] is copied on the way in and the results never come back.
    private static readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Collider> Buffer = new(MaxColliders);
    private static readonly Dictionary<IntPtr, PickUp?> PickupOf = new();
    private static readonly Dictionary<int, bool> Listed = new();
    private static readonly Queue<PickUp> Pending = new();
    private static readonly HashSet<IntPtr> Queued = new();
    private static float _cacheAge;

    /// <summary>Colliders the last cast looked at and the time it took (self-test, perf).</summary>
    public static int LastColliders { get; private set; }
    public static double LastMs { get; private set; }
    public static int PendingCount => Pending.Count;
    /// <summary>Why the last cast left listed pickups alone (self-test).</summary>
    public static string LastSkips { get; private set; } = "";

    private static void CollectGamePickups(Vector3 center, float radius)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int n = Physics.OverlapSphereNonAlloc(center, radius, Buffer, ~0, QueryTriggerInteraction.Collide);
        LastColliders = n;
        var inv = LocalPlayer.Inventory;
        var space = new Dictionary<int, int>();
        int pickups = 0, collected = 0, listedCount = 0, full = 0;
        for (int i = 0; i < n; i++)
        {
            var col = Buffer[i];
            try
            {
                if (col == null) continue;
                var key = col.Pointer;
                if (!PickupOf.TryGetValue(key, out var pickup))
                    PickupOf[key] = pickup = col.GetComponentInParent<PickUp>();
                if (pickup == null) continue;
                pickups++;
                if (pickup._isCollected || !pickup.gameObject.activeInHierarchy || Queued.Contains(pickup.Pointer)) { collected++; continue; }
                int id = pickup._itemId;
                if (!IsListed(id)) continue;
                listedCount++;
                // No room for it: leave it where it is (COS-247).
                if (!space.TryGetValue(id, out int room)) room = inv != null ? inv.GetAvailableSpaceForItem(id) : 0;
                if (room <= 0) { space[id] = 0; full++; continue; }
                space[id] = room - 1;
                Queued.Add(pickup.Pointer);
                Pending.Enqueue(pickup);
                LastGamePickups++;
            }
            catch (Exception e)
            {
                RLog.Warning($"Champions of the Sons: Wide Reach pickup failed: {e.Message}");
            }
        }
        LastMs = watch.Elapsed.TotalMilliseconds;
        LastSkips = $"{pickups} pickups, {collected} collected or hidden, {listedCount} listed, {full} no room";
    }

    private static bool IsListed(int itemId)
    {
        if (Listed.TryGetValue(itemId, out bool listed)) return listed;
        listed = ItemDatabaseManager.TryFindItemById(itemId, out var data) && data != null && WideReachRules.IsGamePickup(data.Name);
        Listed[itemId] = listed;
        return listed;
    }

    /// <summary>Collects a few queued pickups a frame (PerkHooksFeature.Update), without the fly-to-player effect.</summary>
    public static void Tick(float dt)
    {
        _cacheAge += dt;
        // Colliders come and go (pickups collected, chunks streamed); start the collider cache over now and then.
        if (_cacheAge > 60f || PickupOf.Count > 50000) { PickupOf.Clear(); _cacheAge = 0; }
        if (Pending.Count == 0) return;
        var inv = LocalPlayer.Inventory;
        for (int i = 0; i < CollectPerFrame && Pending.Count > 0; i++)
        {
            var pickup = Pending.Dequeue();
            try
            {
                if (pickup == null) continue;
                Queued.Remove(pickup.Pointer);
                if (pickup._isCollected || !pickup.gameObject.activeInHierarchy) continue;
                if (inv != null)
                {
                    if (inv.GetAvailableSpaceForItem(pickup._itemId) <= 0) continue;
                    inv.SkipNextAddItemWoosh = true;
                }
                pickup.Collect();
            }
            catch (Exception e)
            {
                RLog.Warning($"Champions of the Sons: Wide Reach pickup failed: {e.Message}");
            }
            finally
            {
                if (inv != null) inv.SkipNextAddItemWoosh = false;
            }
        }
        if (Pending.Count == 0) Queued.Clear();
    }

    public static void Reset()
    {
        Pending.Clear();
        Queued.Clear();
        PickupOf.Clear();
        _sledCheck = 0;
    }

    private static float _sledCheck;
    private static bool _sled;

    /// <summary>Whether the local player pushes a sled; the scene search runs at most once a second (the boots cast every second).</summary>
    private static bool PushingSled()
    {
        if (Time.realtimeSinceStartup < _sledCheck) return _sled;
        _sledCheck = Time.realtimeSinceStartup + 1f;
        return _sled = SearchSled();
    }

    private static bool SearchSled()
    {
        try
        {
            foreach (var sled in UnityEngine.Object.FindObjectsOfType<LogSledController>())
                if (sled != null && sled.IsLocalPlayerConnected()) return true;
        }
        catch
        {
            // no sled data: not pushing
        }
        return false;
    }

    /// <summary>Which listed loose-pickup names exist as game items (self-test: the list must name real items).</summary>
    public static (List<string> Found, List<string> Missing) CheckList()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = ItemDatabaseManager.Items;
        for (int i = 0; i < list.Count; i++)
            if (list[i] != null) names.Add(list[i].Name);
        var found = WideReachRules.GamePickups.Where(names.Contains).ToList();
        var missing = WideReachRules.GamePickups.Where(n => !names.Contains(n)).ToList();
        return (found, missing);
    }
}
