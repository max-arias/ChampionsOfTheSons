using Sons.Gameplay;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.QualityOfLife;

/// <summary>COS-229 in-game checks: every raft the game has loaded is listed, and a houseboat takes the multiplier and gives it back.</summary>
internal static class BoatSpeedSelfTest
{
    public static void Register()
    {
        SelfTest.Add(4, "houseboat speed: scales the houseboat and restores it", () =>
        {
            // One scan of loaded objects (prefabs included): the test save may have no houseboat built.
            var all = Resources.FindObjectsOfTypeAll<RaftController>();
            RaftController? boat = null;
            foreach (var raft in all)
            {
                var def = raft._definition;
                var entity = raft.GetComponentInParent<BoltEntity>(true);
                bool house = BoatSpeedFeature.IsHouseBoat(raft);
                SelfTest.Log($"raft '{raft.name}' root '{raft.transform.root.name}' prefab {(entity != null ? entity.prefabId.Value.ToString() : "none")} houseboat {house} " +
                    $"definition '{(def != null ? def.name : "none")}' forward {def?._ForwardForce_k__BackingField} turn {def?._TurnForce_k__BackingField} " +
                    $"clampXZ {def?._VelocityClampXZ_k__BackingField} max {raft._maxXZVelocity} mass {def?._RaftMass_k__BackingField} drag {def?._RaftDrag_k__BackingField}");
                if (house && def != null) boat ??= raft;
            }
            SelfTest.Log($"houseboat prefab id {BoltPrefabs.HouseBoatStructure.Value}, rafts loaded {all.Length}");
            SelfTest.Check("a houseboat is loaded and recognized", boat != null, $"{all.Length} rafts loaded");
            if (boat == null) return;

            var d = boat._definition;
            float forward = d._ForwardForce_k__BackingField, turn = d._TurnForce_k__BackingField, clamp = d._VelocityClampXZ_k__BackingField;
            BoatSpeedFeature.Apply(boat, 2);
            SelfTest.Check("x2 doubles rowing force, turning force and the speed cap",
                Mathf.Approximately(d._ForwardForce_k__BackingField, forward * 2) && Mathf.Approximately(d._TurnForce_k__BackingField, turn * 2)
                && Mathf.Approximately(d._VelocityClampXZ_k__BackingField, clamp * 2) && Mathf.Approximately(boat._maxXZVelocity, clamp * 2),
                $"forward {d._ForwardForce_k__BackingField}, cap {boat._maxXZVelocity}");
            BoatSpeedFeature.Apply(boat, 1);
            SelfTest.Check("x1 puts the game's values back",
                Mathf.Approximately(d._ForwardForce_k__BackingField, forward) && Mathf.Approximately(d._TurnForce_k__BackingField, turn)
                && Mathf.Approximately(d._VelocityClampXZ_k__BackingField, clamp),
                $"forward {d._ForwardForce_k__BackingField}, cap {d._VelocityClampXZ_k__BackingField}");
        });
    }
}
