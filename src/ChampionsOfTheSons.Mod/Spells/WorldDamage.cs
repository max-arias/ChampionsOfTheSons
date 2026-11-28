using ChampionsOfTheSons.Core.Networking;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Bridge;
using RedLoader;
using Sons.Ai.Vail;
using Sons.Crafting.Structures;
using Sons.Gameplay;
using Sons.Gameplay.TreeCutting;
using Sons.TerrainDetail;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Spells;

/// <summary>
/// Spell damage on everything that is not a tracked enemy (COS-213; Max, 2026-11-24: "every spell that does damage should
/// damage everything"): animals and other untracked actors (the companions too), breakables (bushes, plants, crates), trees
/// (a health pool per tree, <see cref="WorldDamageRules"/>) and player-built structures. Host and single player only: a
/// co-op client's spells do not touch the host's world.
/// </summary>
internal static class WorldDamage
{
    /// <summary>What the last <see cref="Area"/> call hit (self-tests, logs).</summary>
    public static (int Actors, int Breakables, int Trees, int Felled, int Structures) Last { get; private set; }

    private static readonly Dictionary<int, (double Left, float Time)> TreePools = new();
    private static readonly HashSet<int> Seen = new();
    private static readonly HashSet<string> Warned = new();

    /// <summary>Overlap results, reused (a fresh array per scan was most of a Black Hole's garbage).</summary>
    private static readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Collider> Found = new(2048);

    /// <summary>Layers that never hold anything a spell breaks: ground, water, players, creature triggers, held items, camera volumes.</summary>
    private static int WorldMask => _worldMask ??= ~LayerMask.GetMask("Terrain", "Water", "Player", "Character", "CharacterTrigger", "Held", "Camera", "Grab");
    private static int? _worldMask;

    private static readonly HashSet<int> Inert = new();
    private static float _inertAt = -100;
    private static Vector3 _inertCenter;
    private const float InertSeconds = 3;

    /// <summary>Trees a hit felled and objects it broke, a few per frame: many trunks or debris sets spawning in one frame was a long hitch.</summary>
    private static readonly Queue<Action> Falls = new();
    private const int FallsPerFrame = 2;
    private static readonly HashSet<int> PendingBreaks = new();

    /// <summary>Most loose bodies one Black Hole pulls (the nearest): break debris alone can be hundreds of rigidbodies.</summary>
    private const int MaxLoose = 40;
    private static readonly List<(float D, Rigidbody Rb, float Size)> LooseFound = new();
    private static readonly int PerfArea = Perf.Perf.Register("world.area"), PerfPull = Perf.Perf.Register("world.pull"), PerfScan = Perf.Perf.Register("world.pull.scan"),
        PerfActors = Perf.Perf.Register("world.area.actors"), PerfLoop = Perf.Perf.Register("world.area.loop"), PerfFalls = Perf.Perf.Register("world.falls");

    /// <summary>The world is this machine's to change (single player or host; a dedicated server has no local player).</summary>
    private static bool Allowed => EnemyRegistry.IsAuthority;

    /// <summary>A co-op client: its spells' world damage goes to the host as <see cref="WorldHit"/> (COS-213).</summary>
    private static bool Forwards => Net.CoopHits.ForwardsToHost;

    /// <summary>World hits this client sent to the host (co-op test).</summary>
    public static int Forwarded { get; private set; }

    private static void Send(WorldHitKind kind, Vector3 center, float radius, double amount, Vector3 target = default, float seconds = 0)
    {
        if (!(amount > 0) || double.IsInfinity(amount)) return;
        Net.CoopSession.SendToHost(new WorldHit(kind, Net.CoopSession.ToVec(center), radius, (float)Math.Min(amount, float.MaxValue / 2),
            Net.CoopSession.ToVec(target), seconds));
        Forwarded++;
    }

    // ---------------------------------------------------------------- actors

    /// <summary>Live actors near a point that are not tracked enemies: animals, the companions.</summary>
    public static List<VailActor> ActorsWithin(Vector3 center, float radius)
    {
        var found = new List<VailActor>();
        try
        {
            var active = VailActorManager.GetActiveActors();
            if (active == null) return found;
            var self = LocalPlayer.Transform != null ? LocalPlayer.Transform.root : null;
            for (int i = 0; i < active.Count; i++)
            {
                var a = active[i];
                if (a == null || !a.gameObject.activeInHierarchy || a.IsDead() || EnemyRegistry.Get(a) != null) continue;
                if (a.TypeId is VailActorTypeId.PlayerRobby or VailActorTypeId.None) continue;   // players' own stand-ins
                if (self != null && a.transform.IsChildOf(self)) continue;
                if (Vector3.Distance(a.transform.position + Vector3.up * 0.5f, center) <= radius + 0.5f) found.Add(a);
            }
        }
        catch (Exception e)
        {
            Warn("actors", e);
        }
        return found;
    }

    /// <summary>A spell hit on an untracked actor, through the game's own damage call; a kill counts for the local player.</summary>
    public static void Strike(VailActor actor, double amount, Vector3 from)
    {
        if (actor == null || amount <= 0) return;
        if (Forwards)
        {
            // The host finds the same animal by place: a small sphere around it.
            try { if (!actor.IsDead()) Send(WorldHitKind.Area, actor.transform.position + Vector3.up * 0.5f, 0.8f, amount); }
            catch (Exception e) { Warn("forward", e); }
            return;
        }
        if (!Allowed) return;
        try
        {
            if (actor.IsDead()) return;
            World.WorldXpFeature.MarkPlayerHit(actor);
            var dir = actor.transform.position - from;
            dir.y = 0;
            actor.ReceivedDamage(null, ImpactType.Melee, 0, null, (float)amount, true, false, false, dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward);
            // The damage call alone does not start the death sequence (its usual caller does).
            if (!actor.IsDead() && actor.GetHealth() <= 0) actor.OnDeath();
        }
        catch (Exception e)
        {
            Warn("strike", e);
        }
    }

    // ---------------------------------------------------------------- area

    /// <summary>
    /// A spell's damage on the world inside a sphere: untracked actors take <paramref name="hit"/>, breakables break, trees lose
    /// health and fall (away from the centre, or toward <paramref name="pullTo"/>), structures take their share.
    /// </summary>
    public static void Area(Vector3 center, float radius, OutgoingHit hit, Vector3? pullTo = null)
    {
        if (radius <= 0 || hit.Amount <= 0) return;
        if (Forwards)
        {
            Send(pullTo == null ? WorldHitKind.Area : WorldHitKind.AreaToward, center, radius, hit.Amount, pullTo ?? default);
            return;
        }
        if (Allowed) Apply(center, radius, hit.Amount, pullTo, null);
    }

    /// <summary>Host: a client's spell on the world, applied as the host's own (COS-213). Refuses claims no spell makes.</summary>
    public static void ApplyRemote(WorldHit m, BoltConnection from)
    {
        if (!Allowed || !(m.Radius > 0) || m.Radius > MaxRemoteRadius || !(m.Amount > 0) || float.IsInfinity(m.Amount)) return;
        var center = Net.CoopSession.ToUnity(m.Center);
        switch (m.Kind)
        {
            case WorldHitKind.Area: Apply(center, m.Radius, m.Amount, null, from); break;
            case WorldHitKind.AreaToward: Apply(center, m.Radius, m.Amount, Net.CoopSession.ToUnity(m.Target), from); break;
            case WorldHitKind.Pull:
                if (m.Seconds > 0 && m.Seconds <= 1 && m.Amount <= 100) RemotePulls.Add((center, m.Radius, m.Amount, m.Seconds, m.Target.Equals(default(Core.Networking.Vec3)) ? center : Net.CoopSession.ToUnity(m.Target)));
                break;
        }
        RemoteApplied++;
    }

    /// <summary>World hits from clients the host applied (co-op test).</summary>
    public static int RemoteApplied { get; private set; }

    private const float MaxRemoteRadius = 60;
    private static readonly List<(Vector3 Center, float Radius, float Speed, float Left, Vector3 Orbit)> RemotePulls = new();

    /// <summary>Host: clients' Black Hole pulls, each for the short time its message covers.</summary>
    public static void StepRemote(float dt)
    {
        for (int i = RemotePulls.Count - 1; i >= 0; i--)
        {
            var p = RemotePulls[i];
            PullHere(p.Center, p.Radius, p.Speed, dt, p.Orbit, 1f);
            p.Left -= dt;
            if (p.Left <= 0) RemotePulls.RemoveAt(i);
            else RemotePulls[i] = p;
        }
        Step(); // a dedicated server runs no spell world: clients' area hits and tree falls are worked through here
    }

    private static void Apply(Vector3 center, float radius, double amount, Vector3? pullTo, BoltConnection? caster)
    {
        using var _ = Perf.Perf.Scope(PerfArea);
        var hit = new OutgoingHit(amount, DamageKind.Magic, false, 0);
        HitPlayers(center, radius, amount, caster);
        int actors = 0, breakables = 0, trees = 0, felled = 0, structures = 0;
        using (Perf.Perf.Scope(PerfActors))
            foreach (var a in ActorsWithin(center, radius))
            {
                Strike(a, hit.Amount, center);
                actors++;
            }
        int count;
        try
        {
            count = Physics.OverlapSphereNonAlloc(center, radius, Found, WorldMask, QueryTriggerInteraction.Collide);
        }
        catch (Exception e)
        {
            Warn("overlap", e);
            Last = (actors, 0, 0, 0, 0);
            return;
        }
        float now = Time.realtimeSinceStartup;
        // A Black Hole hits the same spot every second with a growing radius: colliders that held nothing to break stay
        // skipped while the hits stay there, so each pulse only looks up what is new.
        if (now - _inertAt > InertSeconds || Vector3.Distance(center, _inertCenter) > 1f) Inert.Clear();
        _inertAt = now;
        _inertCenter = center;
        var job = new AreaJob { Center = center, Radius = radius, Amount = amount, PullTo = pullTo, Now = now, Actors = actors };
        for (int i = 0; i < count; i++)
        {
            var c = Found[i];
            if (c != null) job.Left.Add(c);
        }
        Jobs.Enqueue(job);
        RunJobs();
        if (TreePools.Count > 64) Forget(now);
    }

    /// <summary>One area hit's colliders, worked through within a time budget per frame: a wide hit in a forest is hundreds of
    /// colliders, each several component lookups, which took 25 ms in one frame.</summary>
    private sealed class AreaJob
    {
        public Vector3 Center;
        public float Radius, Now;
        public double Amount;
        public Vector3? PullTo;
        public readonly List<Collider> Left = new();
        public readonly HashSet<int> Seen = new();
        public int Next, Actors, Breakables, Trees, Felled, Structures;
    }

    private static readonly Queue<AreaJob> Jobs = new();
    private static readonly System.Diagnostics.Stopwatch JobClock = new();
    private const double JobBudgetMs = 1.5;

    /// <summary>Area hits still being worked through (self-tests).</summary>
    public static bool Busy => Jobs.Count > 0 || Falls.Count > 0;

    private static void RunJobs()
    {
        if (Jobs.Count == 0) return;
        using var _ = Perf.Perf.Scope(PerfLoop);
        JobClock.Restart();
        while (Jobs.Count > 0)
        {
            var job = Jobs.Peek();
            while (job.Next < job.Left.Count)
            {
                if (JobClock.Elapsed.TotalMilliseconds > JobBudgetMs) return;
                HitCollider(job, job.Left[job.Next++]);
            }
            Jobs.Dequeue();
            Last = (job.Actors, job.Breakables, job.Trees, job.Felled, job.Structures);
        }
    }

    private static void HitCollider(AreaJob job, Collider c)
    {
        if (c == null) return; // gone since the overlap
        try
        {
            int cid = c.GetInstanceID();
            if (Inert.Contains(cid)) return;
            var center = job.Center;
            var tree = c.GetComponentInParent<TreeCutManager>();
            if (tree != null)
            {
                if (!job.Seen.Add(tree.GetInstanceID())) return;
                job.Trees++;
                if (HitTree(tree, job.Amount, job.PullTo ?? center, job.PullTo != null, job.Now)) job.Felled++;
                return;
            }
            // Standing trees are pooled LOD proxies with no TreeCutManager (the game spawns one only when chopping
            // starts): their Tree-tagged colliders lead to the world locator, which fells them.
            if (c.CompareTag("Tree") && c.GetComponentInParent<WorldObjectLocatorHolder>() is { } holder)
            {
                if (!job.Seen.Add(holder.GetInstanceID())) return;
                var locator = holder.GetLocator();
                if (locator == null || !locator.IsTree) return;
                job.Trees++;
                if (HitLocatorTree(locator, job.Amount, job.PullTo ?? center, job.PullTo != null, job.Now)) job.Felled++;
                return;
            }
            var breakable = c.GetComponentInParent<BreakableObject>();
            if (breakable != null)
            {
                int bid = breakable.GetInstanceID();
                if (!job.Seen.Add(bid) || breakable.IsBroken || !PendingBreaks.Add(bid)) return;
                // Breaking spawns the game's debris, up to ~13 ms for one object: a few per frame, like tree falls.
                Falls.Enqueue(() =>
                {
                    PendingBreaks.Remove(bid);
                    if (breakable != null && !breakable.IsBroken) breakable.BreakImmediate();
                });
                job.Breakables++;
                return;
            }
            var screw = c.GetComponentInParent<ScrewStructureDestruction>();
            if (screw != null)
            {
                if (!job.Seen.Add(screw.GetInstanceID())) return;
                screw.ProcessImpact((float)WorldDamageRules.Structure(job.Amount), ImpactType.Explosion, center, job.Radius);
                job.Structures++;
                return;
            }
            var built = c.GetComponentInParent<Construction.StructureDestruction>();
            if (built != null)
            {
                if (!job.Seen.Add(built.GetInstanceID())) return;
                if (HitStructure(built, center, job.Radius, job.Amount)) job.Structures++;
                return;
            }
            Inert.Add(cid);
        }
        catch (Exception e)
        {
            Warn("object", e);
        }
    }

    // ---------------------------------------------------------------- players (PvP)

    /// <summary>Player hits the host sent or took (self-tests, co-op test).</summary>
    public static int PlayerHitsSent { get; private set; }

    /// <summary>
    /// Host: other players inside the sphere take the spell's hit when the game's PvP damage is on (COS-213, Max 2026-11-24:
    /// co-op honours the base game's PvP setting): full on Normal, half on Reduced. The caster is never hit by their own spell.
    /// The host's own player is hit here; a client gets <see cref="PlayerSpellHit"/> and applies it through its own defenses.
    /// </summary>
    private static void HitPlayers(Vector3 center, float radius, double amount, BoltConnection? caster)
    {
        if (!Net.CoopSession.Active) return;
        double factor = PvpRules.Factor(WorldState.Pvp);
        if (factor <= 0) return;
        float dealt = (float)Math.Min(amount * factor, float.MaxValue / 2);
        uint casterId = caster != null ? Net.CoopSession.IdOf(caster) : Net.CoopSession.HostId;
        try
        {
            // The host's own player (not on a dedicated server), when a client cast it.
            if (caster != null && LocalPlayer.IsInWorld && LocalPlayer.Transform != null
                && Vector3.Distance(LocalPlayer.Transform.position + Vector3.up, center) <= radius + 0.5f)
            {
                TakePlayerHit(dealt);
                PlayerHitsSent++;
            }
            foreach (var conn in Net.CoopSession.Peers)
            {
                if (caster != null && conn.ConnectionId == caster.ConnectionId) continue;
                if (!Net.CoopSession.TryPosition(conn, out var pos)) continue;
                if (Vector3.Distance(Net.CoopSession.ToUnity(pos) + Vector3.up, center) > radius + 0.5f) continue;
                Net.CotsNetEvent.Instance.SendTo(new PlayerSpellHit(casterId, dealt), conn);
                PlayerHitsSent++;
            }
        }
        catch (Exception e)
        {
            Warn("players", e);
        }
    }

    /// <summary>A teammate's spell hit the local player: magic damage through the player's own defenses (the enemy-magic path).</summary>
    public static void TakePlayerHit(double amount)
    {
        if (amount <= 0 || !LocalPlayer.IsInWorld || LocalPlayer.Stats == null) return;
        try
        {
            LocalPlayer.Stats.Hit((float)amount, isDemonic: true);
        }
        catch (Exception e)
        {
            Warn("player hit", e);
        }
    }

    /// <summary>Spell damage on one tree: its pool goes down, and at zero the tree falls. True when it fell.</summary>
    private static bool HitTree(TreeCutManager tree, double amount, Vector3 point, bool toward, float now)
    {
        var at = tree.transform.position;
        if (!TreePoolFalls(tree.GetInstanceID(), amount, now)) return false;
        var dir = FallDirection(at, point, toward);
        Falls.Enqueue(() =>
        {
            if (tree == null) return;
            tree.InstantCutForceFall(dir);
            World.WorldXpFeature.PaySpellFelledTree(at);
        });
        return true;
    }

    /// <summary>The same for a standing tree that is still a world locator (no cut instance yet). Keyed by position: pooled holders are reused.</summary>
    private static bool HitLocatorTree(WorldObjectLocator tree, double amount, Vector3 point, bool toward, float now)
    {
        var at = tree.Position;
        int id = HashCode.Combine("locator", Mathf.RoundToInt(at.x * 4), Mathf.RoundToInt(at.z * 4));
        if (!TreePoolFalls(id, amount, now)) return false;
        var dir = FallDirection(at, point, toward);
        Falls.Enqueue(() =>
        {
            tree.TriggerTreeFall(dir);
            World.WorldXpFeature.PaySpellFelledTree(at);
        });
        return true;
    }

    /// <summary>Every frame: the next queued trees fall.</summary>
    public static void Step()
    {
        StepHeld();
        RunJobs();
        if (Falls.Count == 0) return;
        if (_fallRest > 0)
        {
            _fallRest--;
            return;
        }
        using var _ = Perf.Perf.Scope(PerfFalls);
        JobClock.Restart();
        for (int i = 0; i < FallsPerFrame && Falls.Count > 0 && (i == 0 || JobClock.Elapsed.TotalMilliseconds < JobBudgetMs); i++)
        {
            try
            {
                Falls.Dequeue()();
            }
            catch (Exception e)
            {
                Warn("tree fall", e);
            }
        }
        // One fall or break can be 15-20 ms of the game's own work: frames between them keep a burst from feeling like lag.
        if (JobClock.Elapsed.TotalMilliseconds > SlowFallMs) _fallRest = FallRestFrames;
    }

    private static int _fallRest;
    private const double SlowFallMs = 5;
    private const int FallRestFrames = 2;

    /// <summary>One spell hit on the pool of tree <paramref name="id"/>: true when this hit fells it.</summary>
    private static bool TreePoolFalls(int id, double amount, float now)
    {
        double left = TreePools.TryGetValue(id, out var pool) && now - pool.Time <= WorldDamageRules.TreeForgetSeconds ? pool.Left : WorldDamageRules.TreeHealth;
        if (left <= 0) return false; // already felled by a spell
        var (after, fell) = WorldDamageRules.TreeHit(left, amount);
        TreePools[id] = (after, fell ? float.MaxValue : now);
        return fell;
    }

    private static Vector3 FallDirection(Vector3 at, Vector3 point, bool toward)
    {
        var dir = toward ? point - at : at - point;
        dir.y = 0;
        return dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward;
    }

    /// <summary>A built structure takes the hit as an explosion, through the game's own impact call.</summary>
    private static bool HitStructure(Construction.StructureDestruction built, Vector3 center, float radius, double amount)
    {
        var data = new ExplosionImpactData(null, ImpactExplosionType.Bomb, (float)WorldDamageRules.Structure(amount), Vector3.zero, 1f, 0f, center, radius, null);
        built.Cast<IImpactReceiver>().OnImpact(null, data.Cast<IImpactData>());
        return true;
    }

    private static void Forget(float now)
    {
        foreach (var id in TreePools.Where(kv => kv.Value.Time != float.MaxValue && now - kv.Value.Time > WorldDamageRules.TreeForgetSeconds).Select(kv => kv.Key).ToList())
            TreePools.Remove(id);
    }

    // ---------------------------------------------------------------- pull (Black Hole)

    /// <summary>A loose body a Black Hole holds: weightless, collisions off (no physics contacts while dozens of them circle
    /// one point), on its own orbit around the hole.</summary>
    private sealed class Held
    {
        public Rigidbody Rb = null!;
        public bool Collisions, Gravity;
        public float Radius, Height, Phase, Seen;
    }

    private static readonly Dictionary<int, Held> Holding = new();

    /// <summary>Bodies let go with their collisions still off for a moment (flung from one point, they would start inside each other).</summary>
    private static readonly List<(Rigidbody Rb, bool Collisions, float At)> Landing = new();
    private static float _looseAt = -1;
    private static Vector3 _looseCenter;

    /// <summary>Orbits: distance from the hole's centre (m), height above or below it, speed along the orbit (m/s).</summary>
    private const float OrbitMin = 2.6f, OrbitMax = 5.2f, OrbitHeight = 1.3f, OrbitSpeed = 5.5f;

    /// <summary>Bodies longer than this (m, across their collider) are big: their orbits, and how far below the hole they stay.</summary>
    private const float BigBody = 3.5f, BigOrbitMin = 7f, BigOrbitMax = 10f, BigOrbitDrop = 3.2f;

    /// <summary>A held body nobody pulled for this long is let go (the hole ended without a fling: a client's hole, a reset).</summary>
    private const float HoldSeconds = 0.5f;

    /// <summary>
    /// Black Hole's pull on the world: untracked actors slide toward <paramref name="center"/>, and loose bodies (break
    /// debris, logs, felled trunks, sticks) inside <paramref name="radius"/> are lifted into orbits around
    /// <paramref name="orbit"/> (the hole itself; <paramref name="center"/> when null). <paramref name="tight"/> scales the
    /// orbits (the collapse draws them in). Call every frame while the hole lives.
    /// </summary>
    public static void Pull(Vector3 center, float radius, float speed, float dt, Vector3? orbit = null, float tight = 1f)
    {
        if (radius <= 0.1f || dt <= 0) return;
        if (Forwards)
        {
            // A message covers a quarter second of pull (a little more, so there is no gap between them).
            _pullSendTimer -= dt;
            if (_pullSendTimer <= 0)
            {
                _pullSendTimer = 0.25f;
                Send(WorldHitKind.Pull, center, radius, speed, orbit ?? center, seconds: 0.3f);
            }
            return;
        }
        if (Allowed) PullHere(center, radius, speed, dt, orbit ?? center, tight);
    }

    private static float _pullSendTimer;

    private static void PullHere(Vector3 center, float radius, float speed, float dt, Vector3 orbit, float tight)
    {
        using var _ = Perf.Perf.Scope(PerfPull);
        foreach (var a in ActorsWithin(center, radius))
        {
            var to = center - a.transform.position;
            float d = to.magnitude;
            if (d > 2f) a.transform.position += to / d * Mathf.Min(speed * dt, d - 2f);
        }
        float now = Time.realtimeSinceStartup;
        if (Holding.Count < MaxLoose && (now - _looseAt > 0.25f || Vector3.Distance(center, _looseCenter) > 1f))
        {
            _looseAt = now;
            _looseCenter = center;
            using var scan = Perf.Perf.Scope(PerfScan);
            try
            {
                var self = LocalPlayer.Transform != null ? LocalPlayer.Transform.root : null;
                LooseFound.Clear();
                int count = Physics.OverlapSphereNonAlloc(center, radius, Found, WorldMask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    var c = Found[i];
                    var rb = c != null ? c.attachedRigidbody : null;
                    if (rb == null || rb.isKinematic || Holding.ContainsKey(rb.GetInstanceID())) continue;
                    LooseFound.Add(((rb.worldCenterOfMass - center).sqrMagnitude, rb, c!.bounds.size.magnitude));
                }
                LooseFound.Sort((a, b) => a.D.CompareTo(b.D));
                foreach (var (_, rb, size) in LooseFound)
                {
                    if (Holding.Count >= MaxLoose) break;
                    int id = rb.GetInstanceID();
                    if (Holding.ContainsKey(id)) continue; // a body with several colliders
                    if (self != null && rb.transform.IsChildOf(self)) continue;
                    if (rb.GetComponentInParent<VailActor>() != null) continue;
                    // Each body keeps its own orbit, spread by its id. Big ones (felled trees) circle wider and below the
                    // hole: close in, a whole tree hides it.
                    float a = Mathf.Abs(id * 0.6180339f) % 1f, b = Mathf.Abs(id * 0.3819660f) % 1f;
                    bool big = size > BigBody;
                    Holding[id] = new Held
                    {
                        Rb = rb, Collisions = rb.detectCollisions, Gravity = rb.useGravity, Phase = a * Mathf.PI * 2f,
                        Radius = big ? Mathf.Lerp(BigOrbitMin, BigOrbitMax, a) : Mathf.Lerp(OrbitMin, OrbitMax, a),
                        Height = big ? Mathf.Lerp(-BigOrbitDrop, -BigOrbitDrop * 0.4f, b) : Mathf.Lerp(-OrbitHeight, OrbitHeight, b),
                    };
                    rb.detectCollisions = false;
                    rb.useGravity = false;
                }
                LooseFound.Clear();
            }
            catch (Exception e)
            {
                Warn("pull", e);
            }
        }
        float reach = Mathf.Max(speed, 6f);
        foreach (var h in Holding.Values)
        {
            var rb = h.Rb;
            if (rb == null) continue;
            h.Seen = now;
            var at = rb.worldCenterOfMass;
            var flat = new Vector3(at.x - orbit.x, 0, at.z - orbit.z);
            float rho = flat.magnitude;
            var outward = rho > 0.05f ? flat / rho : new Vector3(Mathf.Cos(h.Phase), 0, Mathf.Sin(h.Phase));
            var along = Vector3.Cross(Vector3.up, outward);
            float off = rho - h.Radius * tight;
            // In towards its orbit (fast from far away), around the hole once it is near, and up or down to its height.
            float radial = Mathf.Clamp(-off * 2.5f, -reach, 4f);
            float turn = OrbitSpeed * Mathf.Clamp01(1.4f - off / 6f) / Mathf.Max(tight, 0.35f);
            float rise = Mathf.Clamp((orbit.y + h.Height * tight - at.y) * 2.5f, -6f, 9f);
            var want = outward * radial + along * turn + Vector3.up * rise;
            rb.velocity = Vector3.Lerp(rb.velocity, want, Mathf.Clamp01(6f * dt));
            if (rb.IsSleeping()) rb.WakeUp();
        }
    }

    /// <summary>
    /// The hole bursts: everything it holds is thrown outward from <paramref name="center"/> at about
    /// <paramref name="speed"/> m/s, weight back at once, collisions a moment later. Host and single player (a client's
    /// hole just lets its bodies drop).
    /// </summary>
    public static void Fling(Vector3 center, float speed)
    {
        if (!Allowed) return;
        float now = Time.realtimeSinceStartup;
        foreach (var h in Holding.Values)
        {
            var rb = h.Rb;
            if (rb == null) continue;
            try
            {
                var rel = rb.worldCenterOfMass - center;
                rel.y = 0;
                var outward = rel.sqrMagnitude > 0.04f ? rel.normalized : new Vector3(Mathf.Cos(h.Phase), 0, Mathf.Sin(h.Phase));
                float k = 0.7f + 0.6f * ((h.Phase * 7.3f) % 1f);
                rb.useGravity = h.Gravity;
                rb.velocity = (outward + Vector3.up * 0.45f).normalized * speed * k;
                rb.angularVelocity = UnityEngine.Random.insideUnitSphere * 6f;
                Landing.Add((rb, h.Collisions, now + 0.3f));
            }
            catch (Exception e)
            {
                Warn("fling", e);
            }
        }
        Flung = Holding.Count;
        Holding.Clear();
    }

    /// <summary>Bodies the last <see cref="Fling"/> threw (self-tests).</summary>
    public static int Flung { get; private set; }

    /// <summary>Every frame: held bodies nobody pulls any more drop, and flung ones get their collisions back.</summary>
    private static void StepHeld()
    {
        if (Holding.Count == 0 && Landing.Count == 0) return;
        float now = Time.realtimeSinceStartup;
        if (Holding.Count > 0)
        {
            List<int>? gone = null;
            foreach (var kv in Holding)
            {
                if (kv.Value.Rb != null && now - kv.Value.Seen <= HoldSeconds) continue;
                Release(kv.Value);
                (gone ??= new List<int>()).Add(kv.Key);
            }
            if (gone != null) foreach (int id in gone) Holding.Remove(id);
        }
        for (int i = Landing.Count - 1; i >= 0; i--)
        {
            var (rb, collisions, at) = Landing[i];
            if (rb != null && now < at) continue;
            if (rb != null) rb.detectCollisions = collisions;
            Landing.RemoveAt(i);
        }
    }

    private static void Release(Held h)
    {
        if (h.Rb == null) return;
        h.Rb.detectCollisions = h.Collisions;
        h.Rb.useGravity = h.Gravity;
    }

    private static void ReleaseAll()
    {
        foreach (var h in Holding.Values) Release(h);
        Holding.Clear();
        foreach (var (rb, collisions, _) in Landing)
            if (rb != null) rb.detectCollisions = collisions;
        Landing.Clear();
    }

    /// <summary>Loose bodies a Black Hole holds now (self-tests).</summary>
    public static int Pulled => Holding.Count;

    public static void Reset()
    {
        TreePools.Clear();
        ReleaseAll();
        Falls.Clear();
        Jobs.Clear();
        PendingBreaks.Clear();
        _fallRest = 0;
        Inert.Clear();
        RemotePulls.Clear();
        _looseAt = -1;
        Last = default;
    }

    private static void Warn(string where, Exception e)
    {
        if (Warned.Add(where + e.GetType().Name)) RLog.Warning($"[COTS] world damage ({where}): {e.Message}");
    }
}
