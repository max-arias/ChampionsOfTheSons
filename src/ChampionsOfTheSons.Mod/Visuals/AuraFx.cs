using UnityEngine;

namespace ChampionsOfTheSons.Mod.Visuals;

/// <summary>
/// Black Flame (Max, 2026-11-28: "swirling black fire all around me"): a vortex of black flames with violet-glowing edges
/// turning around the caster's body, and a slower ring of black flames on the ground at the edge of the damage radius
/// (COS-179: they stand on the ground under their spots and climb slopes). The black flames are the pack flame drawn with
/// alpha blending (<see cref="FxKit.Darken"/>); the violet ones stay additive and glow through them. The same effect is drawn
/// for the local player and for teammates.
/// </summary>
internal sealed class FlameRing
{
    private const int Swirl = 12, Embers = 6, Edge = 12;

    /// <summary>Flames placed (black vortex, violet embers, black ground ring), plus one violet halo behind each black flame.</summary>
    public const int Count = Swirl + Embers + Edge + Swirl + Edge;
    private static readonly Color Violet = new(0.55f, 0.2f, 1f);
    private static readonly Color Black = new(0.01f, 0.005f, 0.02f, 1f);

    /// <summary>A black flame's halo: the same flame, larger and additive, so the black core shows violet edges (black on a dark
    /// forest floor is otherwise invisible).</summary>
    private const float HaloScale = 0.9f, HaloFade = 0.3f, SmokeScale = 0.75f;

    /// <summary>Vortex around the body: radius (m), turn speed (degrees per second); the ground ring turns the other way, slower.</summary>
    private const float SwirlRadius = 1.5f, SwirlSpeed = 150f, EdgeSpeed = -35f;

    private readonly GameObject _root;
    private readonly GameObject?[] _flames = new GameObject?[Count];
    private readonly float[] _groundY = new float[Edge];

    /// <summary>The vortex's black smoke materials and their current opacity, faded where they pass in front of the camera.</summary>
    private readonly (List<Material>? Mats, float Alpha)[] _smoke = new (List<Material>?, float)[Swirl];

    /// <summary>Opacity of black smoke straight in front of the camera and close to it (Max, 2026-11-28: too dark when it swirls past).</summary>
    private const float InFrontAlpha = 0.3f, NearFrom = 2.2f, NearTo = 4f;
    private bool _placed;
    private readonly float _start = Time.time;

    public FlameRing(Color? color = null)
    {
        var glow = color ?? Violet;
        _root = new GameObject("cots-flame-ring");
        int placed = Swirl + Embers + Edge, halo = placed;
        for (int i = 0; i < placed; i++)
        {
            bool ember = i >= Swirl && i < Swirl + Embers;
            // The black body is smoke, darkened: the pack flame's opacity follows its brightness, so a darkened flame was
            // mostly see-through, while smoke billows draw solid black.
            var go = ember ? FxKit.Spawn(FxKit.Flame, Vector3.zero, Size(i), glow, essential: true)
                : FxKit.Spawn(FxKit.Gas, Vector3.zero, Size(i) * SmokeScale, Black, essential: true);
            if (go == null) continue;
            go.transform.SetParent(_root.transform, true);
            _flames[i] = go;
            if (ember) continue;
            FxKit.Darken(go, Black);
            if (i < Swirl)
            {
                var mats = new List<Material>();
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    if (r.material is { } m && m.HasProperty("_TintColor")) mats.Add(m);
                _smoke[i] = (mats, 1f);
            }
            // The violet fire rides on its black smoke, so only the placed ones are moved.
            var back = FxKit.Spawn(FxKit.Flame, Vector3.zero, Size(i) * HaloScale, glow, go.transform, essential: true);
            if (back == null) continue;
            back.transform.localPosition = Vector3.zero;
            FxKit.Fade(back, HaloFade);
            _flames[halo++] = back;
        }
    }

    /// <summary>Per flame: the vortex's black flames are body-sized, the violet edges smaller, the ground ring mixed.</summary>
    private static float Size(int i) => i < Swirl ? 0.7f + 0.35f * (i * 5 % 7) / 6f
        : i < Swirl + Embers ? 0.4f + 0.25f * (i * 3 % 5) / 4f
        : 0.55f + 0.6f * ((i * 7 + 3) % 11) / 10f;

    public bool Alive => _root != null;

    /// <summary>Moves the vortex with the caster at <paramref name="center"/> (their feet) and the ground ring to <paramref name="radius"/>.</summary>
    public void Update(Vector3 center, float radius)
    {
        if (_root == null) return;
        float t = Time.time - _start;
        float spin = t * SwirlSpeed * Mathf.Deg2Rad;
        var cam = Camera.main != null ? Camera.main.transform : null;
        // The vortex: two interleaved spirals rising up the body, the violet edges between the black flames.
        for (int i = 0; i < Swirl + Embers; i++)
        {
            var f = _flames[i];
            if (f == null) continue;
            bool ember = i >= Swirl;
            int k = ember ? i - Swirl : i;
            int n = ember ? Embers : Swirl;
            float a = spin + k * Mathf.PI * 2f / n + (ember ? Mathf.PI / n : 0);
            float h = (k % 4) * 0.28f + 0.15f * Mathf.Sin(t * 2.3f + k); // below eye level: first person looks through the vortex
            float r = (ember ? SwirlRadius * 0.85f : SwirlRadius) * (1f - 0.12f * (k % 4)) + 0.12f * Mathf.Sin(t * 3.1f + k * 1.7f);
            var pos = center + new Vector3(Mathf.Cos(a) * r, h, Mathf.Sin(a) * r);
            f.transform.position = pos;
            if (!ember && cam != null) SeeThrough(k, pos, cam);
        }
        // The ground ring at the edge of the damage radius: re-grounded a third per frame, turning slowly.
        int turn = Time.frameCount % 3;
        float edgeSpin = t * EdgeSpeed * Mathf.Deg2Rad;
        for (int j = 0; j < Edge; j++)
        {
            var f = _flames[Swirl + Embers + j];
            if (f == null) continue;
            float a = edgeSpin + j * Mathf.PI * 2f / Edge;
            float r = radius * (0.82f + 0.14f * ((j * 5) % 3) / 2f);
            var spot = center + new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r);
            if (!_placed || j % 3 == turn) _groundY[j] = Ground(spot).y;
            spot.y = _groundY[j];
            f.transform.position = spot;
        }
        _placed = true;
    }

    /// <summary>Black smoke <paramref name="k"/> grows see-through as it passes close in front of the camera (the caster's own view;
    /// a teammate's vortex is far away and stays solid).</summary>
    private void SeeThrough(int k, Vector3 pos, Transform cam)
    {
        var (mats, alpha) = _smoke[k];
        if (mats == null) return;
        var to = pos - cam.position;
        float dist = to.magnitude;
        float inFront = dist > 0.01f ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 0.85f, Vector3.Dot(cam.forward, to / dist))) : 1f;
        float near = 1f - Mathf.InverseLerp(NearFrom, NearTo, dist);
        float want = Mathf.Lerp(1f, InFrontAlpha, inFront * near);
        if (Mathf.Abs(want - alpha) < 0.03f) return;
        foreach (var m in mats)
            if (m != null) m.SetColor("_TintColor", Black with { a = Black.a * want });
        _smoke[k] = (mats, want);
    }

    /// <summary>The ground under a spot: a ray down from 3 m above the caster's height; the spot itself when nothing is hit.</summary>
    public static Vector3 Ground(Vector3 spot)
    {
        var from = spot + Vector3.up * 3f;
        return Physics.Raycast(from, Vector3.down, out var hit, 10f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hit.point : spot;
    }

    public void Destroy()
    {
        if (_root != null) UnityEngine.Object.Destroy(_root);
    }

    /// <summary>Flames in the effect (self-tests).</summary>
    public int Flames => _flames.Count(f => f != null);
}

/// <summary>Self buffs (COS-181): no ground ring; an aura rising around the body, tinted per buff (flames without the pack aura).</summary>
internal static class BodyAura
{
    public static GameObject? On(Transform body, Color color)
    {
        var go = FxKit.Spawn(FxKit.AuraBuff, body.position, Vector3.one, color, body)
            ?? FxKit.Spawn(FxKit.Flame, body.position + Vector3.up * 1.0f, new Vector3(0.6f, 1.2f, 0.6f), color, body);
        if (go != null) FxKit.AddLight(go, color, 2, 4);
        return go;
    }
}
