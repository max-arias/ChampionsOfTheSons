using ChampionsOfTheSons.Core.Content;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Bridge;
using Sons.Ai.Vail;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Spells;

/// <summary>
/// COS-26 in-game checks: every spell besides Blink is cast and its effect measured (damage dealt, debuff applied, buff in the stat sheet,
/// zone/projectile/portal behaviour). The headless game runs at time scale 0 with spawned enemies dormant, so the tests
/// switch enemies on, place them where the spell will reach and step the spell world and enemy time themselves.
/// </summary>
internal static class Spells2SelfTest
{
    private const float T0 = 60;
    private const int PoolSize = 28;
    private static readonly List<VailActor?> Pool = new();
    private static int _next;
    private static int _castEvents;
    private static PlayerCharacter Pc => PlayerState.Character;

    public static void Register()
    {
        SelfTest.Add(T0, "spells2: spawn the target pool", Spawn);
        SelfTest.Add(T0 + 5, "spells2: cast every spell", RunAll);
        // COS-178: objects are destroyed at the end of a frame, so the scene is counted a moment after the leak case ran.
        SelfTest.Add(T0 + 20, "spells2: nothing left in the scene", () =>
        {
            int after = LeftoverRoots();
            SelfTest.Check("spells2: no cots effect object is left in the scene", after <= _rootsBefore, $"{_rootsBefore} -> {after}: {string.Join(", ", LeftoverNames().Take(8))}");
        });
    }

    // ---------------------------------------------------------------- harness

    private static void Spawn()
    {
        PlayerState.FromSave(new Core.Saving.PlayerSave { Level = 60 });
        SpellWorld.Reset();
        // Plenty of energy so the 500-energy spells can be cast; the cost itself is checked in the Blink test.
        Pc.Stats.SetSource("test.energy", new[] { new StatModifier(StatIds.MaxEnergy, EffectOp.Add, 3000) });
        // A fresh test save (COS-129) has a 100-health character; spell costs and test hits killed it mid-phase. Plenty of health too.
        Pc.Stats.SetSource("test.tank", new[] { new StatModifier(StatIds.MaxHealth, EffectOp.Add, 1e5) });
        var rules = WorldState.Rules;
        WorldState.SetRulesForTest(rules with { PartyLevelOverride = 1, AllowElites = false });
        try
        {
            var t = LocalPlayer.Transform;
            for (int i = 0; i < PoolSize; i++)
                Pool.Add(ActorTools.Spawn(VailActorTypeId.Carl, t.position + t.right * (80 + i * 3) + t.forward * 5));
        }
        finally
        {
            WorldState.SetRulesForTest(rules);
        }
        SelfTest.Check("spells2: target pool spawned", Pool.All(a => a != null), $"{Pool.Count(a => a != null)}/{PoolSize}");
    }

    private static EnemyRuntime? Rt(VailActor? a) => a == null ? null : EnemyRegistry.Get(a);

    /// <summary>The next unused enemy, parked far away and switched off until a test places it.</summary>
    private static VailActor Foe()
    {
        var a = Pool[_next++ % Pool.Count]!;
        var rt = Rt(a);
        if (rt != null) rt.TestActive = false;
        return a;
    }

    /// <summary>Puts the enemy's body centre at a point and switches it on.</summary>
    private static VailActor Put(VailActor a, Vector3 center)
    {
        a.transform.position = center - Vector3.up;
        var rt = Rt(a);
        if (rt != null) rt.TestActive = true;
        return a;
    }

    private static Vector3 OnRay(float distance) => SpellWorld.Eye.position + SpellWorld.Eye.forward * distance;

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z).normalized;

    /// <summary>Scene roots our effects create, not riding on the player (COS-178).</summary>
    private static IEnumerable<string> LeftoverNames() =>
        UnityEngine.Object.FindObjectsOfType<Transform>()
            .Where(t => t.parent == null && (t.name.StartsWith("cots-fx-", StringComparison.Ordinal) || t.name.StartsWith("cots-flame-ring", StringComparison.Ordinal)))
            .Select(t => t.name);

    private static int LeftoverRoots() => LeftoverNames().Count();

    private static void Advance(double seconds, float step = 0.1f)
    {
        for (double t = 0; t < seconds - 1e-4; t += step)
        {
            SpellWorld.Step(step);
            EnemyAbilityFeature.Step(step);
            Pc.Spells.Tick(step, Pc.Stats);
        }
    }

    private static SpellCastOutcome CastSpell(string id)
    {
        Pc.Spells.Equip(0, id);
        Pc.Spells.Tick(1e6, Pc.Stats);
        var st = LocalPlayer.Vitals.Stamina;
        st.SetCurrentValue(st.GetMax());
        LocalPlayer.Vitals.Health.SetCurrentValue(LocalPlayer.Vitals.Health.GetMax());
        return SpellCaster.Cast(0);
    }

    private static bool Ok(string id)
    {
        var outcome = CastSpell(id);
        SelfTest.Check($"spells2: {id} casts", outcome == SpellCastOutcome.Cast, outcome.ToString());
        return outcome == SpellCastOutcome.Cast;
    }

    private static float Hp(VailActor a) => a.GetHealth();

    private static float Dist(VailActor a, Vector3 to) => Vector3.Distance(a.transform.position + Vector3.up, to);

    private static void Case(string name, Action body)
    {
        try
        {
            body();
        }
        catch (Exception e)
        {
            SelfTest.Check($"spells2: {name}", false, e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
        }
        // Leave nothing running into the next case.
        var st = LocalPlayer.Vitals?.Stamina;
        if (st != null) st.SetCurrentValue(st.GetMax());
        for (int s = 0; s < SpellBook.Slots; s++)
            if (Pc.Spells.IsActive(s)) { Pc.Spells.Stop(s); SpellEffects.Stopped(s); }
        SpellWorld.Reset();
        // Park every target so the next case only sees the enemy it places.
        foreach (var a in Pool)
        {
            var rt = Rt(a);
            if (rt != null) rt.TestActive = false;
        }
    }

    private static double Stat(string id) => Pc.Stats.Get(id);

    // ---------------------------------------------------------------- the spells

    private static int _rootsBefore;

    private static void RunAll()
    {
        // COS-183: spell damage grows with the caster's level; the cases' small test numbers hold at the level-1 scale (an earlier phase
        // can leave the character at a high level, where every spell kills the test enemy before its slow or burn can be read).
        // Only the scale is neutralised: changing the level would refund perks and spells that later checks rely on.
        Pc.Stats.SetSource("spell_level", new[] { new StatModifier(StatIds.SpellBaseScale, EffectOp.Mult, 1) });
        var hp = LocalPlayer.Vitals.Health;
        hp.SetCurrentValue(hp.GetMax());
        SpellCaster.Casted += _ => _castEvents++;
        SelfTest.Check("spells2: every spell in the content has an effect", ModContent.Db.Spells.Keys.All(SpellCaster.IsImplemented),
            string.Join(", ", ModContent.Db.Spells.Keys.Where(k => !SpellCaster.IsImplemented(k))));

        // ---- player buffs
        Case("golden skin", () =>
        {
            double armor = Stat(StatIds.Armor);
            if (!Ok("spell.golden_skin")) return;
            SelfTest.Check("spells2: Golden Skin adds armor", Stat(StatIds.Armor) >= armor + SpellTuning.GoldenSkinArmor - 0.5, $"armor {armor:0}->{Stat(StatIds.Armor):0}");
        });

        // ---- zones
        Case("healing dome", () =>
        {
            var health = LocalPlayer.Vitals.Health;
            CastSpell("spell.healing_dome");
            health.SetCurrentValue(health.GetMax() * 0.5f);
            float before = health._currentValue;
            SelfTest.Check("spells2: Healing Dome zone exists", SpellWorld.ZoneCount == 1);
            Advance(2);
            SelfTest.Check("spells2: Healing Dome heals the player inside", health._currentValue > before + 3, $"{before:0.#} -> {health._currentValue:0.#}");
            // Perks that act while the player is inside (the dome lasts 10 s: checked at 2-3 s): damage up, damage taken down, stun and debuff immunity.
            SelfTest.Check("spells2: Healing Dome perks give nothing without the perks", !SpellWorld.Buffs.Has("healing_dome") && !PlayerDebuffs.Buffs.Has(PlayerDebuffs.DebuffImmune));
            Pc.Stats.SetSource("test.dome", new[]
            {
                new StatModifier("spell_healing_dome_damage_increase", EffectOp.Add, 0.2),
                new StatModifier("spell_healing_dome_damage_resistance", EffectOp.Add, 0.7),
                new StatModifier("spell_healing_dome_gives_immunity", EffectOp.Enable, 1),
            });
            Advance(1);
            SelfTest.Check("spells2: Healing Dome gives damage up and less damage taken while inside",
                SpellWorld.Buffs.Has("healing_dome") && Stat(StatIds.AllDamageTaken) < 0.5, $"taken x{Stat(StatIds.AllDamageTaken):0.##}");
            SelfTest.Check("spells2: Healing Dome gives stun and debuff immunity while inside",
                PlayerDebuffs.Buffs.Has(PlayerDebuffs.StunImmune) && PlayerDebuffs.Buffs.Has(PlayerDebuffs.DebuffImmune));
            Advance(10);
            Pc.Stats.RemoveSource("test.dome");
            SelfTest.Check("spells2: Healing Dome ends", SpellWorld.ZoneCount == 0);
        });
        Case("black hole", () =>
        {
            var center = SpellWorld.AimGround(40) + Vector3.up * 1.5f;
            var foe = Put(Foe(), center + Flat(SpellWorld.Eye.right) * 9);
            float d0 = Dist(foe, center), before = Hp(foe);
            // A loose body at the pull point: held weightless with its collisions off, then thrown when the hole bursts.
            var crate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            crate.name = "cots-test-crate";
            crate.transform.position = center;
            crate.transform.localScale = Vector3.one * 0.4f;
            var body = crate.AddComponent<Rigidbody>();
            if (!Ok("spell.black_hole")) return;
            Advance(0.5f); // the catch radius is still small: an enemy 9 m out is not caught or pulled yet
            SelfTest.Check("spells2: Black Hole catches nothing outside its growing radius", Hp(foe) == before && Dist(foe, center) > d0 - 0.5f, $"{d0:0.##} m -> {Dist(foe, center):0.##} m");
            Advance(2.5f);
            TestKit.Screenshot("spells2-black-hole");
            float d1 = Dist(foe, center);
            SelfTest.Check("spells2: Black Hole damages", Hp(foe) < before, $"{before:0.#} -> {Hp(foe):0.#}");
            SelfTest.Check("spells2: Black Hole pulls enemies in", d1 < d0 - 2, $"{d0:0.##} m -> {d1:0.##} m");
            bool held = WorldDamage.Pulled >= 1 && !body.detectCollisions && !body.useGravity;
            SelfTest.Check("spells2: Black Hole holds a loose body weightless, collisions off", held, $"{WorldDamage.Pulled} held, collisions {body.detectCollisions}, gravity {body.useGravity}");
            Advance(7.5f); // to its end
            SelfTest.Check("spells2: Black Hole throws what it held when it bursts", WorldDamage.Flung >= 1 && WorldDamage.Pulled == 0 && body.useGravity && body.velocity.magnitude > 8,
                $"{WorldDamage.Flung} flung, {WorldDamage.Pulled} still held, gravity {body.useGravity}, {body.velocity.magnitude:0.#} m/s");
            UnityEngine.Object.Destroy(crate);
        });
        Case("ball lightning", () =>
        {
            var foe = Put(Foe(), LocalPlayer.Transform.position + Flat(SpellWorld.Eye.forward) * 8 + Vector3.up * 1.5f);
            float before = Hp(foe);
            if (!Ok("spell.ball_lightning")) return;
            Advance(3.2f);
            SelfTest.Check("spells2: Ball Lightning zaps what it passes", Hp(foe) < before, $"{before:0.#} -> {Hp(foe):0.#}");
        });
        Case("portal", () =>
        {
            var origin = LocalPlayer.Transform.position;
            // COS-84: one cast places one gate; the second cast links them and starts the timer.
            if (!Ok("spell.portal")) return;
            SelfTest.Check("spells2: the first Portal cast places one waiting gate", SpellPortals.Count == 0 && SpellPortals.HasPending);
            SpellCaster.TeleportPlayer(origin + Flat(SpellWorld.Eye.forward) * 14);
            if (!Ok("spell.portal")) return;
            SelfTest.Check("spells2: the second Portal cast links the pair", SpellPortals.Count == 1 && !SpellPortals.HasPending);
            var (entrance, exit) = SpellPortals.LastOpened;
            SpellCaster.TeleportPlayer(entrance);
            Advance(0.8f);
            float toExit = Vector3.Distance(LocalPlayer.Transform.position, exit);
            SelfTest.Check("spells2: Portal carries the player to the other gate", toExit < 3, $"{toExit:0.##} m from the exit, gates {Vector3.Distance(entrance, exit):0.#} m apart");
            SpellCaster.TeleportPlayer(origin);
        });

        // ---- the world (COS-213)
        Case("world damage", () =>
        {
            var eye = SpellWorld.Eye;
            var deer = TestKit.Spawn(VailActorTypeId.Deer, 5);
            if (deer != null)
            {
                float before = deer.GetHealth();
                WorldDamage.Strike(deer, 5, LocalPlayer.Transform.position);
                SelfTest.Check("spells2: a spell hit damages an animal", deer.GetHealth() < before || deer.IsDead(), $"{before:0.#} -> {deer.GetHealth():0.#}");
                bool listed = WorldDamage.ActorsWithin(deer.transform.position, 2).Any(a => a.Pointer == deer.Pointer);
                SelfTest.Log($"spells2: world damage: the deer is {(listed ? "" : "not ")}in the area list (headless keeps spawned actors dormant)");
                WorldDamage.Strike(deer, 1e6, LocalPlayer.Transform.position);
                SelfTest.Check("spells2: a lethal spell hit kills an animal", deer.IsDead() || deer.GetHealth() <= 0, $"hp {deer.GetHealth():0.#}");
            }
            // Standing trees are pooled locator proxies, not TreeCutManagers: a spell must fell them through the locator.
            var standing = Physics.OverlapSphere(LocalPlayer.Transform.position, 25, ~0, QueryTriggerInteraction.Collide)
                .Where(c => c != null && c.CompareTag("Tree"))
                .Select(c => c.GetComponentInParent<Sons.TerrainDetail.WorldObjectLocatorHolder>()?.GetLocator())
                .FirstOrDefault(l => l != null && l.IsTree);
            string stateBefore = standing?.GetState().ToString() ?? "";
            WorldDamage.Area(LocalPlayer.Transform.position, 25, new OutgoingHit(1e5, DamageKind.Physical, false, 0));
            for (int i = 0; i < 400 && WorldDamage.Busy; i++) Advance(0.1f); // worked through a few per frame
            var last = WorldDamage.Last;
            SelfTest.Log($"spells2: world damage within 25 m: {last.Actors} actors, {last.Breakables} breakables, {last.Trees} trees ({last.Felled} felled), {last.Structures} structures");
            if (standing == null) SelfTest.Log("spells2: no standing tree within 25 m: tree felling not checked here");
            else SelfTest.Check("spells2: a spell fells a standing tree", last.Felled > 0 && standing.GetState().ToString() != stateBefore,
                $"{last.Felled}/{last.Trees} felled, state {stateBefore} -> {standing.GetState()}");

            // A bolt aimed at the ground ends there instead of flying through it.
            var down = (eye.forward + Vector3.down * 3).normalized;
            bool impacted = false;
            var bolt = SpellWorld.AddBolt(new SpellBolt { Id = "test", Pos = eye.position, Dir = down, Speed = 40, Range = 60, OnImpact = (_, _) => impacted = true });
            Advance(1f);
            SelfTest.Check("spells2: a bolt stops at the ground", impacted && bolt.Travelled < 20, $"impact {impacted}, travelled {bolt.Travelled:0.#} m");
        });

        // ---- bursts and melee
        Case("wide reach", () =>
        {
            var foe = Put(Foe(), SpellWorld.Eye.position + SpellWorld.Eye.forward * 3);
            float before = Hp(foe);
            if (!Ok("spell.wide_reach")) return;
            SelfTest.Check("spells2: Wide Reach is a pickup and deals no damage (COS-85)", Math.Abs(Hp(foe) - before) < 0.01, $"{before:0.#} -> {Hp(foe):0.#}");
        });
        Case("snap freeze", () =>
        {
            var foe = Put(Foe(), LocalPlayer.Transform.position + Flat(SpellWorld.Eye.forward) * 8 + Vector3.up);
            float before = Hp(foe);
            if (!Ok("spell.snap_freeze")) return;
            Advance(0.2f);
            var rt = Rt(foe)!;
            SelfTest.Check("spells2: Snap Freeze damages and freezes", Hp(foe) < before && rt.Combat.SpeedMultiplier < 0.3, $"hp {before:0.#}->{Hp(foe):0.#}, speed ×{rt.Combat.SpeedMultiplier:0.##}");
        });

        // ---- projectiles
        // COS-213: bolts stop at the world now, so the shots need a clear line (the save's start faces a rock 4 m away).
        // The headless camera looks down at the ground a few metres ahead: level it along the player's heading.
        TestKit.FaceOpenGround(new[] { (10f, 0f), (25f, 0f), (45f, 0f) });
        var cam = SpellWorld.Eye;
        var camPitch = cam.rotation;
        cam.rotation = Quaternion.LookRotation(Flat(LocalPlayer.Transform.forward));
        SelfTest.Log($"spells2: camera levelled for the bolts, forward {cam.forward}");
        Case("firebolt", () =>
        {
            var foe = Put(Foe(), OnRay(10));
            float before = Hp(foe);
            if (!Ok("spell.firebolt")) return;
            SelfTest.Check("spells2: Firebolt is in flight", SpellWorld.BoltCount == 1);
            Advance(0.6f);
            SelfTest.Check("spells2: Firebolt hits and sets the target burning", Hp(foe) < before && Rt(foe)!.Combat.DotCount > 0, $"{before:0.#} -> {Hp(foe):0.#}, dots {Rt(foe)!.Combat.DotCount}");
        });
        Case("seeking arrow", () =>
        {
            // COS-171: its own homing bolt, off to the side of the view (it turns to find the target).
            var eye = SpellWorld.Eye;
            var dir = Quaternion.AngleAxis(30, Vector3.up) * eye.forward;
            var foe = Put(Foe(), eye.position + dir * 8);
            float before = Hp(foe);
            if (!Ok("spell.seeking_arrow")) return;
            SelfTest.Check("spells2: Seeking Arrow fires its own bolt", SpellWorld.BoltCount == 1);
            Advance(1.5f);
            SelfTest.Check("spells2: the seeking bolt finds the target, hurts and slows it", Hp(foe) < before && Rt(foe)!.Combat.HasSlow, $"{before:0.#} -> {Hp(foe):0.#}");
        });

        cam.rotation = camPitch;

        // ---- toggles
        Case("black flame", () =>
        {
            // COS-171: an aura; no weapon hit needed.
            var foe = Put(Foe(), LocalPlayer.Transform.position + Flat(SpellWorld.Eye.forward) * 4 + Vector3.up);
            var far = Put(Foe(), LocalPlayer.Transform.position + Flat(SpellWorld.Eye.forward) * 14 + Vector3.up);
            float before = Hp(foe), farBefore = Hp(far);
            if (!Ok("spell.black_flame")) return;
            Advance(2.2f);
            SelfTest.Check("spells2: Black Flame burns an enemy in its radius", Hp(foe) < before, $"{before:0.#} -> {Hp(foe):0.#}");
            TestKit.Screenshot("spells2-black-flame-ring");
            SelfTest.Check("spells2: Black Flame stands a ring of flames on the ground (COS-179)", !Visuals.FxKit.Available || SpellEffects.FlameRingFlames == Visuals.FlameRing.Count,
                $"{SpellEffects.FlameRingFlames} flames");
            SelfTest.Check("spells2: Black Flame leaves an enemy outside its radius alone", Math.Abs(Hp(far) - farBefore) < 0.01, $"{farBefore:0.#} -> {Hp(far):0.#}");
            SelfTest.Check("spells2: switching it off starts the cooldown", SpellCaster.Cast(0) == SpellCastOutcome.Stopped && !Pc.Spells.IsReady(0));
        });
        // COS-178: every spell, cast back to back with nothing reset between, leaves nothing behind once its time is up.
        Case("nothing lingers", () =>
        {
            int before = SpellFx.LiveCount, roots = LeftoverRoots();
            foreach (var id in ModContent.Db.Spells.Keys.Where(SpellCaster.IsImplemented).OrderBy(i => i, StringComparer.Ordinal))
            {
                if (id is "spell.flicker_strike") continue; // a run with targets
                CastSpell(id);
                for (int s = 0; s < SpellBook.Slots; s++)
                    if (Pc.Spells.IsActive(s)) { Pc.Spells.Stop(s); SpellEffects.Stopped(s); } // toggles off again
            }
            Advance(200, 0.25f);
            SelfTest.Check("spells2: no spell effect is still alive after its time", SpellFx.LiveCount <= before && SpellWorld.ZoneCount == 0 && SpellWorld.BoltCount == 0
                && SpellPortals.Count == 0 && !SpellPortals.HasPending, $"fx {before} -> {SpellFx.LiveCount} [{SpellFx.LiveNames}], zones {SpellWorld.ZoneCount}, bolts {SpellWorld.BoltCount}, portals {SpellPortals.Count}, pending {SpellPortals.HasPending}");
            _rootsBefore = roots;
        });
        Case("multishot", () =>
        {
            if (!Ok("spell.multishot")) return;
            // The volley itself needs the game's weapon (RangedWeapon.Shoot); the falloff of its arrows is a real-hit rule.
            SpellHits.QueueVolleyForTest(2);
            var foe = Put(Foe(), OnRay(8));
            PerkHooks.ShotTracker.RecordKind(RangedKind.Bow);
            SelfTest.Check("spells2: Multishot queues the volley's arrows", SpellHits.VolleyPending == 3);
            TestKit.Hit(foe, 5f, ImpactType.Projectile);
            TestKit.Hit(foe, 5f, ImpactType.Projectile);
            SelfTest.Check("spells2: each arrow that lands takes its place in the volley", SpellHits.VolleyPending == 1, $"{SpellHits.VolleyPending} left");
        });

        SelfTest.Check("spells2: casts raised the cast event", _castEvents >= 15, _castEvents.ToString());
        Pc.Stats.SetSource("spell_level", new[] { new StatModifier(StatIds.SpellBaseScale, EffectOp.Mult, SpellTuning.SpellLevelScale(Pc.Progress.Level)) });
        SpellWorld.Reset();
    }
}
