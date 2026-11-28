using Il2CppInterop.Runtime;
using RedLoader;
using TheForest.Utils;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace ChampionsOfTheSons.Mod.Visuals;

/// <summary>
/// Starfall's sky (COS-220): while the meteor falls the world goes dark and burnt orange, and the impact flashes. Two global
/// HDRP volumes whose weights are ramped by code (the way <see cref="ScreenFx"/> does it): a dark one (exposure down, orange
/// filter, orange fog) and a short bright one. Local to each viewer and scaled by how far they stand from where it lands, so
/// a teammate across the map sees nothing. The dark holds until <see cref="Impact"/>, or its time runs out.
/// </summary>
internal static class SkyFx
{
    private const float FadeIn = 0.5f, FadeOut = 3f, FlashOut = 0.4f;

    /// <summary>Full strength within <see cref="Near"/> metres of the impact, none beyond <see cref="Far"/>.</summary>
    private const float Near = 60f, Far = 200f;

    private const float DarkExposure = -1.1f, DarkContrast = 15f, FlashExposure = 1.4f;
    private static readonly Color DarkFilter = new(1f, 0.66f, 0.4f), FogTint = new(1f, 0.45f, 0.18f), FlashFilter = new(1f, 0.88f, 0.7f);

    private static Volume? _dark, _flash;
    private static bool _broken;
    private static Vector3 _center;
    private static float _hold, _level, _flashLevel;

    /// <summary>True from the cast until the impact (self-test).</summary>
    public static bool Held => _hold > 0;

    /// <summary>Weight of the dark volume now, and the highest since the last <see cref="Darken"/> (self-test).</summary>
    public static float Weight => _dark != null ? _dark.weight : 0;
    public static float LastPeak { get; private set; }

    /// <summary>Whether the fog override could be added (self-test log).</summary>
    public static bool HasFog { get; private set; }

    /// <summary>Darkens the sky around <paramref name="center"/> until <see cref="Impact"/>, at most <paramref name="seconds"/> and a moment.</summary>
    public static void Darken(Vector3 center, float seconds)
    {
        if (!Ensure()) return;
        _center = center;
        _hold = seconds + 0.5f;
        LastPeak = 0;
    }

    /// <summary>The meteor landed: a flash, and the dark fades out.</summary>
    public static void Impact(Vector3 center)
    {
        _hold = 0;
        if (_flash == null) return;
        _center = center;
        _flashLevel = 1;
    }

    public static void Update(float dt)
    {
        if (_dark == null || _flash == null) return;
        if (_hold > 0)
        {
            _hold -= dt;
            _level = Mathf.Min(1, _level + dt / FadeIn);
        }
        else if (_level > 0) _level = Mathf.Max(0, _level - dt / FadeOut);
        if (_flashLevel > 0) _flashLevel = Mathf.Max(0, _flashLevel - dt / FlashOut);

        float reach = _level > 0 || _flashLevel > 0 ? Reach() * (FxKit.Reduced ? 0.5f : 1f) : 0;
        _dark.weight = _level * reach;
        _flash.weight = _flashLevel * reach;
        LastPeak = Mathf.Max(LastPeak, _dark.weight);
    }

    /// <summary>Leaving the world: nothing left on the screen.</summary>
    public static void Clear()
    {
        _hold = _level = _flashLevel = 0;
        if (_dark != null) _dark.weight = 0;
        if (_flash != null) _flash.weight = 0;
    }

    private static float Reach()
    {
        var t = LocalPlayer.Transform;
        if (t == null) return 0;
        float d = Vector3.Distance(t.position, _center);
        return 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(Near, Far, d));
    }

    private static bool Ensure()
    {
        if (_dark != null && _flash != null) return true;
        if (_broken) return false;
        try
        {
            _dark = Make("cots-skyfx-dark", 400, out var darkProfile);
            var grade = darkProfile.Add(Il2CppType.Of<ColorAdjustments>(), true).Cast<ColorAdjustments>();
            grade.postExposure.value = DarkExposure;
            grade.postExposure.overrideState = true;
            grade.colorFilter.value = DarkFilter;
            grade.colorFilter.overrideState = true;
            grade.contrast.value = DarkContrast;
            grade.contrast.overrideState = true;
            try
            {
                var fog = darkProfile.Add(Il2CppType.Of<Fog>(), true).Cast<Fog>();
                fog.tint.value = FogTint;
                fog.tint.overrideState = true;
                fog.albedo.value = FogTint;
                fog.albedo.overrideState = true;
                HasFog = true;
            }
            catch (Exception e)
            {
                RLog.Warning($"[COTS] sky effect: no fog tint: {e.Message}");
            }

            _flash = Make("cots-skyfx-flash", 410, out var flashProfile);
            var bright = flashProfile.Add(Il2CppType.Of<ColorAdjustments>(), true).Cast<ColorAdjustments>();
            bright.postExposure.value = FlashExposure;
            bright.postExposure.overrideState = true;
            bright.colorFilter.value = FlashFilter;
            bright.colorFilter.overrideState = true;
            return true;
        }
        catch (Exception e)
        {
            _broken = true;
            _dark = _flash = null;
            RLog.Warning($"[COTS] sky effect unavailable: {e.Message}");
            return false;
        }
    }

    private static Volume Make(string name, float priority, out VolumeProfile profile)
    {
        var go = new GameObject(name);
        UnityEngine.Object.DontDestroyOnLoad(go);
        var volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = priority;
        volume.weight = 0;
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        volume.sharedProfile = profile;
        return volume;
    }
}
