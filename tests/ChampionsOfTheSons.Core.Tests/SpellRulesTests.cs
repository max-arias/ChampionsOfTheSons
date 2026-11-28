using ChampionsOfTheSons.Core.Content;
using ChampionsOfTheSons.Core.Rules;

namespace ChampionsOfTheSons.Core.Tests;

public class SpellRulesTests
{
    private const string Spells = """
    { "spells": [
      { "id": "spell.hold", "name": "Hold", "levelReq": 1, "energyCost": 50, "cooldown": 0, "channeled": true },
      { "id": "spell.aura", "name": "Aura", "levelReq": 1, "energyCost": 25, "cooldown": 2.5, "toggle": true },
      { "id": "spell.shot", "name": "Shot", "levelReq": 1, "energyCost": 10, "cooldown": 5 }
    ] }
    """;

    private const string Stats = """
    { "playerStats": [
      { "id": "max_health", "kind": "add", "default": 0 },
      { "id": "i_infinity_loop", "kind": "bool", "default": 0 },
      { "id": "all_damage", "kind": "multi", "default": 1, "defaultMult": 1 },
      { "id": "attack_speed", "kind": "multi", "default": 1, "defaultMult": 1 },
      { "id": "all_damage_taken", "kind": "mult", "default": 1 },
      { "id": "spell_increased_dmg", "kind": "multi", "default": 1, "defaultMult": 1 },
      { "id": "spell_dmg_from_int", "kind": "add", "default": 0 },
      { "id": "intelligence", "kind": "add", "default": 0 },
      { "id": "spell_flat_dmg", "kind": "add", "default": 0 },
      { "id": "crit_chance", "kind": "add", "default": 0 },
      { "id": "crit_damage", "kind": "add", "default": 0 },
      { "id": "cooldown_rate", "kind": "mult", "default": 1 },
      { "id": "cooldown", "kind": "mult", "default": 1 },
      { "id": "spell_cost", "kind": "mult", "default": 1 },
      { "id": "spell_cost_energy_cost", "kind": "mult", "default": 1 }
    ] }
    """;

    private readonly ContentDb _db = TestContent.Create(new() { ["spells.json"] = Spells, ["player_stats.json"] = Stats });

    [Fact]
    public void Black_hole_catch_radius_grows_from_zero_to_the_full_radius()
    {
        Assert.Equal(0, SpellTuning.BlackHoleCatchRadius(15, 0), 6);
        Assert.Equal(7.5, SpellTuning.BlackHoleCatchRadius(15, SpellTuning.BlackHoleCatchSeconds / 2), 6);
        Assert.Equal(15, SpellTuning.BlackHoleCatchRadius(15, 50), 6);
    }

    [Fact]
    public void Toggle_costs_upkeep_per_second_and_switching_off_starts_the_cooldown()
    {
        var book = new SpellBook(_db);
        var stats = new StatSheet(_db);
        book.Restore(new[] { "spell.aura" });
        Assert.Equal(CastResult.Ok, book.TryCast(0, 100, stats, out _));
        Assert.True(book.IsActive(0));
        var tick = book.SustainTick(2, 100, stats);
        Assert.Equal(50, tick.Spent, 6);
        Assert.Empty(tick.Stopped);
        Assert.Equal(CastResult.Stopped, book.TryCast(0, 100, stats, out _));
        Assert.False(book.IsActive(0));
        Assert.Equal(CastResult.OnCooldown, book.TryCast(0, 100, stats, out _));
        book.Tick(2.5, stats);
        Assert.Equal(CastResult.Ok, book.TryCast(0, 100, stats, out _));
    }

    [Fact]
    public void A_running_spell_switches_off_when_energy_runs_out_and_needs_one_second_to_start()
    {
        var book = new SpellBook(_db);
        var stats = new StatSheet(_db);
        book.Restore(new[] { "spell.hold" });
        Assert.Equal(CastResult.NotEnoughEnergy, book.TryCast(0, 49, stats, out _));
        Assert.False(book.IsActive(0));
        Assert.Equal(CastResult.Ok, book.TryCast(0, 50, stats, out _));
        var tick = book.SustainTick(1, 30, stats);
        Assert.Equal(0, tick.Spent);
        Assert.Equal(new[] { 0 }, tick.Stopped);
        Assert.False(book.IsActive(0));
    }

    [Fact]
    public void Re_equipping_a_running_spell_stops_it_and_normal_spells_ignore_upkeep()
    {
        var book = new SpellBook(_db);
        var stats = new StatSheet(_db);
        book.Restore(new[] { "spell.aura", "spell.shot" });
        book.TryCast(0, 100, stats, out _);
        book.TryCast(1, 100, stats, out _);
        Assert.False(book.IsActive(1));
        Assert.Equal(25, book.SustainTick(1, 100, stats).Spent, 6);
        book.Equip(2, "spell.aura");
        Assert.False(book.IsActive(0));
        Assert.Equal(0, book.SustainTick(1, 100, stats).Spent);
    }

    [Fact]
    public void Buffs_change_stats_while_they_last_and_refresh_instead_of_stacking()
    {
        var stats = new StatSheet(_db);
        var buffs = new SpellBuffs(stats);
        var mods = new[] { new StatModifier("all_damage", EffectOp.Mult, 1.5) };
        buffs.Apply("war_cry", 10, mods);
        buffs.Apply("war_cry", 4, mods);
        Assert.Equal(1.5, stats.Get("all_damage"), 6);
        Assert.Equal(10, buffs.Remaining("war_cry"), 6);
        Assert.Empty(buffs.Tick(9));
        Assert.Equal(new[] { "war_cry" }, buffs.Tick(1.5));
        Assert.Equal(1, stats.Get("all_damage"), 6);
        Assert.False(buffs.Has("war_cry"));
    }

}
