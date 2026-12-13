using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Content;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Bridge;
using TheForest.Utils;
using UnityEngine;
using static ChampionsOfTheSons.Mod.Spells.SpellWorld;

namespace ChampionsOfTheSons.Mod.Spells;

/// <summary>
/// What each of the 12 spells besides Blink does when cast. No spell needs a weapon hit (COS-171, Max 2026-11-23): damage and area
/// spells act on their own when cast or while they run; only Multishot changes the player's own attacks. Numbers come from <see cref="SpellTuning"/> and the character's
/// <c>spell_*</c> stats, so perks that edit a spell change it here. Visuals are placeholders (<see cref="SpellFx"/>).
/// Enemy damage goes through <see cref="SpellWorld.Strike"/>, the bridge's forced-hit path, so armor, shields and caps apply.
/// </summary>
internal static class SpellEffects
{
    public static readonly Dictionary<string, Func<bool>> Table = new()
    {
        ["spell.golden_skin"] = GoldenSkin,
        ["spell.healing_dome"] = HealingDome,
        ["spell.black_hole"] = BlackHole,
        ["spell.wide_reach"] = WideReach,
        ["spell.black_flame"] = StartBlackFlame,
        ["spell.portal"] = Portal,
        ["spell.multishot"] = StartMultishot,
        ["spell.snap_freeze"] = SnapFreeze,
        ["spell.ball_lightning"] = BallLightning,
        ["spell.seeking_arrow"] = SeekingArrow,
        ["spell.firebolt"] = Firebolt,
        ["spell.spark"] = Spark,
        ["spell.frost_shard"] = FrostShard,
        ["spell.arcane_dart"] = ArcaneDart,
        ["spell.flicker_strike"] = () => FlickerRun.Start(FlickerRun.Reachable()),
        ["spell.starfall"] = Starfall.Cast,
        ["spell.tempest"] = Tempest.Cast,
    };

    private static GameObject? _multishotFx;
    private static Visuals.FlameRing? _flameRing;
    private static float _flameTimer;

    public static void ResetState()
    {
        _multishotFx = null;
        _flameRing?.Destroy();
        _flameRing = null;
        _flameTimer = 0;
    }

    // ---------------------------------------------------------------- player buffs

    private static bool GoldenSkin()
    {
        Buffs.Apply("golden_skin", SpellTuning.GoldenSkinDuration, SpellTuning.GoldenSkin(Stats));
        return true;
    }

    // ---------------------------------------------------------------- zones

    private static bool HealingDome()
    {
        var at = Feet();
        float radius = (float)SpellTuning.HealingDomeRadius;
        float interval = 0.5f;
        AddZone(new SpellZone
        {
            Id = "healing_dome", Center = at, Radius = radius, Left = S("spell_healing_dome_duration"), Interval = interval,
            Visual = SpellFx.Disc(at, radius, SpellFx.Heal, 1e6f, look: SpellFx.Look.Dome),
            Pulse = z =>
            {
                // Teammates inside heal by the caster's dome numbers, as a share of their own max health (COS-23).
                Net.CoopExtras.SendTeamSpell("spell.healing_dome", z.Center, z.Radius, z.Interval,
                    SpellTuning.HealingDomeHeal(1, Stats), SpellTuning.HealingDomeEnergy(1, Stats));
                if (Vector3.Distance(PlayerPos, z.Center) > z.Radius) return;
                PlayerEffects.Heal(SpellTuning.HealingDomeHeal(LocalPlayer.Vitals.Health.GetMax(), Stats) * z.Interval);
                PlayerEffects.AddEnergy(SpellTuning.HealingDomeEnergy(Derived.MaxEnergy(Stats), Stats) * z.Interval); // Humming Ground (COS-94)
                // Perks that act while the player stands inside: short buffs, refreshed every pulse.
                var boost = SpellTuning.HealingDomeBoost(Stats);
                if (boost.Length > 0) Buffs.Apply("healing_dome", (float)SpellTuning.HealingDomeBuffSeconds, boost);
                if (Stats.IsOn("spell_healing_dome_gives_immunity"))
                {
                    PlayerDebuffs.Buffs.Apply(PlayerDebuffs.StunImmune, "spell.healing_dome", SpellTuning.HealingDomeBuffSeconds);
                    PlayerDebuffs.Buffs.Apply(PlayerDebuffs.DebuffImmune, "spell.healing_dome", SpellTuning.HealingDomeBuffSeconds);
                }
            },
        });
        return true;
    }

    /// <summary>Black Hole: how far above its pull point it floats (m), its last seconds (swell, collapse to a dot, burst), and
    /// how fast the burst throws what it held (m/s).</summary>
    private const float BlackHoleLift = 3f, BlackHoleFling = 34f;
    internal const float BlackHoleEndSeconds = 0.9f;

    /// <summary>The black sphere's radius, m.</summary>
    public const float BlackHoleCore = 1.25f;

    /// <summary>The running hole's wind loop and its pitch from opening to collapse.</summary>
    private static Audio.AudioLoop? _holeWind;
    private const float BlackHoleWindLow = 0.45f, BlackHoleWindHigh = 1.25f;

    private static bool BlackHole() => BlackHoleAt(AimGround(40));

    /// <summary>The burst's sound: a deep boom with a crack on top (the mod's impacts and its lightning cast, pitched far down).
    /// The caster plays it at the end of the zone, a teammate when the burst's shape arrives.</summary>
    internal static void HoleBoom(Vector3 at)
    {
        Audio.ModAudio.PlayAt("cast_lightning", at, 110f, 1f, 0.6f);
        Audio.ModAudio.PlayAt("impact_metal", at, 110f, 0.8f, 0.4f);
        Audio.ModAudio.PlayAt("impact_fire", at, 110f, 1f, 0.5f);
        Audio.ModAudio.PlayAt("hit_heavy", at, 110f, 1f, 0.55f);
    }

    /// <summary>A Black Hole over a point on the ground (the cast aims it; the demo places it).</summary>
    internal static bool BlackHoleAt(Vector3 ground)
    {
        var at = ground + Vector3.up * 1.5f;
        float radius = S("spell_blackhole_radius"), pull = S("spell_blackhole_pullforce") / (float)SpellTuning.BlackHolePullDivisor;
        // The hole floats above head height (the pull point stays lower, where the enemies are).
        var showAt = at + Vector3.up * BlackHoleLift;
        var core = SpellFx.Sphere(showAt, BlackHoleCore, SpellFx.Dark, 1e6f, look: SpellFx.Look.BlackHole);
        float life = S("spell_blackhole_duration");
        // A low wind that climbs in pitch as the hole grows angrier.
        _holeWind?.Stop();
        _holeWind = Audio.ModAudio.StartLoop("loop_wind", showAt, 80f);
        _holeWind?.Pitch(BlackHoleWindLow);
        var caught = new HashSet<EnemyRuntime>();
        float age = 0;
        AddZone(new SpellZone
        {
            Id = "black_hole", Center = at, Radius = radius, Left = S("spell_blackhole_duration"), Interval = (float)SpellTuning.BlackHoleTick,
            Visual = core,
            Frame = (z, dt) =>
            {
                // The catch radius grows from 0 to the full radius; whatever it caught stays caught until the hole ends.
                age += dt;
                float reach = (float)SpellTuning.BlackHoleCatchRadius(z.Radius, age);
                foreach (var e in EnemiesWithin(z.Center, reach)) caught.Add(e);
                // The caster's view darkens and tints violet, deeper the longer it lives; the wind climbs with it.
                float grown = life > 0 ? Mathf.Clamp01(age / life) : 1f;
                Visuals.ScreenFx.Mood(z.Left, Mathf.Lerp(0.5f, 1f, grown));
                _holeWind?.Pitch(Mathf.Lerp(BlackHoleWindLow, BlackHoleWindHigh, grown * grown));
                // Its last moments: it swells, then falls in to a dot, drawing what circles it in with it.
                float tight = 1f;
                if (z.Left <= BlackHoleEndSeconds)
                {
                    Visuals.BlackHoleFx.Collapse(core, z.Left);
                    tight = Visuals.BlackHoleFx.EndShape(1f - z.Left / BlackHoleEndSeconds);
                }
                // COS-213: animals slide in; loose things (break debris, felled trunks) inside the reach are lifted into
                // orbit around the hole itself.
                WorldDamage.Pull(z.Center, reach * (float)SpellTuning.BlackHoleWorldReach, pull, dt, showAt, tight);
                caught.RemoveWhere(e => !e.IsActive);
                foreach (var e in caught)
                {
                    var to = z.Center - Center(e);
                    float d = to.magnitude;
                    if (d < 2f) continue;
                    Push(e, to / d * Mathf.Min(pull * dt, d - 2f));
                }
            },
            Pulse = z =>
            {
                foreach (var e in caught.ToList())
                    if (e.IsActive) Strike(e, Hit(S("spell_blackhole_damage"), S("spell_blackhole_damage_scaling")));
                // COS-213: whatever the growing reach covers breaks; trees fall toward the hole.
                WorldDamage.Area(z.Center, (float)(SpellTuning.BlackHoleCatchRadius(z.Radius, age) * SpellTuning.BlackHoleWorldReach), Hit(S("spell_blackhole_damage"), S("spell_blackhole_damage_scaling")), pullTo: z.Center);
            },
            // Last Engineer's Note: a black hole that caught enough enemies releases a Ball Lightning where it was.
            End = z =>
            {
                // The burst: a shockwave from the dot, everything it held thrown far, and the sky clears.
                // One shape for the shockwave and the burst, so the teammates get both (COS-227).
                SpellFx.Sphere(showAt, 11f, SpellFx.Arcane, 1f, look: SpellFx.Look.HoleBurst);
                WorldDamage.Fling(showAt, BlackHoleFling);
                Visuals.ScreenFx.EndMood();
                _holeWind?.Stop();
                _holeWind = null;
                HoleBoom(showAt);
                if (!Stats.IsOn(UniqueFlagIds.Spark) || caught.Count < UniqueTuning.SparkEnemies) return;
                var dir = Eye.forward;
                dir.y = 0;
                LaunchBallLightning(z.Center, dir.normalized);
            },
        });
        SpellFx.Disc(at - Vector3.up * 1.4f, radius, SpellFx.Dark, 0.6f);
        return true;
    }

    private static bool BallLightning()
    {
        var dir = Eye.forward;
        dir.y = 0;
        dir.Normalize();
        LaunchBallLightning(PlayerPos + Vector3.up * 1.5f + dir * 2f, dir);
        return true;
    }

    private static void LaunchBallLightning(Vector3 start, Vector3 dir)
    {
        float seconds = (float)SpellTuning.BallLightningSeconds;
        // No radius ring (Max, 2026-11-23): the ball itself, crackling and striking down, is the effect. It flies straight through
        // everything (nothing here collides) and dwindles away over its last moments.
        var ball = SpellFx.Sphere(start, 0.8f, SpellFx.Lightning, seconds, look: SpellFx.Look.BallLightning);
        AddZone(new SpellZone
        {
            Id = "ball_lightning", Center = start, Radius = (float)SpellTuning.BallLightningRadius, Left = seconds,
            Interval = (float)SpellTuning.BallLightningTick, Visual = ball,
            Frame = (z, dt) =>
            {
                z.Center += dir * (float)SpellTuning.BallLightningSpeed * dt;
                if (z.Visual != null) z.Visual.transform.position = z.Center;
            },
            Pulse = z =>
            {
                var rng = Rng.FromTime();
                StrikeAll(z.Center, z.Radius, () => SpellTuning.BallLightningZap(Stats, rng));
            },
        });
        // Teammates fly their copy along the same line for the same time, so it ends at the same place (COS-80).
        SpellNet.NoteMotion(ball, (float)SpellTuning.BallLightningSeconds, dir * (float)SpellTuning.BallLightningSpeed);
    }

    // ---------------------------------------------------------------- bursts and melee

    /// <summary>Wide Reach (COS-85): collects the mod's drops in range that pass the rarity rule (through the normal pickup, so the
    /// host's single-pickup rule holds in co-op) and the game's loose resource pickups. No damage. Not while pushing a sled.</summary>
    private static bool WideReach()
    {
        var eye = Eye;
        PerkHooks.WideReachPickup.Cast();
        SpellFx.Disc(Feet(), PerkHooks.WideReachPickup.Radius, SpellFx.Steel, 0.5f, LocalPlayer.Transform, SpellFx.Look.Ring);
        return true;
    }

    private static bool SnapFreeze()
    {
        float dist = S("spell_snap_freeze_dist");
        foreach (var e in EnemiesWithin(PlayerPos, dist))
        {
            Strike(e, Hit(SpellTuning.SnapFreezeDamage, S("spell_snap_damage_scaling")));
            if (e.IsActive) e.Combat.ApplySlow("spell.snap_freeze", S("spell_snap_float_amount"), S("spell_snap_freeze_duration"));
        }
        WorldDamage.Area(PlayerPos, dist, Hit(SpellTuning.SnapFreezeDamage, S("spell_snap_damage_scaling")));
        SpellFx.Disc(Feet(), dist, SpellFx.Ice, 1.2f, look: SpellFx.Look.HitIce);
        return true;
    }

    private static bool Portal()
    {
        SpellPortals.Place(S("spell_portal_duration"));
        return true;
    }

    // ---------------------------------------------------------------- projectiles

    private static bool Firebolt()
    {
        var eye = Eye;
        OutgoingHit FireHit() => Hit(SpellTuning.FireboltDamage, S("spell_firebolt_damage_scaling"));
        float blast = (float)SpellTuning.FireboltExplosionRadius;
        AddBolt(new SpellBolt
        {
            Id = "firebolt", Pos = eye.position + eye.forward, Dir = eye.forward, Speed = (float)SpellTuning.ProjectileSpeed, Range = 60, Radius = 1f,
            Visual = SpellFx.Sphere(eye.position + eye.forward, 0.3f, SpellFx.Fire, 1e6f),
            OnHit = (b, e) =>
            {
                var hit = FireHit();
                Strike(e, hit);
                Ignite(e, hit.Amount);
            },
            // COS-213 (Max, 2026-11-24): it explodes where it ends, on an enemy, an animal or the world. Everything else in the blast
            // takes half the bolt's hit and burns; the world damage there is the bolt's own (SpellWorld.End).
            WorldHit = FireHit, ImpactRadius = blast,
            OnImpact = (b, at) =>
            {
                foreach (var e in EnemiesWithin(at, blast))
                {
                    if (b.Hit.Contains(e)) continue;
                    var hit = FireHit();
                    hit = hit with { Amount = hit.Amount * SpellTuning.FireboltExplosionShare };
                    Strike(e, hit);
                    Ignite(e, hit.Amount);
                }
                SpellFx.Sphere(at, blast, SpellFx.Fire, 0.9f, look: SpellFx.Look.HitFire);
            },
        });
        return true;
    }

    // Starter element bolts (Max 2026-12-13): cheap, quick, one per element before level 10.

    private static bool Spark()
    {
        var eye = Eye;
        OutgoingHit SparkHit() => Hit(SpellTuning.SparkDamage, SpellTuning.SparkScaling);
        AddBolt(new SpellBolt
        {
            Id = "spark", Pos = eye.position + eye.forward, Dir = eye.forward, Speed = (float)SpellTuning.ProjectileSpeed * 1.5f, Range = 50, Radius = 1f,
            Visual = SpellFx.Sphere(eye.position + eye.forward, 0.2f, SpellFx.Lightning, 1e6f),
            WorldHit = SparkHit, ImpactRadius = 1f,
            OnImpact = (b, at) => SpellFx.Sphere(at, 0.8f, SpellFx.Lightning, 0.3f, look: SpellFx.Look.HitArcane),
            OnHit = (b, e) =>
            {
                var hit = SparkHit();
                Strike(e, hit);
                SpellFx.Sphere(Center(e), 0.8f, SpellFx.Lightning, 0.3f, look: SpellFx.Look.HitArcane);
                // It jumps once to the nearest other enemy.
                var next = Nearest(Center(e), (float)SpellTuning.SparkJumpRange, o => o != e);
                if (next == null) return;
                Strike(next, hit with { Amount = hit.Amount * SpellTuning.SparkJumpShare });
                SpellFx.Sphere(Center(next), 0.8f, SpellFx.Lightning, 0.3f, look: SpellFx.Look.HitArcane);
            },
        });
        return true;
    }

    private static bool FrostShard()
    {
        var eye = Eye;
        OutgoingHit ShardHit() => Hit(SpellTuning.FrostShardDamage, SpellTuning.FrostShardScaling);
        AddBolt(new SpellBolt
        {
            Id = "frost_shard", Pos = eye.position + eye.forward, Dir = eye.forward, Speed = (float)SpellTuning.ProjectileSpeed, Range = 50, Radius = 1f,
            Visual = SpellFx.Sphere(eye.position + eye.forward, 0.25f, SpellFx.Ice, 1e6f),
            WorldHit = ShardHit, ImpactRadius = 1f,
            OnImpact = (b, at) => SpellFx.Sphere(at, 1f, SpellFx.Ice, 0.4f, look: SpellFx.Look.HitIce),
            OnHit = (b, e) =>
            {
                Strike(e, ShardHit());
                if (e.IsActive) e.Combat.ApplySlow("spell.frost_shard", SpellTuning.FrostShardSlow, SpellTuning.FrostShardSlowSeconds);
                SpellFx.Sphere(Center(e), 1f, SpellFx.Ice, 0.4f, look: SpellFx.Look.HitIce);
            },
        });
        return true;
    }

    private static bool ArcaneDart()
    {
        var eye = Eye;
        OutgoingHit DartHit() => Hit(SpellTuning.ArcaneDartDamage, SpellTuning.ArcaneDartScaling);
        AddBolt(new SpellBolt
        {
            Id = "arcane_dart", Pos = eye.position + eye.forward, Dir = eye.forward, Speed = (float)SpellTuning.ArcaneDartSpeed,
            Range = (float)SpellTuning.ArcaneDartRange, Radius = 1f, Pierces = true,
            Visual = SpellFx.Sphere(eye.position + eye.forward, 0.22f, SpellFx.Arcane, 1e6f),
            WorldHit = DartHit, ImpactRadius = 1f,
            OnImpact = (b, at) => SpellFx.Sphere(at, 0.8f, SpellFx.Arcane, 0.3f, look: SpellFx.Look.HitArcane),
            OnHit = (b, e) =>
            {
                Strike(e, DartHit());
                SpellFx.Sphere(Center(e), 0.8f, SpellFx.Arcane, 0.3f, look: SpellFx.Look.HitArcane);
            },
        });
        return true;
    }

    private static void Ignite(EnemyRuntime e, double amount)
    {
        if (!e.IsActive) return;
        var (ps, sec) = Net.CoopParty.TeamBurn(amount * SpellTuning.FireboltBurnFraction, SpellTuning.FireboltBurnSeconds);
        e.Combat.ApplyDot("player.firebolt", DotKind.Fire, ps, sec);
    }

    /// <summary>The Hung Quiver's free arcane arrow: a piercing bolt (it was the Magic Arrow spell's, which is cut).</summary>
    private static void FireArcaneArrow(Vector3 from, Vector3 dir)
    {
        AddBolt(new SpellBolt
        {
            Id = "arcane_arrow", Pos = from + dir, Dir = dir, Speed = (float)SpellTuning.ArcaneArrowSpeed, Range = (float)SpellTuning.ArcaneArrowRange, Radius = 1f, Pierces = true,
            Visual = SpellFx.Sphere(from + dir, 0.25f, SpellFx.Arcane, 1e6f),
            WorldHit = () => Hit(SpellTuning.ArcaneArrowDamage, SpellTuning.ArcaneArrowScaling), ImpactRadius = 1f,
            OnImpact = (b, at) => SpellFx.Sphere(at, 0.8f, SpellFx.Arcane, 0.3f, look: SpellFx.Look.HitArcane),
            OnHit = (b, e) =>
            {
                Strike(e, Hit(SpellTuning.ArcaneArrowDamage, SpellTuning.ArcaneArrowScaling));
                SpellFx.Sphere(b.Pos, 0.8f, SpellFx.Arcane, 0.3f, look: SpellFx.Look.HitArcane);
            },
        });
    }

    // ---------------------------------------------------------------- unique items that drive spells (COS-42)

    private static float _crossfireReadyAt, _greedTimer;

    /// <summary>Free arcane arrows Crossfire has fired, Wide Reach casts Greed has made (self-test).</summary>
    public static int CrossfireArrows { get; private set; }
    public static int GreedCasts { get; private set; }

    /// <summary>Crossfire: a projectile hit fires a free arcane arrow at the target, at most once per gap.</summary>
    public static void OnWeaponHit(EnemyRuntime enemy, WeaponClass weapon)
    {
        if (weapon != WeaponClass.Ranged || !Stats.IsOn(UniqueFlagIds.Crossfire) || Time.time < _crossfireReadyAt) return;
        _crossfireReadyAt = Time.time + (float)UniqueTuning.CrossfireGapFor(Stats);
        var from = Eye.position;
        FireArcaneArrow(from, (Center(enemy) - from).normalized);
        CrossfireArrows++;
    }

    /// <summary>Per-frame item effects: Greed casts Wide Reach once a second.</summary>
    public static void ItemTick(float dt)
    {
        if (!Stats.IsOn(UniqueFlagIds.Greed)) { _greedTimer = 0; return; }
        _greedTimer += dt;
        if (_greedTimer < UniqueTuning.GreedInterval) return;
        _greedTimer = 0;
        WideReach();
        GreedCasts++;
    }

    /// <summary>Seeking Arrow (COS-171): its own homing bolt at the nearest enemy within 60 degrees of the view; it hunts for
    /// <c>spell_seeking_arrow_duration</c> s, then slows what it hits.</summary>
    private static bool SeekingArrow()
    {
        var eye = Eye;
        var target = Nearest(eye.position, (float)SpellTuning.SeekingArrowRange, e => Vector3.Angle(eye.forward, Center(e) - eye.position) < 60);
        AddBolt(new SpellBolt
        {
            Id = "seeking_arrow", Pos = eye.position + eye.forward, Dir = eye.forward, Speed = (float)SpellTuning.SeekingArrowSpeed,
            Range = 1000, Life = S("spell_seeking_arrow_duration"), Homing = true, Target = target, Radius = 1f,
            Visual = SpellFx.Sphere(eye.position + eye.forward, 0.25f, SpellFx.Steel, 1e6f),
            WorldHit = () => SpellTuning.SeekingArrowHit(Hit(SpellTuning.SeekingArrowDamage, SpellTuning.SeekingArrowScaling), Stats), ImpactRadius = 1f,
            OnHit = (b, e) =>
            {
                Strike(e, SpellTuning.SeekingArrowHit(Hit(SpellTuning.SeekingArrowDamage, SpellTuning.SeekingArrowScaling), Stats));
                if (e.IsActive) e.Combat.ApplySlow("spell.seeking_arrow", S("spell_seeking_arrow_slow_amount"), S("spell_seeking_arrow_slow_duration"));
                SpellFx.Sphere(b.Pos, 0.7f, SpellFx.Steel, 0.3f);
            },
        });
        return true;
    }

    // ---------------------------------------------------------------- channeled and toggle spells

    private static bool Has(string perkId) => Pc.Perks.TimesBought(perkId) > 0;

    /// <summary>Black Flame (COS-171): while it burns, everything within <see cref="SpellTuning.BlackFlameRadius"/> of the player takes fire
    /// damage every <see cref="SpellTuning.BlackFlameTick"/> s; no weapon hit needed. The ring shows the radius.</summary>
    private static bool StartBlackFlame()
    {
        _flameTimer = 0;
        // Enchant Weapon (perk): all damage x1.33 for as long as the flame burns.
        if (Has(PerkEffectIds.EnchantWeapon))
            Buffs.Apply("enchant_weapon", 1e6, new[] { new StatModifier(StatIds.AllDamage, EffectOp.Mult, PerkTuning.EnchantWeaponDamage) });
        // COS-179: flames along the edge that follow the ground, no disc (teammates draw the same ring, StateTints).
        _flameRing?.Destroy();
        _flameRing = new Visuals.FlameRing();
        _flameRing.Update(PlayerPos, (float)SpellTuning.BlackFlameRadius);
        return true;
    }

    /// <summary>Flames in the local Black Flame ring (self-tests).</summary>
    public static int FlameRingFlames => _flameRing?.Flames ?? 0;

    /// <summary>Per-frame work of the running toggle spells (SpellWorld.Step).</summary>
    public static void Sustained(float dt)
    {
        if (!SpellHits.Running("spell.black_flame")) { _flameTimer = 0; return; }
        _flameRing?.Update(PlayerPos, (float)SpellTuning.BlackFlameRadius);
        _flameTimer += dt;
        while (_flameTimer >= SpellTuning.BlackFlameTick)
        {
            _flameTimer -= (float)SpellTuning.BlackFlameTick;
            bool afterburn = Has(PerkEffectIds.Afterburn);
            foreach (var e in EnemiesWithin(PlayerPos, (float)SpellTuning.BlackFlameRadius))
            {
                Strike(e, Hit(SpellTuning.BlackFlameTickDamage(Has(PerkEffectIds.Netherflame)), S("spell_black_flame_damage_scaling")));
                if (afterburn && e.IsActive && UnityEngine.Random.value < PerkTuning.AfterburnChance)
                    e.Combat.ApplyWeaken(PerkEffectIds.Afterburn, PerkTuning.AfterburnDamageTaken, PerkTuning.AfterburnSeconds);
            }
            WorldDamage.Area(PlayerPos, (float)SpellTuning.BlackFlameRadius, Hit(SpellTuning.BlackFlameTickDamage(Has(PerkEffectIds.Netherflame)), S("spell_black_flame_damage_scaling")));
        }
    }

    private static bool StartMultishot()
    {
        // A ring at the feet while it runs, so teammates see it on and off (COS-80).
        _multishotFx = SpellFx.Disc(Feet(), 1.2f, SpellFx.Arcane, 1e6f, LocalPlayer.Transform, SpellFx.Look.Ring);
        return true;
    }

    /// <summary>A channeled or toggle spell in <paramref name="slot"/> was switched off or ran out of energy.</summary>
    public static void Stopped(int slot)
    {
        if (Pc.Spells.Loadout[slot] is string stoppedId) SpellNet.ToggleOff(stoppedId);
        switch (Pc.Spells.Loadout[slot])
        {
            case "spell.multishot":
                SpellFx.Remove(_multishotFx);
                _multishotFx = null;
                break;
            case "spell.black_flame":
                _flameRing?.Destroy();
                _flameRing = null;
                Buffs.Remove("enchant_weapon");
                break;
        }
    }

    private static Vector3 Feet() => PlayerPos + Vector3.up * 0.1f;
}
