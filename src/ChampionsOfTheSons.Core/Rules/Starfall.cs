using ChampionsOfTheSons.Core.Content;

namespace ChampionsOfTheSons.Core.Rules;

/// <summary>
/// Starfall (COS-220), this mod's own spell: a meteor lands on the aimed spot a few seconds after the cast. One hit that is
/// strongest in the middle, enemies thrown outward and set burning, then a field of burning ground. Damage, radius, fall time,
/// burn time and the shower count are <c>spell_starfall_*</c> player stats (the mastery perks change them); the rest is here.
/// </summary>
public static class StarfallRules
{
    public const string Damage = "spell_starfall_damage", Scaling = "spell_starfall_damage_scaling", Radius = "spell_starfall_radius",
        FallSeconds = "spell_starfall_fall_seconds", BurnSeconds = "spell_starfall_burn_seconds",
        BurnRadiusShare = "spell_starfall_burn_radius_share", Shower = "spell_starfall_shower";

    public const double AimRange = 60;

    /// <summary>Full damage inside this share of the radius; from there it falls in a line to <see cref="EdgeDamage"/> at the edge.</summary>
    public const double InnerShare = 0.4, EdgeDamage = 0.4;

    /// <summary>Metres an enemy at the centre is thrown outward; less toward the edge, by the same falloff as the damage.</summary>
    public const double Knockback = 6;

    /// <summary>The burn a struck enemy carries: this share of its hit per second.</summary>
    public const double IgniteFraction = 0.25, IgniteSeconds = 4;

    /// <summary>The burning ground: one tick per <see cref="BurnTick"/> s, each this share of a centre hit.</summary>
    public const double BurnTick = 1, BurnDamageShare = 0.05;

    /// <summary>No perk or item brings the fall below this: the mark has to be readable.</summary>
    public const double MinFallSeconds = 1;

    /// <summary>The meteor's path: it starts this high and comes in at this angle above the ground, from beyond the target
    /// and this far to the side of the caster's line, so the caster sees it and its trail the whole way down.</summary>
    public const double FallHeight = 150, FallAngleDegrees = 30, FallSideDegrees = 35;

    // Trailing Stars (mastery): small meteors after the big one.
    public const double ShowerFallSeconds = 0.6, ShowerInterval = 0.45, ShowerRadiusShare = 0.4, ShowerDamageShare = 0.3, ShowerSpread = 0.8;

    /// <summary>The share of the centre hit something <paramref name="distance"/> from the centre takes; 0 outside the radius.</summary>
    public static double Falloff(double distance, double radius)
    {
        if (radius <= 0 || distance > radius) return 0;
        double inner = radius * InnerShare;
        if (distance <= inner) return 1;
        return 1 - (1 - EdgeDamage) * (distance - inner) / (radius - inner);
    }

    public static double Fall(StatSheet s) => Math.Max(MinFallSeconds, s.Get(FallSeconds));

    public static int ShowerCount(StatSheet s) => Math.Max(0, (int)Math.Round(s.Get(Shower)));

    /// <summary>Where one small meteor lands, as an offset from the centre: anywhere within <see cref="ShowerSpread"/> of the radius, evenly over the area.</summary>
    public static (double X, double Z) ShowerPoint(Rng rng, double radius)
    {
        double r = radius * ShowerSpread * Math.Sqrt(rng.NextDouble()), a = rng.NextDouble() * Math.PI * 2;
        return (Math.Cos(a) * r, Math.Sin(a) * r);
    }
}
