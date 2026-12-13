using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.UI;
using SUI;
using TMPro;
using UnityEngine;
using static SUI.SUI;

namespace ChampionsOfTheSons.Mod.UI;

/// <summary>Base for the modal panels: a dimmed full-screen root with a centered window and a title.</summary>
internal abstract class ModalPanel
{
    protected SPanelOptions Root = null!;
    protected SContainerOptions Window = null!;

    protected static Color C(string hex) => ColorFromString(hex);

    public bool IsOpen => Root != null && Root.Root.activeSelf;
    public GameObject? PadRoot => Root?.Root;

    protected void BuildShell(string id, float w, float h, string title)
    {
        Root = RegisterNewPanel(id, enableInput: true);
        Root.Add(SContainer.Anchor(AnchorType.Fill).Background(C(UiTheme.Dim), EBackground.None));
        Window = SContainer.Anchor(AnchorType.MiddleCenter).Pivot(0.5f, 0.5f).Size(w, h).Background(C(UiTheme.Window), EBackground.Round10);
        Root.Add(Window);
        Window.Add(Label(title, 30, UiTheme.Gold, TextAlignmentOptions.MidlineLeft).TopLeft(28, 14).Size(w - 120, 44));
        Root.Active(false);
    }

    protected static SLabelOptions Label(string text, int size, string hex, TextAlignmentOptions align)
    {
        var l = SLabel.Text(text).FontSize(size).FontColor(hex).Alignment(align).Wrap(true);
        l.TextObject.raycastTarget = false;
        l.TextObject.richText = true;
        return l;
    }

    protected static SBgButtonOptions Button(string text, int size, Action click, string normal = "#2B333E", string hover = "#3C4755")
    {
        var b = SBgButton.Text(text).FontSize(size).FontColor(UiTheme.Text).Color(C(normal), C(hover)).Notify(() => { Audio.ModAudio.Play(Audio.SoundCues.UiClick, 0.6f); click(); });
        b.TextObject.enableWordWrapping = false;
        return b;
    }

    public void Open()
    {
        Root.Active(true);
        Refresh();
    }

    public void Close() => Root.Active(false);

    protected abstract void Refresh();
}
