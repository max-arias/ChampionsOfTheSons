using ChampionsOfTheSons.Core.Networking;
using ChampionsOfTheSons.Mod.Visuals;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Spells;

/// <summary>
/// Spell visuals that live for a time and then go. With the asset bundle (COS-5) they are the bundled particle effects
/// (COS-102, <see cref="FxKit"/>); without it, coloured Unity primitives (spheres, flat discs, columns). The size passed
/// in is the spell's real radius either way, so what you see matches what is hit. Timers run on the dt the spell world
/// is stepped with, so they work while the game itself is paused (headless self-tests).
/// </summary>
internal static class SpellFx
{
    /// <summary>
    /// Which effect a call draws. <see cref="Look.Auto"/> picks from the shape and lifetime: a short disc or sphere is a
    /// burst, a lasting disc an area ring, a lasting small sphere an orb, a lasting sphere that follows the player a bubble.
    /// </summary>
    public enum Look { Auto, Burst, Ring, Dome, Orb, Bubble, BlackHole, Snow, Gas, Glyph, Flame, SunFlare, BallLightning,
        // Appended only: the value travels in the co-op cast message.
        HitFire, HitIce, HitArcane, HitStone,
        // COS-220 Starfall: the ground mark, the falling meteor, its impact, the burning ground left behind.
        StarMark, Starfall, StarImpact, StarBurn,
        // COS-221 Tempest: the storm's area, and a bolt from the sky onto a spot.
        Tempest, TempestBolt,
        // COS-227: the Black Hole's end (shockwave, embers, rings), and Flicker Strike's afterimage and cut, which carry
        // their sound to the teammates.
        HoleBurst, FlickerGhost, FlickerCut }

    private sealed class Item
    {
        public GameObject Go = null!;
        public IntPtr Ptr;
        /// <summary>Position in Items, kept by Track and RemoveAt.</summary>
        public int Index;
        public float Left;
        public Transform? Follow;
        public Vector3 Offset;
        public Vector3 Velocity;
        public Transform? Homing;
        /// <summary>Shrinks to nothing over its last seconds instead of popping out (0: no fade).</summary>
        public float Fade;
        public Vector3 FullScale;
        /// <summary>Ball Lightning: bolts leap from the effect to enemies and to the ground within this radius (0: none).</summary>
        public float StrikeRadius;
        public float StrikeTimer;
        public Color Color;
        /// <summary>A Black Hole: it swells and falls in to a dot over its last moments (COS-227: a teammate's copy runs on
        /// its own timer; the caster's lives as long as its zone, which starts the collapse itself).</summary>
        public bool Collapses;
    }

    /// <summary>
    /// <paramref name="go"/> lives <paramref name="seconds"/> from now and shrinks away over the last <paramref name="fade"/> of them
    /// (particles scale with the transform, so the whole effect dwindles).
    /// </summary>
    public static void SetLife(GameObject? go, float seconds, float fade)
    {
        if (go == null) return;
        var it = Find(go);
        if (it == null) return;
        it.Left = seconds;
        it.Fade = fade;
        it.FullScale = go.transform.localScale;
    }

    /// <summary>How long Ball Lightning takes to dwindle away at the end of its flight.</summary>
    public const float BallLightningFade = 1.5f;

    /// <summary>A flying visual turns toward <paramref name="target"/> at the caster's bolt turn rate (a teammate's Seeking Arrow).</summary>
    public static void SetHoming(GameObject? go, Transform target)
    {
        if (go == null) return;
        var it = Find(go);
        if (it != null) it.Homing = target;
    }

    private static readonly List<Item> Items = new();
    private static readonly Dictionary<IntPtr, Item> ByGo = new();
    private static Shader? _unlit;
    private static bool _looked;

    // One colour per kind of magic, so a spell reads at a glance (Max, 2026-11-24): fire orange, ice blue-white, lightning
    // yellow, arcane violet, holy gold, healing green, blood red, dark violet-black, poison green; plain physical effects
    // (shields, blade work, shoves) a neutral silver-white that cannot be taken for ice.
    public static readonly Color Fire = new(1f, 0.45f, 0.1f), Ice = new(0.55f, 0.85f, 1f), Arcane = new(0.7f, 0.35f, 1f),
        Holy = new(1f, 0.9f, 0.4f), Heal = new(0.4f, 1f, 0.5f), Blood = new(0.75f, 0.05f, 0.1f), Dark = new(0.12f, 0.05f, 0.2f),
        Lightning = new(1f, 0.9f, 0.45f), Storm = new(0.7f, 0.85f, 1f), Poison = new(0.5f, 0.75f, 0.15f), Steel = new(0.92f, 0.92f, 0.9f);

    /// <summary>Lifetime below which a disc or sphere counts as a one-shot burst.</summary>
    private const float BurstSeconds = 2f;

    public static GameObject Sphere(Vector3 pos, float radius, Color color, float seconds, Transform? follow = null, Look look = Look.Auto)
    {
        if (look == Look.Auto)
            look = seconds <= BurstSeconds && follow == null ? Look.Burst : follow != null ? Look.Bubble : radius <= 1f ? Look.Orb : Look.Bubble;
        var go = Fx(look, pos, radius, color, seconds, follow) ?? Make(PrimitiveType.Sphere, pos, Vector3.one * radius * 2, color, seconds, follow);
        StarfallFx.Drawn(look, pos, radius, seconds);
        TempestFx.Drawn(look, pos, radius, seconds);
        return Record(go, FxKind.Sphere, look, pos, radius, 0, color, seconds, follow != null, Vector3.zero);
    }

    /// <summary>A flat disc lying on the ground, <paramref name="radius"/> across to its edge.</summary>
    public static GameObject Disc(Vector3 pos, float radius, Color color, float seconds, Transform? follow = null, Look look = Look.Auto)
    {
        if (look == Look.Auto) look = seconds <= BurstSeconds ? Look.Burst : Look.Ring;
        var go = Fx(look, pos, radius, color, seconds, follow) ?? Make(PrimitiveType.Cylinder, pos, new Vector3(radius * 2, 0.04f, radius * 2), color, seconds, follow);
        StarfallFx.Drawn(look, pos, radius, seconds);
        TempestFx.Drawn(look, pos, radius, seconds);
        return Record(go, FxKind.Disc, look, pos, radius, 0, color, seconds, follow != null, Vector3.zero);
    }

    public static GameObject Column(Vector3 pos, float radius, float height, Color color, float seconds)
    {
        var go = FxKit.Spawn(FxKit.Column, pos, new Vector3(radius, height, radius), color);
        if (go != null)
        {
            FxKit.AddLight(go, color, radius * 3 + 6, 60, offset: Vector3.up * 0.3f);
            Track(go, seconds, null);
        }
        else
        {
            go = Make(PrimitiveType.Cylinder, pos + Vector3.up * height / 2, new Vector3(radius * 2, height / 2, radius * 2), color, seconds, null);
        }
        return Record(go, FxKind.Column, Look.Auto, pos, radius, height, color, seconds, false, Vector3.zero);
    }

    /// <summary>A standing portal facing <paramref name="facing"/> (its 1 m radius ring stands on the ground); a column without the bundle.</summary>
    public static GameObject Portal(Vector3 pos, Vector3 facing, Color color, float seconds)
    {
        var context = Spells.SpellNet.Context;
        Spells.SpellNet.Context = null; // the fallback column is part of this portal, not a shape of its own
        var go = FxKit.Spawn(FxKit.Portal, pos, 1f, color);
        if (go == null)
        {
            go = Column(pos, 0.9f, 2.4f, color, seconds);
        }
        else
        {
            facing.y = 0;
            if (facing.sqrMagnitude > 1e-4f) go.transform.rotation = Quaternion.LookRotation(facing.normalized);
            FxKit.AddLight(go, color, 6, 40, offset: Vector3.up * 1.1f);
            Track(go, seconds, null);
        }
        Spells.SpellNet.Context = context;
        return Record(go, FxKind.Portal, Look.Auto, pos, 1f, 0, color, seconds, false, facing);
    }

    /// <summary>COS-80: hands a visual the local caster drew to the cast sync (no-op outside a cast).</summary>
    private static GameObject Record(GameObject go, FxKind kind, Look look, Vector3 pos, float radius, float height, Color color, float seconds,
        bool follow, Vector3 facing)
    {
        if (Spells.SpellNet.Context == null) return go;
        uint rgb = ((uint)Mathf.Clamp(Mathf.RoundToInt(color.r * 255), 0, 255) << 16) | ((uint)Mathf.Clamp(Mathf.RoundToInt(color.g * 255), 0, 255) << 8) |
                   (uint)Mathf.Clamp(Mathf.RoundToInt(color.b * 255), 0, 255);
        var v = new Vec3(pos.x, pos.y, pos.z);
        Spells.SpellNet.Recorded(go, new FxShape(kind, (byte)look, v, radius, height, rgb, seconds, follow, default, new Vec3(facing.x, facing.y, facing.z)));
        return go;
    }

    /// <summary>Makes a visual fly (a teammate's bolt or Ball Lightning, drawn from the caster's numbers).</summary>
    public static void SetVelocity(GameObject? go, Vector3 velocity)
    {
        if (go == null) return;
        var it = Find(go);
        if (it != null) it.Velocity = velocity;
    }

    /// <summary>The bundled effect for <paramref name="look"/>, tracked like a primitive; null without the bundle.</summary>
    private static GameObject? Fx(Look look, Vector3 pos, float radius, Color color, float seconds, Transform? follow)
    {
        if (!FxKit.Available) return null;
        GameObject? go;
        switch (look)
        {
            case Look.Burst:
            case Look.HoleBurst:
            case Look.FlickerGhost:
            case Look.FlickerCut:
                go = FxKit.Spawn(FxKit.Burst, pos, radius, color);
                if (go != null && radius >= 1.5f) FxKit.AddLight(go, color, radius + 4, 30, offset: Vector3.up);
                seconds = Mathf.Max(seconds, 0.7f); // let the wave finish
                if (look == Look.HoleBurst) BlackHoleFx.Burst(pos);
                break;
            case Look.HitFire:
            case Look.HitIce:
            case Look.HitArcane:
            case Look.HitStone:
                string hit = look switch
                {
                    Look.HitFire => FxKit.HitFire, Look.HitIce => FxKit.HitIce, Look.HitArcane => FxKit.HitArcane, _ => FxKit.HitStone,
                };
                go = FxKit.Spawn(hit, pos, radius, color) ?? FxKit.Spawn(FxKit.Burst, pos, radius, color);
                if (go != null) FxKit.AddLight(go, color, radius + 4, 30, offset: Vector3.up * 0.3f);
                seconds = Mathf.Max(seconds, 1.1f); // the longest particles live a second
                break;
            case Look.Ring:
                go = FxKit.Spawn(FxKit.Ring, pos, radius, color);
                break;
            case Look.Dome:
                go = FxKit.Spawn(FxKit.Dome, pos, radius, color);
                if (go != null) FxKit.AddLight(go, color, radius + 4, 40, offset: Vector3.up * 1.5f);
                break;
            case Look.Orb:
                go = FxKit.Spawn(FxKit.Orb, pos, radius, color);
                if (go != null) FxKit.AddLight(go, color, 6 + radius * 4, 40);
                break;
            case Look.Bubble:
                go = FxKit.Spawn(FxKit.Bubble, pos, radius, color);
                break;
            case Look.BallLightning:
                go = FxKit.Spawn(FxKit.BallLightning, pos, radius, color) ?? FxKit.Spawn(FxKit.Orb, pos, radius, color);
                if (go == null) break;
                FxKit.AddLight(go, color, 14, 50);
                Track(go, seconds, follow);
                Items[^1].StrikeRadius = (float)Core.Rules.SpellTuning.BallLightningRadius;
                Items[^1].Color = color;
                SetLife(go, seconds, BallLightningFade);
                return go;
            case Look.BlackHole:
                // radius = the dark core's; the prefab's core is 0.22 of its unit size, the pull swirl reaches the rest.
                go = FxKit.Spawn(FxKit.BlackHole, pos, radius / 0.22f, color);
                if (go == null) break;
                FxKit.AddLight(go, new Color(0.55f, 0.25f, 1f), radius + 6, 80, essential: true);
                WidenLens(go);
                BlackHoleFx.Build(go);
                Track(go, seconds, follow);
                Items[^1].Collapses = true;
                return go;
            case Look.Snow:
                go = FxKit.Spawn(FxKit.Ring, pos, radius, color);
                if (go != null)
                {
                    var snow = FxKit.Spawn(FxKit.Snow, pos, new Vector3(radius, 7, radius), Color.white);
                    snow?.transform.SetParent(go.transform, true);
                }
                break;
            case Look.Gas:
                go = FxKit.Spawn(FxKit.Gas, pos, radius, Color.Lerp(color, new Color(0.45f, 0.6f, 0.2f), 0.6f));
                seconds = Mathf.Max(seconds, 2.5f); // the cloud lingers a moment after the hit
                break;
            case Look.Glyph:
                go = FxKit.Spawn(FxKit.Glyph, pos, radius, color) ?? FxKit.Spawn(FxKit.Burst, pos, radius, color);
                break;
            case Look.Flame:
                go = FxKit.Spawn(FxKit.Flame, pos, radius, color);
                break;
            case Look.SunFlare:
                // A ring on the ground and a beam from the sky onto it, lit from above.
                go = FxKit.Spawn(FxKit.Ring, pos, radius, color);
                if (go != null)
                {
                    var beam = FxKit.Spawn(FxKit.Beam, pos, new Vector3(radius * 0.4f, 60, radius * 0.4f), color);
                    beam?.transform.SetParent(go.transform, true);
                    FxKit.AddLight(go, color, radius + 10, 200, essential: true, offset: Vector3.up * 4);
                }
                break;
            // Starfall (COS-220). Each falls back to an older prefab until the bundle carries its own.
            case Look.StarMark:
                go = FxKit.Spawn(FxKit.StarMark, pos, radius, color, essential: true) ?? FxKit.Spawn(FxKit.Glyph, pos, radius, color, essential: true);
                break;
            case Look.Starfall:
                go = FxKit.Spawn(FxKit.Starfall, pos, radius, color, essential: true) ?? FxKit.Spawn(FxKit.Orb, pos, radius, color);
                // The meteor lights the ground it is about to hit.
                if (go != null) FxKit.AddLight(go, new Color(1f, 0.6f, 0.3f), 40 + radius * 20, 600, essential: true);
                break;
            case Look.StarImpact:
                go = FxKit.Spawn(FxKit.StarImpact, pos, radius, color, essential: true) ?? FxKit.Spawn(FxKit.HitFire, pos, radius, color);
                if (go != null) FxKit.AddLight(go, new Color(1f, 0.7f, 0.4f), radius * 3 + 10, 400, essential: true, offset: Vector3.up * 2);
                seconds = Mathf.Max(seconds, 2.5f); // smoke and debris outlive the flash
                break;
            case Look.StarBurn:
                go = FxKit.Spawn(FxKit.StarScorch, pos, radius, color, essential: true) ?? FxKit.Spawn(FxKit.Ring, pos, radius, color);
                if (go != null)
                {
                    FlameField(go.transform, pos, radius, color);
                    FxKit.AddLight(go, color, radius + 6, 60, offset: Vector3.up * 1.5f);
                }
                break;
            // Tempest (COS-221).
            case Look.Tempest:
                // No ring on the ground (a ring this wide was a field of floating blobs): the storm is the cloud overhead.
                go = new GameObject("cots-fx-tempest");
                go.transform.position = pos;
                TempestSky.Gather(go, pos, radius, seconds);
                break;
            case Look.TempestBolt:
                go = new GameObject("cots-fx-tempest-bolt");
                go.transform.position = pos;
                TempestSky.Strike(go, pos, color);
                seconds = Mathf.Max(seconds, 1.1f); // the burst on the ground plays out
                break;
            default:
                go = null;
                break;
        }
        return go == null ? null : Track(go, seconds, follow);
    }

    /// <summary>
    /// The black hole's lensing sphere, wider and stronger than the bundle's prefab authors it (Max, 2026-11-28: the bend
    /// should reach further): about 1.5× the radius, so trees and ground well around the hole visibly curve in and swirl.
    /// </summary>
    private const float LensScale = 1.1f, LensStrength = 0.55f, LensSwirl = 0.7f, LensBlur = 0.8f, LensDarken = 0.3f;

    private static void WidenLens(GameObject go)
    {
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (t.name != "lens") continue;
            t.localScale = Vector3.one * LensScale;
            var r = t.GetComponent<Renderer>();
            if (r == null) continue;
            var m = r.material;
            m.SetFloat("_Strength", LensStrength);
            m.SetFloat("_Swirl", LensSwirl);
            m.SetFloat("_Blur", LensBlur);
            m.SetFloat("_Darken", LensDarken);
        }
    }

    /// <summary>
    /// Starfall's burning ground: flames of mixed sizes standing on the ground all over the radius (each on the ground under
    /// its own spot, so the field follows slopes), living and dying with <paramref name="owner"/>.
    /// </summary>
    private static void FlameField(Transform owner, Vector3 center, float radius, Color color)
    {
        const int count = 40;
        const float golden = 2.39996323f; // the golden angle: spots spread evenly over the disc
        for (int i = 0; i < count; i++)
        {
            float r = radius * Mathf.Sqrt((i + 0.5f) / count), a = i * golden;
            var spot = FlameRing.Ground(center + new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r));
            FxKit.Spawn(FxKit.Flame, spot, 0.7f + 1.6f * ((i * 7 + 3) % 11) / 10f, color, owner, essential: true);
        }
    }

    private static GameObject Track(GameObject go, float seconds, Transform? follow)
    {
        var it = new Item { Go = go, Ptr = go.Pointer, Index = Items.Count, Left = seconds, Follow = follow, Offset = follow != null ? go.transform.position - follow.position : Vector3.zero };
        Items.Add(it);
        ByGo[it.Ptr] = it;
        return go;
    }

    private static GameObject Make(PrimitiveType type, Vector3 pos, Vector3 scale, Color color, float seconds, Transform? follow)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = "cots-spell-fx";
        var col = go.GetComponent<Collider>();
        if (col != null) UnityEngine.Object.Destroy(col); // never block the player, bullets or enemies
        go.transform.position = pos;
        go.transform.localScale = scale;
        var rend = go.GetComponent<Renderer>();
        if (rend != null)
        {
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            var unlit = FindUnlit();
            if (unlit != null)
            {
                var mat = new Material(unlit);
                mat.SetColor("_UnlitColor", color);
                mat.color = color;
                rend.material = mat;
            }
            else
            {
                rend.material.color = color;
            }
        }
        return Track(go, seconds, follow);
    }

    /// <summary>Effects alive now (self-tests, COS-178).</summary>
    public static int LiveCount => Items.Count(i => i.Go != null);

    /// <summary>Names and time left of the effects alive now (self-tests, COS-178).</summary>
    public static string LiveNames => string.Join(", ", Items.Where(i => i.Go != null).Select(i => $"{i.Go.name} {i.Left:0}s{(i.Follow != null ? " following " + i.Follow.name : "")}"));

    /// <summary>Removes one effect early.</summary>
    public static void Remove(GameObject? go)
    {
        if (go == null) return;
        if (Find(go) is { } it) RemoveAt(it.Index);
        Spells.SpellNet.Removed(go);
        UnityEngine.Object.Destroy(go);
    }

    /// <summary>
    /// Ball Lightning's bolts (Max, 2026-11-24): several a second, each from the ball to an enemy in its radius or, when
    /// none is picked, to a random spot on the ground there, with a flash where it lands. Drawn the same for the caster
    /// and for teammates; the damage is the zone's own tick, not these.
    /// </summary>
    private static void Strikes(Item it, float dt)
    {
        it.StrikeTimer -= dt;
        if (it.StrikeTimer > 0 || !FxKit.Available) return;
        it.StrikeTimer = UnityEngine.Random.Range(0.05f, 0.16f) * (FxKit.Reduced ? 3f : 1f);
        var from = it.Go.transform.position;
        Vector3 to;
        var enemies = SpellWorld.EnemiesWithin(from, it.StrikeRadius);
        // COS-213: animals in range draw bolts too, since the zone's tick hits them as well.
        var animals = UnityEngine.Random.value < 0.6f ? Spells.WorldDamage.ActorsWithin(from, it.StrikeRadius) : new List<Sons.Ai.Vail.VailActor>();
        int targets = enemies.Count + animals.Count;
        if (targets > 0 && UnityEngine.Random.value < 0.6f)
        {
            int pick = UnityEngine.Random.Range(0, targets);
            to = pick < enemies.Count ? SpellWorld.Center(enemies[pick]) : animals[pick - enemies.Count].transform.position + Vector3.up * 0.5f;
        }
        else
        {
            var p = UnityEngine.Random.insideUnitCircle * it.StrikeRadius;
            if (!Physics.Raycast(from + new Vector3(p.x, 0, p.y), Vector3.down, out var hit, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return;
            to = hit.point;
        }
        Arc(from, to, it.Color);
    }

    /// <summary>A lightning bolt from <paramref name="from"/> down to <paramref name="to"/>, gone in a blink, with a flash where it lands.</summary>
    public static GameObject? Arc(Vector3 from, Vector3 to, Color color, bool shared = false)
    {
        if (!FxKit.Available) return null;
        var d = from - to;
        float len = d.magnitude;
        if (len < 0.3f) return null;
        float width = Mathf.Clamp(len * 0.16f, 0.4f, 1.1f) * (UnityEngine.Random.value < 0.5f ? 1 : -1);   // mirrored at random
        var bolt = FxKit.Spawn(FxKit.Bolt, to, new Vector3(width, len, 1), color, essential: true);
        if (bolt != null)
        {
            // The bolt is a flat quad along its own up axis: turn its face to the camera around that axis.
            var eye = TheForest.Utils.LocalPlayer.MainCam != null ? TheForest.Utils.LocalPlayer.MainCam.transform.position : from + Vector3.forward;
            var face = Vector3.ProjectOnPlane(eye - to, d / len);
            bolt.transform.rotation = Quaternion.LookRotation(face.sqrMagnitude > 1e-4f ? face.normalized : Vector3.forward, d / len);
            Track(bolt, UnityEngine.Random.Range(0.07f, 0.14f), null);
        }
        var flash = FxKit.Spawn(FxKit.HitLightning, to, 0.6f, color);
        if (flash != null) Track(flash, 0.6f, null);
        // COS-227: a shared arc (Tempest's forks) reaches the teammates. The decorative ones (Ball Lightning's strikes, the
        // black hole's storm) are drawn by every machine for itself: sharing those would use up the cast's shape numbers.
        var shown = bolt ?? flash;
        if (shown == null || !shared) return shown;
        return Record(shown, FxKind.Arc, Look.Auto, from, 0, 0, color, 0.6f, false, to);
    }

    public static void Step(float dt)
    {
        BlackHoleFx.Step();
        TempestFx.Step(dt);
        TempestSky.Step(dt);
        StepItems(dt);
    }

    private static void StepItems(float dt)
    {
        for (int i = Items.Count - 1; i >= 0; i--)
        {
            var it = Items[i];
            if (it.Go == null)
            {
                RemoveAt(i);
                continue;
            }
            if (it.Follow != null) it.Go.transform.position = it.Follow.position + it.Offset;
            else if (it.Velocity != Vector3.zero)
            {
                if (it.Homing != null)
                {
                    var want = (it.Homing.position + Vector3.up * 1.2f - it.Go.transform.position).normalized;
                    it.Velocity = Vector3.RotateTowards(it.Velocity, want * it.Velocity.magnitude, SpellWorld.BoltTurnRate * dt, 0);
                }
                it.Go.transform.position += it.Velocity * dt;
            }
            if (it.StrikeRadius > 0) Strikes(it, dt);
            it.Left -= dt;
            if (it.Collapses && it.Left > 0 && it.Left <= SpellEffects.BlackHoleEndSeconds) BlackHoleFx.Collapse(it.Go, it.Left);
            if (it.Fade > 0 && it.Left < it.Fade) it.Go.transform.localScale = it.FullScale * Mathf.Max(0.01f, it.Left / it.Fade);
            if (it.Left > 0) continue;
            Spells.SpellNet.Expired(it.Go);
            UnityEngine.Object.Destroy(it.Go);
            RemoveAt(i);
        }
    }

    /// <summary>COS-257: the tracked item of a visual, O(1) by its object pointer (was a list search per call).</summary>
    private static Item? Find(GameObject go) => ByGo.TryGetValue(go.Pointer, out var it) && it.Go == go ? it : null;

    /// <summary>O(1) removal: the last item takes the freed place (the update walks the list backwards, so it was already stepped).</summary>
    private static void RemoveAt(int i)
    {
        if (i < 0 || i >= Items.Count) return;
        ByGo.Remove(Items[i].Ptr);
        int last = Items.Count - 1;
        Items[i] = Items[last];
        Items[i].Index = i;
        Items.RemoveAt(last);
    }

    public static void Clear()
    {
        foreach (var it in Items)
            if (it.Go != null) UnityEngine.Object.Destroy(it.Go);
        Items.Clear();
        ByGo.Clear();
        TempestFx.Clear();
        TempestSky.Clear();
    }

    internal static Shader? FindUnlit()
    {
        if (_looked) return _unlit;
        _looked = true;
        _unlit = Shader.Find("HDRP/Unlit") ?? Shader.Find("Unlit/Color");
        return _unlit;
    }
}
