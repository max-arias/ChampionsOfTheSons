using ChampionsOfTheSons.Core.Networking;
using ChampionsOfTheSons.Core.Rules;
using Xunit;

namespace ChampionsOfTheSons.Core.Tests;

public class PersonalLootTests
{
    [Fact]
    public void Eligible_players_are_those_in_kill_xp_range()
    {
        var players = new List<(uint Id, Vec3 Position)> { (0, new Vec3(0, 0, 0)), (1, new Vec3(10, 0, 0)), (2, new Vec3(500, 0, 0)) };
        Assert.Equal(new uint[] { 0, 1 }, PersonalLoot.Eligible(players, new Vec3(0, 0, 0)));
    }

    [Fact]
    public void Everyone_is_eligible_when_nobody_is_in_range()
    {
        var players = new List<(uint Id, Vec3 Position)> { (0, new Vec3(1000, 0, 0)), (1, new Vec3(-1000, 0, 0)) };
        Assert.Equal(new uint[] { 0, 1 }, PersonalLoot.Eligible(players, new Vec3(0, 0, 0)));
    }

    [Fact]
    public void Owned_drop_goes_only_to_its_owner_and_shared_drop_to_first_requester()
    {
        var ground = new GroundLoot();
        var item = new ItemInstance { BaseId = "x" };
        var owned = ground.Add(item, 0, 0, 0, owner: 1);
        Assert.Null(PickupArbiter.Claim(ground, (uint)owned.Id, requester: 2));
        Assert.NotNull(ground.Get(owned.Id));
        Assert.Same(item, PickupArbiter.Claim(ground, (uint)owned.Id, requester: 1));

        var shared = ground.Add(item, 0, 0, 0);
        Assert.NotNull(PickupArbiter.Claim(ground, (uint)shared.Id, requester: 2));
    }
}
