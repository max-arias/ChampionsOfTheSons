using ChampionsOfTheSons.Core.Content;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Bridge;
using ChampionsOfTheSons.Mod.Visuals;
using Il2CppInterop.Runtime;
using Sons.Ai.Vail;
using TheForest.Utils;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace ChampionsOfTheSons.Mod.Spells;

/// <summary>Starfall (COS-220) owns only its self-test; the spell itself is in the spell table.</summary>
public sealed class StarfallFeature : IModFeature
{
    public void RegisterSelfTests() => StarfallSelfTest.Register();
}

/// <summary>
/// COS-220 in game. The rules part steps the spell world itself (the headless game stands still): nothing is hurt before the
/// meteor lands, the middle is hit harder than the edge, outside is untouched, enemies burn and are thrown outward, the
/// ground keeps burning, the sky darkens and clears, the mastery stats change the spell, nothing is left behind. With a
/// window it then casts two in real time (a plain one, then one with every mastery perk) for screenshots and recordings.
/// </summary>
internal static class StarfallSelfTest
{
    private static PlayerCharacter Pc => PlayerState.Character;
    private static readonly List<VailActor> Foes = new();
    private static Vector3 _showAt;
    private static int _treesInBlast;

    /// <summary>Where the measured casts land: 40 m ahead of the caster, who stands well outside the blast.</summary>
    private static readonly (float Forward, float Side)[] RuleSpots = { (40, 0), (40, 11), (40, 18) };

    public static void Register()
    {
        SelfTest.Add(0.5f, "starfall: unpause", TestKit.Unpause);
        SelfTest.Add(1.5f, "starfall: setup", Setup);
        SelfTest.Add(2.5f, "starfall: the cast, the fall and the impact", () => Guard("impact", Rules));
        SelfTest.Add(3.5f, "starfall: mastery", () => Guard("mastery", Mastery));
        SelfTest.Add(4.5f, "starfall: what the game offers", () => Guard("probes", Probes));
        if (!Application.isBatchMode)
        {
            // In real time, for screenshots and screen recordings: one plain cast, then one with all three mastery perks.
            const float t = 7f;
            SelfTest.Add(t, "starfall: show setup", () => Show(ShowSetup));
            SelfTest.Add(t + 1f, "starfall: show cast", () => Show(() => ShowCast(0, false)));
            SelfTest.Add(t + 1.5f, "starfall: shot mark and sky", () => TestKit.Screenshot("starfall-1-mark-sky"));
            SelfTest.Add(t + 2.6f, "starfall: shot mid fall", () => TestKit.Screenshot("starfall-2-fall"));
            SelfTest.Add(t + 3.7f, "starfall: shot just before", () => TestKit.Screenshot("starfall-3-before"));
            SelfTest.Add(t + 4.08f, "starfall: shot impact", () => TestKit.Screenshot("starfall-4-impact"));
            SelfTest.Add(t + 4.5f, "starfall: shot fireball", () => TestKit.Screenshot("starfall-5-fireball"));
            SelfTest.Add(t + 7f, "starfall: shot burning ground", () => Show(ShowBurn));
            SelfTest.Add(t + 15f, "starfall: show cast with mastery", () => Show(() => ShowCast(9, true)));
            SelfTest.Add(t + 18.5f, "starfall: shot trailing stars", () => TestKit.Screenshot("starfall-7-trailing-stars"));
            SelfTest.Add(t + 26f, "starfall: shot afterwards", () => TestKit.Screenshot("starfall-8-after"));
        }
        SelfTest.Add(Application.isBatchMode ? 6f : 36f, "starfall: cleanup", Cleanup);
    }

    // ---------------------------------------------------------------- harness

    /// <summary>A measured step: a failure is reported, and nothing it started runs into the next step.</summary>
    private static void Guard(string name, Action body)
    {
        try
        {
            body();
        }
        catch (Exception e)
        {
            SelfTest.Check($"starfall: {name}", false, e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
        }
        SpellWorld.Reset();
        SkyFx.Clear();
        foreach (var a in Foes)
            if (a != null && EnemyRegistry.Get(a) is { } rt) rt.TestActive = false;
    }

    /// <summary>A step of the show: what it starts keeps running (no reset); a failure is reported.</summary>
    private static void Show(Action body)
    {
        try
        {
            body();
        }
        catch (Exception e)
        {
            SelfTest.Check("starfall: show", false, e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
        }
    }

    private static Vector3 Ahead(float forward, float side = 0)
    {
        var t = LocalPlayer.Transform;
        var p = t.position + t.forward * forward + t.right * side;
        return TestKit.GroundAt(p) ?? p;
    }

    private static void Setup()
    {
        Pc.SetLevel(Math.Max(Pc.Progress.Level, 60));
        Pc.Stats.SetSource("test.energy", new[] { new StatModifier(StatIds.MaxEnergy, EffectOp.Add, 3000) });
        // Small numbers, so the test enemies live through the hit and what happens to them after it can be read.
        Pc.Stats.SetSource("spell_level", new[] { new StatModifier(StatIds.SpellBaseScale, EffectOp.Mult, 1) });
        Weak(true);
        SpellWorld.Reset();
        TestKit.LookLevel();
        // Open ground if there is some (the measured casts place their own enemies and do not need a clear view).
        SelfTest.Log($"starfall: open ground for the measured casts: {TestKit.FaceOpenGround(RuleSpots)}");
        var plain = WorldState.Rules with { AllowElites = false, PartyLevelOverride = 1 };
        for (int i = 0; i < 4; i++)
            if (TestKit.Spawn(VailActorTypeId.Carl, 90 + i * 3, 40, plain) is { } a) Foes.Add(a);
        SelfTest.Check("starfall: test enemies spawned", Foes.Count == 4, Foes.Count.ToString());
        SelfTest.Check("starfall: the spell has an effect and an aim aid", SpellCaster.IsImplemented("spell.starfall") && SpellControl.AimOf("spell.starfall") != null);
    }

    /// <summary>Test damage: 10 at the centre instead of the spell's own.</summary>
    private static void Weak(bool on)
    {
        if (on) Pc.Stats.SetSource("test.starfall.weak", new[] { new StatModifier(StarfallRules.Damage, EffectOp.Add, 10 - Pc.Stats.Get(StarfallRules.Damage)) });
        else Pc.Stats.RemoveSource("test.starfall.weak");
    }

    private static VailActor Put(int i, Vector3 feet)
    {
        var a = Foes[i];
        a.transform.position = feet;
        if (EnemyRegistry.Get(a) is { } rt) rt.TestActive = true;
        return a;
    }

    private static void Advance(double seconds, float step = 0.1f)
    {
        for (double t = 0; t < seconds - 1e-4; t += step)
        {
            SpellWorld.Step(step);
            EnemyAbilityFeature.Step(step);
            Pc.Spells.Tick(step, Pc.Stats);
        }
    }

    private static float Hp(VailActor a) => a.GetHealth();

    private static float Flat(VailActor a, Vector3 from)
    {
        var d = a.transform.position - from;
        d.y = 0;
        return d.magnitude;
    }

    // ---------------------------------------------------------------- rules

    private static void Rules()
    {
        if (Foes.Count < 4) return;
        // Through the spell bar: it casts, starts its cooldown and the fall (where the aim lands is the aim aid's business).
        Pc.Spells.Equip(0, "spell.starfall");
        Pc.Spells.Tick(1e6, Pc.Stats);
        var st = LocalPlayer.Vitals.Stamina;
        st.SetCurrentValue(st.GetMax());
        var outcome = SpellCaster.Cast(0);
        SelfTest.Check("starfall: casts from the spell bar and starts its cooldown", outcome == SpellCastOutcome.Cast && !Pc.Spells.IsReady(0) && SpellWorld.ZoneCount == 1,
            $"{outcome}, ready {Pc.Spells.IsReady(0)}, {SpellWorld.ZoneCount} zones");
        SpellWorld.Reset();
        SkyFx.Clear();

        // Measured at a known spot, the caster well outside the blast.
        var at = Ahead(40);
        float radius = SpellWorld.S(StarfallRules.Radius), fall = (float)StarfallRules.Fall(Pc.Stats);
        var side = LocalPlayer.Transform.right;
        var middle = Put(0, at);
        var edge = Put(1, at + side * radius * 0.85f);
        var outside = Put(2, at + side * (radius + 5));
        float hpMiddle = Hp(middle), hpEdge = Hp(edge), hpOutside = Hp(outside);
        float edgeBefore = Flat(edge, at);
        float casterHp = LocalPlayer.Vitals.Health._currentValue;
        Starfall.ResetCounters();
        Starfall.Launch(at);

        SelfTest.Check("starfall: the mark and the meteor are drawn, the fall is running", SpellFx.LiveCount >= 2 && SpellWorld.ZoneCount == 1,
            $"{SpellFx.LiveCount} effects ({SpellFx.LiveNames}), {SpellWorld.ZoneCount} zones");
        SkyFx.Update(1f);
        SelfTest.Check("starfall: the sky darkens on the cast", SkyFx.Held && SkyFx.Weight > 0.4f, $"held {SkyFx.Held}, weight {SkyFx.Weight:0.00}, fog {SkyFx.HasFog}");

        Advance(fall - 0.5);
        SelfTest.Check("starfall: nothing is hurt before it lands", Hp(middle) >= hpMiddle && Hp(edge) >= hpEdge && Starfall.Impacts == 0,
            $"middle {hpMiddle:0.#} -> {Hp(middle):0.#}, impacts {Starfall.Impacts}");

        Advance(0.8);
        float lostMiddle = hpMiddle - Hp(middle), lostEdge = hpEdge - Hp(edge);
        SelfTest.Check("starfall: it lands once", Starfall.Impacts == 1, $"{Starfall.Impacts} impacts, {Starfall.Last.Enemies} enemies, centre hit {Starfall.Last.Centre:0.#}");
        SelfTest.Check("starfall: the middle is hit harder than the edge", lostMiddle > lostEdge && lostEdge > 0, $"middle -{lostMiddle:0.##}, edge -{lostEdge:0.##}");
        SelfTest.Check("starfall: outside the radius nothing is hit", Hp(outside) >= hpOutside, $"{hpOutside:0.#} -> {Hp(outside):0.#}");
        SelfTest.Check("starfall: struck enemies burn", EnemyRegistry.Get(edge) is { } rt && rt.Combat.DotCount > 0);
        SelfTest.Check("starfall: struck enemies are thrown outward", Flat(edge, at) > edgeBefore + 0.5f, $"{edgeBefore:0.#} m -> {Flat(edge, at):0.#} m");
        SelfTest.Check("starfall: the impact asks for a camera shake", StarfallFx.Shakes > 0, StarfallFx.Shakes.ToString());
        SelfTest.Check("starfall: a caster outside the blast is not hurt", LocalPlayer.Vitals.Health._currentValue >= casterHp - 0.5f,
            $"{Vector3.Distance(LocalPlayer.Transform.position, at):0.#} m away, health {casterHp:0.#} -> {LocalPlayer.Vitals.Health._currentValue:0.#}");
        SelfTest.Log($"starfall: world damage at the impact: {WorldDamage.Last}");
        SelfTest.Check("starfall: the ground is burning", SpellWorld.ZoneCount == 1 && SpellFx.LiveCount >= 1, $"{SpellWorld.ZoneCount} zones, effects: {SpellFx.LiveNames}");

        SkyFx.Update(5f);
        SelfTest.Check("starfall: the sky clears after the impact", !SkyFx.Held && SkyFx.Weight < 0.01f, $"held {SkyFx.Held}, weight {SkyFx.Weight:0.00}, peak {SkyFx.LastPeak:0.00}");

        // The fourth enemy walks into the burning ground after the impact: only the ground can hurt it.
        var late = Put(3, at + side * 2);
        float hpLate = Hp(late);
        Advance(2.5);
        SelfTest.Check("starfall: the burning ground hurts what stands in it", Hp(late) < hpLate, $"{hpLate:0.##} -> {Hp(late):0.##}");

        Advance(SpellWorld.S(StarfallRules.BurnSeconds) + 2);
        SelfTest.Check("starfall: nothing is left when the fire is out", SpellWorld.ZoneCount == 0 && SpellFx.LiveCount == 0,
            $"{SpellWorld.ZoneCount} zones, effects: {SpellFx.LiveNames}");
    }

    private static void Mastery()
    {
        if (Foes.Count < 4) return;
        var at = Ahead(40);

        // Swift Descent: a shorter fall.
        Pc.Stats.SetSource("test.starfall.perk", new[] { new StatModifier(StarfallRules.FallSeconds, EffectOp.Add, -1) });
        var foe = Put(0, at);
        float before = Hp(foe);
        Starfall.ResetCounters();
        Starfall.Launch(at);
        Advance(StarfallRules.Fall(Pc.Stats) + 0.3);
        SelfTest.Check("starfall: a shorter fall lands sooner", Starfall.Impacts == 1 && Hp(foe) < before && StarfallRules.Fall(Pc.Stats) < 2.5,
            $"fall {StarfallRules.Fall(Pc.Stats):0.#} s, impacts {Starfall.Impacts}");
        SpellWorld.Reset();

        // Trailing Stars: small meteors after the big one.
        Pc.Stats.SetSource("test.starfall.perk", new[] { new StatModifier(StarfallRules.Shower, EffectOp.Add, 4) });
        Starfall.ResetCounters();
        Starfall.Launch(at);
        Advance(StarfallRules.Fall(Pc.Stats) + 4 * StarfallRules.ShowerInterval + StarfallRules.ShowerFallSeconds + 0.6);
        SelfTest.Check("starfall: four small meteors follow the big one", Starfall.Impacts == 5, $"{Starfall.Impacts} impacts");
        Pc.Stats.RemoveSource("test.starfall.perk");
    }

    // ---------------------------------------------------------------- probes (logged, not judged)

    private static void Probes()
    {
        try
        {
            var env = VolumeManager.instance.stack.GetComponent(Il2CppType.Of<VisualEnvironment>())?.Cast<VisualEnvironment>();
            SelfTest.Log($"starfall probe: sky type {(env != null ? env.skyType.value.ToString() : "?")} (1 HDRI, 2 procedural, 3 gradient, 4 physically based)");
        }
        catch (Exception e)
        {
            SelfTest.Log($"starfall probe: sky type unknown: {e.Message}");
        }
    }

    // ---------------------------------------------------------------- show (windowed, real time)

    private const float ShowDistance = 26f;

    private static Vector3 ViewForward()
    {
        var cam = Camera.main != null ? Camera.main.transform : LocalPlayer.Transform;
        return Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
    }

    private static bool Sees(Vector3 eye, Vector3 point)
    {
        var dir = point - eye;
        float dist = dir.magnitude;
        foreach (var hit in Physics.RaycastAll(eye, dir / dist, dist))
        {
            if (hit.transform == null || hit.collider.isTrigger) continue;
            if (LocalPlayer.Transform != null && hit.transform.IsChildOf(LocalPlayer.Transform)) continue;
            if (hit.transform.GetComponentInParent<VailActor>() != null) continue;
            return false;
        }
        return true;
    }

    /// <summary>Water over or under a spot: any collider on a column through it whose name or layer says so.</summary>
    private static bool Wet(Vector3 p)
    {
        foreach (var hit in Physics.RaycastAll(p + Vector3.up * 8f, Vector3.down, 20f, ~0, QueryTriggerInteraction.Collide))
        {
            if (hit.collider == null) continue;
            string what = (hit.collider.name + " " + LayerMask.LayerToName(hit.collider.gameObject.layer)).ToLowerInvariant();
            if (what.Contains("water") || what.Contains("river") || what.Contains("stream") || what.Contains("lake") || what.Contains("ocean")) return true;
        }
        return false;
    }

    /// <summary>
    /// A place to watch from: the camera keeps its own heading whatever the body does, so the player is moved (up to 90 m)
    /// to where the spot <see cref="ShowDistance"/> m along the view, the air above it and both sides of the blast are in plain sight.
    /// </summary>
    private static bool FindVantage(out Vector3 target)
    {
        var fwd = ViewForward();
        var right = Vector3.Cross(Vector3.up, fwd);
        var start = LocalPlayer.Transform.position;
        float eyeHeight = Camera.main != null ? Camera.main.transform.position.y - start.y : 1.6f;
        // Where the meteor is half a second before it lands: first choice is a place that also sees that piece of sky.
        var incoming = Quaternion.AngleAxis((float)StarfallRules.FallSideDegrees, Vector3.up) * fwd;
        float fallAngle = (float)StarfallRules.FallAngleDegrees * Mathf.Deg2Rad;
        var approach = (incoming * Mathf.Cos(fallAngle) + Vector3.up * Mathf.Sin(fallAngle)) * 50f;
        for (int pass = 0; pass < 2; pass++)
        for (int ring = 0; ring <= 6; ring++)
            for (int k = 0; k < (ring == 0 ? 1 : 12); k++)
            {
                var offset = Quaternion.Euler(0, k * 30f, 0) * Vector3.forward * (ring * 15f);
                if (TestKit.GroundAt(start + offset) is not { } stand || Mathf.Abs(stand.y - start.y) > 12) continue;
                if (TestKit.GroundAt(stand + fwd * ShowDistance) is not { } spot || Mathf.Abs(spot.y - stand.y) > 3) continue;
                if (Wet(stand) || Wet(spot) || Wet(spot + right * 6f) || Wet(spot - right * 6f)) continue; // flames under water show nothing
                var eye = stand + Vector3.up * eyeHeight;
                if (!Sees(eye, spot + Vector3.up * 0.4f) || !Sees(eye, spot + Vector3.up * 7f)
                    || !Sees(eye, spot + right * 7f + Vector3.up) || !Sees(eye, spot - right * 7f + Vector3.up)) continue;
                if (pass == 0 && !Sees(eye, spot + approach)) continue;
                SpellCaster.TeleportPlayer(stand + Vector3.up * 0.05f);
                Physics.SyncTransforms();
                target = spot;
                SelfTest.Log($"starfall: watching from {stand}, {ring * 15} m from the start{(pass == 0 ? ", the incoming meteor in sight" : "")}");
                return true;
            }
        target = TestKit.GroundAt(start + fwd * ShowDistance) ?? start + fwd * ShowDistance;
        return false;
    }

    private static void ShowSetup()
    {
        Weak(false);
        TestKit.LookLevel();
        SelfTest.Check("starfall: a clear view for the show", FindVantage(out _showAt));
        var plain = WorldState.Rules with { AllowElites = false, PartyLevelOverride = 60 };
        foreach (var (f, s) in new (float Forward, float Side)[] { (ShowDistance, 0), (ShowDistance - 3, -5), (ShowDistance + 3, 6), (ShowDistance + 6, -3), (ShowDistance + 1, 10) })
            if (TestKit.Spawn(VailActorTypeId.Carl, f, s, plain, inView: true) is { } a)
            {
                Foes.Add(a);
                if (EnemyRegistry.Get(a) is { } rt) rt.Combat.ApplyStun(5);
            }
    }

    private static void ShowCast(float side, bool mastery)
    {
        if (mastery)
            Pc.Stats.SetSource("test.starfall.perk", new[]
            {
                new StatModifier(StarfallRules.FallSeconds, EffectOp.Add, -1), new StatModifier(StarfallRules.BurnSeconds, EffectOp.Add, 6),
                new StatModifier(StarfallRules.BurnRadiusShare, EffectOp.Add, 0.4), new StatModifier(StarfallRules.Shower, EffectOp.Add, 4),
            });
        Starfall.ResetCounters();
        var at = _showAt + Vector3.Cross(Vector3.up, ViewForward()) * side;
        at = TestKit.GroundAt(at) ?? at;
        // Trees the blast should fell: counted the way the game sees them, by their trunks' colliders.
        float radius = SpellWorld.S(StarfallRules.Radius);
        var trees = new HashSet<int>();
        foreach (var c in Physics.OverlapSphere(at, radius - 1f, ~0, QueryTriggerInteraction.Collide))
            if (c != null && c.GetComponentInParent<Sons.Gameplay.TreeCutting.TreeSwapper>() is { } tree && !tree._isSwapped) trees.Add(tree.GetInstanceID());
        _treesInBlast = trees.Count;
        Starfall.Launch(at);
        SelfTest.Log($"starfall: show cast {Vector3.Distance(at, LocalPlayer.Transform.position):0} m away, {_treesInBlast} trees in the blast{(mastery ? ", with the mastery perks" : "")}");
    }

    private static void ShowBurn()
    {
        TestKit.Screenshot("starfall-6-burn");
        SelfTest.Check("starfall: the show's meteor landed", Starfall.Impacts == 1,
            $"{Starfall.Impacts} impacts, {Starfall.Last.Enemies} enemies, centre hit {Starfall.Last.Centre:0}");
        SelfTest.Check("starfall: the impact fells the trees in the blast", Starfall.LastWorld.Felled >= _treesInBlast && Starfall.LastWorld.Trees >= _treesInBlast,
            $"{_treesInBlast} standing trees within the radius before the cast; world (actors, breakables, trees, felled, structures) {Starfall.LastWorld}");
    }

    private static void Cleanup()
    {
        foreach (var a in Foes)
            if (a != null) TestKit.Kill(a);
        Foes.Clear();
        SpellWorld.Reset();
        SkyFx.Clear();
        Weak(false);
        Pc.Stats.RemoveSource("test.energy");
        Pc.Stats.RemoveSource("test.starfall.perk");
        Pc.Spells.Equip(0, null);
    }
}
