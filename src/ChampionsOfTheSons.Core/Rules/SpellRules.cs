using ChampionsOfTheSons.Core.Content;

namespace ChampionsOfTheSons.Core.Rules;

/// <summary>
/// Numbers and rules of the 12 spells besides Blink. Most numbers are player stats named <c>spell_*</c> (the original values,
/// so perks can change them); the ones listed here are this mod's own and documented in docs/mechanics.md.
/// </summary>
public static class SpellTuning
{
    // Own numbers (the original spell text is not available) ---------------------------------------------------------
    public const double GoldenSkinDuration = 20, GoldenSkinArmor = 250, GoldenSkinDamageTaken = 0.75;
    public const double PortalMaxRange = 40, PortalReenterLock = 1.5, PortalRadius = 1.5;
    public const double FireboltDamage = 30, FireboltBurnSeconds = 4, FireboltBurnFraction = 0.25, ProjectileSpeed = 40;
    /// <summary>Firebolt explodes where it ends (COS-213): everything else within the radius takes this share of the bolt's hit.</summary>
    public const double FireboltExplosionRadius = 3, FireboltExplosionShare = 0.5;
    public const double SeekingArrowDamage = 30, SeekingArrowScaling = 1, SeekingArrowSpeed = 30, SeekingArrowRange = 40;
    public const double BlackFlameRadius = 6, BlackFlameDamage = 8, BlackFlameTick = 1;
    public const double BlackHoleTick = 1, BlackHolePullDivisor = 5, BlackHoleCatchSeconds = 2;

    /// <summary>Black Hole: share of the catch radius that pulls and breaks the world (trees, loose bodies); enemies use the full radius. A whole radius of felled, pulled trunks lagged (Max, 2026-11-28).</summary>
    public const double BlackHoleWorldReach = 0.6;
    // Heal: 10% of max health per second, so the base 10 s dome fills the player from empty to full (Max, 2026-11-24, COS-213).
    public const double HealingDomeRadius = 8, HealingDomeHealFraction = 0.1, HealingDomeBuffSeconds = 1;
    public const double SnapFreezeDamage = 40;
    /// <summary>Starter element bolts (Max 2026-12-13: one attack spell of each element before level 10). Spark: a lightning bolt
    /// that jumps once to the nearest other enemy for a share of its hit. Frost Shard: a cold bolt that slows. Arcane Dart: a
    /// piercing magic bolt.</summary>
    public const double SparkDamage = 22, SparkScaling = 1, SparkJumpRange = 8, SparkJumpShare = 0.6;
    public const double FrostShardDamage = 26, FrostShardScaling = 1.1, FrostShardSlow = 0.5, FrostShardSlowSeconds = 3;
    public const double ArcaneDartDamage = 20, ArcaneDartScaling = 1, ArcaneDartRange = 60, ArcaneDartSpeed = 55;
    public const double BallLightningRadius = 7, BallLightningSeconds = 10, BallLightningSpeed = 6, BallLightningTick = 1, BallLightningShare = 0.1;
    /// <summary>The Hung Quiver's free arcane arrow (the Magic Arrow spell is cut; the quiver keeps its bolt).</summary>
    public const double ArcaneArrowDamage = 60, ArcaneArrowScaling = 4.2, ArcaneArrowRange = 70, ArcaneArrowSpeed = 70;
    public const double MultishotInterval = 0.75, MultishotRange = 30, MultishotDamage = 15, MultishotScaling = 1;

    // Weapon-linked spells (COS-84): this mod's own numbers where the stand-ins had none --------------------------------
    /// <summary>Portal: a first gate waits this long for the second cast.</summary>
    public const double PortalPendingSeconds = 120;
    /// <summary>Multishot: energy per shot is <c>base x extra^1.5</c>; the extra arrows fan out this many degrees apart.</summary>
    public const double MultishotShotEnergy = 5, MultishotShotExponent = 1.5, MultishotSpreadDegrees = 4;
    /// <summary>Black Flame: seconds a weapon hit's burn lasts, the chance an arrow ignites (melee always).</summary>
    public const double BlackFlameBurnSeconds = 5;
    /// <summary>Seeking Arrow: ranged damage factor while a mark is up; the armed mark waits this long.</summary>
    public const double SeekingRangedMult = 0.9, ArrowChargeSeconds = 30;

    // Buff modifiers -------------------------------------------------------------------------------------------------

    /// <summary>Healing Dome perks for a player inside: all damage up by <c>spell_healing_dome_damage_increase</c>, damage taken down by
    /// <c>spell_healing_dome_damage_resistance</c>; empty without them. (The immunity perk is two timed buffs, see the spell.)</summary>
    public static StatModifier[] HealingDomeBoost(StatSheet s)
    {
        var mods = new List<StatModifier>();
        double up = s.Get("spell_healing_dome_damage_increase"), resist = s.Get("spell_healing_dome_damage_resistance");
        if (up > 0) mods.Add(new StatModifier(StatIds.AllDamage, EffectOp.Mult, 1 + up));
        if (resist > 0) mods.Add(new StatModifier(StatIds.AllDamageTaken, EffectOp.Mult, Math.Max(0, 1 - resist)));
        return mods.ToArray();
    }

    /// <summary>Black Hole: how far from its centre an enemy gets caught, <paramref name="elapsed"/> seconds after the cast (grows from 0 to the radius over <see cref="BlackHoleCatchSeconds"/>).</summary>
    public static double BlackHoleCatchRadius(double radius, double elapsed) => radius * Math.Clamp(elapsed / BlackHoleCatchSeconds, 0, 1);

    public static StatModifier[] GoldenSkin(StatSheet s)
    {
        var mods = new List<StatModifier>
        {
            new(StatIds.Armor, EffectOp.Add, GoldenSkinArmor),
            new(StatIds.AllDamageTaken, EffectOp.Mult, GoldenSkinDamageTaken),
        };
        // Golden Resolve (perk or the gold set, COS-105 wave: dead stats get a use): gold halves the damage taken on top.
        if (s.IsOn(GoldenResolve)) mods.Add(new StatModifier(StatIds.AllDamageTaken, EffectOp.Mult, GoldenResolveDamageTaken));
        return mods.ToArray();
    }

    public const string GoldenResolve = "perk_golden_resolve",
        MultishotCount = "perk_multishot_projectile_count", MultishotPenalty = "perk_multishot_damage_pennalty",
        DebuffResistance = "debuff_resistance";
    public const double GoldenResolveDamageTaken = 0.5, MaxDebuffResistance = 0.75;

    /// <summary>Multishot: arrows per volley (<c>perk_multishot_projectile_count</c>, 1 without perks or items).</summary>
    public static int MultishotShots(StatSheet s) => Math.Max(1, (int)Math.Round(s.Get(MultishotCount)));

    /// <summary>Multishot: the i-th arrow of a volley (0 = first) deals the penalty to the i-th power (×0.75, ×0.56, ...).</summary>
    public static double MultishotCopyDamage(StatSheet s, int i)
    {
        double penalty = s.Get(MultishotPenalty);
        return Math.Pow(penalty > 0 ? Math.Min(1, penalty) : 0.75, i);
    }

    /// <summary>Multishot: extra arrows per shot, at least one: the count stat's volley minus the first arrow, plus the bracers' four.</summary>
    public static int MultishotExtras(StatSheet s) =>
        Math.Max(1, MultishotShots(s) - 1) + (s.IsOn(UniqueFlagIds.Sora) ? UniqueTuning.SoraExtraProjectiles : 0);

    /// <summary>Multishot: energy one shot with <paramref name="extras"/> extra arrows costs (the bracers make it cheaper).</summary>
    public static double MultishotShotCost(StatSheet s, int extras) =>
        MultishotShotEnergy * Math.Pow(Math.Max(0, extras), MultishotShotExponent) * (s.IsOn(UniqueFlagIds.Sora) ? UniqueTuning.SoraCostScale : 1);

    /// <summary>Black Flame: burn per second a weapon hit sets: <c>(8 x Netherflame + flat x scaling) x spell multiplier</c>.</summary>
    public static double BlackFlameBurn(StatSheet s, bool nether) =>
        (BlackFlameDamage * (nether ? PerkTuning.NetherflameDamage : 1) + s.Get(StatIds.SpellFlatDmg) * s.Get("spell_black_flame_damage_scaling"))
        * Derived.SpellMultiplier(s);

    /// <summary>Black Flame: chance a weapon hit ignites (melee always, arrows half the time).</summary>
    /// <summary>Black Flame's damage per tick to each enemy in its radius, before spell damage scaling (COS-171).</summary>
    public static double BlackFlameTickDamage(bool nether) => BlackFlameDamage * (nether ? PerkTuning.NetherflameDamage : 1);

    /// <summary>Seeking Arrow's bolt: Head Hunting (perk, <c>spell_seeking_arrow_head_damage</c>) adds its share to every hit.</summary>
    public static OutgoingHit SeekingArrowHit(OutgoingHit hit, StatSheet s) =>
        hit with { Amount = hit.Amount * (1 + s.Get("spell_seeking_arrow_damage_bonus")) * (1 + Math.Max(0, s.Get("spell_seeking_arrow_head_damage"))) };

    /// <summary>Seeking Arrow: the factor on a headshot while a mark is up (<c>spell_seeking_arrow_head_damage</c>, at most 1).</summary>
    public static double SeekingHeadMult(StatSheet s) => Math.Clamp(s.Get("spell_seeking_arrow_head_damage"), 0, 1);

    /// <summary>Debuff resistance (a fraction, the gold set gives 0.25) shortens slows, stuns and poison on the player, at most by 75%.</summary>
    public static double DebuffSeconds(StatSheet s, double seconds) => seconds * (1 - Math.Clamp(s.Get(DebuffResistance), 0, MaxDebuffResistance));

    public static StatModifier[] Speed(double mult) => new[] { new StatModifier(StatIds.MovementSpeed, EffectOp.Mult, mult) };

    // Damage ---------------------------------------------------------------------------------------------------------

    /// <summary>A spell hit: (base + spellFlat × scaling) × spell multiplier, magic damage.</summary>
    /// <summary>COS-183 (Max: spells were barely denting enemies of the player's level): every spell's base damage is multiplied by how
    /// much tougher a normal enemy of the caster's level is than one of level 1, so a spell keeps its level-1 share of a same-level
    /// enemy's health at every level. Spell-damage gear and Intelligence add on top.</summary>
    public static double SpellLevelScale(int level) => EnemyScaler.HealthCurve.At(Math.Max(1, level)) / EnemyScaler.HealthCurve.At(1);

    public static OutgoingHit Hit(StatSheet s, double baseDamage, double scaling, Rng rng, bool canCrit = false) =>
        PlayerAttack.Spell(s, baseDamage, scaling, rng, canCrit);

    /// <summary>Health per second the Healing Dome gives to a player standing in it.</summary>
    public static double HealingDomeHeal(double maxHealth, StatSheet s) => maxHealth * HealingDomeHealFraction * s.Get(StatIds.AllRecoveryMult);

    /// <summary>Energy per second the Healing Dome gives with Humming Ground (<c>spell_healing_dome_reg_energy</c>): the heal's share of max energy.</summary>
    public static double HealingDomeEnergy(double maxEnergy, StatSheet s) =>
        s.IsOn("spell_healing_dome_reg_energy") ? maxEnergy * HealingDomeHealFraction * s.Get(StatIds.AllRecoveryMult) : 0;

    /// <summary>Ball Lightning: each zap does a tenth of (<c>spell_ball_lightning_damage</c> + flat × scaling).</summary>
    public static OutgoingHit BallLightningZap(StatSheet s, Rng rng) =>
        PlayerAttack.Spell(s, s.Get("spell_ball_lightning_damage") * BallLightningShare, s.Get("spell_ball_lightning_damage_scaling") * BallLightningShare, rng,
            canCrit: s.IsOn("spell_ball_lightning_crit"));
}
