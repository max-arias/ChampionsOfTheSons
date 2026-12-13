using Bolt;
using ChampionsOfTheSons.Core.Networking;
using RedLoader;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Net;

/// <summary>Who is in the game and where, plus the send helpers every co-op feature uses.</summary>
public static class CoopSession
{
    /// <summary>The host's own player id (a dedicated server has no local player but still uses it for host-made events).</summary>
    public const uint HostId = 0;

    private static readonly Dictionary<BoltConnection, Vec3> Positions = new(ConnectionComparer.Instance);
    private static readonly Dictionary<BoltConnection, int> Levels = new(ConnectionComparer.Instance);

    public static bool Active => BoltNetwork.isRunning;
    public static bool IsHost => BoltNetwork.isRunning && BoltNetwork.isServer;
    public static bool IsClient => BoltNetwork.isRunning && BoltNetwork.isClient;

    /// <summary>Id the host gives a client (stable for the connection).</summary>
    public static uint IdOf(BoltConnection connection) => (uint)connection.ConnectionId + 1;

    public static List<BoltConnection> Peers => CoopFeature.Verified.ToList();

    public static BoltConnection? ByPlayerId(uint id)
    {
        foreach (var c in CoopFeature.Verified)
            if (IdOf(c) == id) return c;
        return null;
    }

    /// <summary>Host: a verified client left (before its state is forgotten).</summary>
    public static event Action<BoltConnection>? Left;

    public static void Forget(BoltConnection connection)
    {
        if (CoopFeature.Verified.Contains(connection))
        {
            try { Left?.Invoke(connection); }
            catch (Exception e) { RLog.Warning($"{CoopTestJoin.Tag} leave handler failed: {e.Message}"); }
        }
        Positions.Remove(connection);
        Levels.Remove(connection);
        CoopFeature.Verified.Remove(connection);
        CotsNetEvent.ResetLink(connection);
    }

    public static bool TryPosition(BoltConnection connection, out Vec3 position) => Positions.TryGetValue(connection, out position);

    public static void SetLevel(BoltConnection connection, int level) => Levels[connection] = level;

    public static int LevelOf(BoltConnection connection) => Levels.GetValueOrDefault(connection, 1);

    /// <summary>The level a kill's loot is rolled at: by the host's loot-level policy over every player the host knows.
    /// A dedicated server has no character of its own, so only the clients count then.</summary>
    public static int LootLevel(int hostLevel)
    {
        var nearby = new List<(int Level, float Distance)>();
        if (LocalPlayer.IsInWorld && LocalPlayer.Transform != null) nearby.Add((hostLevel, 0));
        foreach (var c in Peers) nearby.Add((LevelOf(c), 0));
        return KillCredit.LootLevel(WorldState.Rules.LootLevel, nearby, hostLevel);
    }

    /// <summary>
    /// COS-130: the party level an enemy at <paramref name="at"/> is rolled against (<see cref="Core.Rules.EnemyLevels.PartyLevel"/>):
    /// the host's own character (if it has a body) and every verified client, by their distance to the enemy. Without a position
    /// every player counts as near. A dedicated server has no character of its own, so only the clients count there.
    /// </summary>
    public static int PartyLevelAt(Vector3? at)
    {
        var players = new List<(int Level, float Distance)>();
        if (LocalPlayer.IsInWorld && LocalPlayer.Transform != null)
            players.Add((PlayerState.Character.Progress.Level, at is { } a ? Vector3.Distance(a, LocalPlayer.Transform.position) : 0));
        if (IsHost)
            foreach (var c in CoopFeature.Verified)
            {
                float d = 0;
                if (at is { } p && Positions.TryGetValue(c, out var pos)) d = Vector3.Distance(p, new Vector3(pos.X, pos.Y, pos.Z));
                players.Add((LevelOf(c), d));
            }
        return Core.Rules.EnemyLevels.PartyLevel(players);
    }

    public static void SetPosition(BoltConnection connection, Vec3 position) => Positions[connection] = position;

    /// <summary>Every player the host knows with a position: itself (if it has a body) and each verified client.</summary>
    public static List<(uint Id, Vec3 Position)> Players()
    {
        var list = new List<(uint, Vec3)>();
        if (LocalPlayer.IsInWorld && LocalPlayer.Transform != null)
        {
            var p = LocalPlayer.Transform.position;
            list.Add((HostId, new Vec3(p.x, p.y, p.z)));
        }
        foreach (var c in Peers)
            if (Positions.TryGetValue(c, out var pos)) list.Add((IdOf(c), pos));
        return list;
    }

    public static Vec3 ToVec(Vector3 v) => new(v.x, v.y, v.z);
    public static Vector3 ToUnity(Vec3 v) => new(v.X, v.Y, v.Z);

    /// <summary>Host: sends to every verified client, optionally skipping one (the sender of a relayed message).</summary>
    public static void SendToPeers(IMessage message, BoltConnection? except = null)
    {
        if (!IsHost || CoopFeature.Verified.Count == 0) return;
        byte[] encoded = MessageCodec.Encode(message); // once, not per client (COS-226)
        foreach (var c in CoopFeature.Verified)
        {
            // By the native connection: interop wraps the same peer in a new object each time (see ConnectionComparer).
            if (except != null && ConnectionComparer.Instance.Equals(c, except)) continue;
            try { CotsNetEvent.Instance.SendTo(encoded, message.Type, c); }
            catch (Exception e) { RLog.Warning($"{CoopTestJoin.Tag} send {message.Type} failed: {e.Message}"); }
        }
    }

    /// <summary>Host: sends to one client.</summary>
    public static void SendTo(IMessage message, BoltConnection connection)
    {
        if (!IsHost) return;
        try { CotsNetEvent.Instance.SendTo(message, connection); }
        catch (Exception e) { RLog.Warning($"{CoopTestJoin.Tag} send {message.Type} failed: {e.Message}"); }
    }

    /// <summary>Client: sends to the host.</summary>
    public static void SendToHost(IMessage message)
    {
        if (!IsClient) return;
        try { CotsNetEvent.Instance.Send(message, GlobalTargets.OnlyServer); }
        catch (Exception e) { RLog.Warning($"{CoopTestJoin.Tag} send {message.Type} failed: {e.Message}"); }
    }

    /// <summary>From either side: client → host, host → all clients.</summary>
    public static void Broadcast(IMessage message)
    {
        if (IsHost) SendToPeers(message);
        else SendToHost(message);
    }
}

/// <summary>Compares Bolt connections by the native object: IL2CPP interop hands out a new managed wrapper for the same connection
/// on every callback, so reference equality would count one peer several times and drop its later messages.</summary>
public sealed class ConnectionComparer : IEqualityComparer<BoltConnection>
{
    public static readonly ConnectionComparer Instance = new();

    public bool Equals(BoltConnection? a, BoltConnection? b) =>
        ReferenceEquals(a, b) || (a != null && b != null && a.Pointer == b.Pointer);

    public int GetHashCode(BoltConnection c) => c.Pointer.GetHashCode();
}
