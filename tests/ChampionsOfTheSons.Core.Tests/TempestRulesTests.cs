using ChampionsOfTheSons.Core.Rules;

namespace ChampionsOfTheSons.Core.Tests;

/// <summary>COS-221: Tempest's own rules.</summary>
public class TempestRulesTests
{
    [Fact]
    public void A_bolt_goes_to_an_enemy_struck_least_so_far()
    {
        var rng = new Rng(3);
        for (int i = 0; i < 50; i++)
        {
            int pick = TempestRules.PickTarget(new[] { 2, 0, 1, 0 }, rng);
            Assert.True(pick is 1 or 3, pick.ToString());
        }
    }

    [Fact]
    public void A_pack_is_struck_evenly_over_a_storm()
    {
        var rng = new Rng(11);
        var struck = new int[5];
        for (int bolt = 0; bolt < 28; bolt++) struck[TempestRules.PickTarget(struck, rng)]++;
        Assert.True(struck.Max() - struck.Min() <= 1, string.Join(",", struck));
    }

    [Fact]
    public void With_nobody_in_the_radius_there_is_no_target_and_the_ground_spot_is_inside_it()
    {
        var rng = new Rng(5);
        Assert.Equal(-1, TempestRules.PickTarget(Array.Empty<int>(), rng));
        for (int i = 0; i < 200; i++)
        {
            var (x, z) = TempestRules.GroundSpot(rng, 18);
            Assert.True(Math.Sqrt(x * x + z * z) <= 18 + 1e-9);
        }
    }

    [Fact]
    public void Overlapping_storms_restore_the_weather_found_by_the_first_and_only_when_the_last_ends()
    {
        var hold = new StormHold<string>();
        Assert.True(hold.Begin(() => "clear"));
        Assert.False(hold.Begin(() => "storm"));   // a second cast finds the first one's storm: not what to go back to
        Assert.False(hold.End(out _));
        Assert.True(hold.Held);
        Assert.True(hold.End(out var found));
        Assert.Equal("clear", found);
        Assert.False(hold.Held);
        Assert.False(hold.End(out _));              // nothing held: nothing to restore
    }

    [Fact]
    public void Clearing_ends_every_hold_at_once()
    {
        var hold = new StormHold<string>();
        hold.Begin(() => "light rain");
        hold.Begin(() => "storm");
        Assert.True(hold.Clear(out var found));
        Assert.Equal("light rain", found);
        Assert.False(hold.Held);
        Assert.False(hold.Clear(out _));
    }
}
