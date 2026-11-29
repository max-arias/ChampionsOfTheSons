using ChampionsOfTheSons.Core.Content;

namespace ChampionsOfTheSons.Core.Rules;

/// <summary>
/// Tempest (COS-221), this mod's own spell: a storm over the aimed ground for a while, a lightning bolt every so often. Each
/// bolt strikes one enemy in the radius (the least-struck first, so a pack is spread over) or, with nobody there, the ground.
/// Damage, radius, duration, interval, stun and forks are <c>spell_tempest_*</c> player stats (mastery perks and the Whiteout
/// items change them); the rest is here.
/// </summary>
public static class TempestRules
{
    public const string Damage = "spell_tempest_damage", Scaling = "spell_tempest_damage_scaling", DamageMult = "spell_tempest_damage_mult",
        Radius = "spell_tempest_radius", Duration = "spell_tempest_duration", Interval = "spell_tempest_interval",
        Stun = "spell_tempest_stun", Fork = "spell_tempest_fork";

    public const double AimRange = 50;

    /// <summary>Around the struck spot: everything else this close takes this share of the bolt, and the world there takes the bolt.</summary>
    public const double SplashRadius = 3, SplashShare = 0.5;

    /// <summary>Forked Lightning: each fork jumps to another enemy this close to the first and does this share of the bolt.</summary>
    public const double ForkRange = 6, ForkShare = 0.5;

    /// <summary>No perk or item brings the bolts closer together than this.</summary>
    public const double MinInterval = 0.2;

    /// <summary>The storm gathers this long before its first bolt: wind, rain and a darkening sky first.</summary>
    public const double WindUp = 2;

    /// <summary>When the last storm ends its rain eases to light for this long before the old weather returns.</summary>
    public const double EaseSeconds = 4;

    public static double Seconds(StatSheet s) => Math.Max(1, s.Get(Duration));

    public static double Between(StatSheet s) => Math.Max(MinInterval, s.Get(Interval));

    public static int Forks(StatSheet s) => Math.Max(0, (int)Math.Round(s.Get(Fork)));

    /// <summary>
    /// Which enemy the next bolt strikes: <paramref name="struck"/> holds how often each enemy in the radius was struck so
    /// far; the least-struck wins, ties at random. -1 with nobody in the radius.
    /// </summary>
    public static int PickTarget(IReadOnlyList<int> struck, Rng rng)
    {
        if (struck.Count == 0) return -1;
        int least = struck.Min();
        var ties = new List<int>();
        for (int i = 0; i < struck.Count; i++)
            if (struck[i] == least) ties.Add(i);
        return rng.Pick(ties);
    }

    /// <summary>Where a bolt lands with nobody to strike, as an offset from the centre: anywhere in the radius, evenly over the area.</summary>
    public static (double X, double Z) GroundSpot(Rng rng, double radius)
    {
        double r = radius * Math.Sqrt(rng.NextDouble()), a = rng.NextDouble() * Math.PI * 2;
        return (Math.Cos(a) * r, Math.Sin(a) * r);
    }
}

/// <summary>
/// Who holds a storm (COS-221): the first hold takes a snapshot of the weather it found, the last release hands that snapshot
/// back to be restored. Casts that overlap extend the storm instead of each putting back a weather the other one made.
/// </summary>
public sealed class StormHold<T>
{
    private int _holds;
    private T? _found;

    public bool Held => _holds > 0;

    /// <summary>True for the first hold: the caller starts the storm (the snapshot was just taken).</summary>
    public bool Begin(Func<T> snapshot)
    {
        if (_holds++ > 0) return false;
        _found = snapshot();
        return true;
    }

    /// <summary>True when the last hold ends: the caller restores <paramref name="found"/>.</summary>
    public bool End(out T found)
    {
        found = _found!;
        if (_holds == 0 || --_holds > 0) return false;
        _found = default;
        return true;
    }

    /// <summary>Drops every hold at once (leaving the world, a reset). True when there was a storm to end.</summary>
    public bool Clear(out T found)
    {
        found = _found!;
        bool held = _holds > 0;
        _holds = 0;
        _found = default;
        return held;
    }
}
