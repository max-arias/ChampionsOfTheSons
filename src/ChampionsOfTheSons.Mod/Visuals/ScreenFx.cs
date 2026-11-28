using Il2CppInterop.Runtime;
using RedLoader;
using SonsSdk;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace ChampionsOfTheSons.Mod.Visuals;

/// <summary>
/// Local full-screen moments (COS-141): a global HDRP volume with a vignette and desaturation whose weight is ramped by
/// code, plus a duck of the game's sound (FMOD master bus; the mod's own sounds play on the core system and are not
/// ducked). Never touches <c>Time.timeScale</c>, so co-op is unaffected. One moment at a time; a new one replaces the old.
/// </summary>
internal static class ScreenFx
{
    private const float FadeIn = 0.06f, FadeOut = 0.18f, Duck = 0.35f;

    private static Volume? _volume;
    private static float _hold, _fade, _strength;
    private static float? _busBefore;
    private static bool _broken;

    /// <summary>Weight of the volume now (self-test).</summary>
    public static float Weight => _volume != null ? _volume.weight : 0;

    /// <summary>True while the game's sound is ducked (self-test).</summary>
    public static bool Ducked => _busBefore != null;

    /// <summary>Highest weight and whether the sound was ducked during the last beat (self-test).</summary>
    public static float LastPeak { get; private set; }
    public static bool LastDucked { get; private set; }

    /// <summary>Starts a beat: in fast, held for <paramref name="seconds"/>, out. <paramref name="strength"/> 0..1.</summary>
    public static void Beat(float seconds, float strength = 1f)
    {
        if (!Ensure()) return;
        _hold = seconds;
        _fade = 0;
        _strength = Mathf.Clamp01(FxKit.Reduced ? strength * 0.5f : strength);
        LastPeak = 0;
        DuckSound(true);
        LastDucked = Ducked;
    }

    /// <summary>Ends the hold early (the payoff), leaving the fade-out.</summary>
    public static void Release()
    {
        _hold = 0;
        DuckSound(false);
    }

    public static void Update(float dt)
    {
        UpdateMood(dt);
        UpdateTremble(dt);
        UpdateBeat(dt);
    }

    private static void UpdateBeat(float dt)
    {
        if (_volume == null) return;
        if (_hold > 0)
        {
            _hold -= dt;
            _fade = Mathf.Min(1, _fade + dt / FadeIn);
            if (_hold <= 0) DuckSound(false);
        }
        else if (_fade > 0) _fade = Mathf.Max(0, _fade - dt / FadeOut);
        _volume.weight = _fade * _strength;
        LastPeak = Mathf.Max(LastPeak, _volume.weight);
    }

    /// <summary>Leaving the world or a cancelled cast: no effect, sound back.</summary>
    public static void Clear()
    {
        ClearMood();
        ClearTremble();
        _hold = 0;
        _fade = 0;
        if (_volume != null) _volume.weight = 0;
        DuckSound(false);
    }

    private static bool Ensure()
    {
        if (_volume != null) return true;
        if (_broken) return false;
        try
        {
            var go = new GameObject("cots-screenfx");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _volume = go.AddComponent<Volume>();
            _volume.isGlobal = true;
            _volume.priority = 500;
            _volume.weight = 0;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var vignette = profile.Add(Il2CppType.Of<Vignette>(), true).Cast<Vignette>();
            vignette.intensity.value = 0.42f;
            vignette.intensity.overrideState = true;
            vignette.smoothness.value = 0.6f;
            vignette.smoothness.overrideState = true;
            var color = profile.Add(Il2CppType.Of<ColorAdjustments>(), true).Cast<ColorAdjustments>();
            color.saturation.value = -55f;
            color.saturation.overrideState = true;
            _volume.sharedProfile = profile;
            return true;
        }
        catch (Exception e)
        {
            _broken = true;
            _volume = null;
            RLog.Warning($"[COTS] screen effect unavailable: {e.Message}");
            return false;
        }
    }

    private static void DuckSound(bool on)
    {
        try
        {
            var bus = SoundTools.MasterBus;
            if (on && _busBefore == null)
            {
                bus.getVolume(out float v);
                _busBefore = v;
                bus.setVolume(v * Duck);
            }
            else if (!on && _busBefore is { } before)
            {
                bus.setVolume(before);
                _busBefore = null;
            }
        }
        catch
        {
            _busBefore = null; // the bus is not there (dedicated server, early load): no duck
        }
    }

    // ---------------------------------------------------------------- mood (Black Hole)

    private static Volume? _mood;
    private static float _moodLeft, _moodFade, _moodStrength;
    private const float MoodIn = 0.6f, MoodOut = 1.2f;

    /// <summary>Weight of the mood volume now (self-tests).</summary>
    public static float MoodWeight => _mood != null ? _mood.weight : 0;

    /// <summary>
    /// Darkens and tints the whole view violet for <paramref name="seconds"/> (Max, 2026-11-28: the sky tint and darkness
    /// while a Black Hole lives add atmosphere). Fades in and out; <see cref="EndMood"/> starts the fade-out early.
    /// </summary>
    public static void Mood(float seconds, float strength = 1f)
    {
        if (!EnsureMood()) return;
        _moodLeft = seconds;
        _moodStrength = Mathf.Clamp01(FxKit.Reduced ? strength * 0.6f : strength);
    }

    public static void EndMood() => _moodLeft = 0;

    private static void UpdateMood(float dt)
    {
        if (_mood == null) return;
        if (_moodLeft > 0)
        {
            _moodLeft -= dt;
            _moodFade = Mathf.Min(1, _moodFade + dt / MoodIn);
        }
        else if (_moodFade > 0) _moodFade = Mathf.Max(0, _moodFade - dt / MoodOut);
        _mood.weight = Mathf.SmoothStep(0, 1, _moodFade) * _moodStrength;
    }

    private static void ClearMood()
    {
        _moodLeft = 0;
        _moodFade = 0;
        if (_mood != null) _mood.weight = 0;
    }

    private static bool EnsureMood()
    {
        if (_mood != null) return true;
        if (_broken) return false;
        try
        {
            var go = new GameObject("cots-screenfx-mood");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _mood = go.AddComponent<Volume>();
            _mood.isGlobal = true;
            _mood.priority = 510;
            _mood.weight = 0;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var color = profile.Add(Il2CppType.Of<ColorAdjustments>(), true).Cast<ColorAdjustments>();
            color.postExposure.value = -0.3f;
            color.postExposure.overrideState = true;
            color.colorFilter.value = new Color(0.66f, 0.5f, 1f);
            color.colorFilter.overrideState = true;
            color.saturation.value = -25f;
            color.saturation.overrideState = true;
            color.contrast.value = 8f;
            color.contrast.overrideState = true;
            var vignette = profile.Add(Il2CppType.Of<Vignette>(), true).Cast<Vignette>();
            vignette.intensity.value = 0.3f;
            vignette.intensity.overrideState = true;
            vignette.smoothness.value = 0.7f;
            vignette.smoothness.overrideState = true;
            _mood.sharedProfile = profile;
            return true;
        }
        catch (Exception e)
        {
            _broken = true;
            _mood = null;
            RLog.Warning($"[COTS] screen mood unavailable: {e.Message}");
            return false;
        }
    }

    // ---------------------------------------------------------------- tremble (Black Hole)

    private static float _trembleWant, _tremble, _kick, _kickLeft, _kickSeconds, _trembleClock;
    private static bool _shifted;
    private static Camera? _shiftedCam;

    /// <summary>The camera's wobble now, in degrees (self-tests).</summary>
    public static float TrembleNow { get; private set; }

    /// <summary>
    /// Asks for a steady tremble of the view of about <paramref name="degrees"/> for this frame; the strongest ask of the
    /// frame wins. It must be asked for every frame, so it ends by itself when its source is gone.
    /// The game's own camera shakes could not be used: its looping shake has one strength whatever it is told, and
    /// scaling its link to the camera drags the aim off (measured, 2026-11-28). This one moves the picture, not the
    /// camera: the aim, the body and the hands stay where they are. Off with reduced effects.
    /// </summary>
    public static void Tremble(float degrees) => _trembleWant = Mathf.Max(_trembleWant, degrees);

    /// <summary>A single jolt of <paramref name="degrees"/> that dies away over <paramref name="seconds"/> (a blast).</summary>
    public static void Kick(float degrees, float seconds)
    {
        if (degrees <= _kick * (_kickSeconds > 0 ? _kickLeft / _kickSeconds : 0)) return;
        _kick = degrees;
        _kickLeft = _kickSeconds = Mathf.Max(0.05f, seconds);
    }

    private static void UpdateTremble(float dt)
    {
        float want = FxKit.Reduced ? 0 : _trembleWant;
        _trembleWant = 0;
        // Eased, so walking in and out of range has no step in it.
        _tremble = Mathf.MoveTowards(_tremble, want, Mathf.Max(0.5f, want * 4f) * dt);
        float kick = 0;
        if (_kickLeft > 0)
        {
            _kickLeft -= dt;
            float k = Mathf.Clamp01(_kickLeft / _kickSeconds);
            kick = FxKit.Reduced ? 0 : _kick * k * k;
        }
        float amount = _tremble + kick;
        TrembleNow = amount;
        var cam = TheForest.Utils.LocalPlayer.MainCam != null ? TheForest.Utils.LocalPlayer.MainCam : Camera.main;
        if (amount < 0.003f || cam == null)
        {
            Unshift();
            return;
        }
        try
        {
            if (_shifted && _shiftedCam != null && _shiftedCam != cam) Unshift();
            _trembleClock += dt;
            // Two noises that never line up, so there is no beat; the jolt is faster and rougher.
            float t = _trembleClock * (11f + 9f * Mathf.Clamp01(kick));
            float x = (Mathf.PerlinNoise(t, 3.7f) - 0.5f) * 2f, y = (Mathf.PerlinNoise(8.3f, t * 1.13f) - 0.5f) * 2f;
            float shift = Mathf.Tan(amount * Mathf.Deg2Rad);
            // From the camera's own projection every frame, so a zoom or a field-of-view change still takes.
            cam.ResetProjectionMatrix();
            var m = cam.projectionMatrix;
            m.m02 += x * shift * m.m00;
            m.m12 += y * shift * m.m11;
            cam.projectionMatrix = m;
            _shifted = true;
            _shiftedCam = cam;
        }
        catch (Exception e)
        {
            if (!_broken) RLog.Warning($"[COTS] tremble unavailable: {e.Message}");
            _shifted = false;
        }
    }

    /// <summary>Gives the camera its own projection back.</summary>
    private static void Unshift()
    {
        if (!_shifted) return;
        _shifted = false;
        try { if (_shiftedCam != null) _shiftedCam.ResetProjectionMatrix(); } catch { /* camera gone */ }
        _shiftedCam = null;
    }

    private static void ClearTremble()
    {
        _trembleWant = _tremble = _kick = _kickLeft = 0;
        TrembleNow = 0;
        Unshift();
    }
}
