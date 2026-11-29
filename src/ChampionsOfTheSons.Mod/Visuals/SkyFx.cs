using Il2CppInterop.Runtime;
using RedLoader;
using TheForest.Utils;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace ChampionsOfTheSons.Mod.Visuals;

/// <summary>
/// A spell's sky (COS-220, COS-221): the world around a spot goes dark in the spell's colour, and flashes. Global HDRP volumes
/// whose weights are ramped by code (the way <see cref="ScreenFx"/> does it): one dark volume per <see cref="Grade"/>
/// (exposure down, a colour filter, a fog tint) and a short bright one. Local to each viewer and scaled by how far they stand
/// from the spot, so a teammate across the map sees nothing. A dark holds until it is lifted or its time runs out.
/// </summary>
internal static class SkyFx
{
    /// <summary>Ember: Starfall's burnt orange. Storm: Tempest's cold blue-grey.</summary>
    public enum Grade { Ember, Storm }


    /// <summary>Full strength within <see cref="Near"/> metres of the spot, none beyond <see cref="Far"/>.</summary>
    private const float Near = 60f, Far = 200f;

    private sealed class Dark
    {
        public float Exposure, Contrast, Saturation, FadeIn, FadeOut;
        public Color Filter, Fog;
        public Volume? Volume;
        public Vector3 Center;
        public float Hold, Level, Peak;
    }

    private static readonly Dark[] Darks =
    {
        new() { Exposure = -1.1f, Contrast = 15f, Saturation = 0f, FadeIn = 0.5f, FadeOut = 3f, Filter = new Color(1f, 0.66f, 0.4f), Fog = new Color(1f, 0.45f, 0.18f) },
        // The storm's dark comes on over its wind-up and lifts slowly, with the easing rain.
        new() { Exposure = -0.8f, Contrast = 12f, Saturation = -25f, FadeIn = 2f, FadeOut = 5f, Filter = new Color(0.7f, 0.8f, 1f), Fog = new Color(0.45f, 0.55f, 0.7f) },
    };

    private static Volume? _flash;
    private static ColorAdjustments? _flashGrade;
    private static bool _broken;
    private static Vector3 _flashCenter;
    private static float _flashLevel, _flashOut = 0.4f;

    /// <summary>True from the cast until the dark is lifted (self-test). Without an argument: Starfall's.</summary>
    public static bool Held => Darks[0].Hold > 0;
    public static bool HeldOf(Grade grade) => Darks[(int)grade].Hold > 0;

    /// <summary>Weight of a dark volume now, and the highest since its last <see cref="Darken"/> (self-test).</summary>
    public static float Weight => WeightOf(Grade.Ember);
    public static float LastPeak => Darks[0].Peak;
    public static float WeightOf(Grade grade) => Darks[(int)grade].Volume is { } v ? v.weight : 0;

    /// <summary>Whether the fog override could be added (self-test log).</summary>
    public static bool HasFog { get; private set; }

    /// <summary>Darkens the sky around <paramref name="center"/> until it is lifted, at most <paramref name="seconds"/> and a moment.</summary>
    public static void Darken(Vector3 center, float seconds, Grade grade = Grade.Ember)
    {
        if (!Ensure()) return;
        var d = Darks[(int)grade];
        d.Center = center;
        d.Hold = Mathf.Max(d.Hold, seconds + 0.5f);
        d.Peak = 0;
    }

    /// <summary>Lets a dark fade out now.</summary>
    public static void Lift(Grade grade) => Darks[(int)grade].Hold = 0;

    /// <summary>Starfall's meteor landed: a flash, and its dark fades out.</summary>
    public static void Impact(Vector3 center)
    {
        Lift(Grade.Ember);
        Flash(center, 1.4f, new Color(1f, 0.88f, 0.7f), 0.4f);
    }

    /// <summary>A flash of light seen from near <paramref name="center"/>: exposure up by <paramref name="stops"/>, gone after <paramref name="seconds"/>.</summary>
    public static void Flash(Vector3 center, float stops, Color filter, float seconds)
    {
        if (!Ensure() || _flashGrade == null) return;
        _flashCenter = center;
        _flashGrade.postExposure.value = stops;
        _flashGrade.colorFilter.value = filter;
        _flashOut = Mathf.Max(0.05f, seconds);
        _flashLevel = 1;
    }

    public static void Update(float dt)
    {
        if (_flash == null) return;
        float reduced = FxKit.Reduced ? 0.5f : 1f;
        foreach (var d in Darks)
        {
            if (d.Volume == null) continue;
            if (d.Hold > 0)
            {
                d.Hold -= dt;
                d.Level = Mathf.Min(1, d.Level + dt / d.FadeIn);
            }
            else if (d.Level > 0) d.Level = Mathf.Max(0, d.Level - dt / d.FadeOut);
            d.Volume.weight = d.Level > 0 ? d.Level * Reach(d.Center) * reduced : 0;
            d.Peak = Mathf.Max(d.Peak, d.Volume.weight);
        }
        if (_flashLevel > 0) _flashLevel = Mathf.Max(0, _flashLevel - dt / _flashOut);
        _flash.weight = _flashLevel > 0 ? _flashLevel * Reach(_flashCenter) * reduced : 0;
    }

    /// <summary>Leaving the world: nothing left on the screen.</summary>
    public static void Clear()
    {
        foreach (var d in Darks)
        {
            d.Hold = d.Level = 0;
            if (d.Volume != null) d.Volume.weight = 0;
        }
        _flashLevel = 0;
        if (_flash != null) _flash.weight = 0;
    }

    private static float Reach(Vector3 center)
    {
        var t = LocalPlayer.Transform;
        if (t == null) return 0;
        float d = Vector3.Distance(t.position, center);
        return 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(Near, Far, d));
    }

    private static bool Ensure()
    {
        if (_flash != null) return true;
        if (_broken) return false;
        try
        {
            for (int i = 0; i < Darks.Length; i++)
            {
                var d = Darks[i];
                d.Volume = Make("cots-skyfx-" + ((Grade)i).ToString().ToLowerInvariant(), 400 + i, out var profile);
                var grade = profile.Add(Il2CppType.Of<ColorAdjustments>(), true).Cast<ColorAdjustments>();
                grade.postExposure.value = d.Exposure;
                grade.postExposure.overrideState = true;
                grade.colorFilter.value = d.Filter;
                grade.colorFilter.overrideState = true;
                grade.contrast.value = d.Contrast;
                grade.contrast.overrideState = true;
                grade.saturation.value = d.Saturation;
                grade.saturation.overrideState = true;
                try
                {
                    var fog = profile.Add(Il2CppType.Of<Fog>(), true).Cast<Fog>();
                    fog.tint.value = d.Fog;
                    fog.tint.overrideState = true;
                    fog.albedo.value = d.Fog;
                    fog.albedo.overrideState = true;
                    HasFog = true;
                }
                catch (Exception e)
                {
                    RLog.Warning($"[COTS] sky effect: no fog tint: {e.Message}");
                }
            }

            _flash = Make("cots-skyfx-flash", 410, out var flashProfile);
            _flashGrade = flashProfile.Add(Il2CppType.Of<ColorAdjustments>(), true).Cast<ColorAdjustments>();
            _flashGrade.postExposure.value = 1.4f;
            _flashGrade.postExposure.overrideState = true;
            _flashGrade.colorFilter.value = Color.white;
            _flashGrade.colorFilter.overrideState = true;
            return true;
        }
        catch (Exception e)
        {
            _broken = true;
            _flash = null;
            foreach (var d in Darks) d.Volume = null;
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
