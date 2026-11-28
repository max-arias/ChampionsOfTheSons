using ChampionsOfTheSons.Core.Rules;

namespace ChampionsOfTheSons.Core.Tests;

/// <summary>COS-220: Starfall's own rules.</summary>
public class StarfallRulesTests
{
    [Fact]
    public void Damage_is_full_in_the_middle_and_falls_to_the_edge_share_at_the_edge()
    {
        const double radius = 10;
        double inner = radius * StarfallRules.InnerShare;
        Assert.Equal(1, StarfallRules.Falloff(0, radius), 6);
        Assert.Equal(1, StarfallRules.Falloff(inner, radius), 6);
        Assert.Equal(StarfallRules.EdgeDamage, StarfallRules.Falloff(radius, radius), 6);
        Assert.Equal((1 + StarfallRules.EdgeDamage) / 2, StarfallRules.Falloff((inner + radius) / 2, radius), 6);
    }

    [Fact]
    public void Nothing_outside_the_radius_is_hit()
    {
        Assert.Equal(0, StarfallRules.Falloff(10.01, 10));
        Assert.Equal(0, StarfallRules.Falloff(1, 0));
    }

    [Fact]
    public void Small_meteors_land_inside_the_blast()
    {
        var rng = new Rng(7);
        for (int i = 0; i < 200; i++)
        {
            var (x, z) = StarfallRules.ShowerPoint(rng, 12);
            Assert.True(Math.Sqrt(x * x + z * z) <= 12 * StarfallRules.ShowerSpread + 1e-9);
        }
    }
}
