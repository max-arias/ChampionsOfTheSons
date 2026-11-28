using ChampionsOfTheSons.Core.Rules;
using Sons.Ai.Vail;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Bridge;

/// <summary>
/// COS-219: enemies ran in place. Scaling an actor while the game was still setting it up (inside SetMaxHealthStat) left
/// CharacterControllers at radius 0 / height 0, so root motion never moved them, and not only on the scaled enemy. A scaled
/// elite, and a plain enemy spawned after it, must both keep a real controller.
/// </summary>
public sealed class EnemyMovementFeature : IModFeature
{
    private static VailActor? _actor;
    private static Vector3 _start;

    public void RegisterSelfTests()
    {
        float t = 0;
        Case(ref t, "elite", EnemyTier.Elite);
        Case(ref t, "plain enemy after it", null);
    }

    private static void Case(ref float t, string name, EnemyTier? tier)
    {
        SelfTest.Add(t += 1f, $"enemy movement: {name}: spawn", () =>
        {
            TestKit.Unpause();
            TestKit.FaceOpenGround(new[] { (10f, 0f) });
            var rules = new WorldRules { PartyLevelOverride = 1, AllowElites = tier != null, ForcedTier = tier };
            _actor = TestKit.Spawn(VailActorTypeId.Carl, 10, 0, rules);
            SelfTest.Check($"enemy movement: {name} spawned", _actor != null);
            if (_actor != null) _start = _actor.transform.position;
        });
        SelfTest.Add(t += 2f, $"enemy movement: {name}: controller and scale", () =>
        {
            if (_actor == null) return;
            var cc = _actor.GetComponent<CharacterController>();
            var r = EnemyRegistry.Get(_actor);
            float want = r != null ? EnemyAbilityFeature.WantedScale(r) : 1;
            SelfTest.Check($"enemy movement: {name} keeps a real CharacterController", cc != null && cc.height > 0.5f && cc.radius > 0.05f,
                cc == null ? "no controller" : $"radius {cc.radius:0.00}, height {cc.height:0.00}");
            // At 1 the mod leaves the game's own size variation alone.
            if (Mathf.Abs(want - 1) > 0.001f)
                SelfTest.Check($"enemy movement: {name} has its rolled scale", r != null && Mathf.Abs(_actor.GetScaleMult() - want) < 0.02f,
                    $"scale {_actor.GetScaleMult():0.00}, wanted {want:0.00}, tier {r?.Profile.Tier}");
        });
        // Whether it walks or runs depends on its AI; how far it went is logged, not checked.
        SelfTest.Add(t += 8f, $"enemy movement: {name}: how far it went", () =>
        {
            if (_actor == null) return;
            var cc = _actor.GetComponent<CharacterController>();
            SelfTest.Log($"enemy movement: {name} moved {Vector3.Distance(_start, _actor.transform.position):0.0} m in 10 s, controller {cc?.radius:0.00} x {cc?.height:0.00}");
            TestKit.Kill(_actor);
            _actor = null;
        });
    }
}
