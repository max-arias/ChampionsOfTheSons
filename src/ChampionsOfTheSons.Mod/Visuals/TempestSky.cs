using RedLoader;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Visuals;

/// <summary>
/// What Tempest looks like (COS-221; Max, 2026-11-28: the first version, a magic ring blown up to the storm's size and thin
/// yellow bolts, looked bad). Built at runtime on the bundle's shader, like the Black Hole: a low deck of dark cloud that
/// gathers over the storm's ground and thins out when it ends, and lightning that comes out of that deck: a crooked
/// blue-white channel with a soft glow, a branch or two, a flicker, a flash in the cloud, a light and a burst where it lands.
/// Stepped with the spell world's dt, so it runs the same in headless tests and recordings.
/// </summary>
internal static class TempestSky
{
    /// <summary>How high the cloud deck hangs: where the bolts come from.</summary>
    public const float CloudHeight = 40f;

    private const int Puffs = 52, PuffsReduced = 26;

    /// <summary>The deck reaches far past the storm's ground (a storm 30 m away must still darken the sky ahead and overhead).</summary>
    private const float DeckReach = 4.2f, DeckMin = 75f;
    private const float GatherSeconds = 2.5f, ThinSeconds = 3f;
    private const float BoltSeconds = 0.34f;

    private static Material? _source;
    private static Texture2D? _puff, _core, _glow, _spot;
    private static Mesh? _quad;
    private static bool _broken;

    private sealed class Deck
    {
        public GameObject Root = null!;
        public readonly List<(Transform T, float Turn)> Boards = new();
        public Material Mat = null!;
        public float Age, Life, Alpha;
    }

    private sealed class Bolt
    {
        public GameObject Root = null!;
        public readonly List<(LineRenderer Line, Color Color)> Lines = new();
        public Light? Light;
        public float LightPeak, Age;
        public Material? CloudGlow;
        public GameObject? Flash;
    }

    private static readonly List<Deck> Decks = new();
    private static readonly List<Bolt> Bolts = new();

    /// <summary>Cloud decks and bolts alive now, and bolts drawn so far (self-test).</summary>
    public static int LiveDecks => Decks.Count;
    public static int LiveBolts => Bolts.Count;
    public static int BoltsDrawn { get; private set; }

    // ---------------------------------------------------------------- the cloud deck

    /// <summary>A cloud deck over <paramref name="center"/> for <paramref name="seconds"/>, living under <paramref name="holder"/> (the storm's shape).</summary>
    public static void Gather(GameObject holder, Vector3 center, float radius, float seconds)
    {
        if (!Ready()) return;
        try
        {
            var deck = new Deck { Root = new GameObject("clouds"), Life = seconds };
            deck.Root.transform.SetParent(holder.transform, false);
            deck.Root.transform.position = center + Vector3.up * CloudHeight;
            deck.Mat = Dark(_puff!, new Color(0.06f, 0.07f, 0.09f, 0f));
            int count = FxKit.Reduced ? PuffsReduced : Puffs;
            for (int i = 0; i < count; i++)
            {
                // Spread evenly over a disc far wider than the storm's ground, thicker and lower in the middle.
                float reach = Mathf.Max(radius * DeckReach, DeckMin);
                float r = reach * Mathf.Sqrt((i + 0.5f) / count), a = i * 2.39996323f;
                var go = new GameObject("puff");
                go.transform.SetParent(deck.Root.transform, false);
                go.transform.localPosition = new Vector3(Mathf.Cos(a) * r, UnityEngine.Random.Range(0f, 9f) + (r / reach) * 6f, Mathf.Sin(a) * r);
                go.transform.localScale = Vector3.one * UnityEngine.Random.Range(30f, 46f);
                go.AddComponent<MeshFilter>().sharedMesh = Quad();
                var rend = go.AddComponent<MeshRenderer>();
                rend.sharedMaterial = deck.Mat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
                deck.Boards.Add((go.transform, UnityEngine.Random.Range(0f, 360f)));
            }
            Decks.Add(deck);
        }
        catch (Exception e)
        {
            Broken("cloud deck", e);
        }
    }

    // ---------------------------------------------------------------- lightning

    /// <summary>A bolt out of the cloud deck onto <paramref name="to"/>, living under <paramref name="holder"/> (the strike's shape).</summary>
    public static void Strike(GameObject holder, Vector3 to, Color color)
    {
        if (!Ready()) return;
        try
        {
            BoltsDrawn++;
            var top = to + new Vector3(UnityEngine.Random.Range(-7f, 7f), CloudHeight, UnityEngine.Random.Range(-7f, 7f));
            var bolt = new Bolt { Root = new GameObject("bolt") };
            bolt.Root.transform.SetParent(holder.transform, false);
            var hot = new Color(color.r * 0.5f + 0.5f, color.g * 0.5f + 0.5f, color.b * 0.5f + 0.5f);

            var path = Crooked(top, to, 32, (top - to).magnitude * 0.085f);
            Line(bolt, path, 2.3f, _glow!, color, 2.2f);
            Line(bolt, path, 0.4f, _core!, hot, 9f);
            // A branch or two that leave the channel and die in the air.
            int branches = FxKit.Reduced ? 1 : UnityEngine.Random.Range(2, 4);
            for (int b = 0; b < branches; b++)
            {
                var from = path[UnityEngine.Random.Range(path.Length / 7, path.Length * 2 / 3)];
                var dir = UnityEngine.Random.onUnitSphere;
                dir.y = -Mathf.Abs(dir.y) * 0.6f - 0.5f; // outward and down
                float reach = UnityEngine.Random.Range(9f, 18f);
                var twig = Crooked(from, from + dir.normalized * reach, 12, reach * 0.11f);
                Line(bolt, twig, 1.5f, _glow!, color, 1.6f);
                Line(bolt, twig, 0.24f, _core!, hot, 7f);
            }

            // The cloud lights up from inside where the bolt leaves it.
            var flash = new GameObject("cloud-flash");
            flash.transform.SetParent(bolt.Root.transform, false);
            flash.transform.position = top;
            flash.transform.localScale = Vector3.one * 34f;
            flash.AddComponent<MeshFilter>().sharedMesh = Quad();
            bolt.CloudGlow = Bright(_spot!, color, 3.5f);
            var fr = flash.AddComponent<MeshRenderer>();
            fr.sharedMaterial = bolt.CloudGlow;
            fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Billboard(flash.transform);
            bolt.Flash = flash;

            // Where it lands: a light on everything around, a burst and sparks on the ground.
            var lamp = new GameObject("light");
            lamp.transform.SetParent(bolt.Root.transform, false);
            lamp.transform.position = to + Vector3.up * 2.5f;
            bolt.Light = lamp.AddComponent<Light>();
            bolt.Light.type = LightType.Point;
            bolt.Light.color = hot;
            bolt.Light.range = 42f;
            bolt.Light.shadows = LightShadows.None;
            bolt.LightPeak = FxKit.Reduced ? 500f : 1100f;
            FxKit.Spawn(FxKit.HitLightning, to, 2.4f, color, bolt.Root.transform);
            FxKit.Spawn(FxKit.Burst, to, 2.2f, hot, bolt.Root.transform);

            Shape(bolt);
            Bolts.Add(bolt);
            Jolt(to);
        }
        catch (Exception e)
        {
            Broken("bolt", e);
        }
    }

    /// <summary>The view jumps a little when lightning lands close by.</summary>
    private static void Jolt(Vector3 at)
    {
        var t = LocalPlayer.Transform;
        if (t == null) return;
        float near = 1f - Mathf.InverseLerp(12f, 70f, Vector3.Distance(t.position, at));
        if (near > 0.05f) ScreenFx.Kick(0.45f * near, 0.22f);
    }

    /// <summary>A line from <paramref name="a"/> to <paramref name="b"/> broken the way lightning is: each half pushed aside, then each half of those.</summary>
    private static Vector3[] Crooked(Vector3 a, Vector3 b, int pieces, float sway)
    {
        var pts = new List<Vector3> { a, b };
        while (pts.Count - 1 < pieces)
        {
            for (int i = pts.Count - 2; i >= 0; i--)
            {
                var mid = (pts[i] + pts[i + 1]) * 0.5f;
                var along = (pts[i + 1] - pts[i]).normalized;
                var side = Vector3.Cross(along, UnityEngine.Random.onUnitSphere);
                pts.Insert(i + 1, mid + side * sway * UnityEngine.Random.Range(0.3f, 1f));
            }
            sway *= 0.6f;
        }
        return pts.ToArray();
    }

    private static void Line(Bolt bolt, Vector3[] path, float width, Texture2D tex, Color color, float intensity)
    {
        var go = new GameObject("line");
        go.transform.SetParent(bolt.Root.transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.alignment = LineAlignment.View;
        line.textureMode = LineTextureMode.Stretch;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.sharedMaterial = Shared(tex, intensity);
        line.widthMultiplier = width;
        line.positionCount = path.Length;
        for (int i = 0; i < path.Length; i++) line.SetPosition(i, path[i]);
        bolt.Lines.Add((line, color));
    }

    /// <summary>One material per kind of line for every bolt: a line's brightness is its vertex colour.</summary>
    private static readonly Dictionary<(string Tex, float Intensity), Material> LineMats = new();

    private static Material Shared(Texture2D tex, float intensity)
    {
        if (LineMats.TryGetValue((tex.name, intensity), out var m) && m != null) return m;
        m = Bright(tex, Color.white, intensity);
        m.hideFlags = HideFlags.HideAndDontSave;
        return LineMats[(tex.name, intensity)] = m;
    }

    /// <summary>How bright a bolt is at its age: a strike, a dark gap, a second strike, a fade.</summary>
    private static float Flicker(float age)
    {
        if (age < 0.09f) return 1f;
        if (age < 0.13f) return 0.08f;
        if (age < 0.22f) return 0.85f;
        return Mathf.Clamp01(1f - (age - 0.22f) / (BoltSeconds - 0.22f)) * 0.7f;
    }

    private static void Shape(Bolt bolt)
    {
        float k = Flicker(bolt.Age);
        foreach (var (line, color) in bolt.Lines)
        {
            if (line == null) continue;
            var c = new Color(color.r * k, color.g * k, color.b * k, 1f);
            line.startColor = c;
            line.endColor = c;
        }
        if (bolt.Light != null) bolt.Light.intensity = bolt.LightPeak * k;
        if (bolt.CloudGlow != null) bolt.CloudGlow.SetFloat("_Intensity", 3.5f * k);
    }

    // ---------------------------------------------------------------- frame

    public static void Step(float dt)
    {
        var cam = LocalPlayer.MainCam != null ? LocalPlayer.MainCam.transform : null;
        for (int i = Decks.Count - 1; i >= 0; i--)
        {
            var d = Decks[i];
            if (d.Root == null)
            {
                if (d.Mat != null) UnityEngine.Object.Destroy(d.Mat);
                Decks.RemoveAt(i);
                continue;
            }
            d.Age += dt;
            // Gathers, holds, thins out as the storm ends.
            float want = Mathf.Min(Mathf.Clamp01(d.Age / GatherSeconds), Mathf.Clamp01((d.Life - d.Age) / ThinSeconds));
            if (Mathf.Abs(want - d.Alpha) > 0.004f)
            {
                d.Alpha = want;
                d.Mat.SetColor("_TintColor", new Color(0.06f, 0.07f, 0.09f, 0.9f * want));
            }
            d.Root.transform.Rotate(0, 2.5f * dt, 0, Space.World); // the deck turns slowly
            if (cam == null) continue;
            foreach (var (t, turn) in d.Boards)
                if (t != null) t.rotation = cam.rotation * Quaternion.Euler(0, 0, turn + d.Age * 3f);
        }
        for (int i = Bolts.Count - 1; i >= 0; i--)
        {
            var b = Bolts[i];
            if (b.Root == null)
            {
                if (b.CloudGlow != null) UnityEngine.Object.Destroy(b.CloudGlow);
                Bolts.RemoveAt(i);
                continue;
            }
            b.Age += dt;
            if (b.Age < BoltSeconds)
            {
                Shape(b);
                continue;
            }
            // The channel and its light go; the burst on the ground plays out with the strike's shape.
            foreach (var (line, _) in b.Lines)
                if (line != null) line.enabled = false;
            if (b.Light != null) b.Light.enabled = false;
            if (b.Flash != null) UnityEngine.Object.Destroy(b.Flash);
            if (b.CloudGlow != null) UnityEngine.Object.Destroy(b.CloudGlow);
            Bolts.RemoveAt(i);
        }
    }

    public static void Clear()
    {
        foreach (var d in Decks)
            if (d.Mat != null) UnityEngine.Object.Destroy(d.Mat);
        foreach (var b in Bolts)
            if (b.CloudGlow != null) UnityEngine.Object.Destroy(b.CloudGlow);
        Decks.Clear();
        Bolts.Clear();
    }

    private static void Billboard(Transform t)
    {
        var cam = LocalPlayer.MainCam != null ? LocalPlayer.MainCam.transform : null;
        if (cam != null) t.rotation = cam.rotation;
    }

    // ---------------------------------------------------------------- materials, meshes, textures

    /// <summary>The Cots/Fx material to copy (the shader lives in the bundle): any effect prefab's own.</summary>
    private static bool Ready()
    {
        if (_source != null) return true;
        if (_broken || !FxKit.Available) return false;
        try
        {
            var probe = FxKit.Spawn(FxKit.Bolt, new Vector3(0, -500, 0), 0.01f, Color.white, essential: true);
            if (probe != null)
            {
                foreach (var r in probe.GetComponentsInChildren<Renderer>(true))
                    if (r.sharedMaterial != null && r.sharedMaterial.HasProperty("_TintColor") && r.sharedMaterial.HasProperty("_SrcBlend"))
                    {
                        _source = new Material(r.sharedMaterial) { name = "cots-tempest-source", hideFlags = HideFlags.HideAndDontSave };
                        break;
                    }
                UnityEngine.Object.Destroy(probe);
            }
            if (_source == null) throw new InvalidOperationException("no Cots/Fx material in the bundle");
            // Cloud: a soft, uneven blob. Channel: a thin hot line across the strip. Glow: a wide soft one. Spot: a round glow.
            _puff = Tex("puff", 128, 128, (u, v) =>
            {
                float x = u * 2 - 1, y = v * 2 - 1, d = Mathf.Sqrt(x * x + y * y);
                float lumps = 0.75f + 0.25f * Mathf.Sin(u * 13f + v * 7f) * Mathf.Sin(v * 11f - u * 5f);
                return Mathf.Clamp01(1f - Mathf.SmoothStep(0.25f, 1f, d / lumps));
            }, alpha: true);
            _core = Tex("core", 4, 64, (_, v) => Bell(v - 0.5f, 0.11f));
            _glow = Tex("glow", 4, 64, (_, v) => Bell(v - 0.5f, 0.24f) * 0.6f);
            _spot = Tex("spot", 64, 64, (u, v) => Bell(Mathf.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)), 0.2f));
            return true;
        }
        catch (Exception e)
        {
            Broken("setup", e);
            return false;
        }
    }

    private static void Broken(string what, Exception e)
    {
        if (!_broken) RLog.Warning($"[COTS] tempest sky: {what} failed: {e.Message}");
        _broken = _source == null;
    }

    private static float Bell(float x, float width) => Mathf.Exp(-(x * x) / (width * width));

    /// <summary>An additive material: light.</summary>
    private static Material Bright(Texture2D tex, Color tint, float intensity)
    {
        var m = new Material(_source!) { name = "cots-tempest-" + tex.name };
        m.SetTexture("_MainTex", tex);
        m.SetColor("_TintColor", tint);
        m.SetFloat("_Intensity", intensity);
        foreach (string off in new[] { "_Fresnel", "_FresnelInvert", "_Pulse", "_FadeEnds", "_Desaturate" }) m.SetFloat(off, 0);
        m.SetVector("_Scroll", Vector4.zero);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
        m.renderQueue = 3100;
        return m;
    }

    /// <summary>An alpha-blended material: dark matter instead of light (cloud).</summary>
    private static Material Dark(Texture2D tex, Color tint)
    {
        var m = Bright(tex, tint, 1f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.renderQueue = 3050; // under the lightning
        return m;
    }

    private static Mesh Quad()
    {
        if (_quad != null) return _quad;
        _quad = new Mesh { name = "cots-tempest-quad", hideFlags = HideFlags.HideAndDontSave };
        _quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
        _quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        _quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        _quad.RecalculateBounds();
        return _quad;
    }

    /// <summary>Brightness in RGB (additive), or white with the value as alpha (<paramref name="alpha"/>: blended).</summary>
    private static Texture2D Tex(string name, int w, int h, Func<float, float, float> f, bool alpha = false)
    {
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                byte b = (byte)Mathf.Clamp(f((x + 0.5f) / w, (y + 0.5f) / h) * 255f, 0, 255);
                px[y * w + x] = alpha ? new Color32(255, 255, 255, b) : new Color32(b, b, b, 255);
            }
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "cots-tempest-" + name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }
}
