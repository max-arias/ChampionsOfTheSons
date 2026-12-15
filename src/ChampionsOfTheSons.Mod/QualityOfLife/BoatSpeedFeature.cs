using ChampionsOfTheSons.Mod.Bridge;
using HarmonyLib;
using RedLoader;
using Sons.Gameplay;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.QualityOfLife;

/// <summary>
/// COS-229: the host's houseboat speed multiplier, and COS-148's "Boat and Swim Speed" item stat on every raft and on swimming. The houseboat is one of the game's rafts (<see cref="RaftController"/>): its
/// rowing and turning forces and its speed cap come from a <see cref="RaftControllerDefinition"/>, and the controller keeps its
/// own copy of the cap. The host moves the raft (clients send steering), so only the host scales. The game's values are kept per
/// definition, so x1 puts them back exactly.
/// </summary>
public sealed class BoatSpeedFeature : IModFeature
{
    internal sealed record Original(float Forward, float Turn, float ClampXZ);

    private static readonly Dictionary<IntPtr, Original> Originals = new();
    private static readonly List<RaftController> Rafts = new();
    private static bool _dirty;
    private static float _timer;

    /// <summary>The host's houseboat setting in force (1 on a client).</summary>
    public static float Multiplier => EnemyRegistry.IsAuthority ? (float)Math.Clamp(WorldState.Rules.BoatSpeed, 1, 3) : 1f;

    /// <summary>COS-148: the "Boat and Swim Speed" item stat (perk_raft_speed_multipier), 1 + its sum. Every raft the host moves
    /// takes the host player's bonus (the host runs the raft, clients only steer); swimming takes the local player's.</summary>
    public static float PlayerBonus => 1f + (float)Math.Clamp(PlayerState.Character.Stats.Get("perk_raft_speed_multipier"), 0, 2);

    private static float BoatBonus => EnemyRegistry.IsAuthority ? PlayerBonus : 1f;

    public void Init() => WorldState.Changed += () => _dirty = true;

    public void OnGameStart()
    {
        _dirty = true;
        _swimMult = _swimMax = -1;
        _swimApplied = 1;
    }

    public void Update(float dt, bool inWorld)
    {
        if (!inWorld) return;
        _timer -= dt;
        if (!_dirty && _timer > 0) return;
        _timer = 2; // also catches a world load that changed the rules without a change event
        _dirty = false;
        ApplyAll(Multiplier);
        ApplySwim(PlayerBonus);
    }

    private static float _swimMult = -1, _swimMax = -1, _swimApplied = 1;

    /// <summary>Scales the local player's swim speed multiplier and swim velocity cap; the game's values are kept, so x1 restores them.</summary>
    internal static void ApplySwim(float bonus)
    {
        try
        {
            var fp = TheForest.Utils.LocalPlayer.FpCharacter;
            if (fp == null) return;
            if (_swimMult < 0)
            {
                if (Mathf.Approximately(bonus, 1)) return;
                _swimMult = fp._swimSpeedMultiplier;
                _swimMax = fp._maxSwimVelocity;
            }
            // Something else (the game, a reload) changed them since: take those as the game's values.
            if (!Mathf.Approximately(fp._swimSpeedMultiplier, _swimMult * _swimApplied)) _swimMult = fp._swimSpeedMultiplier;
            if (!Mathf.Approximately(fp._maxSwimVelocity, _swimMax * _swimApplied)) _swimMax = fp._maxSwimVelocity;
            fp._swimSpeedMultiplier = _swimMult * bonus;
            fp._maxSwimVelocity = _swimMax * bonus;
            _swimApplied = bonus;
        }
        catch (Exception e)
        {
            RLog.Error($"Champions of the Sons: swim speed failed: {e.Message}");
        }
    }

    /// <summary>The game's swim values before the bonus (self-test).</summary>
    internal static (float Mult, float Max) SwimOriginal => (_swimMult, _swimMax);

    /// <summary>A raft came up (read only here; it is scaled on the next update).</summary>
    internal static void Track(RaftController raft)
    {
        if (raft == null) return;
        foreach (var r in Rafts)
            if (r != null && r.Pointer == raft.Pointer) return;
        Rafts.Add(raft);
        _dirty = true;
    }

    internal static void ApplyAll(float multiplier)
    {
        for (int i = Rafts.Count - 1; i >= 0; i--)
        {
            var raft = Rafts[i];
            if (raft == null) { Rafts.RemoveAt(i); continue; }
            try
            {
                Apply(raft, (IsHouseBoat(raft) ? multiplier : 1f) * BoatBonus);
            }
            catch (Exception e)
            {
                RLog.Error($"Champions of the Sons: boat speed failed: {e.Message}");
                Rafts.RemoveAt(i);
            }
        }
    }

    /// <summary>The houseboat by its network prefab; by name where that is missing.</summary>
    internal static bool IsHouseBoat(RaftController raft)
    {
        var entity = raft.GetComponentInParent<BoltEntity>(true);
        if (entity != null && entity.prefabId.Value == BoltPrefabs.HouseBoatStructure.Value) return true;
        return Flat(raft.transform.root.name).Contains("houseboat") || (raft._definition != null && Flat(raft._definition.name).Contains("houseboat"));
    }

    private static string Flat(string? name) => (name ?? "").Replace(" ", "").Replace("_", "").ToLowerInvariant();

    internal static Original? OriginalOf(RaftController raft) =>
        raft._definition != null && Originals.TryGetValue(raft._definition.Pointer, out var o) ? o : null;

    internal static void Apply(RaftController raft, float multiplier)
    {
        var def = raft._definition;
        if (def == null) return;
        if (!Originals.TryGetValue(def.Pointer, out var o))
        {
            if (Mathf.Approximately(multiplier, 1)) return; // nothing to change, nothing to remember
            o = new Original(def._ForwardForce_k__BackingField, def._TurnForce_k__BackingField, def._VelocityClampXZ_k__BackingField);
            Originals[def.Pointer] = o;
        }
        def._ForwardForce_k__BackingField = o.Forward * multiplier;
        def._TurnForce_k__BackingField = o.Turn * multiplier;
        def._VelocityClampXZ_k__BackingField = o.ClampXZ * multiplier;
        raft._maxXZVelocity = o.ClampXZ * multiplier;
    }

    public void RegisterSelfTests() => BoatSpeedSelfTest.Register();
}

[HarmonyPatch]
internal static class BoatSpeedPatch
{
    [HarmonyPatch(typeof(RaftController), nameof(RaftController.OnEnable))]
    [HarmonyPostfix]
    private static void AfterEnable(RaftController __instance)
    {
        if (Net.ServerConfig.OnDedicatedServer) return;
        BoatSpeedFeature.Track(__instance);
    }
}
