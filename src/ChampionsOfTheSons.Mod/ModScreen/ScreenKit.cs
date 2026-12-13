using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChampionsOfTheSons.Mod.ModScreen;

/// <summary>
/// Plain uGUI helpers for the mod screen's pages (COS-59, COS-224). A page is laid out in window pixels
/// (<see cref="W"/> x <see cref="H"/>, origin top-left). Hit-testing is geometry on those pixels, not the EventSystem.
/// </summary>
internal static class ScreenKit
{
    /// <summary>The mod screen's window in canvas units (COS-224): pages are laid out in window pixels, origin top-left.</summary>
    public const float W = UI.PanelKit.WinW, H = UI.PanelKit.WinH;
    /// <summary>Unity's UI layer: the page is plain uGUI inside the window.</summary>
    public const int Layer = 5;
    /// <summary>The tab rail on the left and its width; the item detail pane on the right.</summary>
    public const float RailW = 200, DetailW = 380;
    /// <summary>Page margins every page shares: content starts right of the rail and ends left of the detail pane.</summary>
    public const float Left = RailW + 32, Right = DetailW + 24, Header = 80, Bottom = 24;

    // Colours: UiTheme's (one palette for the HUD, the windows and this screen).
    public static readonly Color Paper = Hex(UI.UiTheme.Panel);
    public static readonly Color PaperShade = Hex(UI.UiTheme.PageSlot);
    public static readonly Color Ink = Hex(UI.UiTheme.Text);
    public static readonly Color InkFaint = Hex(UI.UiTheme.TextDim);
    public static readonly Color TitleBar = Hex(UI.UiTheme.PageBar);
    public static readonly Color TitleText = Hex(UI.UiTheme.PageBarText);
    public static readonly Color Select = Hex(UI.UiTheme.PageSelect);
    public static readonly Color Good = Hex(UI.UiTheme.PageGood);
    /// <summary>Accent text on the dark window (titles, values, key names).</summary>
    public static readonly Color Accent = Hex(UI.UiTheme.Gold);
    public static readonly Color RowShade = Hex(UI.UiTheme.PageRowShade);

    /// <summary>Rarity colours 0..3 (COS-109), the same as everywhere else in the mod.</summary>
    private static readonly Color[] Rarity =
        Enumerable.Range(0, 4).Select(r => Hex(UI.UiTheme.RarityHex((Core.Rarity)r))).ToArray();

    public static Color RarityColor(int r) => Rarity[Math.Clamp(r, 0, Rarity.Length - 1)];

    public static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.magenta;

    /// <summary>"#RRGGBB" (ColorUtility.ToHtmlStringRGB is stripped from the game build).</summary>
    public static string HexOf(Color c) =>
        $"#{(int)Mathf.Round(Mathf.Clamp01(c.r) * 255):X2}{(int)Mathf.Round(Mathf.Clamp01(c.g) * 255):X2}{(int)Mathf.Round(Mathf.Clamp01(c.b) * 255):X2}";

    /// <summary>A child rectangle at page pixels (x, y from the top-left) of <paramref name="parent"/>'s page space.</summary>
    public static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
    {
        var go = new GameObject(name) { layer = Layer };
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
        rt.pivot = new Vector2(0, 1);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
        return rt;
    }

    /// <summary>A child that fills its parent.</summary>
    public static RectTransform Fill(Transform parent, string name, float inset = 0)
    {
        var go = new GameObject(name) { layer = Layer };
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(inset, inset);
        rt.offsetMax = new Vector2(-inset, -inset);
        return rt;
    }

    public static Image Box(Transform parent, string name, float x, float y, float w, float h, Color color)
    {
        var img = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    /// <summary>A 1-unit-wide frame drawn as four thin boxes inside the rectangle.</summary>
    public static Image[] Frame(Transform parent, float x, float y, float w, float h, Color color, float t = 2)
    {
        return new[]
        {
            Box(parent, "frame-t", x, y, w, t, color), Box(parent, "frame-b", x, y + h - t, w, t, color),
            Box(parent, "frame-l", x, y, t, h, color), Box(parent, "frame-r", x + w - t, y, t, h, color),
        };
    }

    public static TextMeshProUGUI Text(Transform parent, string name, float x, float y, float w, float h, string text, float size, Color color,
        TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, bool wrap = false)
    {
        var t = Rect(parent, name, x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.enableWordWrapping = wrap;
        t.overflowMode = wrap ? TextOverflowModes.Truncate : TextOverflowModes.Ellipsis;
        t.richText = true;
        t.raycastTarget = false;
        return t;
    }

    public static bool Inside(Vector2 px, float x, float y, float w, float h) => px.x >= x && px.x <= x + w && px.y >= y && px.y <= y + h;
}

/// <summary>A clickable rectangle on the page (page pixels).</summary>
internal readonly record struct PageHit(string Key, float X, float Y, float W, float H)
{
    public bool Contains(Vector2 px) => ScreenKit.Inside(px, X, Y, W, H);
}
