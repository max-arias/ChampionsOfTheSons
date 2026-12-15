using SUI;
using TMPro;
using UnityEngine;
using static SUI.SUI;

namespace ChampionsOfTheSons.Mod.Hud;

/// <summary>
/// A label on a see-through rounded card that fits the text, for HUD numbers drawn over the world (grass, sky). TMP's own
/// &lt;mark&gt; draws over the glyphs and washes them out, so the card is a real background behind the label.
/// </summary>
internal sealed class HudCard
{
    public readonly SContainerOptions Root;
    public readonly SLabelOptions Label;
    private readonly float _padX, _padY;
    private string _text = "";

    public HudCard(int fontSize, string textHex, string cardHex, float padX, float padY)
    {
        _padX = padX;
        _padY = padY;
        Root = SContainer.Background(HudKit.C(cardHex), EBackground.Round10).Size(10, 10);
        Label = HudKit.Label("", fontSize, textHex, TextAlignmentOptions.Center).Anchor(AnchorType.Fill);
        Label.TextObject.fontStyle = FontStyles.Bold;
        Label.TextObject.enableWordWrapping = false;
        Root.Add(Label);
        HudKit.NoRaycast(Root.Root);
        Root.Active(false);
    }

    public string Text => _text;

    /// <summary>Sets the text (and its colour) and fits the card around it; hidden when empty.</summary>
    public void Set(string text, string? textHex = null)
    {
        if (textHex != null) Label.TextObject.color = HudKit.C(textHex);
        if (text == _text) return;
        _text = text;
        Label.TextObject.text = text;
        Root.Active(text.Length > 0);
        if (text.Length == 0) return;
        var size = Label.TextObject.GetPreferredValues(text);
        Root.RectTransform.sizeDelta = new Vector2(size.x + 2 * _padX, size.y + 2 * _padY);
    }

    public void Hide() => Set("");
}
