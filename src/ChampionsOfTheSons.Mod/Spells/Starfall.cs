using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Audio;
using ChampionsOfTheSons.Mod.Bridge;
using ChampionsOfTheSons.Mod.Visuals;
using TheForest.Utils;
using UnityEngine;
using static ChampionsOfTheSons.Mod.Spells.SpellWorld;

namespace ChampionsOfTheSons.Mod.Spells;

/// <summary>
/// Starfall (COS-220): a mark on the aimed ground, a meteor that takes <see cref="StarfallRules.Fall"/> seconds to reach it,
/// then one hit that is strongest in the middle. Enemies are thrown outward and burn; trees, breakables, structures and
/// animals take the hit through <see cref="WorldDamage"/> (players only as the PvP rule allows); the ground keeps burning.
/// Trailing Stars (mastery) adds small meteors after the big one. Each phase is a <see cref="SpellZone"/>, so the shapes it
/// draws reach teammates when they happen; what a viewer hears and sees on screen hangs on those shapes (<see cref="StarfallFx"/>).
/// </summary>
internal static class Starfall
{
    private const float MarkRadius = 0.9f, MeteorRadius = 2f, SmallMeteorRadius = 0.7f, SmallFallHeight = 60f, BurnFade = 1.5f;
    private static readonly Rng Rng = Rng.FromTime();

    /// <summary>The meteor and its blast: a hot near-white (their fire colours are in the effects themselves).</summary>
    private static readonly Color Hot = new(1f, 0.82f, 0.6f);

    /// <summary>Impacts since the last <see cref="ResetCounters"/>, the big one and the small ones (self-test).</summary>
    public static int Impacts { get; private set; }

    /// <summary>Enemies the last impact hit and the hit at its centre (self-test).</summary>
    public static (int Enemies, double Centre) Last { get; private set; }

    /// <summary>What the last big impact did to the world, on the machine that owns the world (self-test).</summary>
    public static (int Actors, int Breakables, int Trees, int Felled, int Structures) LastWorld { get; private set; }

    public static void ResetCounters()
    {
        Impacts = 0;
        Last = default;
        LastWorld = default;
    }

    public static bool Cast()
    {
        Launch(AimGround((float)StarfallRules.AimRange));
        return true;
    }

    /// <summary>The cast, at a given spot on the ground.</summary>
    public static void Launch(Vector3 at)
    {
        float radius = S(StarfallRules.Radius);
        float fall = (float)StarfallRules.Fall(Stats);
        SpellFx.Disc(at + Vector3.up * 0.05f, MarkRadius, SpellFx.Fire, fall, look: SpellFx.Look.StarMark);
        Meteor(at, MeteorRadius, fall, (float)StarfallRules.FallHeight);
        AddZone(new SpellZone
        {
            Id = "starfall-fall", Center = at, Radius = radius, Left = fall, Interval = 0,
            End = z => Impact(z.Center, z.Radius, 1, main: true),
        });
    }

    /// <summary>The meteor: a visual that flies a straight line and is on the spot when its time is up.</summary>
    private static void Meteor(Vector3 at, float size, float seconds, float height)
    {
        var toward = at - PlayerPos;
        toward.y = 0;
        if (toward.sqrMagnitude < 0.01f) toward = new Vector3(Eye.forward.x, 0, Eye.forward.z);
        var flat = Quaternion.AngleAxis((float)StarfallRules.FallSideDegrees, Vector3.up) * toward.normalized;
        float back = height / Mathf.Tan((float)StarfallRules.FallAngleDegrees * Mathf.Deg2Rad);
        var start = at + flat * back + Vector3.up * height;
        var velocity = (at - start) / seconds;
        var go = SpellFx.Sphere(start, size, Hot, seconds, look: SpellFx.Look.Starfall);
        SpellFx.SetVelocity(go, velocity);
        SpellNet.NoteMotion(go, seconds, velocity);
    }

    private static OutgoingHit CentreHit(double share)
    {
        var hit = Hit(S(StarfallRules.Damage), S(StarfallRules.Scaling));
        return hit with { Amount = hit.Amount * share };
    }

    private static void Impact(Vector3 at, float radius, double share, bool main)
    {
        Impacts++;
        SpellFx.Disc(at, radius, Hot, 2.5f, look: SpellFx.Look.StarImpact);

        int struck = 0;
        double centre = 0;
        foreach (var e in EnemiesWithin(at, radius))
        {
            var away = Center(e) - at;
            away.y = 0;
            double falloff = StarfallRules.Falloff(Math.Min(away.magnitude, radius), radius);
            var hit = CentreHit(share * falloff);
            centre = Math.Max(centre, hit.Amount / Math.Max(falloff, 1e-6));
            struck++;
            Strike(e, hit);
            if (!e.IsActive) continue;
            var (perSecond, seconds) = Net.CoopParty.TeamBurn(hit.Amount * StarfallRules.IgniteFraction, StarfallRules.IgniteSeconds);
            e.Combat.ApplyDot("player.starfall", DotKind.Fire, perSecond, seconds);
            if (away.sqrMagnitude < 0.01f)
            {
                float a = Rng.Range(0f, Mathf.PI * 2);
                away = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            }
            Knock(e, away.normalized * (float)(StarfallRules.Knockback * falloff * share));
        }
        Last = (struck, centre);
        WorldDamage.Area(at, radius, CentreHit(share));
        if (!main) return;
        LastWorld = WorldDamage.Last;

        float burnRadius = radius * Mathf.Clamp(S(StarfallRules.BurnRadiusShare), 0.1f, 1f);
        float burnSeconds = S(StarfallRules.BurnSeconds);
        if (burnSeconds > 0)
        {
            var burn = AddZone(new SpellZone
            {
                Id = "starfall-burn", Center = at, Radius = burnRadius, Left = burnSeconds, Interval = (float)StarfallRules.BurnTick,
                Visual = SpellFx.Disc(at, burnRadius, SpellFx.Fire, 1e6f, look: SpellFx.Look.StarBurn),
                Pulse = z => StrikeAll(z.Center, z.Radius, () => CentreHit(StarfallRules.BurnDamageShare)),
            });
            SpellFx.SetLife(burn.Visual, burnSeconds, BurnFade); // the fire dies down instead of vanishing
        }

        int stars = StarfallRules.ShowerCount(Stats);
        if (stars <= 0) return;
        float small = radius * (float)StarfallRules.ShowerRadiusShare;
        AddZone(new SpellZone
        {
            Id = "starfall-shower", Center = at, Radius = radius,
            Left = stars * (float)StarfallRules.ShowerInterval + 0.05f, Interval = (float)StarfallRules.ShowerInterval,
            Pulse = z =>
            {
                if (stars-- <= 0) return;
                var (x, dz) = StarfallRules.ShowerPoint(Rng, z.Radius);
                var spot = z.Center + new Vector3((float)x, 0, (float)dz);
                if (SpellCaster.TerrainY(spot + Vector3.up * 3) is float y) spot.y = y;
                Meteor(spot, SmallMeteorRadius, (float)StarfallRules.ShowerFallSeconds, SmallFallHeight);
                AddZone(new SpellZone
                {
                    Id = "starfall-small", Center = spot, Radius = small, Left = (float)StarfallRules.ShowerFallSeconds, Interval = 0,
                    End = s => Impact(s.Center, s.Radius, StarfallRules.ShowerDamageShare, main: false),
                });
            },
        });
    }
}

/// <summary>
/// What a viewer hears and sees on screen when Starfall's shapes are drawn (COS-220): the caster and every teammate draw the
/// same shapes (<see cref="SpellNet"/>), so the dark sky, the roar, the boom and the shake need no message of their own.
/// </summary>
internal static class StarfallFx
{
    public const string FallCue = "starfall_fall", ImpactCue = "starfall_impact";

    /// <summary>Length of the fall cue: it is sped up or slowed so its peak meets the impact.</summary>
    private const float FallCueSeconds = 3f;

    /// <summary>An impact at least this wide is the big one: it flashes the sky and shakes hard.</summary>
    private const float BigRadius = 6f;

    /// <summary>Camera shakes asked of the game (self-test).</summary>
    public static int Shakes { get; private set; }

    public static void Drawn(SpellFx.Look look, Vector3 pos, float radius, float seconds)
    {
        switch (look)
        {
            case SpellFx.Look.StarMark:
                SkyFx.Darken(pos, seconds);
                ModAudio.PlayAt(FallCue, pos, 250f, 1f, Mathf.Clamp(FallCueSeconds / Mathf.Max(0.5f, seconds), 0.7f, 2f));
                break;
            case SpellFx.Look.StarImpact:
                bool big = radius >= BigRadius;
                if (big) SkyFx.Impact(pos);
                ModAudio.PlayAt(ImpactCue, pos, big ? 300f : 120f, big ? 1f : 0.6f, big ? 1f : 1.4f);
                Shake(pos, radius, big);
                break;
        }
    }

    private static void Shake(Vector3 pos, float radius, bool big)
    {
        try
        {
            if (!LocalPlayer.IsInWorld || LocalPlayer.Transform == null) return;
            LocalPlayer.CameraShakeRadius(pos, radius * 6f, big ? 1f : 0.4f);
            Shakes++;
        }
        catch (Exception e)
        {
            RedLoader.RLog.Warning($"[COTS] starfall: camera shake failed: {e.Message}");
        }
    }
}
