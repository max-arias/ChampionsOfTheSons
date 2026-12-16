using RedLoader;
using Bolt;
using ChampionsOfTheSons.Core.Networking;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Bridge;
using Sons.Ai.Vail;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Net;

/// <summary>
/// COS-12: the host owns every enemy's rolled profile and sends it to the clients, so a client's nameplates show the host's
/// level, tier and health. The host announces an enemy once (<see cref="EnemySync"/>), then only sends <see cref="EnemyHealth"/>
/// when health or armor changed.
/// Enemies are matched by the Bolt network id of their entity.
/// </summary>
public sealed class EnemySyncFeature : IModFeature
{
    private const float Interval = 0.25f;
    private const int MaxPerTick = 30;

    // host
    /// <summary>Last sent health and armor by net id; Repeat: that went out as a lone <see cref="EnemyHealth"/>, which may get lost, so
    /// it is sent once more on the next tick without a change (COS-267).</summary>
    private static readonly Dictionary<ulong, (float Health, float Armor, bool Repeat)> Announced = new();
    private static float _timer;

    // client
    private static readonly Dictionary<ulong, EnemySync> Pending = new();
    private static readonly Dictionary<ulong, EnemyRuntime> Mirrors = new();
    private static readonly Dictionary<ulong, EnemySync> ReceivedProfiles = new();
    private static float _clientTimer;

    /// <summary>Client: what the host said about each boss noticing a player, kept for a mirror that is not made yet or made again (COS-267).</summary>
    private static readonly Dictionary<ulong, bool> AwareFromHost = new();

    /// <summary>Host: the clients have this enemy's profile.</summary>
    public static bool IsAnnounced(ulong netId) => netId != 0 && Announced.ContainsKey(netId);

    /// <summary>Client: the mirror of the host's enemy with this net id.</summary>
    public static EnemyRuntime? MirrorOf(ulong netId) => Mirrors.GetValueOrDefault(netId);

    /// <summary>Profiles the client has received, by net id (self-tests and nameplates read this).</summary>
    public static IReadOnlyDictionary<ulong, EnemySync> Received => ReceivedProfiles;

    /// <summary>Client: enemies it holds a mirror for (co-op test).</summary>
    public static int MirrorCount => Mirrors.Count;

    /// <summary>The packed Bolt network id of an enemy, or 0 when it is not a networked entity.</summary>
    public static ulong NetIdOf(VailActor? actor)
    {
        try
        {
            if (actor == null) return 0;
            // COS-226: the hierarchy walk for the entity ran per enemy per lookup; the entity of an actor does not change.
            if (!Entities.TryGetValue(actor.Pointer, out var entity) || entity == null)
            {
                entity = actor.GetComponentInParent<BoltEntity>();
                if (entity == null) return 0;
                Entities[actor.Pointer] = entity;
            }
            return entity.isAttached ? entity.networkId.PackedValue : 0;
        }
        catch
        {
            return 0;
        }
    }

    public static VailActor? ActorOf(ulong netId)
    {
        try
        {
            var entity = BoltNetwork.FindEntity(new NetworkId(netId));
            if (entity == null) return null;
            // GetComponentInChildren<T>(true) throws through IL2CPP interop here; the actor sits on the entity or below it.
            var actor = entity.GetComponent<VailActor>();
            if (actor != null) return actor;
            var below = entity.GetComponentsInChildren<VailActor>(true);
            return below.Length > 0 ? below[0] : null;
        }
        catch (Exception e)
        {
            if (!_lookupWarned) { _lookupWarned = true; RLog.Warning($"{CoopTestJoin.Tag} enemy lookup by net id failed: {e.Message}"); }
            return null;
        }
    }

    private static readonly Dictionary<IntPtr, BoltEntity> Entities = new();
    private static readonly Dictionary<ulong, EnemyRuntime> ByNetId = new();
    private static float _indexedAt = -10;

    /// <summary>The live enemy with this net id (host: the target of a client's hit, effect or push). A dictionary, rebuilt
    /// from the live enemies at most four times a second when an id is not in it (COS-226: was a scan per message).</summary>
    public static EnemyRuntime? LiveByNetId(ulong netId)
    {
        if (netId == 0) return null;
        if (ByNetId.TryGetValue(netId, out var r) && r.Actor != null && NetIdOf(r.Actor) == netId) return r;
        if (Time.realtimeSinceStartup - _indexedAt < 0.25f) return null;
        _indexedAt = Time.realtimeSinceStartup;
        ByNetId.Clear();
        foreach (var e in EnemyRegistry.Live)
        {
            ulong id = NetIdOf(e.Actor);
            if (id != 0) ByNetId[id] = e;
        }
        return ByNetId.TryGetValue(netId, out r) ? r : null;
    }

    private static bool _lookupWarned;
    private static readonly HashSet<ulong> _missLogged = new();

    public void Init() => CotsNetEvent.Received += OnNet;

    public void OnGameStart()
    {
        Announced.Clear();
        Pending.Clear();
        Mirrors.Clear();
        ReceivedProfiles.Clear();
        Entities.Clear();
        ByNetId.Clear();
        Joiners.Clear();
        AwareSent.Clear();
        AwareFromHost.Clear();
    }

    // ---------------------------------------------------------------- host

    public static EnemySync Describe(EnemyRuntime r, ulong netId)
    {
        var health = r.Stats == null ? null : EnemyRegistry.Health(r.Stats);
        float hp = health?._currentValue ?? (float)r.Profile.MaxHealth;
        // KindId carries the actor type: content keys enemy kinds by it (several actor types share one kind id).
        return new EnemySync(netId, r.Kind.ActorType.ToString(), r.Profile.Level, (byte)r.Profile.Tier, (float)r.Profile.MaxHealth, hp,
            (float)r.Profile.Armor, r.Profile.Abilities.Select(a => a.ToString()).ToList(), (long)r.Profile.Bounty,
            (float)r.Profile.DamageMult, r.Profile.Name?.GivenId ?? "", r.Profile.Name?.EpithetId ?? "", (float)r.Profile.Scale);
    }

    public void Update(float dt, bool inWorld)
    {
        if (CoopSession.IsHost) HostTick(dt);
        else if (CoopSession.IsClient) ClientTick(dt);
    }

    private static readonly Dictionary<ulong, bool> AwareSent = new();

    /// <summary>Host: a boss's "aware of a player" state, sent when it changes (and again to a late joiner via <see cref="ResendAll"/>).</summary>
    private static void SendAwareness(EnemyRuntime r, ulong id)
    {
        bool aware;
        try { aware = r.TestAware ?? (r.Actor != null && r.Actor.IsInCombatAwareState()); }
        catch { return; }
        if (!Announced.ContainsKey(id)) return; // the profile goes first; the next tick sends the state
        if (AwareSent.TryGetValue(id, out var last) && last == aware) return;
        AwareSent[id] = aware;
        CoopSession.SendToPeers(new EnemyAware(id, aware));
    }

    private static void HostTick(float dt)
    {
        _timer -= dt;
        if (_timer > 0 || CoopFeature.Verified.Count == 0) return;
        _timer = Interval;
        // The Bridge features that normally re-resolve actors do not run on a dedicated server: without this the registry keeps
        // the actor SetMaxHealthStat saw, which is not the networked one (net id 0), and nothing is announced.
        // With a player on the host they ran a moment ago on the same quarter-second beat: not walked twice (COS-226).
        if (EnemyRegistry.Dirty || Time.realtimeSinceStartup - EnemyRegistry.ResolvedAt > 0.3f) EnemyRegistry.ResolveActors();
        int sent = 0;
        var live = new HashSet<ulong>();
        foreach (var r in EnemyRegistry.Live) // only enemies in the scene have a net id (COS-132: was every tracked enemy)
        {
            ulong id = NetIdOf(r.Actor);
            if (id == 0) continue;
            live.Add(id);
            ByNetId[id] = r;
            // COS-226: at the cap the rest wait for the next tick. Leaving the loop here dropped every enemy not reached yet
            // from Announced below, so each was sent in full again, tick after tick.
            if (sent >= MaxPerTick) continue;
            if (r.Profile.Tier == EnemyTier.Boss) SendAwareness(r, id);
            var health = r.Stats == null ? null : EnemyRegistry.Health(r.Stats);
            float hp = health?._currentValue ?? 0;
            float armor = (float)System.Math.Max(0, r.Profile.Armor - r.ArmorReduction);
            if (!Announced.TryGetValue(id, out var last))
            {
                CoopSession.SendToPeers(Describe(r, id));
                if (CoopTest.Enabled || Net.CoopSelfTest.ServerDriver) RLog.Msg($"{CoopTestJoin.Tag} host: announced enemy {id} ({r.Kind.Id}, level {r.Profile.Level}) to {CoopFeature.Verified.Count} peer(s)");
                Announced[id] = (hp, armor, false);
                sent++;
            }
            else if (System.Math.Abs(last.Health - hp) > 0.5f || System.Math.Abs(last.Armor - armor) > 0.5f)
            {
                CoopSession.SendToPeers(new EnemyHealth(id, hp, armor));
                Announced[id] = (hp, armor, true);
                sent++;
            }
            else if (last.Repeat)
            {
                CoopSession.SendToPeers(new EnemyHealth(id, hp, armor));
                Announced[id] = (hp, armor, false);
                sent++;
            }
        }
        if (Announced.Count > live.Count)
            foreach (var gone in Announced.Keys.Where(k => !live.Contains(k)).ToList())
            {
                Announced.Remove(gone);
                AwareSent.Remove(gone);
                ByNetId.Remove(gone);
                StateNetFeature.Forget(gone);
                // COS-226: the clients drop what they kept for it (they looked every such enemy up twice a second for the
                // rest of the session). One that comes back is announced again in full, as it left Announced here.
                CoopSession.SendToPeers(new EnemyGone(gone));
            }
        SendToJoiners();
    }

    // Host: clients that joined and still miss some of the enemies the others already know, with the ids sent to each so far.
    private static readonly List<(BoltConnection Conn, HashSet<ulong> Sent)> Joiners = new();

    /// <summary>A late joiner gets the profile of every enemy already announced (COS-79), a capped batch per tick, and only
    /// the joiner gets them (COS-226: a join made the host send every enemy to every client again).</summary>
    private static void SendToJoiners()
    {
        for (int j = Joiners.Count - 1; j >= 0; j--)
        {
            var (conn, done) = Joiners[j];
            if (!CoopFeature.Verified.Contains(conn)) { Joiners.RemoveAt(j); continue; }
            int sent = 0;
            bool more = false;
            foreach (var (id, r) in ByNetId)
            {
                if (!Announced.ContainsKey(id) || done.Contains(id)) continue;
                if (sent >= MaxPerTick) { more = true; break; }
                done.Add(id);
                sent++;
                CoopSession.SendTo(Describe(r, id), conn);
                if (r.Profile.Tier == EnemyTier.Boss && AwareSent.TryGetValue(id, out var aware)) CoopSession.SendTo(new EnemyAware(id, aware), conn);
                if (StateNetFeature.ForJoiner(r, id) is { } state) CoopSession.SendTo(state, conn);
            }
            if (!more) Joiners.RemoveAt(j);
        }
    }

    /// <summary>A client just passed the handshake: announce every enemy again, so a late joiner gets the profiles of enemies that
    /// already exist (COS-79).</summary>
    public static void ResendAll()
    {
        Announced.Clear();
        AwareSent.Clear();
    }

    /// <summary>Host: <paramref name="joiner"/> just passed the handshake and gets the enemies that already exist.</summary>
    public static void ResendTo(BoltConnection joiner)
    {
        // Enemies announced from now on reach the joiner with everyone else (it is verified); the earlier ones are sent to it alone.
        Joiners.RemoveAll(x => ConnectionComparer.Instance.Equals(x.Conn, joiner));
        Joiners.Add((joiner, new HashSet<ulong>()));
    }

    // ---------------------------------------------------------------- client

    private static void ClientTick(float dt)
    {
        _clientTimer -= dt;
        if (_clientTimer > 0) return;
        _clientTimer = 0.5f;
        KeepScale();
        foreach (var (id, sync) in Pending.ToList())
        {
            bool ok;
            try { ok = TryApply(sync); }
            catch (Exception e) { RLog.Error($"{CoopTestJoin.Tag} client: mirroring enemy {id} failed: {e.Message}"); ok = false; }
            if (ok) Pending.Remove(id);
        }
    }

    /// <summary>The game resets an actor's scale when it activates it, so the host's scale is put back on every mirror (COS-79).
    /// An enemy whose live actor now has another stats object than its mirror is mirrored again (the old entry is dropped), and so
    /// is one the registry lost while the host still has it (the client's world simulation removed and re-added it, COS-258).</summary>
    private static void KeepScale()
    {
        foreach (var (id, mirror) in Mirrors.ToList())
        {
            try
            {
                var live = ActorOf(id);
                if (mirror.Stats != null && EnemyRegistry.Get(mirror.Stats) != mirror && ReceivedProfiles.TryGetValue(id, out var lost))
                {
                    if (live != null && live.IsDead()) continue; // a corpse: the host's EnemyGone clears it
                    Mirrors.Remove(id);
                    Pending[id] = lost;
                    continue;
                }
                var liveStats = live?.GetStatsManager()?.GetStatsManager();
                if (liveStats != null && mirror.Stats != null && liveStats.Pointer != mirror.Stats.Pointer && ReceivedProfiles.TryGetValue(id, out var again))
                {
                    if (CoopTest.Enabled) RLog.Msg($"{CoopTestJoin.Tag} client: enemy {id} changed its stats object: mirrored again");
                    EnemyRegistry.Remove(mirror.Stats);
                    Mirrors.Remove(id);
                    Pending[id] = again;
                    continue;
                }
                var actor = mirror.Actor;
                if (actor == null || !actor.gameObject.activeInHierarchy) continue;
                float want = EnemyAbilityFeature.WantedScale(mirror); // a revived Undead is larger (COS-262)
                if (Mathf.Abs(want - 1) > 0.001f && Mathf.Abs(actor.GetScaleMult() - want) > 0.01f) actor.SetScaleMult(want);
            }
            catch
            {
                // Dropped whole and tried again: without the profile back in Pending the enemy stayed without a plate (COS-258).
                EnemyRegistry.Remove(mirror.Stats);
                Mirrors.Remove(id);
                if (ReceivedProfiles.TryGetValue(id, out var retry)) Pending[id] = retry;
            }
        }
    }

    private static bool TryApply(EnemySync sync)
    {
        var actor = ActorOf(sync.EnemyNetId);
        var stats = actor?.GetStatsManager()?.GetStatsManager();
        if (actor == null || stats == null)
        {
            if (_missLogged.Add(sync.EnemyNetId))
                RLog.Msg($"{CoopTestJoin.Tag} client: enemy {sync.EnemyNetId} not mirrored yet: entity {(BoltNetwork.FindEntity(new NetworkId(sync.EnemyNetId)) != null)}, actor {actor != null}, stats {stats != null}");
            return false;
        }
        if (!ModContent.Db.Enemies.TryGetValue(sync.KindId, out var kind))
        {
            RLog.Warning($"{CoopTestJoin.Tag} client: enemy {sync.EnemyNetId} has an unknown kind '{sync.KindId}': not mirrored");
            return true;
        }
        var abilities = sync.AffixIds.Select(a => Enum.TryParse<EnemyAbility>(a, out var v) ? (EnemyAbility?)v : null)
            .Where(a => a != null).Select(a => a!.Value).ToList();
        var profile = new EnemyProfile
        {
            KindId = sync.KindId,
            Level = sync.Level,
            Tier = (EnemyTier)sync.Tier,
            Abilities = abilities,
            MaxHealth = sync.MaxHealth,
            Armor = sync.Armor,
            Bounty = sync.Bounty,
            DamageMult = sync.DamageMult,
            Scale = sync.Scale > 0 && float.IsFinite(sync.Scale) ? sync.Scale : 1,
            Name = sync.NameGivenId.Length > 0 && sync.NameEpithetId.Length > 0 ? new EliteName(sync.NameGivenId, sync.NameEpithetId) : null,
        };
        var runtime = EnemyRegistry.Mirror(stats, kind, profile, actor);
        runtime.ActorLive = true;
        // Scale is applied by the mirror loop once the actor is active: scaling an actor mid-setup zeroes its CharacterController (COS-219).
        Mirrors[sync.EnemyNetId] = runtime;
        ApplyHealth(runtime, sync.MaxHealth, sync.Health);
        if (AwareFromHost.TryGetValue(sync.EnemyNetId, out var aware)) runtime.NetAware = aware;
        StateNetFeature.ApplyTo(runtime, sync.EnemyNetId);
        return true;
    }

    private static void ApplyHealth(EnemyRuntime runtime, float max, float current)
    {
        var health = runtime.Stats == null ? null : EnemyRegistry.Health(runtime.Stats);
        if (health == null) return;
        health.SetMax(max);
        health.SetCurrentValue(current);
    }

    /// <summary>Co-op test: forget the received profiles (not the mirrors), as if this client had just joined.</summary>
    internal static void ForgetReceived() => ReceivedProfiles.Clear();

    // ---------------------------------------------------------------- messages

    private static void OnNet(IMessage message, BoltConnection from)
    {
        switch (message)
        {
            case EnemySync s when !CoopSession.IsHost:
                if (!ReceivedProfiles.ContainsKey(s.EnemyNetId)) RLog.Msg($"{CoopTestJoin.Tag} client: got enemy {s.EnemyNetId} ({s.KindId}, level {s.Level})");
                ReceivedProfiles[s.EnemyNetId] = s;
                bool applied;
                try { applied = TryApply(s); }
                catch (Exception e) { RLog.Error($"{CoopTestJoin.Tag} client: mirroring enemy {s.EnemyNetId} failed: {e}"); applied = false; }
                if (!applied) Pending[s.EnemyNetId] = s;
                break;
            case EnemyGone g when !CoopSession.IsHost:
                // Numbered like EnemySync, so a leave and a new announce of the same enemy arrive in the order sent.
                // COS-231: the mirror leaves the registry too (the host's death hook does not run here), or its nameplate,
                // scanner card and spell targeting outlive the enemy.
                if (Mirrors.TryGetValue(g.EnemyNetId, out var goneMirror)) EnemyRegistry.Remove(goneMirror.Stats);
                Mirrors.Remove(g.EnemyNetId);
                Pending.Remove(g.EnemyNetId);
                ReceivedProfiles.Remove(g.EnemyNetId);
                _missLogged.Remove(g.EnemyNetId);
                AwareFromHost.Remove(g.EnemyNetId);
                StateNetFeature.Forget(g.EnemyNetId);
                break;
            case EnemyAware a when !CoopSession.IsHost:
                AwareFromHost[a.EnemyNetId] = a.Aware;
                if (MirrorOf(a.EnemyNetId) is { } awareMirror) awareMirror.NetAware = a.Aware;
                break;
            case EnemyHealth h when !CoopSession.IsHost:
                if (ReceivedProfiles.TryGetValue(h.EnemyNetId, out var known))
                {
                    var latest = known with { Health = h.Health, Armor = h.Armor };
                    ReceivedProfiles[h.EnemyNetId] = latest;
                    if (Pending.ContainsKey(h.EnemyNetId)) Pending[h.EnemyNetId] = latest; // or the mirror starts with the old health (COS-267)
                    if (Mirrors.TryGetValue(h.EnemyNetId, out var mirror))
                    {
                        ApplyHealth(mirror, known.MaxHealth, h.Health);
                        // The host sends armor after reduction; the scanner shows how much was stripped.
                        mirror.ArmorReduction = System.Math.Max(0, mirror.Profile.Armor - h.Armor);
                    }
                }
                break;
        }
    }
}
