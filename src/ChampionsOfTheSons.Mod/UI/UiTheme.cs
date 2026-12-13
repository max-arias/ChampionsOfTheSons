using ChampionsOfTheSons.Core;

namespace ChampionsOfTheSons.Mod.UI;

/// <summary>Colors shared by the panels. All values are hex strings (#RRGGBB or #RRGGBBAA) so the text builders stay free of Unity types.</summary>
internal static class UiTheme
{
    /// <summary>Rarity 0..3 (COS-109): Common white, Magic blue, Rare yellow, Legendary red (Max, 2026-11-21). Readable on the dark window.</summary>
    private static readonly string[] RarityHexes =
    {
        "#E8E8E8", // Common: white
        "#4D9DFF", // Magic: blue
        "#FFD94A", // Rare: yellow
        "#FF3B30", // Legendary: red
    };

    public static string RarityHex(Rarity r) => RarityHexes[Math.Clamp((int)r, 0, RarityHexes.Length - 1)];

    /// <summary>Stat lines by the stat's own rarity (COS-96): the rarity colours mixed 35% toward grey, so a card of
    /// stats stays calm next to the item name in full colour.</summary>
    private static readonly string[] StatHexes = RarityHexes.Select(h => Mix(h, "#9AA3AF", 0.35f)).ToArray();

    public static string StatHex(Rarity r) => StatHexes[Math.Clamp((int)r, 0, StatHexes.Length - 1)];

    private static string Mix(string a, string b, float t)
    {
        int C(string h, int i) => Convert.ToInt32(h.Substring(1 + i * 2, 2), 16);
        return "#" + string.Concat(Enumerable.Range(0, 3).Select(i => ((int)Math.Round(C(a, i) * (1 - t) + C(b, i) * t)).ToString("X2")));
    }

    public const string Text = "#E6E9EE";
    public const string TextDim = "#8A93A0";
    public const string TextFaint = "#707A89";
    public const string Description = "#A3ACB9";
    public const string Gold = "#E3B341";
    public const string Good = "#6FE07A";
    public const string Bad = "#FF6B6B";
    public const string Stat = "#9CCBFF";
    public const string Unique = "#FF8A4C";

    // COS-224: the mod's windows let the world show through: a light veil over the screen, a window four fifths opaque.
    public const string Dim = "#00000040";
    public const string Window = "#12161CCC";
    // The mod screen's page roles (COS-224), the same hide, bone and rune set as the HUD.
    public const string PageSlot = "#232A33E0";
    public const string PageBar = "#4A3626";
    public const string PageBarText = "#E8DCC0";
    public const string PageSelect = "#C8402E";
    public const string PageGood = "#4E9A3A";
    public const string PageRowShade = "#FFFFFF0A";
    public const string PageCard = "#14120FF2";
    public const string Panel = "#1A2029";
    public const string SlotInner = "#0B0E12";
    public const string SlotFrameEmpty = "#2B333E";
    public const string Divider = "#2B333E";
    public const string BarBack = "#232A33";
    // Rune & bone action bar (COS-151). Fallbacks when the ui.hud.* art is missing, and the tints laid over it.
    public const string Bone = "#E8DCC0";
    public const string BoneDark = "#7A6246";
    public const string Hide = "#2A1B12";
    public const string Ink = "#2A1A10";
    public const string Ash = "#0A0604C8";
    public const string RuneGlow = "#7FDCFFB0";
    public const string EmberGlow = "#FF9A3CE0";
    public const string PickGlow = "#FFF1C890";
    public const string Starved = "#FF8070";
    /// <summary>A spell slot while the player is silenced (COS-95): dark, set apart from a cooldown and from too little energy.</summary>
    public const string Silenced = "#4A4458";
    public const string HealthText = "#E8B4A0";
    public const string ShieldText = "#9FD4F0";
    public const string EnergyFill = "#6F8FE8";
    public const string BoneTint = "#D2C5AA";
    public const string XpFill = "#E3B341";
}
