using ChampionsOfTheSons.Core.Networking;
using ChampionsOfTheSons.Mod.Bridge;
using RedLoader;
using SonsSdk.Networking;

namespace ChampionsOfTheSons.Mod.Net;

/// <summary>
/// Enemy states (COS-106, COS-154, COS-262): the host sends shield, revive, rain and the damage multiplier of each enemy to the
/// clients, and a client puts them on its mirrors. A player's
/// state effects are relayed by the host to the other players. In <c>Net</c> so a dedicated server runs it too (it loads only the networking,
/// loot and admin features); the tints themselves are drawn by <see cref="Visuals.StateTintsFeature"/>.
/// </summary>
public sealed class StateNetFeature : IModFeature
{
    private const float Scan = 0.15f;
    /// <summary>Host: the state last sent of each announced enemy, by net id; one that is missing was sent nothing (the default).</summary>
    private static readonly Dictionary<ulong, (EnemyStateFlags Flags, float Damage)> Sent = new();
    /// <summary>Client: the host's state of each enemy, kept for the enemies whose mirror is not made yet (COS-267).</summary>
    private static readonly Dictionary<ulong, EnemyState> Received = new();
    private float _scan;

    public void Init() => CotsNetEvent.Received += OnNet;

    public void OnGameStart()
    {
        Sent.Clear();
        Received.Clear();
    }

    /// <summary>The enemy left the scene (either side): one that comes back starts from the default state again.</summary>
    public static void Forget(ulong netId)
    {
        Sent.Remove(netId);
        Received.Remove(netId);
    }

    /// <summary>Client: the flags the host sent for this enemy.</summary>
    public static EnemyStateFlags FromHost(ulong netId) => Received.TryGetValue(netId, out var s) ? s.Flags : EnemyStateFlags.None;

    /// <summary>Client: puts the host's state on a mirror (a new one, or when the state changed).</summary>
    public static void ApplyTo(EnemyRuntime mirror, ulong netId)
    {
        if (Received.TryGetValue(netId, out var s))
            mirror.Combat.FollowHost(s.Flags.HasFlag(EnemyStateFlags.ShieldUp), s.Flags.HasFlag(EnemyStateFlags.RainFed), s.Flags.HasFlag(EnemyStateFlags.Revived), s.DamageDealt);
    }

    /// <summary>Host: an enemy's state for a client that was just sent its profile, or null when it is the default one.</summary>
    public static EnemyState? ForJoiner(EnemyRuntime e, ulong netId)
    {
        var (flags, damage) = Now(e);
        return IsDefault(flags, damage) ? null : new EnemyState(netId, flags, damage);
    }

    private static bool IsDefault(EnemyStateFlags flags, float damage) => flags == EnemyStateFlags.None && Math.Abs(damage - 1) < 0.001f;

    private static (EnemyStateFlags Flags, float Damage) Now(EnemyRuntime e)
    {
        var flags = StateOf(e);
        if (e.Combat.RainActive) flags |= EnemyStateFlags.RainFed;
        return (flags, (float)e.Combat.DamageDealtMultiplier);
    }

    /// <summary>An enemy's visible state as the host sees it.</summary>
    public static EnemyStateFlags StateOf(EnemyRuntime e)
    {
        var flags = EnemyStateFlags.None;
        if (e.Combat.ShieldUp) flags |= EnemyStateFlags.ShieldUp;
        if (e.Revived) flags |= EnemyStateFlags.Revived;
        return flags;
    }

    public void Update(float dt, bool inWorld)
    {
        // Not gated on inWorld: a dedicated server has no player in the world.
        if (!CoopSession.IsHost || CoopFeature.Verified.Count == 0) return;
        _scan -= dt;
        if (_scan > 0) return;
        _scan = Scan;
        try
        {
            foreach (var e in EnemyRegistry.Live)
            {
                if (e.Actor == null) continue;
                ulong id = EnemySyncFeature.NetIdOf(e.Actor);
                if (!EnemySyncFeature.IsAnnounced(id)) continue; // the profile goes first
                var (flags, damage) = Now(e);
                var (lastFlags, lastDamage) = Sent.TryGetValue(id, out var last) ? last : (EnemyStateFlags.None, 1f);
                if (flags == lastFlags && Math.Abs(damage - lastDamage) < 0.001f) continue;
                Sent[id] = (flags, damage);
                CoopSession.SendToPeers(new EnemyState(id, flags, damage));
                if ((CoopTest.Enabled || CoopSelfTest.ServerDriver) && flags != EnemyStateFlags.None)
                    RLog.Msg($"{CoopTestJoin.Tag} host: enemy {id} state {flags}, damage x{damage:0.##} sent");
            }
        }
        catch (Exception ex)
        {
            RLog.Warning($"[COTS] enemy states: {ex.Message}");
        }
    }

    private static void OnNet(IMessage message, BoltConnection from)
    {
        if (message is EnemyState s && CoopSession.IsClient)
        {
            Received[s.EnemyNetId] = s;
            if (EnemySyncFeature.MirrorOf(s.EnemyNetId) is { } mirror) ApplyTo(mirror, s.EnemyNetId);
            return;
        }
        if (message is not PlayerStateNet p || !CoopSession.IsHost) return;
        try
        {
            if (!CoopFeature.Verified.Contains(from)) return;
            CoopSession.SendToPeers(p with { PlayerId = CoopSession.IdOf(from) }, except: from);
        }
        catch (Exception e)
        {
            RLog.Error($"[COTS] player state relay failed: {e}");
        }
    }
}
