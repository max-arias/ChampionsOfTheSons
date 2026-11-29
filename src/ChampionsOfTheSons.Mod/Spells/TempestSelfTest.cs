using ChampionsOfTheSons.Core.Content;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Bridge;
using ChampionsOfTheSons.Mod.Visuals;
using Sons.Ai.Vail;
using TheForest.Utils;
using TheForest.World;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Spells;

/// <summary>Tempest (COS-221): a storm never outlives the world it was cast in, and the spell's self-test.</summary>
public sealed class TempestFeature : IModFeature
{
    public void Update(float dt, bool inWorld)
    {
        if (!inWorld && (TempestFx.Live > 0 || TempestWeather.Held || TempestWeather.Easing)) TempestFx.Clear();
    }

    public void RegisterSelfTests() => TempestSelfTest.Register();
}

/// <summary>
/// COS-221 in game, stepping the spell world itself (the headless game stands still): the storm holds the game's weather and
/// puts it back, its rain does not feed Rain Empowerment, bolts fall at the spell's pace on enemies inside the radius and
/// spread over them, and the stun, fork and damage stats (mastery perks, Whiteout items) change what a bolt does.
/// </summary>
internal static class TempestSelfTest
{
    private static PlayerCharacter Pc => PlayerState.Character;
    private static readonly List<VailActor> Foes = new();

    public static void Register()
    {
        SelfTest.Add(0.5f, "tempest: unpause", TestKit.Unpause);
        SelfTest.Add(1.5f, "tempest: setup", Setup);
        SelfTest.Add(2.5f, "tempest: the storm and its bolts", () => Guard("storm", Storm));
        SelfTest.Add(3.5f, "tempest: stun, fork and damage", () => Guard("stats", Stats));
        SelfTest.Add(4.5f, "tempest: cleanup", Cleanup);
    }

    // ---------------------------------------------------------------- harness

    private static void Guard(string name, Action body)
    {
        try
        {
            body();
        }
        catch (Exception e)
        {
            SelfTest.Check($"tempest: {name}", false, e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
        }
        SpellWorld.Reset();
        SkyFx.Clear();
        Pc.Stats.RemoveSource("test.tempest.stat");
        foreach (var a in Foes)
            if (a != null && EnemyRegistry.Get(a) is { } rt) rt.TestActive = false;
    }

    private static void Setup()
    {
        Pc.SetLevel(Math.Max(Pc.Progress.Level, 60));
        Pc.Stats.SetSource("test.energy", new[] { new StatModifier(StatIds.MaxEnergy, EffectOp.Add, 3000) });
        // Small numbers, so the test enemies live through a whole storm.
        Pc.Stats.SetSource("spell_level", new[] { new StatModifier(StatIds.SpellBaseScale, EffectOp.Mult, 1) });
        Pc.Stats.SetSource("test.tempest.weak", new[] { new StatModifier(TempestRules.Damage, EffectOp.Add, 2 - Pc.Stats.Get(TempestRules.Damage)) });
        SpellWorld.Reset();
        TestKit.LookLevel();
        var plain = WorldState.Rules with { AllowElites = false, PartyLevelOverride = 1 };
        for (int i = 0; i < 4; i++)
            if (TestKit.Spawn(VailActorTypeId.Carl, 110 + i * 3, 50, plain) is { } a) Foes.Add(a);
        SelfTest.Check("tempest: test enemies spawned", Foes.Count == 4, Foes.Count.ToString());
        SelfTest.Check("tempest: the spell has an effect and an aim aid", SpellCaster.IsImplemented("spell.tempest") && SpellControl.AimOf("spell.tempest") != null);
    }

    private static Vector3 Ahead(float forward, float side = 0)
    {
        var t = LocalPlayer.Transform;
        var p = t.position + t.forward * forward + t.right * side;
        return TestKit.GroundAt(p) ?? p;
    }

    private static VailActor Put(int i, Vector3 feet)
    {
        var a = Foes[i];
        a.transform.position = feet;
        if (EnemyRegistry.Get(a) is { } rt) rt.TestActive = true;
        return a;
    }

    private static void Advance(double seconds, float step = 0.1f)
    {
        for (double t = 0; t < seconds - 1e-4; t += step)
        {
            SpellWorld.Step(step);
            EnemyAbilityFeature.Step(step);
            Pc.Spells.Tick(step, Pc.Stats);
        }
    }

    private static float Hp(VailActor a) => a.GetHealth();

    private static int Hits(VailActor a) => EnemyRegistry.Get(a) is { } rt ? Tempest.Struck.GetValueOrDefault(rt) : 0;

    // ---------------------------------------------------------------- the storm

    private static void Storm()
    {
        if (Foes.Count < 4) return;
        var ws = WeatherSystem.Instance;
        bool rainBefore = ws != null && ws.IsRaining;
        var typeBefore = ws != null ? ws.CurrentRainType : WeatherSystem.RainType.None;
        int begunBefore = TempestWeather.Begun, restoredBefore = TempestWeather.Restored;

        // Through the spell bar: it casts and starts its cooldown and the storm.
        Pc.Spells.Equip(0, "spell.tempest");
        Pc.Spells.Tick(1e6, Pc.Stats);
        var st = LocalPlayer.Vitals.Stamina;
        st.SetCurrentValue(st.GetMax());
        var outcome = SpellCaster.Cast(0);
        SelfTest.Check("tempest: casts from the spell bar and starts its cooldown", outcome == SpellCastOutcome.Cast && !Pc.Spells.IsReady(0) && SpellWorld.ZoneCount == 1,
            $"{outcome}, ready {Pc.Spells.IsReady(0)}, {SpellWorld.ZoneCount} zones");
        SpellWorld.Reset();
        SelfTest.Check("tempest: a storm that is cut short gives the weather back", !TempestWeather.Held && TempestFx.Live == 0 && ws != null && ws.IsRaining == rainBefore,
            $"held {TempestWeather.Held}, storms {TempestFx.Live}, raining {ws?.IsRaining} (before {rainBefore})");

        // Measured at a known spot: two enemies inside, well apart, and one outside.
        var at = Ahead(45);
        float radius = SpellWorld.S(TempestRules.Radius), seconds = (float)TempestRules.Seconds(Pc.Stats), every = (float)TempestRules.Between(Pc.Stats);
        float windUp = (float)TempestRules.WindUp;
        var side = LocalPlayer.Transform.right;
        var middle = Put(0, at);
        var inside = Put(1, at + side * radius * 0.6f);
        var outside = Put(2, at + side * (radius + 6));
        float hpMiddle = Hp(middle), hpInside = Hp(inside), hpOutside = Hp(outside);
        Tempest.ResetCounters();
        Tempest.Launch(at);

        SelfTest.Check("tempest: the storm is running and holds the weather", SpellWorld.ZoneCount == 1 && TempestFx.Live == 1 && TempestWeather.Held && TempestWeather.Begun == begunBefore + 2,
            $"{SpellWorld.ZoneCount} zones, {TempestFx.Live} storms, held {TempestWeather.Held}, begun {TempestWeather.Begun - begunBefore}");
        SelfTest.Check("tempest: it rains hard", ws != null && ws.IsRaining && ws.CurrentRainType == WeatherSystem.RainType.Heavy, $"raining {ws?.IsRaining}, {ws?.CurrentRainType}");
        SkyFx.Update(2.5f);
        SelfTest.Check("tempest: the sky darkens near the storm", SkyFx.HeldOf(SkyFx.Grade.Storm) && SkyFx.WeightOf(SkyFx.Grade.Storm) > 0.4f,
            $"held {SkyFx.HeldOf(SkyFx.Grade.Storm)}, weight {SkyFx.WeightOf(SkyFx.Grade.Storm):0.00}");

        Advance(windUp - 0.3);
        SelfTest.Check("tempest: the storm gathers before the first bolt", Tempest.Bolts == 0 && TempestSky.LiveDecks == 1, $"{Tempest.Bolts} bolts, {TempestSky.LiveDecks} cloud decks");
        Advance(1.5);
        if (!rainBefore)
            SelfTest.Check("tempest: the spell's rain does not feed Rain Empowerment", !EnemyAbilityFeature.Raining && TempestWeather.OnlySpellRain,
                $"enemies see rain {EnemyAbilityFeature.Raining}, only the spell's {TempestWeather.OnlySpellRain}");
        else SelfTest.Log("tempest: it was raining before the cast, so the Rain Empowerment exemption cannot be seen here");

        Advance(seconds - 1.2 + 0.5);
        int expected = Mathf.FloorToInt(seconds / every) + 1;
        SelfTest.Check("tempest: bolts fall at the spell's pace", Math.Abs(Tempest.Bolts - expected) <= 1, $"{Tempest.Bolts} bolts in {seconds:0.#} s, one every {every:0.##} s");
        SelfTest.Check("tempest: every bolt has its thunder and is drawn", TempestFx.Thunders >= Tempest.Bolts && TempestSky.BoltsDrawn >= Tempest.Bolts,
            $"{TempestFx.Thunders} thunderclaps, {TempestSky.BoltsDrawn} bolts drawn");
        SelfTest.Check("tempest: both enemies inside are struck and hurt", Hp(middle) < hpMiddle && Hp(inside) < hpInside,
            $"middle {hpMiddle:0.#} -> {Hp(middle):0.#}, inside {hpInside:0.#} -> {Hp(inside):0.#}");
        SelfTest.Check("tempest: the bolts are spread evenly over them", Math.Abs(Hits(middle) - Hits(inside)) <= 1 && Hits(middle) + Hits(inside) == Tempest.Bolts,
            $"{Hits(middle)} and {Hits(inside)} of {Tempest.Bolts}");
        SelfTest.Check("tempest: outside the radius nothing is struck", Hp(outside) >= hpOutside && Hits(outside) == 0, $"{hpOutside:0.#} -> {Hp(outside):0.#}");
        if (!rainBefore)
            SelfTest.Check("tempest: when the storm ends its rain eases off first", !TempestWeather.Held && TempestWeather.Easing && ws != null && ws.IsRaining
                                                                                    && ws.CurrentRainType == WeatherSystem.RainType.Light && TempestWeather.OnlySpellRain,
                $"held {TempestWeather.Held}, easing {TempestWeather.Easing}, raining {ws?.IsRaining} {ws?.CurrentRainType}");
        Advance(TempestRules.EaseSeconds + 1.2);
        SelfTest.Check("tempest: when it ends nothing is left and the weather is what it was",
            SpellWorld.ZoneCount == 0 && SpellFx.LiveCount == 0 && TempestFx.Live == 0 && TempestSky.LiveBolts == 0 && !TempestWeather.Held && !TempestWeather.Easing
            && TempestWeather.Restored == restoredBefore + 2
            && ws != null && ws.IsRaining == rainBefore && ws.CurrentRainType == typeBefore,
            $"{SpellWorld.ZoneCount} zones, effects [{SpellFx.LiveNames}], storms {TempestFx.Live}, held {TempestWeather.Held}, restored {TempestWeather.Restored - restoredBefore}, " +
            $"raining {ws?.IsRaining} {ws?.CurrentRainType} (before {rainBefore} {typeBefore})");
    }

    // ---------------------------------------------------------------- stats the perks and items change

    private static void Stats()
    {
        if (Foes.Count < 4) return;
        var at = Ahead(45);
        var side = LocalPlayer.Transform.right;

        // One bolt on a lone enemy: the plain hit.
        var foe = Put(0, at);
        float hp = Hp(foe);
        Tempest.ResetCounters();
        Tempest.Launch(at);
        Advance(TempestRules.WindUp + 0.15);
        float plain = hp - Hp(foe);
        SelfTest.Check("tempest: a bolt hurts and does not stun by itself", plain > 0 && EnemyRegistry.Get(foe) is { } r0 && !r0.Combat.Stunned, $"-{plain:0.##}");
        SpellWorld.Reset();

        // Whiteout: three pieces, +150%.
        Pc.Stats.SetSource("test.tempest.stat", new[] { new StatModifier(TempestRules.DamageMult, EffectOp.Add, 1.5) });
        hp = Hp(foe);
        Tempest.Launch(at);
        Advance(TempestRules.WindUp + 0.15);
        float boosted = hp - Hp(foe);
        SelfTest.Check("tempest: the damage multiplier raises a bolt", boosted > plain * 1.8f, $"-{plain:0.##} plain, -{boosted:0.##} at x2.5");
        SpellWorld.Reset();

        // Thunderclap.
        Pc.Stats.SetSource("test.tempest.stat", new[] { new StatModifier(TempestRules.Stun, EffectOp.Add, 1) });
        Tempest.Launch(at);
        Advance(TempestRules.WindUp + 0.15);
        SelfTest.Check("tempest: with the stun stat a struck enemy is stunned", EnemyRegistry.Get(foe) is { } r1 && r1.Combat.Stunned);
        SpellWorld.Reset();

        // Forked Lightning: two more within reach of the first, far enough apart that the splash does not touch them.
        Pc.Stats.SetSource("test.tempest.stat", new[] { new StatModifier(TempestRules.Fork, EffectOp.Add, 2) });
        var second = Put(1, at + side * 4f);
        var third = Put(2, at + LocalPlayer.Transform.forward * 4f); // every pair within fork reach, none within the splash
        float hp2 = Hp(second), hp3 = Hp(third);
        hp = Hp(foe);
        Tempest.ResetCounters();
        Tempest.Launch(at);
        Advance(TempestRules.WindUp + 0.15);
        int hurt = (Hp(foe) < hp ? 1 : 0) + (Hp(second) < hp2 ? 1 : 0) + (Hp(third) < hp3 ? 1 : 0);
        SelfTest.Check("tempest: with the fork stat one bolt reaches two more enemies", Tempest.Bolts == 1 && Tempest.Forks == 2 && hurt == 3,
            $"{Tempest.Bolts} bolt, {Tempest.Forks} forks, {hurt} of 3 hurt");
    }

    private static void Cleanup()
    {
        foreach (var a in Foes)
            if (a != null) TestKit.Kill(a);
        Foes.Clear();
        SpellWorld.Reset();
        SkyFx.Clear();
        Pc.Stats.RemoveSource("test.energy");
        Pc.Stats.RemoveSource("test.tempest.weak");
        Pc.Stats.RemoveSource("test.tempest.stat");
        Pc.Spells.Equip(0, null);
        SelfTest.Check("tempest: no storm is left behind", !TempestWeather.Held && !TempestWeather.Easing && TempestFx.Live == 0 && TempestSky.LiveDecks == 0);
    }
}

/// <summary>
/// A Tempest for the camera (<c>run-selftest.ps1 -Only TempestDemo</c>, windowed), after <see cref="BlackHoleDemo"/>: the
/// player is moved to a clear view, a few enemies stand where the storm will be, then one whole cast with its mastery stats.
/// With the launch option <c>--cots-tempest-video</c> every frame of the game's own picture is written to
/// <c>%TEMP%\cots-ui\tempestvideo\</c> at a fixed 30 frames per second of game time; ffmpeg turns those into a video:
/// <c>ffmpeg -framerate 30 -i frame_%05d.png -pix_fmt yuv420p tempest.mp4</c>. Never records the screen.
/// </summary>
internal sealed class TempestDemo : IModFeature
{
    private static readonly bool Video = Environment.GetCommandLineArgs().Any(a => a == "--cots-tempest-video");
    private static PlayerCharacter Pc => PlayerState.Character;
    private static readonly List<VailActor> Foes = new();
    private static int _phase, _frame;
    private static float _clock, _next;
    private static bool _done;
    private static Vector3 _at;

    private const float Distance = 30f;
    private static string FrameDir => Path.Combine(Path.GetTempPath(), "cots-ui", "tempestvideo");

    public void Update(float dt, bool inWorld)
    {
        if (_phase == 0 || _done || !inWorld) return;
        _clock += Time.deltaTime;
        if (Video && _phase >= 2)
        {
            try { ScreenCapture.CaptureScreenshot(Path.Combine(FrameDir, $"frame_{_frame++:00000}.png")); }
            catch (Exception e) { SelfTest.Log("tempestdemo: frame not saved: " + e.Message); }
        }
        if (_clock < _next) return;
        switch (_phase)
        {
            case 1: Stage(); break;
            case 2: Cast(); break;
            case 3: Finish(); break;
        }
    }

    public void RegisterSelfTests()
    {
        SelfTest.Add(3f, "tempestdemo: setup", Setup);
        // Saving every frame takes several times longer than playing it.
        SelfTest.Add(Video ? 300f : 60f, "tempestdemo: over", () =>
            SelfTest.Check("tempestdemo: played to its end", _done, $"phase {_phase}, {_clock:0.#} s of game time, {_frame} frames saved"));
    }

    private static void Setup()
    {
        TestKit.Unpause();
        Pc.SetLevel(Math.Max(Pc.Progress.Level, 60));
        Pc.Stats.SetSource("test.energy", new[] { new StatModifier(StatIds.MaxEnergy, EffectOp.Add, 3000) });
        Pc.Stats.SetSource("test.tank", new[] { new StatModifier(StatIds.MaxHealth, EffectOp.Add, 1e5) });
        // The whole spell: Thunderclap and Forked Lightning on (Long Storm left off to keep the video short).
        Pc.Stats.SetSource("test.tempest.demo", new[] { new StatModifier(TempestRules.Stun, EffectOp.Add, 1), new StatModifier(TempestRules.Fork, EffectOp.Add, 2) });
        TestKit.LookLevel();
        // The storm overhead should be in the picture: a place that sees the sky above the spot.
        bool clear = TestKit.FindVantage(Distance, _ => Vector3.up * TempestSky.CloudHeight, out _at, maxTrees: 2)
                     || TestKit.FindVantage(Distance, _ => Vector3.up * TempestSky.CloudHeight, out _at);
        if (Video)
        {
            if (Directory.Exists(FrameDir)) Directory.Delete(FrameDir, true);
            Directory.CreateDirectory(FrameDir);
            Screen.SetResolution(1280, 720, false);
        }
        SelfTest.Log($"tempestdemo: storm {Distance:0} m ahead, clear view {clear}, video {Video}");
        _clock = 0;
        _next = 1.5f;
        _phase = 1;
    }

    private static void Stage()
    {
        var plain = WorldState.Rules with { AllowElites = false, PartyLevelOverride = 60 };
        foreach (var (f, s) in new (float Forward, float Side)[] { (Distance, 0), (Distance - 4, -6), (Distance + 3, 7), (Distance + 7, -3), (Distance - 2, 11), (Distance + 9, 9) })
            if (TestKit.Spawn(VailActorTypeId.Carl, f, s, plain, inView: true) is { } a) Foes.Add(a);
        if (Video) Time.captureFramerate = 30;
        SelfTest.Log($"tempestdemo: start, {Foes.Count} enemies");
        _next = _clock + 2f;
        _phase = 2;
    }

    private static void Cast()
    {
        Tempest.ResetCounters();
        Tempest.Launch(_at);
        _next = _clock + (float)(TempestRules.WindUp + TempestRules.Seconds(Pc.Stats) + TempestRules.EaseSeconds) + 5f;
        _phase = 3;
    }

    private static void Finish()
    {
        Time.captureFramerate = 0;
        var ws = WeatherSystem.Instance;
        SelfTest.Log($"tempestdemo: end; {Tempest.Bolts} bolts, {Tempest.Forks} forks, {TempestFx.Thunders} thunderclaps, {_frame} frames saved; " +
                     $"weather held {TempestWeather.Held}, raining {ws?.IsRaining}, world damage last {WorldDamage.Last}");
        foreach (var a in Foes)
            if (a != null) TestKit.Kill(a);
        Foes.Clear();
        Pc.Stats.RemoveSource("test.energy");
        Pc.Stats.RemoveSource("test.tank");
        Pc.Stats.RemoveSource("test.tempest.demo");
        _done = true;
    }
}
