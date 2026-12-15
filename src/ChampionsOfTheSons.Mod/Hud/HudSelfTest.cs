using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Bridge;
using Sons.Ai.Vail;

namespace ChampionsOfTheSons.Mod.Hud;

/// <summary>HUD checks: nameplates, damage numbers, massacre counter and payout, level-up notice. Screenshots need the windowed run.</summary>
internal static class HudSelfTest
{
    private static HudFeature Hud => HudFeature.Instance!;
    private static PlayerCharacter Pc => PlayerState.Character;

    private static VailActor? _a, _b, _elite;
    private static readonly List<VailActor> Victims = new();
    private static int _numbersBefore;

    private const float T0 = 20f;

    public static void Register()
    {
        SelfTest.Add(T0, "hud: spawn", Spawn);
        // COS-230: the world owner loads its enemies before OnGameStart wipes the tracked list; they must come back without an added event.
        SelfTest.Add(T0 + 1f, "hud: forget tracked enemies (as at game start)", () => Hud.Plates.Clear());
        SelfTest.Add(T0 + 2.5f, "hud: nameplates", Plates);
        SelfTest.Add(T0 + 3f, "hud: hit", Hit);
        SelfTest.Add(T0 + 4f, "hud: numbers + health", Numbers);
        SelfTest.Add(T0 + 4.1f, "hud: shot nameplates", () => TestKit.Screenshot("hud-01-nameplates"));
        SelfTest.Add(T0 + 5f, "hud: toggles", Toggles);
        SelfTest.Add(T0 + 6f, "hud: massacre kills", KillStreak);
        SelfTest.Add(T0 + 8f, "hud: massacre counter", MassacreCounter);
        SelfTest.Add(T0 + 8.1f, "hud: shot massacre", () => TestKit.Screenshot("hud-02-massacre"));
        SelfTest.Add(T0 + 9f, "hud: level up + payout", LevelUpAndPayout);
        SelfTest.Add(T0 + 10f, "hud: notices", Notices);
        SelfTest.Add(T0 + 10.05f, "hud: lift xp bar", () => Hud.Progress.LiftXpBar(200));
        SelfTest.Add(T0 + 10.1f, "hud: shot notices", () => TestKit.Screenshot("hud-03-notices"));
        SelfTest.Add(T0 + 11f, "hud: cleanup", () =>
        {
            Hud.Progress.LiftXpBar(6);
            Cleanup();
        });
        SelfTest.Add(T0 + 11.3f, "hud: vitals, slot states, merged numbers", HudGaps);
        SelfTest.Add(T0 + 11.6f, "hud: shot slot states", () => TestKit.Screenshot("hud-06-slots"));
        // COS-251: current / max health and energy beside the game's vitals arcs.
        SelfTest.Add(T0 + 11.7f, "hud: vitals numbers", () =>
        {
            var v = Hud.Vitals;
            var health = TheForest.Utils.LocalPlayer.Vitals?.Health;
            string want = health != null ? $"{HudKit.Grouped(health._currentValue)} / {HudKit.Grouped(health.GetMax())}" : "?";
            SelfTest.Log($"hud: vitals numbers '{v.HealthText}' at {v.HealthScreen}, '{v.EnergyText}' at {v.EnergyScreen}, screen {UnityEngine.Screen.width}x{UnityEngine.Screen.height}; {v.Why}");
            SelfTest.Check("hud: health shows current / max beside the game's arcs", v.Placed && v.HealthText == want, $"'{v.HealthText}', wanted '{want}', placed {v.Placed}");
            SelfTest.Check("hud: energy shows current / max", v.EnergyText.Contains(" / "), v.EnergyText);
            TestKit.Screenshot("hud-07-vitals");
        });
        SelfTest.Add(T0 + 11.8f, "hud: hide the whole HUD", () => Config.ShowHud.Value = false);
        SelfTest.Add(T0 + 12.3f, "hud: hidden", HudHidden);
        SelfTest.Add(T0 + 13f, "hud: character sheet rows and tips", SheetTips);
        SelfTest.Add(T0 + 15f, "hud: spawn a cluster of 10", SpawnCluster);
        SelfTest.Add(T0 + 18f, "hud: clustered plates readable", ClusterPlates);
        SelfTest.Add(T0 + 18.1f, "hud: shot cluster", () => TestKit.Screenshot("hud-05-cluster"));
        SelfTest.Add(T0 + 19f, "hud: cluster cleanup", () =>
        {
            foreach (var v in Cluster)
                if (v != null && !v.IsDead()) TestKit.Kill(v);
            Cluster.Clear();
            Pc.Massacre.Reset();
        });
    }

    private static readonly List<VailActor> Cluster = new();

    /// <summary>Ten cannibals within a few metres: seven plain (no elites) and three Hell elites limited to passive affixes,
    /// so the affix line limit is exercised without active abilities firing at the player.</summary>
    private static void SpawnCluster()
    {
        var passive = new[] { EnemyAbility.Steadfast, EnemyAbility.EliteSteadfast, EnemyAbility.BossSteadfast, EnemyAbility.ExtraHealth,
            EnemyAbility.ExtraDamage, EnemyAbility.Juggernaut, EnemyAbility.Undead, EnemyAbility.RainEmpowerment };
        var plain = WorldState.Rules with { AllowElites = false };
        var elites = WorldState.Rules with
        {
            PartyLevelOverride = Difficulties.Hell.BaseLevelMin,
            DisabledAbilities = Enum.GetValues<EnemyAbility>().Where(a => !passive.Contains(a)).ToArray(),
        };
        for (int i = 0; i < 10; i++)
        {
            float d = 8 + (i % 3) * 1.2f, side = (i - 4.5f) * 0.9f;
            var v = TestKit.Spawn(VailActorTypeId.Carl, d, side, i < 3 ? elites : plain);
            if (v != null) Cluster.Add(v);
        }
        SelfTest.Check("hud: cluster spawned", Cluster.Count == 10, Cluster.Count.ToString());
    }

    private static void ClusterPlates()
    {
        int shown = Hud.Plates.Visible, overlaps = Hud.Plates.OverlappingPairs(), affixes = Hud.Plates.AffixLinesShown;
        SelfTest.Log($"hud: cluster plates shown {shown}, overlapping pairs {overlaps}, affix lines {affixes}");
        SelfTest.Check("hud: cluster shows plates, at most the cap (COS-54)", shown > 0 && shown <= Nameplates.MaxPlates, shown.ToString());
        SelfTest.Check("hud: no two cluster plates overlap (COS-54)", overlaps == 0, overlaps.ToString());
        SelfTest.Check("hud: affix lines only on the top plates (COS-54)", affixes <= Nameplates.MaxAffixLines, affixes.ToString());
    }

    private static void Spawn()
    {
        var hell = WorldState.Rules with { PartyLevelOverride = Difficulties.Hell.BaseLevelMin, ForcedTier = EnemyTier.Elite }; // an Elite keeps its plate (a Boss gets the boss bar instead)
        var plain = WorldState.Rules with { AllowElites = false }; // COS-112: _a and _b must never roll a tier or affixes
        TestKit.LookLevel(); // COS-175
        _a = TestKit.Spawn(VailActorTypeId.Carl, 7, -2.5f, plain, inView: true);
        _b = TestKit.Spawn(VailActorTypeId.Carl, 9, 2.5f, plain, inView: true);
        _elite = TestKit.Spawn(VailActorTypeId.Carl, 11, 0, hell, inView: true);
        SelfTest.Check("hud: spawned three enemies", _a != null && _b != null && _elite != null);
    }

    private static void Plates()
    {
        var a = Hud.Plates.Info(_a!);
        var e = Hud.Plates.Info(_elite!);
        var prof = TestKit.Profile(_a);
        SelfTest.Log($"hud: tracked {Hud.Plates.Tracked}, plates shown {Hud.Plates.Visible}; a={a}");
        SelfTest.Check("hud: normal enemy has a visible plate", a is { Visible: true }, a?.ToString() ?? "untracked");
        SelfTest.Check("hud: plate level matches profile", a != null && prof != null && a.Value.Level == prof.Profile.Level, $"{a?.Level} vs {prof?.Profile.Level}");
        SelfTest.Check("hud: plate has the kind name and level", a != null && a.Value.Name.Contains("Cannibal") && a.Value.Name.Contains(prof!.Profile.Level.ToString()), a?.Name);
        SelfTest.Check("hud: elite plate has a tier and affixes", e is { Visible: true, Tier: not EnemyTier.Normal } && e.Value.Affixes.Length > 0, e?.ToString() ?? "untracked");
        SelfTest.Check("hud: full health bar", a is { Fraction: > 0.99f });
    }

    private static int _damagingHits;

    private static void Hit()
    {
        _numbersBefore = Hud.Numbers.Spawned;
        _damagingHits = 0;
        Config.MergeDamageNumbers.Value = false; // one number per hit here; merging has its own check (COS-95)
        // A number per hit that dealt damage: the Hell elite may roll a defensive affix that swallows its hit.
        foreach (var (target, amount) in new[] { (_a!, 20f), (_a!, 20f), (_elite!, 5000f), (_b!, 9f) })
        {
            TestKit.Hit(target, amount);
            if (Bridge.EnemyPatches.LastHit is { } h && h.Item2 > 0) _damagingHits++;
        }
    }

    private static void Numbers()
    {
        int spawned = Hud.Numbers.Spawned - _numbersBefore;
        Config.MergeDamageNumbers.Value = true;
        SelfTest.Check("hud: damage numbers spawned per hit", spawned == _damagingHits && _damagingHits >= 3, $"{spawned} (last '{Hud.Numbers.LastText}', crit {Hud.Numbers.LastCrit}), {Hud.Numbers.Active} on screen");
        var a = Hud.Plates.Info(_a!);
        var rt = TestKit.Profile(_a);
        var hp = EnemyRegistry.Health(_a!.GetStatsManager().GetStatsManager());
        double expected = rt == null || hp == null ? 1 : Math.Max(0, hp._currentValue / rt.Profile.MaxHealth);
        SelfTest.Check("hud: health bar follows health", a is { Fraction: < 0.999f } && Math.Abs(a.Value.Fraction - expected) < 0.02, $"{a?.Fraction} vs {expected:0.###}");
    }

    private static void Toggles()
    {
        int n = Hud.Numbers.Spawned;
        Config.ShowDamageNumbers.Value = false;
        TestKit.Hit(_b!, 3);
        SelfTest.Check("hud: damage numbers can be turned off", Hud.Numbers.Spawned == n);
        Config.ShowDamageNumbers.Value = true;

        Config.ShowNameplates.Value = false;
        // Plates drop on the next frame; the check runs in the next step.
    }

    private static void KillStreak()
    {
        // The nameplate toggle is still off here: confirm, then restore.
        SelfTest.Check("hud: nameplates can be turned off", Hud.Plates.Info(_a!) is { Visible: false });
        Config.ShowNameplates.Value = true;

        Pc.Massacre.Reset();
        Victims.Clear();
        for (int i = 0; i < 4; i++) Victims.Add(TestKit.Spawn(VailActorTypeId.Carl, 6 + i, -3 + i * 2)!);
        // COS-95: the first kills of a chain pay at once and start no streak; the 3rd starts it.
        double xp = Pc.Progress.Xp;
        int level = Pc.Progress.Level;
        TestKit.Kill(Victims[0]);
        SelfTest.Check("hud: a single kill pays at once and starts no streak", !Pc.Massacre.Active && (Pc.Progress.Xp > xp || Pc.Progress.Level > level),
            $"xp {xp:N0} -> {Pc.Progress.Xp:N0}, active {Pc.Massacre.Active}");
        foreach (var v in Victims.Skip(1)) TestKit.Kill(v);
    }

    private static void MassacreCounter()
    {
        SelfTest.Log($"hud: massacre kills={Pc.Massacre.Kills} bank={Pc.Massacre.PendingXp:N0} left={Pc.Massacre.TimeLeft:0.0}; widget '{Hud.Progress.MassacreText}'");
        SelfTest.Check("hud: massacre counts kills", Pc.Massacre.Kills >= 3, Pc.Massacre.Kills.ToString());
        SelfTest.Check("hud: massacre counter shown", Hud.Progress.MassacreVisible && Hud.Progress.MassacreText.Contains(Pc.Massacre.Kills.ToString()), Hud.Progress.MassacreText);
        SelfTest.Check("hud: streak title by kill count", Hud.Progress.MassacreTitle.Equals(ProgressHud.StreakTitle(Pc.Massacre.Kills), StringComparison.OrdinalIgnoreCase),
            $"'{Hud.Progress.MassacreTitle}' for {Pc.Massacre.Kills} kills");
        SelfTest.Check("hud: xp bar shows the level", Hud.Progress.XpText.Contains(Pc.Progress.Level.ToString()), Hud.Progress.XpText);
    }

    private static void LevelUpAndPayout()
    {
        SelfTest.Check("hud: no payout banner before the streak ends", !Hud.Progress.PayoutBanner.Visible);
        double before = Pc.Progress.Xp;
        int level = Pc.Progress.Level;
        _sweepsBefore = Hud.Progress.SweepsDone;
        // Streak ends: pays out through AddXp, and enough extra XP to cross level 20 (a Untainted Heart reward).
        Pc.Tick(1000);
        double need = 0;
        for (int l = Pc.Progress.Level; l < 21; l++) need += XpCurve.Goal(l);
        Pc.AddXp(need / Math.Max(0.01, Pc.Stats.Get(StatIds.ExpGain)));
        SelfTest.Log($"hud: xp {before:N0} -> level {level} -> {Pc.Progress.Level}");
    }

    private static int _sweepsBefore;

    private static void Notices()
    {
        var p = Hud.Progress;
        SelfTest.Check("hud: the XP bar swept for the level-ups", p.SweepsDone > _sweepsBefore, $"{_sweepsBefore} -> {p.SweepsDone}");
        SelfTest.Check("hud: massacre payout popup shown", p.PayoutBanner.Visible && p.PayoutBanner.Body.Contains("XP"), p.PayoutBanner.Body);
        SelfTest.Check("hud: massacre counter hidden after payout", !p.MassacreVisible);
        SelfTest.Check("hud: level-up notice shown", p.LevelBanner.Visible && p.LevelBanner.Body.Contains(Pc.Progress.Level.ToString()), p.LevelBanner.Body);
    }

    /// <summary>COS-95: the three spell slot states, merged damage numbers (the health line went with COS-225).</summary>
    private static void HudGaps()
    {
        var bar = ActionBar.ActionBar.Instance;
        // Three slots: one ready-but-unaffordable, one on cooldown; then silence over everything.
        var spells = Pc.Spells;
        spells.Equip(0, "spell.black_hole");
        spells.Equip(1, "spell.blink");
        spells.Tick(1e6, Pc.Stats);
        spells.Equip(1, "spell.blink"); // equipping starts the full cooldown
        TheForest.Utils.LocalPlayer.Vitals.Stamina.SetCurrentValue(0); // energy reads from it
        var sb = Spells.SpellBar.Instance;
        sb.Refresh();
        SelfTest.Check("hud: slot states: no energy and cooldown differ", sb.States[0] == Spells.SpellBar.SlotState.Starved && sb.States[1] == Spells.SpellBar.SlotState.Cooldown,
            $"{sb.States[0]}, {sb.States[1]}");
        PlayerDebuffs.Buffs.Apply(PlayerDebuffs.Silence, "selftest", 3);
        sb.Refresh();
        SelfTest.Check("hud: slot states: silenced darkens every spell", sb.States[0] == Spells.SpellBar.SlotState.Silenced && sb.States[1] == Spells.SpellBar.SlotState.Silenced,
            $"{sb.States[0]}, {sb.States[1]}");

        int merged = Hud.Numbers.Merged;
        var at = TheForest.Utils.LocalPlayer.Transform.position + TheForest.Utils.LocalPlayer.Transform.forward * 4;
        Hud.Numbers.Spawn(at, 100, false);
        Hud.Numbers.Spawn(at, 50, false);
        SelfTest.Check("hud: quick hits on one spot add up into one number", Hud.Numbers.Merged == merged + 1 && Hud.Numbers.LastText.StartsWith("150"), Hud.Numbers.LastText);
    }

    private static void HudHidden()
    {
        var bar = ActionBar.ActionBar.Instance;
        SelfTest.Check("hud: one setting hides the whole mod HUD", !Hud.Shown && bar != null && !bar.Visible, $"hud {Hud.Shown}, bar {bar?.Visible}");
        Config.ShowHud.Value = true;
        PlayerDebuffs.Buffs.Clear();
        Pc.Spells.Equip(0, null);
        Pc.Spells.Equip(1, null);
    }

    private static void Cleanup()
    {
        foreach (var v in new[] { _a, _b, _elite })
            if (v != null && !v.IsDead()) TestKit.Kill(v);
        Pc.Massacre.Reset();
        SelfTest.Log($"hud: tracked after cleanup {Hud.Plates.Tracked}");
    }

    private static void SheetTips()
    {
        var all = UI.SheetData.Build(Pc);
        var rows = all.Where(r => !r.Header).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var id in new[] { "thorns", "health_on_hit", "armor_piercing", "massacre_time" })
            SelfTest.Check($"hud: sheet has row {id}", rows.ContainsKey(id));
        var noTip = all.Where(r => !r.Header && r.Tip.Length == 0).Select(r => r.Id).ToList();
        SelfTest.Check("hud: every sheet row has a tooltip", noTip.Count == 0, string.Join(",", noTip));
        SelfTest.Check("hud: armor tooltip shows the live reduction", rows.TryGetValue("armor", out var armor) && armor.Tip.Contains("%"), armor.Tip);
    }
}
