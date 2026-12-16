using TheForest.UI.Multiplayer;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ChampionsOfTheSons.Mod.Settings;

/// <summary>
/// COS-259: whether the player is typing (the game's multiplayer chat is open, or a text field has focus), so mod keys stay
/// quiet: typing "c" in a chat message must not open the character screen. Read once per frame at most.
/// </summary>
internal static class TextEntry
{
    private static int _frame = -1;
    private static bool _typing;

    public static bool Typing
    {
        get
        {
            int frame = Time.frameCount;
            if (frame == _frame) return _typing;
            _frame = frame;
            _typing = Read();
            return _typing;
        }
    }

    private static bool Read()
    {
        try
        {
            if (ChatBox.IsChatOpen) return true; // the game's multiplayer chat (a static flag the chat box keeps)
        }
        catch
        {
            // chat type not initialised yet
        }
        try
        {
            var selected = EventSystem.current?.currentSelectedGameObject;
            if (selected == null) return false;
            var tmp = selected.GetComponent<TMPro.TMP_InputField>();
            if (tmp != null && tmp.isFocused) return true;
            var legacy = selected.GetComponent<UnityEngine.UI.InputField>();
            return legacy != null && legacy.isFocused;
        }
        catch
        {
            return false;
        }
    }
}
