using RedLoader;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Visuals;

/// <summary>
/// The Black Hole's look (Max, 2026-11-28): a black sphere with a thin white-hot ring at its edge, a wide flat accretion disc
/// (white-hot inside, violet outside, fine concentric lines) that reads as a bright horizontal bar from the ground, the
/// disc's far side bent into a glowing arc over and under the sphere, and a soft halo. It starts small and swells.
/// It is violent: the ring flickers, the disc spins up, lightning snaps to the ground, streaks of light spiral in from far
/// out and the ground under it is torn up into it (<see cref="Storm"/>); the camera shakes nearby.
/// Built on the bundle's Fx_BlackHole (core, lens, debris) with meshes and textures made here, since the layers need
/// shapes the bundle does not have; all on the bundle's Cots/Fx shader.
/// </summary>
internal static partial class BlackHoleFx
{
    /// <summary>The sphere's radius in the prefab's units (its core mesh has radius 1, scaled 0.22).</summary>
    private const float R = 0.22f;

    private static readonly Color Hot = new(1f, 0.86f, 0.74f), Violet = new(0.6f, 0.34f, 1f), Pink = new(0.9f, 0.55f, 1f);

    /// <summary>Seconds to swell from <see cref="StartScale"/> to full size.</summary>
    private const float GrowSeconds = 1.3f, StartScale = 0.12f, DiscTilt = -12f;

    /// <summary>Brightness of the ring, arc and bar before the flicker; seconds over which the hole grows angrier.</summary>
    private const float RingGlow = 9f, ArcGlow = 6f, BarGlow = 9f, MenaceSeconds = 8f;

    /// <summary>Camera shake: only within this distance of the hole (m).</summary>
    private const float ShakeRange = 32f;

    /// <summary>The steady tremble right under an angry hole, and the burst's jolt at point-blank range, in degrees of view
    /// (Max, 2026-11-28: the first version shook too much).</summary>
    private const float TrembleDegrees = 0.5f, KickDegrees = 1.6f;


    private sealed class Hole
    {
        public Transform Holder = null!, Layers = null!, Disc = null!;
        public Quaternion Tilt;
        public Material? Ring, Arc, Bar;
        public Light? Light;
        public float LightBase, Born, Spin, BoltIn, GroundY;
        public Vector3 Full;
        public float EndFrom = -1, EndSeconds;
        public Storm? Storm;
        public bool Grown;
    }

    private static Texture2D? _ring, _arc, _streak, _glow, _disc, _chip, _wave;
    private static Mesh? _quad, _annulus;
    private static readonly List<Transform> Boards = new();
    private static readonly List<Hole> Holes = new();
    private static Material? _source;

    /// <summary>Layers added to the last hole built (self-tests).</summary>
    public static int LastLayers { get; private set; }

    /// <summary>Holes alive now, and particles in the last storm stepped (self-tests).</summary>
    public static int Live => Holes.Count;
    public static int LastStormParticles { get; private set; }

    /// <summary>Makes the textures and meshes ahead of the first cast (a quarter second of work that would otherwise hitch it).</summary>
    public static void Warm()
    {
        try
        {
            Ring(); Arc(); Streak(); Glow(); Disc(); Chip(); Wave(); Quad(); Annulus();
        }
        catch (Exception e)
        {
            RLog.Warning($"[COTS] black hole warm-up: {e.Message}");
        }
    }

    /// <summary>Adds the layers to a spawned Fx_BlackHole (<paramref name="holder"/> from FxKit.Spawn).</summary>
    public static void Build(GameObject holder)
    {
        LastLayers = 0;
        try
        {
            Material? source = null;
            Light? light = null;
            foreach (var r in holder.GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name;
                // The disc replaces the old sprite swirl, the storm the old grey puffs.
                if (n == "swirl" || n == "debris") r.gameObject.SetActive(false);
                else if (n == "rim")
                {
                    source = r.sharedMaterial;
                    if (_sphere == null && r.GetComponent<MeshFilter>() is { } ball) _sphere = ball.sharedMesh;
                }
                // Everything draws after the lens (it shows the scene from before the transparents, so it would paint over
                // anything drawn earlier inside its sphere): halo, disc, then the black sphere over the disc's far side.
                if (n == "core")
                {
                    // Solid black (the prefab's core fades towards its edge and takes the spell's tint).
                    var m = r.material;
                    m.renderQueue = 3060;
                    m.SetFloat("_Fresnel", 0);
                    m.SetColor("_TintColor", new Color(0, 0, 0, 1));
                }
                else if (n == "rim") r.material.renderQueue = 3061;
            }
            if (source == null) return;
            _source = source;
            foreach (var l in holder.GetComponentsInChildren<Light>(true)) light = l;
            var root = new GameObject("hole-layers").transform;
            root.SetParent(holder.transform, false);
            var hole = new Hole { Holder = holder.transform, Layers = root, Born = Time.time, Full = holder.transform.localScale, Light = light };
            if (light != null) hole.LightBase = light.intensity;

            Layer(root, "halo", Quad(), Mat(source, Glow(), Violet, 1.7f, 3050), Vector3.one * R * 10f, board: true);
            hole.Disc = Layer(root, "disc", Annulus(), Mat(source, Disc(), Violet, 5f, 3055), Vector3.one * R * 3.4f, board: false);
            Layer(hole.Disc, "disc-hot", Annulus(), Mat(source, Disc(), Hot, 7f, 3056, scroll: 0.1f), Vector3.one * 0.6f, board: false);
            // Tipped towards whoever is looking when it opens, so the disc shows as an ellipse instead of a hairline.
            var cam = Eye();
            if (cam != null) hole.Disc.rotation = Quaternion.AngleAxis(DiscTilt, cam.right);
            hole.Tilt = hole.Disc.localRotation;
            hole.Arc = Mat(source, Arc(), Pink, ArcGlow, 3070);
            Layer(root, "arc", Quad(), hole.Arc, Vector3.one * R * 4.3f, board: true);
            hole.Ring = Mat(source, Ring(), Hot, RingGlow, 3071);
            Layer(root, "ring", Quad(), hole.Ring, Vector3.one * R * 2.75f, board: true);
            // The disc seen edge-on: a bar through the middle, in front of the sphere.
            hole.Bar = Mat(source, Streak(), Hot, BarGlow, 3080);
            Layer(root, "bar", Quad(), hole.Bar, new Vector3(R * 11.5f, R * 0.8f, 1), board: true);
            Layer(root, "bar-wide", Quad(), Mat(source, Streak(), Pink, 3.2f, 3079), new Vector3(R * 15f, R * 2.6f, 1), board: true);

            var at = holder.transform.position;
            hole.GroundY = Physics.Raycast(at, Vector3.down, out var hit, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hit.point.y : at.y - 4.5f;
            // The sphere's size in metres: the prefab's unit times its core's share.
            hole.Storm = new Storm(at, hole.GroundY, hole.Full.x * R, source);
            hole.BoltIn = 1.2f;

            holder.transform.localScale = hole.Full * StartScale;
            Holes.Add(hole);
            Face();
        }
        catch (Exception e)
        {
            RLog.Warning($"[COTS] black hole layers: {e.Message}");
        }
    }

    /// <summary>Every frame: the camera-facing layers turn to the camera; holes swell, flicker, spin, spark and storm; bursts play out.</summary>
    public static void Step()
    {
        if (Boards.Count > 0) Face();
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        var eye = Eye();
        for (int i = Holes.Count - 1; i >= 0; i--)
        {
            var h = Holes[i];
            if (h.Holder == null)
            {
                h.Storm?.Destroy();
                Holes.RemoveAt(i);
                continue;
            }
            try
            {
                StepHole(h, dt, eye);
            }
            catch (Exception e)
            {
                RLog.Warning($"[COTS] black hole step: {e.Message}");
                h.Storm?.Destroy();
                Holes.RemoveAt(i);
            }
        }
        StepBursts(dt, eye);
    }

    private static void StepHole(Hole h, float dt, Transform? eye)
    {
        float age = Time.time - h.Born;
        // How angry it is: calm as it opens, wild by the end.
        float menace = Mathf.Clamp01(age / MenaceSeconds);
        float ending = h.EndFrom >= 0 ? Mathf.Clamp01((Time.time - h.EndFrom) / h.EndSeconds) : 0f;

        // Size: swelling open, then (at its end) swelling and falling in.
        if (h.EndFrom >= 0) h.Holder.localScale = h.Full * EndShape(ending);
        else if (!h.Grown)
        {
            float k = age / GrowSeconds;
            h.Holder.localScale = h.Full * Mathf.Lerp(StartScale, 1f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k)));
            h.Grown = k >= 1f;
        }

        // Unstable: the light flickers, the whole thing shudders, the disc spins faster and faster.
        float flick = 1f + (0.16f + 0.2f * menace) * Mathf.Sin(age * 31f) * Mathf.Sin(age * 17.3f) + 0.1f * Mathf.Sin(age * 53.1f);
        float glow = (1f + 0.4f * menace + 1.5f * ending) * flick;
        if (h.Ring != null) h.Ring.SetFloat("_Intensity", RingGlow * glow);
        if (h.Arc != null) h.Arc.SetFloat("_Intensity", ArcGlow * (1f + 0.4f * menace) * (2f - flick));
        if (h.Bar != null) h.Bar.SetFloat("_Intensity", BarGlow * glow);
        h.Layers.localScale = Vector3.one * (1f + (0.012f + 0.03f * menace) * Mathf.Sin(age * 23f) * Mathf.Sin(age * 7.1f));
        h.Spin += dt * (35f + 190f * menace + 500f * ending);
        h.Disc.localRotation = h.Tilt * Quaternion.AngleAxis(h.Spin, Vector3.up);
        if (h.Light != null) h.Light.intensity = h.LightBase * (1f + menace) * (0.75f + 0.5f * flick);

        var at = h.Holder.position;
        if (h.Storm != null)
        {
            h.Storm.Step(dt, eye != null ? eye.position : at + Vector3.back * 10f, menace, ending);
            LastStormParticles = h.Storm.Count;
        }

        // Lightning from the disc to the ground, more often as it grows.
        h.BoltIn -= dt;
        if (h.BoltIn <= 0 && !FxKit.Reduced && h.EndFrom < 0)
        {
            h.BoltIn = UnityEngine.Random.Range(0.5f, 1.3f) * Mathf.Lerp(1.4f, 0.45f, menace);
            var p = UnityEngine.Random.insideUnitCircle.normalized * UnityEngine.Random.Range(2f, 8f);
            var from = at + new Vector3(p.x, 0, p.y).normalized * h.Full.x * R * 1.3f;
            if (Physics.Raycast(at + new Vector3(p.x, 0, p.y), Vector3.down, out var hit, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                Spells.SpellFx.Arc(from, hit.point, Pink);
        }

        // The ground trembles near it, without a beat (Max, 2026-11-28: shakes at intervals felt like footsteps): one steady
        // tremble, as strong as the hole is near and angry. It is asked for every frame, so it ends with the hole.
        if (eye != null)
        {
            float near = Mathf.Clamp01(1f - Vector3.Distance(eye.position, at) / ShakeRange);
            ScreenFx.Tremble(near * near * (0.4f + 0.6f * menace + 0.5f * ending) * TrembleDegrees);
        }
    }

    private static Transform? Eye()
    {
        var cam = TheForest.Utils.LocalPlayer.MainCam != null ? TheForest.Utils.LocalPlayer.MainCam : Camera.main;
        return cam != null ? cam.transform : null;
    }

    /// <summary>
    /// The hole's last <paramref name="seconds"/> (Max, 2026-11-28): it swells a little, then falls in on itself to a dot,
    /// the storm rushing in with it. Whoever owns it removes it when the time is up and sets off <see cref="Burst"/>.
    /// </summary>
    public static void Collapse(GameObject? holder, float seconds)
    {
        if (holder == null || seconds <= 0) return;
        var h = Holes.FirstOrDefault(x => x.Holder == holder.transform);
        if (h == null || h.EndFrom >= 0) return;
        h.Full = h.Grown ? h.Holder.localScale : h.Full;
        h.EndFrom = Time.time;
        h.EndSeconds = seconds;
    }

    /// <summary>Size through the collapse, <paramref name="k"/> 0..1: up to 1.3 over the first 45%, then down to a dot.</summary>
    public static float EndShape(float k)
    {
        k = Mathf.Clamp01(k);
        const float swell = 0.45f, peak = 1.3f, dot = 0.03f;
        if (k < swell) return Mathf.Lerp(1f, peak, Mathf.SmoothStep(0f, 1f, k / swell));
        float fall = (k - swell) / (1f - swell);
        return Mathf.Lerp(peak, dot, fall * fall);
    }

    private static void Face()
    {
        var cam = Eye();
        for (int i = Boards.Count - 1; i >= 0; i--)
        {
            var t = Boards[i];
            if (t == null) Boards.RemoveAt(i);
            else if (cam != null) t.rotation = cam.rotation;
        }
    }

    private static Transform Layer(Transform parent, string name, Mesh mesh, Material mat, Vector3 scale, bool board)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localScale = scale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        if (board) Boards.Add(go.transform);
        LastLayers++;
        return go.transform;
    }

    /// <summary>An additive Cots/Fx material from the prefab's own (the shader lives in the bundle).</summary>
    private static Material Mat(Material source, Texture2D tex, Color tint, float intensity, int queue, float scroll = 0)
    {
        var m = new Material(source) { name = "cots-hole-" + tex.name };
        m.SetTexture("_MainTex", tex);
        m.SetColor("_TintColor", tint);
        m.SetFloat("_Intensity", intensity);
        m.SetFloat("_Fresnel", 0);
        m.SetFloat("_FresnelInvert", 0);
        m.SetFloat("_Pulse", 0);
        m.SetFloat("_FadeEnds", 0);
        m.SetFloat("_Desaturate", 0);
        m.SetVector("_Scroll", new Vector4(scroll, 0, 0, 0));
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
        m.renderQueue = queue;
        return m;
    }

    // ---------------------------------------------------------------- meshes

    private static Mesh Quad()
    {
        if (_quad != null) return _quad;
        _quad = new Mesh { name = "cots-hole-quad", hideFlags = HideFlags.HideAndDontSave };
        _quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
        _quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        _quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        _quad.RecalculateBounds();
        return _quad;
    }

    /// <summary>A flat ring in the XZ plane, inner radius 0.36, outer 1; U runs around it, V from the inner edge out.</summary>
    private static Mesh Annulus()
    {
        if (_annulus != null) return _annulus;
        const int n = 72;
        const float inner = 0.36f;
        var v = new Vector3[(n + 1) * 2];
        var uv = new Vector2[v.Length];
        var tri = new int[n * 6];
        for (int i = 0; i <= n; i++)
        {
            float a = i * Mathf.PI * 2f / n, c = Mathf.Cos(a), s = Mathf.Sin(a);
            v[i * 2] = new Vector3(c * inner, 0, s * inner);
            v[i * 2 + 1] = new Vector3(c, 0, s);
            uv[i * 2] = new Vector2((float)i / n, 0);
            uv[i * 2 + 1] = new Vector2((float)i / n, 1);
            if (i == n) break;
            int t = i * 6, b = i * 2;
            tri[t] = b; tri[t + 1] = b + 1; tri[t + 2] = b + 3;
            tri[t + 3] = b; tri[t + 4] = b + 3; tri[t + 5] = b + 2;
        }
        _annulus = new Mesh { name = "cots-hole-annulus", hideFlags = HideFlags.HideAndDontSave };
        _annulus.vertices = v;
        _annulus.uv = uv;
        _annulus.triangles = tri;
        _annulus.RecalculateBounds();
        return _annulus;
    }

    // ---------------------------------------------------------------- textures (brightness in RGB; the materials are additive)

    private static Texture2D Tex(string name, int w, int h, Func<float, float, float> f, TextureWrapMode wrap = TextureWrapMode.Clamp, bool alpha = false)
    {
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            byte b = (byte)Mathf.Clamp(f((x + 0.5f) / w, (y + 0.5f) / h) * 255f, 0, 255);
            px[y * w + x] = alpha ? new Color32(255, 255, 255, b) : new Color32(b, b, b, 255);
        }
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = name, wrapMode = wrap, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    /// <summary>Distance from the centre, 0..1 at the quad's edge, and the upward share (-1 bottom .. 1 top).</summary>
    private static (float D, float Up) Polar(float u, float v)
    {
        float x = u * 2 - 1, y = v * 2 - 1, d = Mathf.Sqrt(x * x + y * y);
        return (d, d > 1e-4f ? y / d : 0);
    }

    private static float Bell(float x, float width) => Mathf.Exp(-(x * x) / (width * width));

    /// <summary>0 at <paramref name="from"/>, 1 at <paramref name="to"/>, smooth between (either order); not Mathf.SmoothStep, which interpolates.</summary>
    private static float Edge(float from, float to, float x)
    {
        float t = Mathf.Clamp01((x - from) / (to - from));
        return t * t * (3 - 2 * t);
    }

    /// <summary>The thin ring at the sphere's edge.</summary>
    private static Texture2D Ring() => _ring ??= Tex("ring", 256, 256, (u, v) =>
    {
        var (d, _) = Polar(u, v);
        return Bell(d - 0.78f, 0.035f) + 0.35f * Bell(d - 0.78f, 0.11f);
    });

    /// <summary>The disc's far side bent around the sphere: a thick ring, brightest over the top, fainter underneath.</summary>
    private static Texture2D Arc() => _arc ??= Tex("arc", 256, 256, (u, v) =>
    {
        var (d, up) = Polar(u, v);
        // An arch: full over the top, a fainter, tighter one underneath, both dying out where they meet the bar.
        float side = (up > 0 ? 1f : 0.6f) * Edge(0.05f, 0.5f, Mathf.Abs(up));
        float radius = up > 0 ? 0.68f : 0.6f;
        float width = Mathf.Lerp(0.03f, 0.085f, Mathf.Abs(up));
        return (Bell(d - radius, width) + 0.22f * Bell(d - radius, 0.2f)) * side * Edge(1f, 0.9f, d);
    });

    /// <summary>The disc edge-on: a long bar, hot in the middle, tapering to points.</summary>
    private static Texture2D Streak() => _streak ??= Tex("streak", 512, 64, (u, v) =>
    {
        float x = u * 2 - 1, y = v * 2 - 1;
        float taper = Mathf.Pow(Mathf.Max(0, 1 - x * x), 1.5f);
        float thin = Bell(y, 0.1f + 0.22f * taper);
        return (0.75f * Bell(x, 0.55f) + 0.5f * Bell(x, 0.2f)) * thin * taper * Edge(1f, 0.7f, Mathf.Abs(y));
    });

    private static Texture2D Glow() => _glow ??= Tex("glow", 128, 128, (u, v) =>
    {
        var (d, _) = Polar(u, v);
        return Mathf.Pow(Mathf.Max(0, 1 - d), 2.4f);
    });

    /// <summary>The disc unrolled: U around it (tiles), V outward. Bright at the inner edge, streaked along the turn, with fine rings.</summary>
    private static Texture2D Disc() => _disc ??= Tex("disc", 512, 128, (u, v) =>
    {
        float fall = Mathf.Exp(-v * 2.6f) * Edge(0f, 0.05f, v) * Edge(1f, 0.75f, v);
        const float tau = Mathf.PI * 2f;
        // Whole turns only, so the seam at U = 0/1 does not show; sheared by V into a spiral.
        float streaks = 0.5f + 0.2f * Mathf.Sin(tau * (3 * u + 1.3f * v)) + 0.16f * Mathf.Sin(tau * (7 * u - 2.1f * v) + 1.7f)
                        + 0.1f * Mathf.Sin(tau * (17 * u + 3.3f * v) + 0.6f) + 0.06f * Mathf.Sin(tau * (41 * u - 5f * v) + 2.9f);
        float bands = 0.7f + 0.3f * Mathf.Sin(tau * 7 * v);
        float lines = 0.9f * Mathf.Pow(Mathf.Max(0, Mathf.Sin(tau * 4.5f * v + 0.8f)), 24);
        return fall * (0.35f + 0.65f * Mathf.Clamp01(streaks)) * bands + lines * (0.25f + 0.5f * fall) * Edge(1f, 0.85f, v);
    }, TextureWrapMode.Repeat);
}
