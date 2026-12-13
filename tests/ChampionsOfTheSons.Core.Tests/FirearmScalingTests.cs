using ChampionsOfTheSons.Core.Rules;
using Xunit;

namespace ChampionsOfTheSons.Core.Tests;

public class FirearmScalingTests
{
    // COS-236: a firearm keeps the base game's shots-to-kill against a plain on-level enemy at every level.
    [Theory]
    [InlineData(25.0)]
    [InlineData(60.0)]
    public void PlainOnLevelEnemyTakesTheBaseGameShots(double gameDamage)
    {
        int vanillaShots = (int)Math.Ceiling(100 / gameDamage);
        foreach (int level in new[] { 1, 6, 20, 50, 100, 200 })
        {
            double health = EnemyScaler.MaxHealth(level + WeaponTypes.OnLevelExtra, 100, 1);
            int shots = (int)Math.Ceiling(health / RangedRules.FirearmBaseDamage(gameDamage, level) - 1e-9);
            Assert.InRange(shots, vanillaShots - 1, vanillaShots + 1);
        }
    }
}
