using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Spells;
using HarmonyLib;
using RedLoader;
using Sons.Weapon;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.PerkHooks;

/// <summary>
/// Game side of the perks that react to the world every frame (COS-87): Light the Way (flashlight data), Momentum Transfer and
/// Bunny Hopping (landing burst). Rules and numbers are in Core (<see cref="PerkRules"/>).
/// </summary>
[HarmonyPatch]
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
    private static readonly Queue<FlashlightController> NewLights = new();

    /// <summary>Only records the controller; the perk is applied from the mod's update (never change game objects in setup).</summary>
    [HarmonyPatch(typeof(FlashlightController), nameof(FlashlightController.Initialize))]
    [HarmonyPostfix]
    private static void AfterFlashlightInit(FlashlightController __instance)
    {
        if (__instance != null && NewLights.Count < 16 && __instance.TryCast<FlashlightController>() != null) NewLights.Enqueue(__instance);
    }

    private static void ApplyFlashlights()
    {
        using var perf = Perf.Perf.Scope(PerfLights);
        var (intensity, drain) = PerkRules.Flashlight(Pc.Stats);
        AppliedLight = (intensity, drain);
        // COS-257: flashlights are picked up when the game initialises them (AfterFlashlightInit), never by a search
        // (COS-140: a scan of every object cost ~60 ms, the name search 5-8 ms).
        while (NewLights.Count > 0)
        {
            var l = NewLights.Dequeue();
            if (l != null && !OwnLights.Contains(l)) OwnLights.Add(l);
        }
        OwnLights.RemoveAll(l => l == null);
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
