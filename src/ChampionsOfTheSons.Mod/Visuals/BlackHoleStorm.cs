using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Visuals;

/// <summary>
/// The Black Hole's particles: streaks of light spiralling in from far out, the ground under it torn up into it, and the
/// embers and shockwave of its burst. Simulated here and drawn as one mesh of quads per kind, rebuilt every frame (the
/// vertex array lives on the game's side, so a frame allocates nothing): a few hundred quads cost far less than as many
/// particle-system calls across the interop boundary, and the motion is ours to shape.
/// </summary>
internal static partial class BlackHoleFx
{
    /// <summary>Quads drawn as one mesh; corners are written straight into the mesh's own vertex array.</summary>
    private sealed class QuadCloud
    {
        public readonly Mesh Mesh;
        public readonly GameObject Go;
        public readonly int Count;
        private readonly Il2CppStructArray<Vector3> _verts;

        public QuadCloud(Transform parent, string name, int count, Material mat)
        {
            Count = count;
            _verts = new Il2CppStructArray<Vector3>(count * 4);
            var uv = new Vector2[count * 4];
            var tri = new int[count * 6];
            for (int i = 0; i < count; i++)
            {
                int v = i * 4, t = i * 6;
                uv[v] = new Vector2(0, 0); uv[v + 1] = new Vector2(1, 0); uv[v + 2] = new Vector2(1, 1); uv[v + 3] = new Vector2(0, 1);
                tri[t] = v; tri[t + 1] = v + 2; tri[t + 2] = v + 1; tri[t + 3] = v; tri[t + 4] = v + 3; tri[t + 5] = v + 2;
            }
            Mesh = new Mesh { name = "cots-hole-" + name };
            Mesh.MarkDynamic();
            Mesh.vertices = _verts;
            Mesh.uv = uv;
            Mesh.triangles = tri;
            // Never culled by its (moving) contents: it sits at the hole and reaches as far as the storm does.
            Mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 60f);
            Go = new GameObject(name);
            Go.transform.SetParent(parent, false);
            Go.AddComponent<MeshFilter>().sharedMesh = Mesh;
            var r = Go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        public void Set(int i, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int v = i * 4;
            _verts[v] = a; _verts[v + 1] = b; _verts[v + 2] = c; _verts[v + 3] = d;
        }

        public void Hide(int i) => Set(i, Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero);

        public void Apply() => Mesh.vertices = _verts;

        public void Destroy()
        {
            if (Mesh != null) UnityEngine.Object.Destroy(Mesh);
        }
    }

    /// <summary>A material like <see cref="Mat"/> but alpha-blended: dark matter instead of light.</summary>
    private static Material DarkMat(Material source, Texture2D tex, Color tint, int queue)
    {
        var m = Mat(source, tex, tint, 1f, queue);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        return m;
    }

    /// <summary>What circles and falls into one hole.</summary>
    private sealed class Storm
    {
        private readonly GameObject _root;
        private readonly QuadCloud _streaks, _chunks;
        private readonly float _sphere, _ground;
        // Streaks: distance from the axis, angle, the distance and height they started at, their own pace.
        private readonly float[] _r, _th, _r0, _h0, _pace;
        // Chunks: distance, angle, height, pace, tumble.
        private readonly float[] _cr, _cth, _cy, _cpace, _crot;
        private float _age;

        /// <summary>Streaks start this far out (m) and this far above or below the hole.</summary>
        private const float FarMin = 6f, FarMax = 13f, HighMin = -3.5f, HighMax = 5f;

        public int Count => _streaks.Count + _chunks.Count;

        public Storm(Vector3 center, float groundY, float sphere, Material source)
        {
            _sphere = sphere;
            _ground = Mathf.Min(groundY - center.y, -1f);
            _root = new GameObject("cots-fx-hole-storm");
            _root.transform.position = center;
            int streaks = FxKit.Reduced ? 110 : 260, chunks = FxKit.Reduced ? 30 : 80;
            _streaks = new QuadCloud(_root.transform, "streaks", streaks, Mat(source, Glow(), Color.Lerp(Pink, Hot, 0.5f), 11f, 3090));
            _chunks = new QuadCloud(_root.transform, "chunks", chunks, DarkMat(source, Chip(), new Color(0.045f, 0.035f, 0.05f, 0.95f), 3085));
            _r = new float[streaks]; _th = new float[streaks]; _r0 = new float[streaks]; _h0 = new float[streaks]; _pace = new float[streaks];
            _cr = new float[chunks]; _cth = new float[chunks]; _cy = new float[chunks]; _cpace = new float[chunks]; _crot = new float[chunks];
            for (int i = 0; i < streaks; i++)
            {
                Respawn(i);
                _r[i] = UnityEngine.Random.Range(_sphere, _r0[i]); // already on their way in when it opens
            }
            for (int i = 0; i < chunks; i++)
            {
                Lift(i);
                _cy[i] = UnityEngine.Random.Range(_ground, -_sphere);
            }
        }

        private void Respawn(int i)
        {
            _r0[i] = _r[i] = UnityEngine.Random.Range(FarMin, FarMax);
            _th[i] = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            _h0[i] = Mathf.Max(UnityEngine.Random.Range(HighMin, HighMax), _ground + 0.2f);
            _pace[i] = UnityEngine.Random.Range(0.7f, 1.4f);
        }

        private void Lift(int i)
        {
            _cr[i] = UnityEngine.Random.Range(1.2f, 7f);
            _cth[i] = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            _cy[i] = _ground;
            _cpace[i] = UnityEngine.Random.Range(0.6f, 1.5f);
            _crot[i] = UnityEngine.Random.Range(0f, 6.28f);
        }

        /// <summary><paramref name="menace"/> 0..1 over the hole's life (more streaks, faster); <paramref name="ending"/> 0..1 through
        /// its collapse (everything rushes in, then nothing: the quiet before the burst).</summary>
        public void Step(float dt, Vector3 eyeWorld, float menace, float ending)
        {
            if (_root == null) return;
            _age += dt;
            var eye = eyeWorld - _root.transform.position;
            float rush = 1f + 0.9f * menace + 6f * ending;
            bool quiet = ending > 0.62f;
            int shown = Mathf.RoundToInt(_streaks.Count * Mathf.Lerp(0.4f, 1f, menace));
            for (int i = 0; i < _streaks.Count; i++)
            {
                if (i >= shown || _r[i] < 0) { _streaks.Hide(i); continue; }
                float r = _r[i], pace = _pace[i];
                float inward = (1f + 14f / (r + 0.6f)) * pace * rush;
                float turn = (0.4f + 5f / (r + 0.4f)) * pace * (1f + menace);
                r -= inward * dt;
                if (r < _sphere * 0.95f)
                {
                    if (quiet) { _r[i] = -1; _streaks.Hide(i); continue; }
                    Respawn(i);
                    r = _r[i];
                }
                _r[i] = r;
                _th[i] += turn * dt;
                float share = r / _r0[i], c = Mathf.Cos(_th[i]), s = Mathf.Sin(_th[i]);
                var pos = new Vector3(c * r, _h0[i] * Mathf.Pow(share, 1.4f), s * r);
                // Its velocity: in, around, and down or up towards the hole's height.
                var vel = new Vector3(-c, 0, -s) * inward + new Vector3(-s, 0, c) * (r * turn)
                          + Vector3.up * (-inward * _h0[i] * 1.4f * Mathf.Pow(share, 0.4f) / _r0[i]);
                float speed = vel.magnitude;
                if (speed < 1e-3f) { _streaks.Hide(i); continue; }
                var dir = vel / speed;
                float length = Mathf.Clamp(speed * 0.075f, 0.12f, 2f);
                float width = (0.035f + 0.04f * pace) * Mathf.Clamp01((_r0[i] - r) / 1.2f);
                var side = Vector3.Cross(dir, eye - pos);
                float sm = side.magnitude;
                if (sm < 1e-4f) { _streaks.Hide(i); continue; }
                side *= width / sm;
                var tail = pos - dir * length;
                _streaks.Set(i, tail - side * 0.3f, tail + side * 0.3f, pos + side, pos - side);
            }
            _streaks.Apply();

            float climb = 1f + menace + 5f * ending;
            for (int i = 0; i < _chunks.Count; i++)
            {
                if (_cy[i] > 1e5f) { _chunks.Hide(i); continue; }
                // How far up it is, 0 on the ground to 1 at the hole: slow to leave the ground, then snatched.
                float up = Mathf.InverseLerp(_ground, 0f, _cy[i]);
                _cy[i] += (0.9f + 10f * up * up) * _cpace[i] * climb * dt;
                _cth[i] += (0.5f + 3.5f * up) * _cpace[i] * dt;
                _cr[i] = Mathf.MoveTowards(_cr[i], _sphere * 0.7f, (0.5f + 5f * up) * _cpace[i] * climb * dt);
                if (_cy[i] > -_sphere * 0.5f)
                {
                    if (quiet) { _cy[i] = 1e6f; _chunks.Hide(i); continue; }
                    Lift(i);
                    up = 0;
                }
                var pos = new Vector3(Mathf.Cos(_cth[i]) * _cr[i], _cy[i], Mathf.Sin(_cth[i]) * _cr[i]);
                var to = eye - pos;
                var right = Vector3.Cross(Vector3.up, to);
                float rm = right.magnitude;
                if (rm < 1e-4f) { _chunks.Hide(i); continue; }
                right /= rm;
                var upward = Vector3.Cross(to, right).normalized;
                // Tumbling, and growing out of the ground instead of popping in.
                float spin = _crot[i] + _age * (1.5f + 3f * _cpace[i]), size = (0.05f + 0.1f * _cpace[i]) * Mathf.Clamp01(up * 8f + 0.15f);
                float cs = Mathf.Cos(spin) * size, sn = Mathf.Sin(spin) * size;
                var a = right * cs + upward * sn;
                var b = upward * cs - right * sn;
                _chunks.Set(i, pos - a - b, pos + a - b, pos + a + b, pos - a + b);
            }
            _chunks.Apply();
        }

        public void Destroy()
        {
            _streaks.Destroy();
            _chunks.Destroy();
            if (_root != null) UnityEngine.Object.Destroy(_root);
        }
    }

    // ---------------------------------------------------------------- the burst

    /// <summary>Things thrown by the burst, drawn as one mesh: where each is, how fast, and how long it lasts.</summary>
    private sealed class Spray
    {
        public QuadCloud Cloud = null!;
        public Vector3[] Pos = null!, Vel = null!;
        public float[] Life = null!;
        public float Fall, Drag, Width, Stretch;

        public Spray(Transform parent, string name, int count, Material mat, float slow, float fast, float shortest, float longest)
        {
            Cloud = new QuadCloud(parent, name, count, mat);
            Pos = new Vector3[count];
            Vel = new Vector3[count];
            Life = new float[count];
            for (int i = 0; i < count; i++)
            {
                // Every way, but mostly outward and up: the ground is in the way below.
                var dir = UnityEngine.Random.onUnitSphere;
                dir.y = Mathf.Abs(dir.y) * 0.75f + 0.08f;
                Vel[i] = dir.normalized * UnityEngine.Random.Range(slow, fast);
                Life[i] = UnityEngine.Random.Range(shortest, longest);
            }
        }

        public void Step(float dt, float age, Vector3 eye)
        {
            for (int k = 0; k < Pos.Length; k++)
            {
                float left = 1f - age / Life[k];
                if (left <= 0) { Cloud.Hide(k); continue; }
                Vel[k] += Vector3.down * (Fall * dt);
                Vel[k] *= 1f - Mathf.Min(0.9f, Drag * dt);
                Pos[k] += Vel[k] * dt;
                float speed = Vel[k].magnitude;
                if (speed < 1e-3f) { Cloud.Hide(k); continue; }
                var dir = Vel[k] / speed;
                var side = Vector3.Cross(dir, eye - Pos[k]);
                float sm = side.magnitude;
                if (sm < 1e-4f) { Cloud.Hide(k); continue; }
                side *= Width * Mathf.Sqrt(left) / sm;
                var tail = Pos[k] - dir * Mathf.Clamp(speed * Stretch, Width * 2f, 2.4f);
                Cloud.Set(k, tail - side * 0.3f, tail + side * 0.3f, Pos[k] + side, Pos[k] - side);
            }
            Cloud.Apply();
        }
    }

    /// <summary>Something of the burst that swells and fades: a shockwave ring on the ground, a shell of light, the flash.</summary>
    private sealed class Swell
    {
        public Transform At = null!;
        public Material Mat = null!;
        public float From, Seconds, Small, Large, Glow;
    }

    private sealed class BurstFx
    {
        public GameObject Root = null!;
        public Spray Embers = null!, Sparks = null!, Chunks = null!;
        public readonly List<Swell> Swells = new();
        public Light? Light;
        public float Born, GroundY;
        public bool Second;
    }

    private static readonly List<BurstFx> Bursts = new();
    private static Mesh? _sphere;

    /// <summary>Seconds the whole burst plays, and its light's fade.</summary>
    private const float BurstSeconds = 2.6f, BurstLight = 600f, BurstLightSeconds = 0.9f;

    /// <summary>Bursts playing now (self-tests).</summary>
    public static int LiveBursts => Bursts.Count;

    /// <summary>
    /// The hole is gone, violently (Max, 2026-11-28: it must not just blink away): a blinding flash, two shells of light
    /// blown outward, three shockwaves racing along the ground, lightning to the ground all around, hundreds of embers and
    /// sparks and torn-up chunks thrown every way, blasts of dust where the first wave lands, and a
    /// jolt of the view for whoever stands near. Cleans itself up.
    /// </summary>
    public static void Burst(Vector3 at)
    {
        if (_source == null) return;
        try
        {
            bool reduced = FxKit.Reduced;
            var b = new BurstFx { Root = new GameObject("cots-fx-hole-burst"), Born = Time.unscaledTime };
            b.GroundY = Physics.Raycast(at, Vector3.down, out var hit, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hit.point.y : at.y - 4.5f;
            var root = b.Root.transform;
            root.position = at;

            b.Embers = new Spray(root, "embers", reduced ? 110 : 320, Mat(_source, Glow(), Color.Lerp(Pink, Hot, 0.6f), 9f, 3090), 9f, 46f, 0.6f, 2.2f)
                { Fall = 7f, Drag = 1.5f, Width = 0.06f, Stretch = 0.06f };
            // White-hot and fast: gone in a blink, they are what makes it a blast.
            b.Sparks = new Spray(root, "sparks", reduced ? 50 : 140, Mat(_source, Glow(), Hot, 14f, 3091), 35f, 80f, 0.15f, 0.45f)
                { Fall = 0f, Drag = 3.5f, Width = 0.045f, Stretch = 0.09f };
            b.Chunks = new Spray(root, "chunks", reduced ? 40 : 120, DarkMat(_source, Chip(), new Color(0.045f, 0.035f, 0.05f, 0.95f), 3085), 6f, 28f, 0.9f, 2.5f)
                { Fall = 14f, Drag = 0.6f, Width = 0.13f, Stretch = 0.012f };

            var ground = new Vector3(at.x, b.GroundY + 0.25f, at.z);
            Ring(b, ground, 0f, 0.75f, 32f, 5f);
            Ring(b, ground, 0.08f, 0.5f, 19f, 6f);
            Ring(b, ground, 0.2f, 1.1f, 44f, 2.2f);
            if (_sphere != null)
            {
                Shell(b, Pink, 0f, 0.55f, 27f, 5f);
                Shell(b, Hot, 0.05f, 0.32f, 13f, 9f);
            }
            var flash = Mat(_source, Glow(), Hot, 14f, 3092);
            b.Swells.Add(new Swell { At = Layer(root, "flash", Quad(), flash, Vector3.one, board: true), Mat = flash, Seconds = 0.45f, Small = 7f, Large = 38f, Glow = 14f });
            b.Light = FxKit.AddLight(b.Root, Color.Lerp(Pink, Hot, 0.4f), 60, BurstLight, essential: true);
            Bursts.Add(b);

            Strikes(at, b.GroundY, reduced ? 4 : 10, 4f, 13f);

            var eye = Eye();
            float near = eye != null ? Mathf.Clamp01(1f - Vector3.Distance(eye.position, at) / (ShakeRange * 1.5f)) : 0f;
            if (near > 0) ScreenFx.Kick(KickDegrees * near, 0.8f);
        }
        catch (Exception e)
        {
            RedLoader.RLog.Warning($"[COTS] black hole burst: {e.Message}");
        }
    }

    private static void Ring(BurstFx b, Vector3 ground, float from, float seconds, float reach, float glow)
    {
        var mat = Mat(_source!, Wave(), Pink, glow, 3088);
        var t = Layer(b.Root.transform, "wave", Annulus(), mat, Vector3.zero, board: false);
        t.position = ground;
        b.Swells.Add(new Swell { At = t, Mat = mat, From = from, Seconds = seconds, Small = 1.5f, Large = reach, Glow = glow });
    }

    /// <summary>A sphere of light blown outward: bright at its edge (the prefab's rim material is a fresnel glow), hollow inside.</summary>
    private static void Shell(BurstFx b, Color tint, float from, float seconds, float reach, float glow)
    {
        var mat = new Material(_source!) { name = "cots-hole-shell" };
        mat.SetColor("_TintColor", tint);
        mat.SetFloat("_Intensity", glow);
        mat.SetFloat("_Fresnel", 2.2f);
        mat.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
        mat.renderQueue = 3087;
        var t = Layer(b.Root.transform, "shell", _sphere!, mat, Vector3.zero, board: false);
        b.Swells.Add(new Swell { At = t, Mat = mat, From = from, Seconds = seconds, Small = 1f, Large = reach, Glow = glow });
    }

    /// <summary>Lightning from the burst to the ground around it.</summary>
    private static void Strikes(Vector3 at, float groundY, int count, float nearest, float farthest)
    {
        for (int i = 0; i < count; i++)
        {
            float a = (i + UnityEngine.Random.value) * Mathf.PI * 2f / count, r = UnityEngine.Random.Range(nearest, farthest);
            var over = new Vector3(at.x + Mathf.Cos(a) * r, at.y, at.z + Mathf.Sin(a) * r);
            var to = Physics.Raycast(over, Vector3.down, out var hit, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hit.point : new Vector3(over.x, groundY, over.z);
            Spells.SpellFx.Arc(at, to, Pink);
        }
    }

    private static void StepBursts(float dt, Transform? eye)
    {
        for (int i = Bursts.Count - 1; i >= 0; i--)
        {
            var b = Bursts[i];
            // Real time: it must end even while the game's clock stands still.
            float age = Time.unscaledTime - b.Born;
            if (b.Root == null || age > BurstSeconds)
            {
                b.Embers?.Cloud.Destroy();
                b.Sparks?.Cloud.Destroy();
                b.Chunks?.Cloud.Destroy();
                if (b.Root != null) UnityEngine.Object.Destroy(b.Root);
                Bursts.RemoveAt(i);
                continue;
            }
            var at = b.Root.transform.position;
            foreach (var s in b.Swells)
            {
                float k = Mathf.Clamp01((age - s.From) / s.Seconds);
                // Fast out of the gate, slowing as it spreads; gone by the time it stops.
                float eased = 1f - (1f - k) * (1f - k) * (1f - k);
                s.At.localScale = age < s.From ? Vector3.zero : Vector3.one * Mathf.Lerp(s.Small, s.Large, eased);
                s.Mat.SetFloat("_Intensity", s.Glow * (1f - k) * (1f - k));
            }
            if (b.Light != null) b.Light.intensity = BurstLight * Mathf.Pow(1f - Mathf.Clamp01(age / BurstLightSeconds), 2f);

            // A beat later: a second round of lightning, further out, and dust blown up where the first wave has reached.
            if (!b.Second && age > 0.14f)
            {
                b.Second = true;
                bool reduced = FxKit.Reduced;
                Strikes(at, b.GroundY, reduced ? 3 : 8, 10f, 22f);
                int blasts = reduced ? 3 : 7;
                for (int k = 0; k < blasts; k++)
                {
                    float a = k * Mathf.PI * 2f / blasts + 0.4f;
                    var over = new Vector3(at.x + Mathf.Cos(a) * 7f, at.y, at.z + Mathf.Sin(a) * 7f);
                    if (Physics.Raycast(over, Vector3.down, out var hit, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        Spells.SpellFx.Sphere(hit.point + Vector3.up * 0.3f, 2.2f, Spells.SpellFx.Arcane, 0.8f, look: Spells.SpellFx.Look.HitStone);
                }
            }

            var eyeAt = (eye != null ? eye.position : at + Vector3.back * 10f) - at;
            b.Embers.Step(dt, age, eyeAt);
            b.Sparks.Step(dt, age, eyeAt);
            b.Chunks.Step(dt, age, eyeAt);
        }
    }

    /// <summary>A chunk: a hard-edged scrap, its shape in the alpha (it is drawn dark, not added as light).</summary>
    private static Texture2D Chip() => _chip ??= Tex("chip", 32, 32, (u, v) =>
        Edge(1f, 0.72f, Mathf.Abs(u * 2 - 1) + 0.35f * Mathf.Abs(v * 2 - 1)) * Edge(1f, 0.78f, Mathf.Abs(v * 2 - 1)), alpha: true);

    /// <summary>The shockwave across the flat ring: a bright front near its outer edge, a fading wake behind.</summary>
    private static Texture2D Wave() => _wave ??= Tex("wave", 8, 128, (u, v) =>
        (Bell(v - 0.88f, 0.05f) + 0.12f * Bell(v - 0.75f, 0.15f)) * Edge(1f, 0.95f, v));
}
