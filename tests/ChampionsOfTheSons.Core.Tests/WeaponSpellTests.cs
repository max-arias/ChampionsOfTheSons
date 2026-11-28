using ChampionsOfTheSons.Core.Content;
using ChampionsOfTheSons.Core.Rules;

namespace ChampionsOfTheSons.Core.Tests;

/// <summary>COS-84: the rules of the spells that work through the player's real weapon hits and shots.</summary>
public class WeaponSpellTests
{
    private static StatSheet Sheet(params StatModifier[] mods)
    {
        const string extra = """
          { "id": "all_damage", "kind": "multi", "default": 1, "defaultMult": 1 },
          { "id": "spell_increased_dmg", "kind": "multi", "default": 1, "defaultMult": 1 },
          { "id": "spell_dmg_from_int", "kind": "add", "default": 0 },
          { "id": "intelligence", "kind": "add", "default": 0 },
          { "id": "spell_flat_dmg", "kind": "add", "default": 0 },
          { "id": "i_sora_bracers", "kind": "bool", "default": 0 },
          { "id": "perk_multishot_projectile_count", "kind": "add", "default": 1, "integer": true },
          { "id": "perk_multishot_damage_pennalty", "kind": "mult", "default": 0.75 },
          { "id": "spell_black_flame_damage_scaling", "kind": "add", "default": 0.4 },
          { "id": "spell_seeking_arrow_head_damage", "kind": "add", "default": 0 },
          { "id": "spell_seeking_arrow_damage_bonus", "kind": "add", "default": 0 },
        """;
        var stats = TestContent.PlayerStats.Replace("{ \"playerStats\": [", "{ \"playerStats\": [" + extra);
        var s = new StatSheet(TestContent.Create(new() { ["player_stats.json"] = stats }));
        s.SetSource("test", mods);
        return s;
    }

    [Fact]
    public void Multishot_always_adds_arrows_and_each_shot_costs_more_than_proportionally()
    {
        Assert.Equal(1, SpellTuning.MultishotExtras(Sheet()));
        var perk = Sheet(new StatModifier("perk_multishot_projectile_count", EffectOp.Add, 2));
        Assert.Equal(2, SpellTuning.MultishotExtras(perk));
        Assert.True(SpellTuning.MultishotShotCost(perk, 4) > 2 * SpellTuning.MultishotShotCost(perk, 2));
        // The bracers add their projectiles and make a shot cheaper.
        var sora = Sheet(new StatModifier("i_sora_bracers", EffectOp.Enable, 1));
        Assert.Equal(1 + UniqueTuning.SoraExtraProjectiles, SpellTuning.MultishotExtras(sora));
        Assert.True(SpellTuning.MultishotShotCost(sora, 3) < SpellTuning.MultishotShotCost(Sheet(), 3));
    }

    [Fact]
    public void Multishot_falloff_compounds_per_arrow()
    {
        var s = Sheet();
        Assert.Equal(1, SpellTuning.MultishotCopyDamage(s, 0), 6);
        Assert.Equal(SpellTuning.MultishotCopyDamage(s, 1) * SpellTuning.MultishotCopyDamage(s, 1), SpellTuning.MultishotCopyDamage(s, 2), 6);
    }

    [Fact]
    public void Black_flame_aura_tick_is_stronger_with_netherflame()
    {
        Assert.True(SpellTuning.BlackFlameTickDamage(nether: true) > SpellTuning.BlackFlameTickDamage(nether: false));
        Assert.True(SpellTuning.BlackFlameTickDamage(nether: false) > 0);
    }

    [Fact]
    public void Seeking_arrow_head_hunting_adds_to_every_hit()
    {
        var hit = new OutgoingHit(100, DamageKind.Physical, false, 0);
        double plain = SpellTuning.SeekingArrowHit(hit, Sheet()).Amount;
        double perk = SpellTuning.SeekingArrowHit(hit, Sheet(new StatModifier("spell_seeking_arrow_head_damage", EffectOp.Add, 0.5))).Amount;
        Assert.True(perk > plain);
    }

    [Fact]
    public void Spell_base_damage_grows_with_level_like_enemy_health()
    {
        Assert.Equal(1, SpellTuning.SpellLevelScale(1), 6);
        Assert.True(SpellTuning.SpellLevelScale(30) > SpellTuning.SpellLevelScale(10));
        Assert.Equal(EnemyScaler.MaxHealth(40, 100, 1) / EnemyScaler.MaxHealth(1, 100, 1), SpellTuning.SpellLevelScale(40), 6);
    }
}
