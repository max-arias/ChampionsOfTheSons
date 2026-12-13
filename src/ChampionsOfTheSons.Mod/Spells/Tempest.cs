using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Audio;
using ChampionsOfTheSons.Mod.Bridge;
using ChampionsOfTheSons.Mod.Visuals;
using UnityEngine;
using static ChampionsOfTheSons.Mod.Spells.SpellWorld;

namespace ChampionsOfTheSons.Mod.Spells;

/// <summary>
/// Tempest (COS-221): a storm over the aimed ground for <see cref="TempestRules.Seconds"/>, a bolt every
/// <see cref="TempestRules.Between"/>. Each bolt strikes the least-struck enemy in the radius, or the ground with nobody
/// there; what stands within <see cref="TempestRules.SplashRadius"/> of it takes half, and the world there takes the bolt.
/// The storm is one <see cref="SpellZone"/>; its area and every bolt are shapes, so teammates see them through the cast
/// sync, and the weather, sky, wind and thunder hang on those shapes (<see cref="TempestFx"/>).
/// </summary>
internal static class Tempest
{
    private static readonly Rng Rng = Rng.FromTime();

    /// <summary>Bolts, forks and enemy hits since the last <see cref="ResetCounters"/>, and how often each enemy was the target (self-test).</summary>
    public static int Bolts { get; private set; }
    public static int Forks { get; private set; }
    public static IReadOnlyDictionary<EnemyRuntime, int> Struck => LastStruck;
    private static Dictionary<EnemyRuntime, int> LastStruck = new();

    public static void ResetCounters()
    {
        Bolts = Forks = 0;
        LastStruck = new();
    }

    public static bool Cast()
    {
        Launch(AimGround((float)TempestRules.AimRange));
        return true;
    }

    /// <summary>The cast, at a given spot on the ground.</summary>
    public static void Launch(Vector3 at)
    {
        float radius = S(TempestRules.Radius), windUp = (float)TempestRules.WindUp, seconds = windUp + (float)TempestRules.Seconds(Stats);
        var struck = LastStruck = new Dictionary<EnemyRuntime, int>();
        var zone = AddZone(new SpellZone
        {
            Id = "tempest", Center = at, Radius = radius, Left = seconds, Interval = (float)TempestRules.Between(Stats),
            // The area's real lifetime, not a placeholder: the storm's weather and sky last as long as this shape says.
            Visual = SpellFx.Disc(at + Vector3.up * 0.05f, radius, SpellFx.Storm, seconds, look: SpellFx.Look.Tempest),
            Pulse = z => Bolt(z, struck),
        });
        zone.Next = windUp; // the storm gathers first: the first bolt falls when the wind-up is over
    }

    private static OutgoingHit BoltHit(double share)
    {
        var hit = Hit(S(TempestRules.Damage), S(TempestRules.Scaling));
        return hit with { Amount = hit.Amount * share * Math.Max(0, S(TempestRules.DamageMult)) };
    }

    private static void Bolt(SpellZone z, Dictionary<EnemyRuntime, int> struck)
    {
        Bolts++;
        var inside = EnemiesWithin(z.Center, z.Radius).ToList();
        if (inside.Count == 0)
        {
            var (x, dz) = TempestRules.GroundSpot(Rng, z.Radius);
            Land(FlameRing.Ground(z.Center + new Vector3((float)x, 0, (float)dz)), null, 1);
            return;
        }
        var target = inside[TempestRules.PickTarget(inside.Select(e => struck.GetValueOrDefault(e)).ToList(), Rng)];
        struck[target] = struck.GetValueOrDefault(target) + 1;
        var at = Center(target);
        Land(at, target, 1);

        // Forked Lightning: the bolt jumps on to the nearest others.
        int forks = TempestRules.Forks(Stats);
        if (forks <= 0) return;
        foreach (var other in EnemiesWithin(at, (float)TempestRules.ForkRange).Where(e => e != target)
                     .OrderBy(e => (Center(e) - at).sqrMagnitude).Take(forks).ToList())
        {
            Forks++;
            SpellFx.Arc(at, Center(other), SpellFx.Storm, shared: true);
            Hurt(other, TempestRules.ForkShare);
        }
    }

    /// <summary>A bolt from the sky onto <paramref name="spot"/>: its target, the splash around it, and the world there.</summary>
    private static void Land(Vector3 spot, EnemyRuntime? target, double share)
    {
        SpellFx.Sphere(spot, 1.5f, SpellFx.Storm, 1.1f, look: SpellFx.Look.TempestBolt);
        if (target != null) Hurt(target, share);
        foreach (var near in EnemiesWithin(spot, (float)TempestRules.SplashRadius).ToList())
            if (near != target) Hurt(near, share * TempestRules.SplashShare);
        WorldDamage.Area(spot, (float)TempestRules.SplashRadius, BoltHit(share));
    }

    private static void Hurt(EnemyRuntime e, double share)
    {
        if (!e.IsActive) return;
        Strike(e, BoltHit(share));
        float stun = S(TempestRules.Stun);
        if (stun > 0 && e.IsActive) e.Combat.ApplyStun(stun);
    }
}

/// <summary>
/// What a viewer gets when Tempest's shapes are drawn (COS-221): the caster and every teammate draw the same shapes
/// (<see cref="SpellNet"/>), so the storm sky, the wind and the thunder need no message of their own, and the machine that
/// owns the world holds the game's weather for as long as a storm's area shape lives (<see cref="TempestWeather"/>).
/// Timed by the dt the spell world is stepped with, like the shapes themselves.
/// </summary>
internal static class TempestFx
{
    public const string ThunderCue = "tempest_thunder";

    /// <summary>A shape's lifetime can be a placeholder on a teammate's machine: no storm holds the weather longer than this.</summary>
    private const float MaxSeconds = 90f;

    private sealed class Storm
    {
        public Vector3 Center;
        public float Left, Total;
        public AudioLoop? Wind;
        public bool Weather;
    }

    private static readonly List<Storm> Storms = new();

    /// <summary>Storms running here now, and thunderclaps played (self-test).</summary>
    public static int Live => Storms.Count;
    public static int Thunders { get; private set; }

    public static void Drawn(SpellFx.Look look, Vector3 pos, float radius, float seconds)
    {
        switch (look)
        {
            case SpellFx.Look.Tempest:
                seconds = Mathf.Min(seconds, MaxSeconds);
                Storms.Add(new Storm
                {
                    Center = pos, Left = seconds, Total = seconds,
                    Weather = TempestWeather.Begin(),
                    Wind = ModAudio.StartLoop("loop_wind", pos, 150f, 0.9f),
                });
                SkyFx.Darken(pos, seconds, SkyFx.Grade.Storm);
                // The storm arrives: a low rumble from far off and the game's own sky lightning, once.
                ModAudio.PlayAt(ThunderCue, pos + Vector3.up * TempestSky.CloudHeight, 300f, 0.55f, 0.6f);
                TempestWeather.Lightning();
                break;
            case SpellFx.Look.TempestBolt:
                Thunders++;
                ModAudio.PlayAt(ThunderCue, pos, 220f, 1f, UnityEngine.Random.Range(0.85f, 1.15f));
                SkyFx.Flash(pos, 0.8f, new Color(0.85f, 0.92f, 1f), 0.18f);
                break;
        }
    }

    public static void Step(float dt)
    {
        TempestWeather.Step(dt);
        for (int i = Storms.Count - 1; i >= 0; i--)
        {
            var s = Storms[i];
            s.Left -= dt;
            // The wind rises as the storm goes on.
            s.Wind?.Pitch(Mathf.Lerp(0.7f, 1.15f, 1f - Mathf.Clamp01(s.Left / Mathf.Max(0.01f, s.Total))));
            if (s.Left > 0) continue;
            Storms.RemoveAt(i);
            End(s);
        }
    }

    private static void End(Storm s)
    {
        s.Wind?.Stop();
        if (s.Weather) TempestWeather.End();
        if (Storms.Count == 0) SkyFx.Lift(SkyFx.Grade.Storm);
    }

    /// <summary>Every storm ends now (a reset, leaving the world): the weather goes back to what it was.</summary>
    public static void Clear()
    {
        foreach (var s in Storms) s.Wind?.Stop();
        Storms.Clear();
        TempestWeather.Clear();
        SkyFx.Lift(SkyFx.Grade.Storm);
    }
}
