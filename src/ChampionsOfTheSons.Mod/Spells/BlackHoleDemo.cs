using ChampionsOfTheSons.Core.Content;
using ChampionsOfTheSons.Core.Rules;
using Sons.Ai.Vail;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Spells;

/// <summary>
/// A Black Hole for the camera (<c>run-selftest.ps1 -Only BlackHoleDemo</c>, windowed): the player steps clear of the tent,
/// loose crates and a few enemies stand where it will open 17 m ahead, then the hole, its whole life and its burst.
/// Plain, it measures the frame times while the hole lives. With the launch option <c>--cots-hole-video</c> it instead
/// writes every frame of the game's own picture to <c>%TEMP%\cots-ui\holevideo\</c> at a fixed 30 frames per second of game
/// time (so the video is smooth however long a frame takes to save); ffmpeg turns those into a video:
/// <c>ffmpeg -framerate 30 -i frame_%05d.png -pix_fmt yuv420p hole.mp4</c>. Never records the screen.
/// </summary>
internal sealed class BlackHoleDemo : IModFeature
{
    private static readonly bool Video = Environment.GetCommandLineArgs().Any(a => a == "--cots-hole-video");
    private static PlayerCharacter Pc => PlayerState.Character;
    private static readonly List<GameObject> Props = new();
    private static readonly List<float> Frames = new();
    private static int _phase, _frame;
    private static float _clock, _next;
    private static bool _done;
    private static Vector3 _at;

    // The view's tremble, its peak in each second of the demo: how strong it is, and that it ends with the hole.
    private static float _secondAt, _peak;
    private static readonly List<string> Tremble = new();

    private static void Jitter()
    {
        _peak = Mathf.Max(_peak, Visuals.ScreenFx.TrembleNow);
        if (_clock - _secondAt < 1f) return;
        Tremble.Add(_peak.ToString("0.00"));
        _secondAt = _clock;
        _peak = 0;
    }

    /// <summary>How far the player steps aside before the cast, and how far ahead the hole opens (m).</summary>
    private const float SideStep = 9f, Ahead = 17f;
    private static string FrameDir => Path.Combine(Path.GetTempPath(), "cots-ui", "holevideo");

    public void Update(float dt, bool inWorld)
    {
        if (_phase == 0 || _done || !inWorld) return;
        _clock += Time.deltaTime;
        if (_phase == 3) Frames.Add(Time.unscaledDeltaTime * 1000f);
        if (_phase >= 2) Jitter();
        if (Video && _phase >= 2)
        {
            try { ScreenCapture.CaptureScreenshot(Path.Combine(FrameDir, $"frame_{_frame++:00000}.png")); }
            catch (Exception e) { SelfTest.Log("holedemo: frame not saved: " + e.Message); }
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
        SelfTest.Add(3f, "holedemo: setup", Setup);
        // Saving every frame takes several times longer than playing it.
        SelfTest.Add(Video ? 170f : 40f, "holedemo: over", () => SelfTest.Check("holedemo: played to its end", _done, $"phase {_phase}, {_clock:0.#} s of game time, {_frame} frames saved"));
    }

    private static void Setup()
    {
        TestKit.Unpause();
        Pc.Stats.SetSource("test.energy", new[] { new StatModifier(StatIds.MaxEnergy, EffectOp.Add, 3000) });
        Pc.Stats.SetSource("test.tank", new[] { new StatModifier(StatIds.MaxHealth, EffectOp.Add, 1e5) });
        // Enough damage that trees in its reach come down and join what circles it.
        Pc.Stats.SetSource("test.hole", new[] { new StatModifier("spell_blackhole_damage", EffectOp.Add, 120) });
        // The test save's player stands facing its tent: step aside, so the view ahead is clear.
        var cam = SpellWorld.Eye;
        var right = cam.right;
        right.y = 0;
        SpellCaster.TeleportPlayer(Visuals.FlameRing.Ground(LocalPlayer.Transform.position + right.normalized * SideStep));
        TestKit.LookLevel();
        float far = Ahead;
        if (Video)
        {
            if (Directory.Exists(FrameDir)) Directory.Delete(FrameDir, true);
            Directory.CreateDirectory(FrameDir);
            Screen.SetResolution(1280, 720, false);
        }
        SelfTest.Log($"holedemo: hole {far:0.#} m ahead, video {Video}");
        _clock = 0;
        _next = 1.5f;
        _phase = 1;
    }

    private static void Stage()
    {
        // The hole is placed, not aimed: straight ahead of the camera, far enough that all of it is in the picture.
        var flat = SpellWorld.Eye.forward;
        flat.y = 0;
        var at = _at = Visuals.FlameRing.Ground(LocalPlayer.Transform.position + flat.normalized * Ahead + Vector3.up);
        for (int i = 0; i < 18; i++)
        {
            var p = UnityEngine.Random.insideUnitCircle * 5f;
            var crate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            crate.name = "cots-demo-crate";
            crate.transform.position = at + new Vector3(p.x, 0.6f + 0.3f * (i % 3), p.y);
            crate.transform.localScale = new Vector3(UnityEngine.Random.Range(0.25f, 0.5f), UnityEngine.Random.Range(0.2f, 0.4f), UnityEngine.Random.Range(0.3f, 0.9f));
            crate.transform.rotation = UnityEngine.Random.rotation;
            var r = crate.GetComponent<Renderer>();
            if (r != null && r.material.HasProperty("_BaseColor")) r.material.SetColor("_BaseColor", new Color(0.3f, 0.2f, 0.12f));
            crate.AddComponent<Rigidbody>().mass = 8;
            Props.Add(crate);
        }
        float ahead = Vector3.Distance(LocalPlayer.Transform.position, at);
        for (int i = 0; i < 3; i++)
        {
            var a = TestKit.Spawn(VailActorTypeId.Carl, Mathf.Max(4f, ahead - 2f), i * 2.5f - 2.5f);
            if (a != null) Props.Add(a.gameObject);
        }
        SelfTest.Log($"holedemo: start ({ahead:0.#} m ahead)");
        if (Video) Time.captureFramerate = 30;
        _next = _clock + 1.2f;
        _phase = 2;
    }

    private static void Cast()
    {
        Frames.Clear();
        SelfTest.Log($"holedemo: cast {SpellEffects.BlackHoleAt(_at)}");
        _next = _clock + (float)Pc.Stats.Get("spell_blackhole_duration") + 4.5f;
        _phase = 3;
    }

    private static void Finish()
    {
        Time.captureFramerate = 0;
        var f = Frames.OrderBy(x => x).ToList();
        if (f.Count > 0 && !Video)
            SelfTest.Log($"holedemo: {f.Count} frames from the cast to after the burst: avg {f.Average():0.0} ms, p95 {f[(int)(f.Count * 0.95f)]:0.0}, p99 {f[(int)(f.Count * 0.99f)]:0.0}, max {f[^1]:0.0}");
        SelfTest.Log("holedemo: tremble of the view, peak degrees in each second from a second before the hole: " + string.Join(" ", Tremble));
        SelfTest.Log($"holedemo: end; {Visuals.BlackHoleFx.LastStormParticles} storm particles, {WorldDamage.Flung} flung, {_frame} frames saved");
        foreach (var p in Props) if (p != null) UnityEngine.Object.Destroy(p);
        Props.Clear();
        _done = true;
    }
}
