using ChampionsOfTheSons.Core.Networking;
using ChampionsOfTheSons.Mod.Weapons;
using RedLoader;
using Sons.Items.Core;
using TheForest.Items.Inventory;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Net;

/// <summary>
/// Weapon types in co-op (COS-93): every player tells the others which type is in their hand; receivers find that
/// player's body (the networked player body nearest to the reported position, COS-235) and put the same model on the weapon
/// in its hand: our item of that type, or the game weapon the body shows instead.
/// In the Net namespace so a dedicated server, which runs no Weapons feature, still relays.
/// </summary>
public sealed class CoopWeapons : IModFeature
{
    /// <summary>Resend interval while a type is held: keeps late joiners and the position current.</summary>
    private const float Resend = 2f;
    /// <summary>A remote held weapon farther than this from the reported position is someone else's.</summary>
    private const float MatchRadius = 4f;

    private sealed class Remote
    {
        public string TypeId = "", ItemId = "";
        public int Rarity;
        public Vector3 Position;
        public float Seen;
        public WeaponSkin? Skin;
    }

    private static readonly Dictionary<uint, Remote> Players = new();
    private static float _sendTimer, _matchTimer;
    private static string _sentType = "", _sentItem = "";
    private static int _sentRarity;

    public void Init() => CotsNetEvent.Received += OnNet;

    public void OnGameStart()
    {
        foreach (var p in Players.Values) p.Skin?.Remove();
        Players.Clear();
        RealWeapons.ResetRemote();
        _sentType = "";
    }

    public void Update(float dt, bool inWorld)
    {
        if (!CoopSession.Active || !inWorld || LocalPlayer.Transform == null) return;
        string type = WeaponModels.Active?.Id ?? "";
        var item = type != "" ? PlayerState.Character.SelectedWeapon : null;
        string itemId = item?.BaseId ?? "";
        int rarity = (int)(item?.Rarity ?? 0);
        _sendTimer -= dt;
        if (type != _sentType || itemId != _sentItem || rarity != _sentRarity || (type != "" && _sendTimer <= 0))
        {
            _sendTimer = Resend;
            (_sentType, _sentItem, _sentRarity) = (type, itemId, rarity);
            CoopSession.Broadcast(new HeldWeapon(0, type, CoopSession.ToVec(LocalPlayer.Transform.position), rarity, itemId));
        }
        _matchTimer -= dt;
        if (_matchTimer <= 0)
        {
            _matchTimer = 0.5f;
            MatchRemotes();
            foreach (var p in Players.Values) p.Skin?.Rescan();
        }
        foreach (var p in Players.Values) p.Skin?.Keep();
    }

    private static void OnNet(IMessage message, BoltConnection from)
    {
        if (message is not HeldWeapon held) return;
        try
        {
            if (CoopSession.IsHost)
            {
                if (!CoopFeature.Verified.Contains(from)) return;
                held = held with { PlayerId = CoopSession.IdOf(from) };
                CoopSession.SendToPeers(held, except: from);
            }
            if (!Players.TryGetValue(held.PlayerId, out var p)) Players[held.PlayerId] = p = new Remote();
            p.TypeId = held.TypeId;
            p.ItemId = held.ItemId;
            p.Rarity = held.Rarity;
            p.Position = CoopSession.ToUnity(held.Position);
            p.Seen = Time.realtimeSinceStartup;
        }
        catch (Exception e)
        {
            RLog.Error($"{CoopTestJoin.Tag} held weapon handler failed: {e}");
        }
    }

    /// <summary>Puts on, swaps or removes each remote player's model. No-op on a dedicated server (no bodies to dress).</summary>
    private static float _nextScan;

    /// <summary>The weapon type a remote player shows now, or null (none, or stale: they left or crashed).</summary>
    private static Core.Content.WeaponTypeDef? WantType(Remote p)
    {
        ModContent.Db.WeaponTypes.TryGetValue(p.TypeId, out var type);
        return type != null && Time.realtimeSinceStartup - p.Seen > Resend * 3 ? null : type;
    }

    private static void MatchRemotes()
    {
        if (Players.Count == 0) return;
        // Only when a model has to be put on or changed, at most once a second. COS-235: the search walks the teammate's own
        // body, not every object in memory (COS-140: that scan cost ~55 ms and ran every second while nothing matched).
        bool needScan = Players.Values.Any(p =>
        {
            var want = WantType(p);
            if (want == null) return false;
            var look = GlowLook.For(p.ItemId == "" ? null : p.ItemId, (Core.Rarity)p.Rarity);
            return p.Skin == null || !p.Skin.Alive || !p.Skin.Holder!.gameObject.activeInHierarchy || p.Skin.Type != want || p.Skin.Look.Key != look.Key;
        });
        if (needScan && Time.realtimeSinceStartup < _nextScan) return;
        if (needScan) _nextScan = Time.realtimeSinceStartup + 1f;
        foreach (var (id, p) in Players)
        {
            var type = WantType(p);
            HeldWeapons.Held? best = null;
            bool ours = true;
            // Nothing to change: a live skin keeps its holder.
            if (!needScan && p.Skin != null && p.Skin.Alive && p.Skin.Holder!.gameObject.activeInHierarchy) best = new HeldWeapons.Held(p.Skin.Holder, 0, Core.Rules.HeldKind.None);
            else if (type != null) (best, ours) = FindHeld(p, type);

            var look = type != null ? GlowLook.For(p.ItemId == "" ? null : p.ItemId, (Core.Rarity)p.Rarity) : GlowLook.None;
            var skin = p.Skin;
            if (skin != null && (!skin.Alive || best == null || skin.Holder != best.Value.Holder || skin.Type != type || skin.Look.Key != look.Key))
            {
                if (skin.Holder != null) skin.Remove();
                p.Skin = null;
            }
            if (p.Skin == null && best != null && type != null)
            {
                p.Skin = new WeaponSkin(best.Value.Holder, type, look, WeaponSkin.GameLookFor(type, p.ItemId == "" ? null : p.ItemId)) { RestoreGameMesh = !ours };
                // Reach stays the wielder's business: their own client computes their hits.
                p.Skin.Apply(stretchReach: false);
                if (ours) RealWeapons.TrackRemote(best.Value.Holder); // their animator needs the base weapon's id too (COS-186)
                RLog.Msg($"{CoopTestJoin.Tag} player {id} shows {type.Id} on {best.Value.Holder.name} ({p.Skin.Source}{(ours ? "" : ", game weapon")})");
            }
        }
    }

    /// <summary>
    /// The weapon in a teammate's hand: the player body nearest to where they said they are, then its active held item.
    /// Our item of the type first; otherwise a game weapon of the same kind (their body may show the base weapon), which is
    /// dressed and given its own mesh back when the skin comes off (<c>ours</c> false).
    /// </summary>
    private static (HeldWeapons.Held? Held, bool Ours) FindHeld(Remote p, Core.Content.WeaponTypeDef type)
    {
        Transform? body = null;
        float bestDist = MatchRadius;
        foreach (var b in CoopBodies.All)
        {
            if (b.Local || b.Root == null) continue;
            float d = Vector3.Distance(b.Root.position, p.Position);
            if (d < bestDist) { bestDist = d; body = b.Root; }
        }
        if (body == null) return (null, true);
        p.Position = body.position; // follow the body between messages
        RealWeapons.EnsureRemote(body); // so the game can put our item in this body's hand at all (COS-235)
        HeldWeapons.Held? fallback = null;
        foreach (var held in body.GetComponentsInChildren<HeldItemIdentifier>(false))
        {
            if (held == null) continue;
            int itemId = held._itemId;
            var kind = HeldWeapons.Classify(itemId);
            if (kind == Core.Rules.HeldKind.Other) continue;
            if (RealWeapons.Get(itemId)?.TypeId == type.Id) return (new HeldWeapons.Held(held.transform, itemId, kind), true);
            if (fallback == null && !RealWeapons.IsReal(itemId) && Core.Rules.WeaponTypes.Fits(type, kind)) fallback = new HeldWeapons.Held(held.transform, itemId, kind);
        }
        return (fallback, fallback == null);
    }
}
