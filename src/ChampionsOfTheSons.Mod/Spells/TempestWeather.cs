using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Bridge;
using HarmonyLib;
using RedLoader;
using Sons.Atmosphere;
using TheForest.World;

namespace ChampionsOfTheSons.Mod.Spells;

/// <summary>
/// Tempest's hold on the game's weather (COS-221), on the machine that owns the world (the host or single player: weather
/// reaches clients only through the game's own replicated state). The first storm remembers the weather it found and
/// forces heavy rain, full storm clouds and storm wind. When the last one ends the rain eases to light for a few seconds and
/// then what was found is put back (probed in game, 2026-11-28: rain, cloud state and storm factor change at once, the wind
/// follows in a few seconds; the world stays wet for a while, as after real rain). The spell's rain is never written to a
/// save and does not count for Rain Empowerment.
/// </summary>
internal static class TempestWeather
{
    private readonly record struct Found(bool Raining, WeatherSystem.RainType Type, int CloudState, float Target, float Current, float Wind);

    private const float StormWind = 3f, EaseClouds = 0.3f, EaseWind = 1.6f;

    private static readonly StormHold<Found> Hold = new();
    private static Found _found;
    private static float _easeLeft;
    private static bool _warned;

    public static bool Held => Hold.Held;

    /// <summary>The storm is over and its rain is easing off before the old weather returns.</summary>
    public static bool Easing => _easeLeft > 0;

    /// <summary>It rains only because of the spell: not weather the Rain Empowerment affix feeds on.</summary>
    public static bool OnlySpellRain => (Hold.Held || Easing) && !_found.Raining;

    /// <summary>Storms begun and weather restores done (self-test).</summary>
    public static int Begun { get; private set; }
    public static int Restored { get; private set; }

    /// <summary>A storm starts holding the weather. False when this machine does not own the weather: nothing to release later.</summary>
    public static bool Begin()
    {
        if (!EnemyRegistry.IsAuthority) return false;
        WeatherSystem ws;
        try
        {
            ws = WeatherSystem.Instance;
            if (ws == null) return false;
        }
        catch (Exception e)
        {
            Warn("no weather system", e);
            return false;
        }
        // A storm cast while the last one's rain is easing goes back to the weather from before that one, not to the easing rain.
        var before = Easing ? _found : default;
        bool easing = Easing;
        _easeLeft = 0;
        Found taken = default;
        if (!Hold.Begin(() => taken = easing ? before : Snapshot(ws))) return true; // another storm already holds it: this one only keeps it going
        _found = taken;
        Begun++;
        Try("rain", () => ws.StartRaining(WeatherSystem.RainType.Heavy));
        Try("storm clouds", () =>
        {
            ws.SetTargetStormFactor(1f);
            if (CloudManager.TryGetInstance(out var cm) && cm != null) cm.SetCurrentStormFactor(1f); // at once, not over the game's 20 s
        });
        Try("wind", () => WindManager.SetStormIntensityMultiplier(StormWind));
        return true;
    }

    /// <summary>A storm that held the weather is over: with no other storm left, the rain eases off, then the old weather returns.</summary>
    public static void End()
    {
        if (!Hold.End(out var found)) return;
        _found = found;
        if (found.Raining)
        {
            // It was raining before: straight back to that rain.
            Restore(found);
            return;
        }
        _easeLeft = (float)TempestRules.EaseSeconds;
        Try("ease", () =>
        {
            var ws = WeatherSystem.Instance;
            if (ws == null) return;
            ws.StartRaining(WeatherSystem.RainType.Light);
            ws.SetTargetStormFactor(EaseClouds);
            if (CloudManager.TryGetInstance(out var cm) && cm != null) cm.SetCurrentStormFactor(EaseClouds);
        });
        Try("ease wind", () => WindManager.SetStormIntensityMultiplier(EaseWind));
    }

    /// <summary>Called with the spell world's dt.</summary>
    public static void Step(float dt)
    {
        if (_easeLeft <= 0) return;
        _easeLeft -= dt;
        if (_easeLeft <= 0) Restore(_found);
    }

    /// <summary>Every hold and any easing ends now: the old weather is back at once.</summary>
    public static void Clear()
    {
        bool easing = Easing;
        _easeLeft = 0;
        if (Hold.Clear(out var found)) Restore(found);
        else if (easing) Restore(_found);
    }

    /// <summary>The game's own sky lightning (flash and far thunder, replicated to clients): once, as a storm arrives.</summary>
    public static void Lightning()
    {
        if (!Hold.Held || !EnemyRegistry.IsAuthority) return;
        Try("lightning", () => WeatherSystem.Instance.TriggerLightning());
    }

    private static Found Snapshot(WeatherSystem ws)
    {
        float target = 0, current = 0, wind = 1;
        try
        {
            if (CloudManager.TryGetInstance(out var cm) && cm != null)
            {
                target = cm._cloudStormFactor;
                current = cm._currentCloudStormFactor;
            }
            if (WindManager._instance != null) wind = WindManager._instance._stormIntensityMultiplier;
        }
        catch (Exception e)
        {
            Warn("reading clouds and wind", e);
        }
        return new Found(ws.IsRaining, ws.CurrentRainType, (int)ws.CloudStateValue, target, current, wind);
    }

    private static void Restore(Found found)
    {
        Restored++;
        Try("restore rain", () =>
        {
            var ws = WeatherSystem.Instance;
            if (ws == null) return;
            if (found.Raining) ws.StartRaining(found.Type);
            else ws.StopRaining();
            ws.SetTargetStormFactor(found.Target);
            if (CloudManager.TryGetInstance(out var cm) && cm != null) cm.SetCurrentStormFactor(found.Current);
        });
        Try("restore wind", () => WindManager.SetStormIntensityMultiplier(found.Wind));
    }

    /// <summary>The weather a save should hold while a storm is on or easing: what was there before it.</summary>
    internal static void Unstorm(WeatherSystem.WeatherSystemSaveData data)
    {
        if ((!Hold.Held && !Easing) || data == null) return;
        data._isRaining = _found.Raining;
        data._currentRainType = (int)_found.Type;
        data._cloudState = _found.CloudState;
        SavesCleaned++;
    }

    /// <summary>Weather saves written without the spell's storm (self-test).</summary>
    public static int SavesCleaned { get; private set; }

    private static void Try(string what, Action body)
    {
        try
        {
            body();
        }
        catch (Exception e)
        {
            Warn(what, e);
        }
    }

    private static void Warn(string what, Exception e)
    {
        if (_warned) return;
        _warned = true;
        RLog.Warning($"[COTS] tempest weather: {what} failed: {e.Message}");
    }
}

/// <summary>The game's weather save never holds a storm the spell made (COS-221): a fresh save-data object is edited, the live weather is not.</summary>
[HarmonyPatch]
internal static class TempestSavePatch
{
    [HarmonyPatch(typeof(WeatherSystem), nameof(WeatherSystem.Sons_Save_ISaveGameSerializer_TheForest_World_WeatherSystem_WeatherSystemSaveData__OnSerialize))]
    [HarmonyPostfix]
    private static void AfterSerialize(WeatherSystem.WeatherSystemSaveData __result)
    {
        try
        {
            TempestWeather.Unstorm(__result);
        }
        catch (Exception e)
        {
            RLog.Error($"Champions of the Sons: cleaning the storm from the weather save failed: {e}");
        }
    }
}
