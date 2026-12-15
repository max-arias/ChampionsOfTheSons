using System.Globalization;
using ChampionsOfTheSons.Core.Rules;

namespace ChampionsOfTheSons.Mod.UI;

internal readonly record struct SheetRow(string Id, string Label, string Value, bool Header = false, string Tip = "");

internal readonly record struct SheetSummary(int Level, double Xp, double Goal, int PerkPoints)
{
    public double Fraction => Goal <= 0 ? 0 : Math.Clamp(Xp / Goal, 0, 1);
}

/// <summary>The character sheet's content, resolved from the stat sheet. Row order and ids are fixed so the view can update text in place.</summary>
internal static class SheetData
{
    public static SheetSummary Summary(PlayerCharacter pc) =>
        new(pc.Progress.Level, pc.Progress.Xp, XpCurve.Goal(pc.Progress.Level), pc.Perks.AvailablePoints(pc.Progress));

    public static List<SheetRow> Build(PlayerCharacter pc)
    {
        var s = pc.Stats;
        var rows = new List<SheetRow>();

        void Header(string id, string label) => rows.Add(new SheetRow(id, UiText.T("ui.sheet." + id, label), "", true));
        // Tooltip text: ui.sheet.tip.<id> (English fallback below, with the live numbers appended where useful).
        // A tip with "{0}" gets tipArg filled in.
        void Row(string id, string label, string value, string tip, string live = "", string? tipArg = null)
        {
            string text = UiText.T("ui.sheet.tip." + id, tip);
            if (tipArg != null) text = string.Format(CultureInfo.InvariantCulture, text, tipArg);
            rows.Add(new SheetRow(id, UiText.T("ui.sheet." + id, label), value, false, text + live));
        }

        // COS-216: two summary numbers first, like COTF's ratings. DPS is for the drawn weapon (or a plain reference weapon).
        Header("ratings", "Ratings");
        var weaponType = WeaponTypes.Selected(pc);
        var weapon = pc.SelectedWeapon;
        double baseDamage = weaponType != null && weapon != null ? WeaponTypes.WeaponDamage(weaponType, weapon.Level, weapon.Rarity) : WeaponTypes.ReferenceTypeDamage;
        double swings = weaponType?.SwingSpeed is double sw && sw > 0 ? sw : 1;
        Row("dps", "Melee DPS", Int(Ratings.MeleeDps(s, baseDamage, swings)),
            "Expected melee damage per second with your selected weapon (or a plain one): its damage plus flat damage, crit chance times crit damage, the melee multiplier, attack speed and the weapon's swing speed. Before enemy armor.");
        Row("toughness", "Toughness", Int(Ratings.Toughness(s)),
            "How much enemy attack damage you can take from full health: max health through damage taken, armor and dodge.");

        Header("attributes", "Attributes");
        Row("strength", "Strength", Int(s.Get(StatIds.Strength)),
            live: Breakdown(s, StatIds.Strength, Int), tip:
            "Raises melee damage (1 + Strength × the melee bonus per point). Each level also adds attribute points.");
        Row("agility", "Agility", Int(s.Get(StatIds.Agility)),
            live: Breakdown(s, StatIds.Agility, Int), tip:
            "Raises ranged damage and max energy.");
        Row("vitality", "Vitality", Int(s.Get(StatIds.Vitality)),
            live: Breakdown(s, StatIds.Vitality, Int), tip:
            "Raises max health (base 100 + Vitality × health per point, then the max health multiplier).");
        Row("intelligence", "Intelligence", Int(s.Get(StatIds.Intelligence)),
            live: Breakdown(s, StatIds.Intelligence, Int), tip:
            "Raises spell damage and energy recovery.");

        Header("vitals", "Vitals");
        Row("max_health", "Max health", Int(Derived.MaxHealth(s)),
            "(100 + Vitality × health per point + flat bonuses) × max health multiplier.",
            live: PoolBreakdown(s, StatIds.Vitality, UiText.T("ui.sheet.vitality", "Vitality"), StatIds.MaxHealthFromVit, StatIds.MaxHealth, StatIds.MaxHealthMult, Derived.MaxHealth(s)));
        Row("max_energy", "Max energy", Int(Derived.MaxEnergy(s)),
            "(100 + Agility × energy per point + flat bonuses) × max energy multiplier. Spells spend it.",
            live: PoolBreakdown(s, StatIds.Agility, UiText.T("ui.sheet.agility", "Agility"), StatIds.MaxEnergyFromAgi, StatIds.MaxEnergy, StatIds.MaxEnergyMult, Derived.MaxEnergy(s)));
        Row("health_regen", "Health regen", Num(Derived.HealthRegenPerSecond(s, 0), 1) + "/s",
            "(0.25% of max health + flat regen) × regen rate × recovery multiplier, on top of the game's own regeneration.");
        double energyFlat = s.Get(CombatStatIds.StaminaPerSecond) + s.Get(CombatStatIds.EnergyPerSecond);
        Row("energy_regen", "Energy regen", Pct(Derived.EnergyRecoveryMultiplier(s) / 2 - 1, 0, signed: true),
            "Change in how fast energy refills: Intelligence × energy per Intelligence × recovery multiplier × regen rate. Flat bonus: {0}/s.",
            tipArg: Num(energyFlat, 1));
        Row("energy_on_hit", "Energy on hit", Num(s.Get(StatIds.EnergyOnHit), 1),
            "Energy you get back every time one of your hits lands (melee hits also give stamina back).",
            live: Breakdown(s, StatIds.EnergyOnHit, v => Num(v, 1)));
        double shield = Followups.FollowupsFeature.Shield.Amount;
        Row("shield", "Shield", Int(shield),
            "Absorbs damage before your health: the dodge shield from perks.");

        Header("offense", "Offense");
        Row("melee_damage", "Melee damage", Mult(Derived.MeleeMultiplier(s)),
            "All-damage × melee bonus × (1 + Strength × melee damage per Strength). Multiplies the weapon's base damage.",
            live: DamageBreakdown(s, StatIds.MeleeIncreasedDmg, StatIds.Strength, UiText.T("ui.sheet.strength", "Strength"), StatIds.MeleeDmgFromStr, Derived.MeleeMultiplier(s)));
        Row("ranged_damage", "Ranged damage", Mult(Derived.RangedMultiplier(s)),
            "All-damage × ranged bonus × (1 + Agility × ranged damage per Agility). Bows, guns and thrown weapons.",
            live: DamageBreakdown(s, StatIds.RangedIncreasedDmg, StatIds.Agility, UiText.T("ui.sheet.agility", "Agility"), StatIds.RangedDmgFromAgi, Derived.RangedMultiplier(s)));
        Row("spell_damage", "Spell damage", Mult(Derived.SpellMultiplier(s)),
            "All-damage × spell bonus × (1 + Intelligence × spell damage per Intelligence).",
            live: DamageBreakdown(s, StatIds.SpellIncreasedDmg, StatIds.Intelligence, UiText.T("ui.sheet.intelligence", "Intelligence"), StatIds.SpellDmgFromInt, Derived.SpellMultiplier(s)));
        Row("crit_chance", "Crit chance", Pct(s.Get(StatIds.CritChance), 1),
            "Chance that a hit is a critical hit.",
            live: Breakdown(s, StatIds.CritChance, v => Pct(v, 1)));
        Row("crit_damage", "Crit damage", Pct(s.Get(StatIds.CritDamage), 0, signed: true),
            "Extra damage a critical hit deals on top of the normal hit.",
            live: Breakdown(s, StatIds.CritDamage, v => Pct(v, 0)));
        Row("attack_speed", "Attack speed", Pct(s.Get(StatIds.AttackSpeed) - 1, 0, signed: true),
            "Change in how fast you swing and shoot.",
            live: Breakdown(s, StatIds.AttackSpeed, v => Pct(v, 0)));
        Row("armor_piercing", "Armor piercing", Int(Derived.MeleeArmorPierce(s)),
            "Flat armor your melee hits ignore on the target (ranged hits: {0}).", tipArg: Int(Derived.RangedArmorPierce(s)),
            live: Breakdown(s, StatIds.MeleeArmorPiercing, Int));
        Row("health_on_hit", "Health on hit", Num(s.Get(StatIds.HealthOnHit), 1),
            "Health you recover every time one of your hits lands.",
            live: Breakdown(s, StatIds.HealthOnHit, v => Num(v, 1)));
        Row("melee_flat", "Melee flat damage", Signed(s.Get(StatIds.MeleeFlatDmg)),
            "Added to the weapon's base damage before the melee multiplier.",
            live: Breakdown(s, StatIds.MeleeFlatDmg, v => Num(v, 1)));
        Row("ranged_flat", "Ranged flat damage", Signed(s.Get(StatIds.RangedFlatDmg)),
            "Added to each projectile's base damage before the ranged multiplier.",
            live: Breakdown(s, StatIds.RangedFlatDmg, v => Num(v, 1)));
        Row("spell_flat", "Spell flat damage", Signed(s.Get(StatIds.SpellFlatDmg)),
            "Spells scale with this: most deal base + a multiple of it, before the spell multiplier.",
            live: Breakdown(s, StatIds.SpellFlatDmg, v => Num(v, 1)));
        Row("fire_damage", "Fire damage", Pct(s.Get(StatIds.FireDamage), 0),
            "Extra damage dealt as burning, as a share of the hit, to enemies you set on fire.");
        Row("bleed_chance", "Bleed chance", Pct(s.Get(StatIds.ChanceToBleed), 0),
            "Chance a hit makes the enemy bleed: damage over time.");
        Row("weaken_chance", "Weaken chance", Pct(s.Get(StatIds.ChanceToWeaken), 0),
            "Chance a hit weakens the enemy: it takes more damage for a while.");
        Row("slow_chance", "Slow chance", Pct(s.Get(StatIds.ChanceToSlow), 0),
            "Chance a hit slows the enemy for a while.");

        Header("ranged", "Ranged");
        Row("headshot", "Headshot damage", Mult(s.Get(StatIds.HeadShotDamage)),
            "Multiplies a ranged hit to the head.");
        Row("projectile_speed", "Projectile speed", Pct(s.Get(CombatStatIds.ProjectileSpeed) - 1, 0, signed: true),
            "Change in how fast your arrows and bolts fly.");
        Row("projectile_size", "Projectile size", Pct(s.Get(CombatStatIds.ProjectileSize) - 1, 0, signed: true),
            "Change in the size of your projectiles: bigger ones hit more easily.");
        Row("pierce", "Pierce", Pct(Math.Clamp(s.Get(StatIds.PierceChance), 0, 1), 0),
            "How well your projectiles punch through what they hit.");
        Row("explosion_damage", "Explosion damage", Pct(s.Get(CombatStatIds.ExplosionDamage), 0, signed: true),
            "Extra damage of explosives and thrown hits (shared with your party in co-op).");

        Header("magic", "Magic");
        Row("spell_cost", "Spell cost", Pct(s.Get(StatIds.SpellCost) - 1, 0, signed: true),
            "Change in the energy every spell costs.",
            live: Breakdown(s, StatIds.SpellCost, v => Pct(v, 0)));
        double cdTime = s.Get(StatIds.Cooldown) / Math.Max(0.0001, s.Get(StatIds.CooldownRate));
        Row("cooldown", "Cooldowns", Pct(cdTime - 1, 0, signed: true),
            "Change in how long spells take to be ready again: cooldown multiplier ÷ cooldown rate.");

        Header("defense", "Defense");
        double armor = s.Get(StatIds.Armor);
        double taken = s.Get(StatIds.AllDamageTaken);
        Row("armor", "Armor", Int(armor),
            "Physical damage reduction from armor = (armor ÷ (armor + 500))², so each point is worth less than the last.",
            "\n" + Pct(ArmorMath.Reduction(armor), 1) + " from armor alone." + Breakdown(s, StatIds.Armor, Int));
        Row("physical_reduction", "Physical reduction", Pct(1 - taken * (1 - ArmorMath.Reduction(armor)), 1),
            "1 − damage taken multiplier × (1 − armor reduction). What you do not take from physical hits.");
        Row("magic_reduction", "Magic reduction", Pct(1 - taken * s.Get(StatIds.MagicDamageTaken), 1),
            "1 − damage taken multiplier × magic damage taken multiplier. Armor does not apply to magic.");
        Row("dodge", "Dodge", Pct(1 - s.Get(StatIds.GetHitChance), 1),
            "Chance that an incoming hit misses you completely.");
        Row("block", "Damage block", Num(s.Get(StatIds.Block), 1),
            "Flat damage removed from every physical hit an enemy lands on you, after armor. Always on, not tied to blocking with a weapon.",
            live: Breakdown(s, StatIds.Block, v => Num(v, 1)));
        // COS-248: the damage actually reflected (flat + per Strength/Vitality, times the multipliers), not the flat stat alone.
        Row("thorns", "Thorns", Num(PlayerHitEffects.Thorns(s), 1),
            "Damage reflected to the enemy that hits you in melee.");
        Row("fire_resist", "Fire resistance", Pct(1 - s.Get(StatIds.FireDamageTaken), 0, signed: true),
            "Less damage from burning and fire.");

        Header("utility", "Utility");
        Row("magic_find", "Magic find", Pct(s.Get(StatIds.MagicFind) - 1, 0, signed: true),
            "Raises the rarity of items that drop.",
            live: Breakdown(s, StatIds.MagicFind, v => Pct(v, 0)));
        Row("xp_gain", "XP gain", Pct(s.Get(StatIds.ExpGain) - 1, 0, signed: true),
            "Multiplies all XP you receive.",
            live: Breakdown(s, StatIds.ExpGain, v => Pct(v, 0)));
        Row("move_speed", "Movement speed", Pct(s.Get(StatIds.MovementSpeed) - 1, 0, signed: true),
            "Change in how fast you walk and run.",
            live: Breakdown(s, StatIds.MovementSpeed, v => Pct(v, 0)));
        Row("massacre_time", "Massacre duration", Num(s.Get(StatIds.MaxMassacreTime), 0) + "s",
            "How long a kill streak lasts after a kill (longest wait). Each kill adds {0}s; the banked XP pays out when it runs out.",
            tipArg: Num(s.Get(StatIds.TimeBonusPerKill), 1));
        Row("jump", "Jump", Pct(s.Get(StatIds.JumpPower) - 1, 0, signed: true),
            "Change in how high you jump.");

        // COS-97: carry bonuses and daily items, only when the player has any.
        var carry = UtilityPerks.Totals(pc.Perks, UtilityKind.Capacity);
        foreach (var (name, amount) in ItemCarry.Totals(pc.Inventory.Equipped.Select(kv => kv.Value)))
            carry[name] = carry.GetValueOrDefault(name) + amount;
        foreach (var (name, amount) in ItemCarry.FromStrength(pc.Attributes.Get(StatIds.Strength)))
            carry[name] = carry.GetValueOrDefault(name) + amount;
        var daily = UtilityPerks.Totals(pc.Perks, UtilityKind.DailyGrant);
        if (carry.Count > 0 || daily.Count > 0)
        {
            Header("carry", "Carrying");
            foreach (var (name, amount) in carry.OrderBy(kv => kv.Key))
                Row("carry." + name, ItemLabel(name), "+" + amount.ToString(CultureInfo.InvariantCulture),
                    "Carry limit raised by your perks and worn items.");
            foreach (var (name, amount) in daily.OrderBy(kv => kv.Key))
                Row("daily." + name, ItemLabel(name), amount.ToString(CultureInfo.InvariantCulture) + " " + UiText.T("ui.sheet.per_day", "a day"),
                    "Given to you at the start of every in-game day, up to the carry limit.");
        }

        // COS-77: every player sees the world's difficulty (a client has it from the host).
        Header("world", "World");
        var rules = WorldState.Rules;
        Row("game_difficulty", "Game difficulty", HostRules.HostSettingsPanel.GameDifficultyText(rules.GameDifficulty),
            "Set by the game's own difficulty: it adds enemy levels and elites on top of the players' level.");
        Row("extra_levels", "Extra enemy levels", "+" + rules.ExtraEnemyLevels.ToString(CultureInfo.InvariantCulture),
            "Levels the host added to every enemy.");
        return rows;
    }

    /// <summary>COS-81: the party list for the Character page in co-op: every player's level and magic find, and the team
    /// magic find the host rolls drops with. Empty outside co-op.</summary>
    public static string PartyText(string headHex, string faintHex)
    {
        if (!Net.CoopSession.Active) return "";
        var sb = new System.Text.StringBuilder();
        sb.Append($"\n\n<color={headHex}><b>{UiText.T("ui.coop.party", "Party").ToUpperInvariant()}</b></color>");
        string lv = UiText.T("ui.hud.level", "Lv");
        string mfLabel = UiText.T("ui.sheet.magic_find", "Magic find");
        void Line(string name, int level, double mf) =>
            sb.Append($"\n{name}  <b>{lv} {level}</b>  <color={faintHex}>{mfLabel} {Pct(mf - 1, 0, signed: true)}</color>");
        Line(Net.CoopParty.LocalName, PlayerState.Character.Progress.Level, Net.CoopParty.LocalMagicFind);
        double team = Net.CoopParty.LocalMagicFind;
        foreach (var m in Net.CoopParty.Others)
        {
            Line(m.Name, m.Level, m.MagicFind);
            team += m.MagicFind > 0 ? m.MagicFind : 1;
        }
        sb.Append($"\n<color={faintHex}>{UiText.T("ui.coop.team_magic_find", "Team magic find (drops)")}: {Pct(team - 1, 0, signed: true)}</color>");
        return sb.ToString();
    }

    /// <summary>
    /// Splits the rows into pages of at most <paramref name="perPage"/> rows, keeping each section (a header and its rows)
    /// on one page unless the section alone is longer than a page.
    /// </summary>
    public static List<List<SheetRow>> Paginate(List<SheetRow> rows, int perPage)
    {
        var pages = new List<List<SheetRow>> { new() };
        int i = 0;
        while (i < rows.Count)
        {
            int end = i + 1;
            while (end < rows.Count && !rows[end].Header) end++;
            var section = rows.GetRange(i, end - i);
            var page = pages[^1];
            if (page.Count > 0 && page.Count + section.Count > perPage) pages.Add(page = new List<SheetRow>());
            foreach (var r in section)
            {
                if (page.Count >= perPage) pages.Add(page = new List<SheetRow>());
                page.Add(r);
            }
            i = end;
        }
        return pages;
    }

    /// <summary>A game item keyword ("TimeBomb") as words ("Time Bomb").</summary>
    private static string ItemLabel(string keyword) => System.Text.RegularExpressions.Regex.Replace(keyword, "(?<=[a-z])(?=[A-Z0-9])", " ");

    private static string Signed(double v) => (v > 0 ? "+" : "") + Num(v, 1);

    // ---------------------------------------------------------------- COS-254: base + modifiers = total

    private static string Part(string key, string fallback) => UiText.T("ui.sheetparts." + key, fallback);

    private static string GroupName(StatGroup g) => g switch
    {
        StatGroup.Attributes => Part("attributes", "Attributes"),
        StatGroup.Gear => Part("gear", "Gear"),
        StatGroup.Sets => Part("sets", "Set bonuses"),
        StatGroup.Perks => Part("perks", "Perks"),
        _ => Part("effects", "Effects"),
    };

    /// <summary>A stat's tooltip breakdown: its base, what each group (gear, perks, ...) adds or multiplies, and the total.
    /// <paramref name="fmt"/> formats a value of the stat (added amounts get a sign). Empty when nothing changes the stat.</summary>
    internal static string Breakdown(StatSheet s, string statId, Func<double, string> fmt)
    {
        var (def, defMult, parts) = s.Breakdown(statId);
        if (parts.Count == 0) return "";
        var sb = new System.Text.StringBuilder("\n");
        sb.Append($"\n{Part("base", "Base")}: {fmt(def * defMult)}");
        foreach (var p in parts)
        {
            sb.Append($"\n{GroupName(p.Group)}:");
            if (p.Add != 0) sb.Append(' ').Append(p.Add > 0 ? "+" : "").Append(fmt(p.Add * defMult));
            if (Math.Abs(p.Mult - 1) > 1e-9) sb.Append(' ').Append(Mult(p.Mult));
        }
        sb.Append($"\n<b>{Part("total", "Total")}: {fmt(s.Get(statId))}</b>");
        return sb.ToString();
    }

    /// <summary>A pool (max health, max energy): base 100, the attribute's share, flat bonuses, the multiplier, the total.</summary>
    private static string PoolBreakdown(StatSheet s, string attr, string attrLabel, string perPoint, string flat, string mult, double total)
    {
        double a = s.Get(attr), per = s.Get(perPoint), m = s.Get(mult);
        var sb = new System.Text.StringBuilder("\n");
        sb.Append($"\n{Part("base", "Base")}: 100");
        if (a * per != 0) sb.Append($"\n{attrLabel} {Int(a)} × {Num(per, 2)}: +{Int(a * per)}");
        foreach (var p in s.Breakdown(flat).Parts)
            if (p.Add != 0) sb.Append($"\n{GroupName(p.Group)}: {(p.Add > 0 ? "+" : "")}{Int(p.Add)}");
        if (Math.Abs(m - 1) > 1e-9) sb.Append($"\n{Part("multiplier", "Multiplier")}: {Mult(m)}");
        sb.Append($"\n<b>{Part("total", "Total")}: {Int(total)}</b>");
        return sb.ToString();
    }

    /// <summary>A damage multiplier: all damage × the kind's bonus × (1 + attribute × per point), each shown, then the total.</summary>
    private static string DamageBreakdown(StatSheet s, string bonus, string attr, string attrLabel, string perPoint, double total)
    {
        double all = s.Get(StatIds.AllDamage), kind = s.Get(bonus), a = s.Get(attr), per = s.Get(perPoint);
        var sb = new System.Text.StringBuilder("\n");
        sb.Append($"\n{UiText.T("ui.sheetparts.all_damage", "All damage")}: {Mult(all)}");
        sb.Append($"\n{Part("bonus", "Bonus")}: {Mult(kind)}");
        sb.Append($"\n{attrLabel} {Int(a)} × {Pct(per, 1)}: {Mult(1 + a * per)}");
        sb.Append($"\n<b>{Part("total", "Total")}: {Mult(total)}</b>");
        return sb.ToString();
    }

    private static string Int(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>Fixed digits with trailing zeros trimmed ("12.50" -> "12.5", "10.0" -> "10").</summary>
    private static string Num(double v, int digits)
    {
        var s = v.ToString("F" + digits, CultureInfo.InvariantCulture);
        return s.Contains('.') ? s.TrimEnd('0').TrimEnd('.') : s;
    }

    private static string Mult(double v) => "×" + v.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Pct(double fraction, int digits, bool signed = false) => UiText.Number(fraction, true, digits, signed);
}
