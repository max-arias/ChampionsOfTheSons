using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Networking;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Loot;
using HarmonyLib;
using RedLoader;
using UnityEngine;
using PickupReq = ChampionsOfTheSons.Core.Networking.PickupRequest;

namespace ChampionsOfTheSons.Mod.Net;

/// <summary>
/// COS-14: drops are made by the host only. The host tells every client about each drop and its removal; a client that walks
/// over a drop asks the host (<see cref="PickupReq"/>) and only the first request wins (<see cref="PickupArbiter"/>): the
/// winner gets <see cref="PickupGranted"/>, everyone else just sees the drop vanish.
/// COS-234 personal loot: a drop with an owner is sent only to its owner, and only the owner may pick it up. The host's own
/// drops are never sent. When a peer leaves, its unclaimed drops despawn.
/// </summary>
[HarmonyPatch]
public sealed class CoopLoot : IModFeature
{
    private static readonly Dictionary<int, float> Asked = new();

    /// <summary>Self-tests: the drops this client currently shows because of the host.</summary>
    public static int MirroredCount { get; private set; }

    /// <summary>Self-tests: last pickup the client was granted.</summary>
    public static ItemInstance? LastGranted { get; private set; }

    public void Init()
    {
        CotsNetEvent.Received += OnNet;
        LootFeature.Ground.Added += d =>
        {
            if (!CoopSession.IsHost) return;
            var msg = new DropSpawned((uint)d.Id, d.Item, new Vec3(d.X, d.Y, d.Z), (float)d.Remaining);
            if (d.Owner == null) CoopSession.SendToPeers(msg);
            else if (CoopSession.ByPlayerId(d.Owner.Value) is { } owner) CoopSession.SendTo(msg, owner); // the host's own drops have no peer: nothing is sent
        };
        LootFeature.Ground.Removed += (d, _) =>
        {
            if (!CoopSession.IsHost) return;
            var msg = new DropRemoved((uint)d.Id);
            if (d.Owner == null) CoopSession.SendToPeers(msg);
            else if (CoopSession.ByPlayerId(d.Owner.Value) is { } owner) CoopSession.SendTo(msg, owner);
        };
        CoopSession.Left += c =>
        {
            uint id = CoopSession.IdOf(c);
            foreach (var d in LootFeature.Ground.All.Where(d => d.Owner == id).ToList()) LootFeature.Ground.Remove(d.Id);
        };
    }

    public void OnGameStart()
    {
        Asked.Clear();
        PendingThrows.Clear();
    }

    /// <summary>Where this client recently asked the host for a drop: the mirror that lands there is not walked over at once.</summary>
    private static readonly List<(Vector3 Pos, float At)> PendingThrows = new();

    /// <summary>Co-op client: asks the host to make a drop for everyone (COS-14). False when not a client: drop locally.</summary>
    public static bool RequestDrop(ItemInstance item, Vector3 pos, DropSource source)
    {
        if (!CoopSession.IsClient || !CoopFeature.Accepted) return false;
        pos = LootFeature.SnapToGround(pos);
        PendingThrows.Add((pos, Time.realtimeSinceStartup));
        CoopSession.SendToHost(new DropRequest(item, CoopSession.ToVec(pos), source));
        return true;
    }

    private static void MarkOwnThrow(int id, Vector3 at)
    {
        float now = Time.realtimeSinceStartup;
        PendingThrows.RemoveAll(p => now - p.At > 10f);
        int i = PendingThrows.FindIndex(p => new Vector2(p.Pos.x - at.x, p.Pos.z - at.z).magnitude < 1.5f);
        if (i < 0) return;
        PendingThrows.RemoveAt(i);
        LootFeature.NoAutoPickup.Add(id);
    }

    /// <summary>Host: the players who each get their own drops from something that died at <paramref name="at"/> (COS-234): the kill-XP rule.</summary>
    public static List<uint> EligiblePlayers(Vector3 at) => PersonalLoot.Eligible(CoopSession.Players(), CoopSession.ToVec(at));

    /// <summary>A client just passed the handshake: send it the shared drops on the ground and its own (not other players').</summary>
    public static void SendAllTo(BoltConnection connection)
    {
        uint id = CoopSession.IdOf(connection);
        foreach (var d in LootFeature.Ground.All.Where(d => d.Owner == null || d.Owner == id).ToList())
            CotsNetEvent.Instance.SendTo(new DropSpawned((uint)d.Id, d.Item, new Vec3(d.X, d.Y, d.Z), (float)d.Remaining), connection);
    }

    // A client does not pick up by itself: it asks the host.
    [HarmonyPatch(typeof(LootFeature), nameof(LootFeature.Pickup))]
    [HarmonyPrefix]
    private static bool BeforePickup(int id, ref PickupResult __result)
    {
        if (!CoopSession.IsClient || !CoopFeature.Accepted) return true;
        float now = Time.realtimeSinceStartup;
        if (!Asked.TryGetValue(id, out var last) || now - last > 1.5f)
        {
            Asked[id] = now;
            CoopSession.SendToHost(new PickupReq((uint)id));
        }
        __result = PickupResult.Unknown;
        return false;
    }

    private static void OnNet(IMessage message, BoltConnection from)
    {
        try
        {
            switch (message)
            {
                case DropSpawned ds when CoopSession.IsClient:
                    int stack = ModContent.Db.Items.TryGetValue(ds.Item.BaseId, out var def) ? def.StackSize : 1;
                    LootFeature.Ground.Mirror((int)ds.DropId, ds.Item, ds.Position.X, ds.Position.Y, ds.Position.Z, stack, ds.Remaining);
                    MarkOwnThrow((int)ds.DropId, new Vector3(ds.Position.X, ds.Position.Y, ds.Position.Z));
                    MirroredCount = LootFeature.Ground.Count;
                    break;
                case DropRemoved dr when CoopSession.IsClient:
                    LootFeature.Ground.Remove((int)dr.DropId);
                    Asked.Remove((int)dr.DropId);
                    MirroredCount = LootFeature.Ground.Count;
                    break;
                case DropRequest dq when CoopSession.IsHost && CoopFeature.Verified.Contains(from):
                    var at = CoopSession.ToUnity(dq.Position);
                    // A throw lands next to the thrower: refuse drops far from where the client last said it was.
                    if (CoopSession.TryPosition(from, out var p) && Vector3.Distance(CoopSession.ToUnity(p), at) > 12f) break;
                    // Personal loot: what a client throws or overflows is its own, so nobody else sees it (COS-234).
                    uint? thrownBy = WorldState.Rules.PersonalLoot ? CoopSession.IdOf(from) : null;
                    var made = LootFeature.SpawnAt(dq.Item, at, dq.Source == DropSource.Overflow ? DropSource.Overflow : DropSource.Thrown, thrownBy);
                    RLog.Msg($"{CoopTestJoin.Tag} host: player {CoopSession.IdOf(from)} dropped {dq.Item.BaseId} as drop {made.Id}");
                    break;
                case PickupReq req when CoopSession.IsHost && CoopFeature.Verified.Contains(from):
                    OnPickupRequest(req, from);
                    break;
                case PickupGranted grant when CoopSession.IsClient:
                    OnGranted(grant);
                    break;
            }
        }
        catch (Exception e)
        {
            RLog.Error($"{CoopTestJoin.Tag} loot handler failed: {e}");
        }
    }

    private static readonly float MaxPickupDistance = (float)WideReachRules.Radius + 8f;

    private static void OnPickupRequest(PickupReq req, BoltConnection from)
    {
        var drop = LootFeature.Ground.Get((int)req.DropId);
        if (drop == null) return; // already taken: the requester was told by DropRemoved
        // Wide Reach picks up from 25 m, so the limit is its radius plus slack for a stale position (was 8 m, which refused
        // every Wide Reach pickup a client made of a drop further away: COS-256).
        if (CoopSession.TryPosition(from, out var pos) && Vector3.Distance(CoopSession.ToUnity(pos), new Vector3(drop.X, drop.Y, drop.Z)) > MaxPickupDistance)
            return; // too far away: a stale request or a cheater
        if (!PersonalLoot.MayPickUp(drop.Owner, CoopSession.IdOf(from))) return; // someone else's personal drop (COS-234)
        var item = PickupArbiter.Claim(LootFeature.Ground, req.DropId, CoopSession.IdOf(from)); // removes the drop; DropRemoved goes to everyone (or its owner)
        if (item == null) return;
        CotsNetEvent.Instance.SendTo(new PickupGranted(req.DropId, item), from);
        RLog.Msg($"{CoopTestJoin.Tag} host: pickup of drop {req.DropId} granted to player {CoopSession.IdOf(from)}");
    }

    private static void OnGranted(PickupGranted grant)
    {
        LastGranted = grant.Item;
        int stack = ModContent.Db.Items.TryGetValue(grant.Item.BaseId, out var def) ? def.StackSize : 1;
        if (!PlayerState.Character.Inventory.AddToBag(grant.Item, stack, out var rest))
        {
            // The bag filled up between the request and the answer: the rest drops at our feet (local only).
            LootFeature.Message(UI.UiText.T("ui.loot.bag_full", "Your bag is full."));
            if (rest != null && TheForest.Utils.LocalPlayer.IsInWorld) RequestDrop(rest, TheForest.Utils.LocalPlayer.Transform.position, DropSource.Overflow);
        }
        else LootFeature.AutoBind(grant.Item);
        RLog.Msg($"{CoopTestJoin.Tag} client: picked up {grant.Item.BaseId} (granted by the host)");
        CoopTest.Check("loot: client was granted the pickup", true, grant.Item.BaseId);
    }
}
