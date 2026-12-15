using ChampionsOfTheSons.Mod.Bridge;
using ChampionsOfTheSons.Mod.UI;
using RedLoader;
using Sons.Ai.Vail;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.HostRules;

/// <summary>
/// COS-255: the host brings Kelvin or Virginia to where they stand. The host runs the AI, so only the host can move them; a
/// companion near the host is a live <c>VailActor</c> and is placed at once, one far away lives only in the world simulation
/// and is moved there, so the game brings it in as the host's neighbour.
/// </summary>
internal static class CompanionRecall
{
    public const float Distance = 2.5f;

    /// <summary>The last outcome, for the panel and the self-test.</summary>
    public static string LastResult { get; private set; } = "";

    /// <summary>Where the last companion was put (self-test).</summary>
    public static Vector3 LastSpot { get; private set; }

    public static string Name(VailActorTypeId type) => type == VailActorTypeId.Virginia
        ? UiText.T("ui.companions.virginia", "Virginia")
        : UiText.T("ui.companions.kelvin", "Kelvin");

    /// <summary>Moves <paramref name="type"/> (Robby = Kelvin, Virginia) beside the host. Returns the text to show.</summary>
    public static string Bring(VailActorTypeId type)
    {
        LastResult = Try(type);
        return LastResult;
    }

    private static string Try(VailActorTypeId type)
    {
        string name = Name(type);
        if (!EnemyRegistry.IsAuthority) return UiText.T("ui.companions.host_only", "Only the host can move companions.");
        var player = LocalPlayer.Transform;
        if (player == null) return "";
        try
        {
            var flat = Vector3.ProjectOnPlane(player.forward, Vector3.up);
            if (flat.sqrMagnitude < 0.01f) flat = Vector3.forward;
            flat.Normalize();
            var spot = Ground(player.position + flat * Distance, player);
            var facing = Quaternion.LookRotation(-flat, Vector3.up); // facing the host
            LastSpot = spot;

            var actor = VailActorManager.FindActiveActor(type);
            if (actor != null)
            {
                if (actor.IsDead()) return string.Format(UiText.T("ui.companions.dead", "{0} is dead."), name);
                actor.SetPositionAndRotation(spot, facing, true);
                actor.GetWorldSimActor()?.SetPosition(spot);
                return string.Format(UiText.T("ui.companions.moved", "{0} is here."), name);
            }
            var sim = VailWorldSimulation._instance;
            var far = sim == null ? null : type == VailActorTypeId.Virginia ? sim.FindVirginiaActor() : sim.FindRobbyActor();
            if (far == null) return string.Format(UiText.T("ui.companions.none", "{0} is not in this world yet."), name);
            if (far.IsDead()) return string.Format(UiText.T("ui.companions.dead", "{0} is dead."), name);
            far.SetPosition(spot);
            return string.Format(UiText.T("ui.companions.coming", "{0} is on the way: here in a moment."), name);
        }
        catch (Exception e)
        {
            RLog.Error($"Champions of the Sons: bringing {type} failed: {e}");
            return string.Format(UiText.T("ui.companions.failed", "Could not move {0}."), name);
        }
    }

    /// <summary>The ground under <paramref name="at"/> (not the player, not an actor), or <paramref name="at"/> itself.</summary>
    private static Vector3 Ground(Vector3 at, Transform player)
    {
        foreach (var h in Physics.RaycastAll(at + Vector3.up * 3f, Vector3.down, 8f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
        {
            if (h.transform == null || h.transform.IsChildOf(player)) continue;
            if (h.transform.GetComponentInParent<VailActor>() != null) continue;
            return h.point + Vector3.up * 0.05f;
        }
        return at;
    }
}
