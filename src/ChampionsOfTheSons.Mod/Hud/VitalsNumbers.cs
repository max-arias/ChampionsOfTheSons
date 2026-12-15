using RedLoader;
using Sons;
using SUI;
using TheForest.Utils;
using TMPro;
using UnityEngine;

namespace ChampionsOfTheSons.Mod.Hud;

/// <summary>
/// COS-251: current / max health and energy as small numbers beside the game's own vitals arcs (the heart). The game draws its
/// vitals as 3D arcs (<see cref="VitalsGui"/>, Shapes discs) seen by its own reference camera and drawn over the view; each arc's
/// ring is anchored bottom-right and sized by screen height, so the numbers are placed the same way. Energy is the mod's spell resource (game stamina in energy units, what spell costs are in).
/// </summary>
internal sealed class VitalsNumbers
{
    private HudCard _health = null!, _energy = null!;
    private VitalsGui? _gui;
    private float _search, _timer;
    private string _lastHealth = "", _lastEnergy = "";

    /// <summary>The texts shown now and where (self-test).</summary>
    public string HealthText => _lastHealth;
    public string EnergyText => _lastEnergy;
    public Vector2 HealthScreen { get; private set; }
    public Vector2 EnergyScreen { get; private set; }
    public bool Placed { get; private set; }
    /// <summary>Why the numbers are not shown (self-test).</summary>
    public string Why { get; private set; } = "";

    public void Build(SContainerOptions layer)
    {
        _health = Make(layer, "#FF8A80");
        _energy = Make(layer, "#7FE3DA");
    }

    // Max (2026-12-15): a see-through grey card behind each number, so it reads over grass and sky.
    private static HudCard Make(SContainerOptions layer, string hex)
    {
        var card = new HudCard(13, hex, "#202020A8", 9, 4);
        layer.Add(card.Root);
        card.Label.TextObject.outlineWidth = 0.15f;
        card.Label.TextObject.outlineColor = new Color32(0, 0, 0, 200);
        return card;
    }

    public void Clear()
    {
        _gui = null;
        _search = 0;
        Placed = false;
        _health?.Hide();
        _energy?.Hide();
    }

    public void Update(float dt, bool show)
    {
        _timer -= dt;
        if (_timer > 0) return;
        _timer = 0.1f;
        if (!show) { Why = "hidden"; Hide(); return; }
        if (!Find()) { Why = "no VitalsGui"; Hide(); return; }
        try
        {
            var vitals = LocalPlayer.Vitals;
            var gui = _gui!;
            if (vitals == null || !gui.isActiveAndEnabled) { Why = $"vitals {vitals != null}, enabled {gui.isActiveAndEnabled}"; Hide(); return; }
            // The game's vitals ring sits around the minimap in the bottom-right corner, sized by screen height (measured on
            // 3440x1440): centre 0.154 H from the right edge and 0.142 H up, radius about 0.077 H, the red health arc on its left
            // half and the teal stamina arc on its right half: health goes left of the ring, energy right of it. (Projecting the arcs through the vitals
            // camera does not work: the health disc is inactive and the energy disc sits behind that camera.)
            float H = UnityEngine.Screen.height, W = UnityEngine.Screen.width;
            // Max (2026-12-15): small, at the bottom of the ring on each side: just outside it, 55° below the horizontal.
            float cx = W - RingRight * H, cy = RingUp * H, r = RingRadius * H + 0.006f * H;
            float dx = r * 0.574f, dy = r * 0.819f; // cos / sin 55°
            var hp = new Vector2(cx - dx, cy - dy);
            var en = new Vector2(cx + dx, cy - dy);
            Why = "placed";
            var health = vitals.Health;
            string h = health != null ? $"{HudKit.Grouped(health._currentValue)} / {HudKit.Grouped(health.GetMax())}" : "";
            string e = $"{HudKit.Grouped(Spells.SpellCaster.Energy)} / {HudKit.Grouped(Spells.SpellCaster.MaxEnergy)}";
            if (h != _lastHealth) { _health.Set(h); _lastHealth = h; }
            if (e != _lastEnergy) { _energy.Set(e); _lastEnergy = e; }
            Put(_health, hp, 1);
            Put(_energy, en, 0);
            HealthScreen = hp;
            EnergyScreen = en;
            Placed = true;
        }
        catch (Exception ex)
        {
            RLog.Warning($"Champions of the Sons: vitals numbers failed: {ex.Message}");
            Hide();
            _gui = null;
        }
    }

    private void Hide()
    {
        if (!Placed) return;
        _health.Hide();
        _energy.Hide();
        _lastHealth = _lastEnergy = "";
        Placed = false;
    }

    private bool Find()
    {
        if (_gui != null) return true;
        _search -= 0.1f;
        if (_search > 0) return false;
        _search = 2f;
        _gui = UnityEngine.Object.FindObjectOfType<VitalsGui>();
        return _gui != null;
    }

    private const float RingRight = 0.154f, RingUp = 0.142f, RingRadius = 0.077f;

    /// <summary>Puts a label's left (pivot 0) or right (pivot 1) edge at a screen point (pixels, origin bottom-left), vertically centred.</summary>
    private static void Put(HudCard card, Vector2 at, float pivotX)
    {
        float k = HudKit.CanvasPerPixel;
        HudKit.Place(card.Root.RectTransform, Vector2.zero, new Vector2(pivotX, 0.5f), at.x * k, at.y * k);
    }
}
