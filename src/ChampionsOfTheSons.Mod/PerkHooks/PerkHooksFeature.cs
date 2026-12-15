using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Spells;
using RedLoader;
using Sons.Weapon;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.PerkHooks;

/// <summary>
/// Game side of the perks that react to the world every frame (COS-87): Light the Way (flashlight data), Momentum Transfer and
/// Bunny Hopping (landing burst). Rules and numbers are in Core (<see cref="PerkRules"/>).
/// </summary>
public sealed class PerkHooksFeature : IModFeature
{
    private sealed record LightOriginal(float Intensity, float Drain);

    private static readonly Dictionary<IntPtr, LightOriginal> Lights = new();
    private static float _scan;
    private static bool _wasGrounded = true;
    private static float _airTime;

    /// <summary>Last applied flashlight factors (self-test).</summary>
    public static (double Intensity, double Drain) AppliedLight { get; private set; } = (1, 1);

    private static PlayerCharacter Pc => PlayerState.Character;

    public void OnGameStart() => Reset();

    public void RegisterSelfTests() => PerkHooksSelfTest.Register();

    public static void Reset()
    {
        Lights.Clear();
        OwnLights.Clear();
        _lightSearch = 0;
        ShotTracker.Reset();
        WideReachPickup.Reset();
        _crossbow = null;
        _crossbowItem = -2;
        if (CrossbowFast && LocalPlayer.Animator != null) LocalPlayer.Animator.speed = 1f;
        CrossbowFast = false;
        _wasGrounded = true;
        _airTime = 0;
    }

    public void Update(float dt, bool inWorld)
    {
        if (!inWorld || LocalPlayer.Vitals == null) return;
        try
        {
            Landing(dt);
            WideReachPickup.Tick(dt);
            CrossbowReload(dt);
            _scan -= dt;
            if (_scan <= 0)
            {
                _scan = 0.5f;
                ApplyFlashlights();
            }
        }
        catch (Exception e)
        {
            RLog.Error($"Champions of the Sons: perk hooks failed: {e}");
        }
    }

    // ---------------------------------------------------------------- Smokey's Sacred Quiver (COS-148)

    private static CrossbowWeaponController? _crossbow;
    private static int _crossbowItem = -2;
    private static float _crossbowSearch;
    private static int _crossbowTries;

    /// <summary>Whether the player's animator runs fast for a crossbow reload right now (self-test).</summary>
    public static bool CrossbowFast { get; private set; }

    /// <summary>With the quiver on, the player's animator runs x<see cref="UniqueTuning.SmokeyReloadSpeed"/> while the held crossbow reloads.</summary>
    private static void CrossbowReload(float dt)
    {
        bool fast = false;
        if (Pc.Stats.IsOn("i_smokey_crossbow_quiver"))
        {
            int id = LocalPlayer.Inventory?.RightHandItem?._itemID ?? -1;
            _crossbowSearch -= dt;
            // Look again on a new item in hand, and a few times after (the held model comes up a moment later).
            if (id != _crossbowItem) _crossbowTries = 4;
            if (id != _crossbowItem || (_crossbow == null && id >= 0 && _crossbowSearch <= 0 && _crossbowTries > 0))
            {
                _crossbowItem = id;
                _crossbowTries--;
                _crossbowSearch = 0.5f;
                _crossbow = id < 0 ? null : LocalPlayer.Transform.GetComponentInChildren<CrossbowWeaponController>(false);
            }
            fast = _crossbow != null && _crossbow.gameObject.activeInHierarchy && _crossbow.IsReloading();
        }
        if (fast == CrossbowFast) return;
        var anim = LocalPlayer.Animator;
        if (anim == null) return;
        anim.speed = fast ? UniqueTuning.SmokeyReloadSpeed : 1f;
        CrossbowFast = fast;
    }

    /// <summary>Whether a channeled or toggle spell is running in any slot.</summary>
    public static bool SpellRunning(string spellId)
    {
        var spells = Pc.Spells;
        for (int i = 0; i < SpellBook.Slots; i++)
            if (spells.Loadout[i] == spellId && spells.IsActive(i)) return true;
        return false;
    }

    // ---------------------------------------------------------------- Momentum Transfer

    private static void Landing(float dt)
    {
        var fp = LocalPlayer.FpCharacter;
        if (fp == null) return;
        bool grounded = fp.Grounded;
        if (!grounded) _airTime += dt;
        else if (!_wasGrounded && _airTime > 0.2f) OnLanded();
        if (grounded) _airTime = 0;
        _wasGrounded = grounded;
    }

    /// <summary>The player landed from a jump: Momentum Transfer gives its burst of movement speed.</summary>
    public static void OnLanded()
    {
        var (mult, seconds) = PerkRules.LandingBoost(Pc.Stats);
        if (seconds > 0) SpellWorld.Buffs.Apply("perk.momentum", seconds, SpellTuning.Speed(mult));
    }

    // ---------------------------------------------------------------- Light the Way

    private static readonly int PerfLights = Perf.Perf.Register("  PerkHooks.ApplyFlashlights");

    private static readonly List<FlashlightController> OwnLights = new();
    private static float _lightSearch;

    private static void ApplyFlashlights()
    {
        using var perf = Perf.Perf.Scope(PerfLights);
        var (intensity, drain) = PerkRules.Flashlight(Pc.Stats);
        AppliedLight = (intensity, drain);
        // The game's flashlight (FlashlightHeld) is its own root object, not under the player. A scan of every object cost ~60 ms;
        // finding the active object by name costs ~5 ms (COS-140). The perk only matters while the flashlight is out (active),
        // and once found it stays cached, so look by name every 5 s only while none is cached or one was destroyed.
        _lightSearch -= 0.5f;
        if (_lightSearch <= 0 && (OwnLights.Count == 0 || OwnLights.Exists(l => l == null)))
        {
            _lightSearch = 5f;
            OwnLights.RemoveAll(l => l == null);
            var root = GameObject.Find("FlashlightHeld");
            if (root != null)
                foreach (var l in root.GetComponentsInChildren<FlashlightController>(true))
                {
                    if (l == null || OwnLights.Contains(l)) continue;
                    if (!Lights.ContainsKey(l.Pointer)) RLog.Msg($"Champions of the Sons: flashlight {l.name} under {(l.transform.root != null ? l.transform.root.name : "-")}");
                    OwnLights.Add(l);
                }
        }
        foreach (var light in OwnLights)
        {
            if (light == null) continue;
            if (!Lights.TryGetValue(light.Pointer, out var orig))
                Lights[light.Pointer] = orig = new LightOriginal(light._maxLightIntensity, light._powerDrainRate);
            light._maxLightIntensity = orig.Intensity * (float)intensity;
            light._powerDrainRate = orig.Drain * (float)drain;
        }
    }

    /// <summary>Flashlight controllers whose data now carries the perk factors (self-test).</summary>
    public static int FlashlightsSeen => Lights.Count;
}
