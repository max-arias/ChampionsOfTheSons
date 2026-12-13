using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.HostRules;
using SonsSdk;
using ChampionsOfTheSons.Mod.UI;
using RedLoader;
using SUI;
using TheForest.Utils;
using UnityEngine;
using UnityEngine.InputSystem;
using static SUI.SUI;

namespace ChampionsOfTheSons.Mod.ModScreen;

/// <summary>The mod screen's pages. <see cref="Gear"/> and <see cref="Bag"/> are the one Inventory page.</summary>
public enum ScreenTab
{
    None,
    Gear,
    Bag,
    Character,
    Help,
    Spells,
    Perks,
}

/// <summary>
/// The mod screen (COS-224): one see-through window with every mod page (Character, Inventory, Spells, Perks, Help), opened
/// with its own key. It replaced the pages drawn on the game's guide book; the book is the game's alone again. The window is
/// a <see cref="ModalPanel"/> like the settings windows; the pages inside are plain uGUI laid out in window pixels
/// (<see cref="ScreenKit"/>), built the first time the screen opens in the world.
/// </summary>
internal static class ScreenHost
{
    public const string PanelId = "cots-screen";

    private sealed class Shell : ModalPanel
    {
        public void Build() => BuildShell(PanelId, ScreenKit.W, ScreenKit.H, "");
        public SContainerOptions WindowRoot => Window;
        protected override void Refresh() { }
    }

    private static Shell? _shell;
    private static GameObject? _cursor;
    private static Vector2? _testCursor;
    private static int _openedFrame = -1, _closedFrame = -1;

    /// <summary>The page content (window pixels, origin top-left), built once.</summary>
    public static RectTransform? Page { get; private set; }

    public static ScreenTab Tab { get; private set; }

    public static bool IsOpen => _shell != null && _shell.IsOpen;

    /// <summary>True while one of the pages shows (the same as <see cref="IsOpen"/>: the screen always shows a page).</summary>
    public static bool ModPageActive => IsOpen && Tab != ScreenTab.None;

    public static event Action<ScreenTab>? TabShown;

    /// <summary>Why the last <see cref="Open"/> failed, for the log and the self-test.</summary>
    public static string LastFailure { get; private set; } = "";

    /// <summary>The window shell, at start-up (SUI containers only; the pages come with the first opening).</summary>
    public static void Init()
    {
        _shell = new Shell();
        _shell.Build();
    }

    /// <summary>
    /// The pointer in screen pixels: the mouse, or the pad's pointer while the stick drives it; settable for self-tests
    /// (cleared when the screen closes).
    /// </summary>
    public static Vector2 CursorScreen
    {
        get => _testCursor ?? Pad.PadPointer.Position;
        set => _testCursor = value;
    }

    // ------------------------------------------------------------------ open / close

    /// <summary>Opens the screen on a page (<see cref="ScreenTab.Gear"/>: the page shown last). False, with
    /// <see cref="LastFailure"/>, when it cannot.</summary>
    public static bool Open(ScreenTab tab)
    {
        if (_shell == null) { LastFailure = "the screen is not built"; return false; }
        if (Time.frameCount == _closedFrame && !SelfTest.Enabled) { LastFailure = "closed this frame"; return false; } // one key press, one action
        if (!LocalPlayer.IsInWorld) { LastFailure = "not in the world"; return false; }
        try
        {
            EnsurePages();
        }
        catch (Exception e)
        {
            LastFailure = "building the pages failed: " + e.Message;
            RLog.Error($"Champions of the Sons screen: {e}");
            return false;
        }
        LastFailure = "";
        if (!_shell.IsOpen)
        {
            _shell.Open();
            _openedFrame = Time.frameCount;
            Audio.ModAudio.Play(Audio.SoundCues.UiClick, 0.5f);
        }
        ShowModPage(tab == ScreenTab.None ? ScreenPages.LastTab : tab);
        return true;
    }

    public static void Close()
    {
        if (_shell != null && _shell.IsOpen) { _shell.Close(); _closedFrame = Time.frameCount; }
        Tab = ScreenTab.None;
        _testCursor = null;
        Pad.PadPointer.Release();
    }

    /// <summary>Opens the screen, or closes it when it already shows <paramref name="tab"/> (the keys' behaviour).</summary>
    public static void Toggle(ScreenTab tab)
    {
        if (Time.frameCount == _openedFrame || Time.frameCount == _closedFrame) return; // Tick already took this key press
        if (IsOpen && (tab == ScreenTab.None || Tab == tab || (tab == ScreenTab.Gear && Tab == ScreenTab.Bag))) Close();
        else Open(tab);
    }

    /// <summary>Shows one of the pages (the screen must be open).</summary>
    public static void ShowModPage(ScreenTab tab)
    {
        if (!IsOpen || Page == null || tab == ScreenTab.None) return;
        Tab = tab;
        TabShown?.Invoke(tab);
    }

    private static void EnsurePages()
    {
        if (Page != null) return;
        var go = new GameObject("cots-screen-pages") { layer = ScreenKit.Layer };
        go.transform.SetParent(_shell!.WindowRoot.Root.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
        rt.pivot = new Vector2(0, 1);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(ScreenKit.W, ScreenKit.H);
        Page = rt;
        ScreenPages.Build(rt);
        // The pad's pointer: a small bone square that follows the stick (the mouse has the system cursor).
        var cursor = ScreenKit.Box(rt, "pad-cursor", 0, 0, 14, 14, ScreenKit.TitleText);
        cursor.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
        _cursor = cursor.gameObject;
        _cursor.SetActive(false);
        ScreenCard.Build(_shell.WindowRoot);
    }

    // ------------------------------------------------------------------ per frame

    /// <summary>Pad stick speed across the window, canvas units a second.</summary>
    private const float StickSpeed = 900;

    /// <summary>Each frame: Esc, the screen's key or pad East close it; the pad's stick moves the pointer.</summary>
    public static void Tick()
    {
        if (!IsOpen) return;
        if (LocalPlayer.Transform == null) { Close(); return; } // left the world
        var kb = Keyboard.current;
        bool own = Time.frameCount != _openedFrame &&
                   (Settings.ModKeys.PressedThisFrame(Config.CharacterKey) || Settings.ModKeys.PressedThisFrame(Config.PerksKey));
        if ((kb != null && kb.escapeKey.wasPressedThisFrame) || Pad.PadInput.Pressed(PadButton.East))
        {
            Close();
            return;
        }
        if (own)
        {
            // The screen's key closes it; the perks key closes it from Perks and jumps there from any other page.
            if (Settings.ModKeys.PressedThisFrame(Config.PerksKey) && Tab != ScreenTab.Perks) ShowModPage(ScreenTab.Perks);
            else { Close(); return; }
        }
        var pad = Gamepad.current;
        if (pad != null)
        {
            var stick = pad.leftStick.ReadValue();
            if (stick.sqrMagnitude > 0.04f)
            {
                float scale = Mathf.Max(0.01f, SUIViewport.scaleFactor);
                var next = Pad.PadPointer.Position + stick * (StickSpeed * scale * Time.unscaledDeltaTime);
                var min = ScreenOfPagePx(new Vector2(0, ScreenKit.H));
                var max = ScreenOfPagePx(new Vector2(ScreenKit.W, 0));
                Pad.PadPointer.MoveTo(new Vector2(Mathf.Clamp(next.x, min.x, max.x), Mathf.Clamp(next.y, min.y, max.y)));
            }
        }
        if (_cursor != null)
        {
            bool show = Pad.PadPointer.Active && _testCursor == null;
            if (_cursor.activeSelf != show) _cursor.SetActive(show);
            if (show && CursorOnPage(Pad.PadPointer.Position, out var px))
            {
                ((RectTransform)_cursor.transform).anchoredPosition = new Vector2(px.x - 7, -(px.y - 7));
                _cursor.transform.SetAsLastSibling();
            }
        }
    }

    // ------------------------------------------------------------------ geometry

    /// <summary>The cursor as window pixels (origin top-left); false when it is outside the window.</summary>
    public static bool CursorOnPage(out Vector2 px) => CursorOnPage(CursorScreen, out px);

    /// <summary>A screen point (pixels, origin bottom-left) as window pixels: the inverse of <see cref="ScreenOfPagePx"/>.</summary>
    public static bool CursorOnPage(Vector2 screen, out Vector2 px)
    {
        px = default;
        if (!IsOpen || SUIViewport == null) return false;
        var canvas = SUIViewport.GetComponent<RectTransform>().rect;
        float scale = Mathf.Max(0.01f, SUIViewport.scaleFactor);
        px = new Vector2(screen.x / scale - (canvas.width - ScreenKit.W) / 2, canvas.height - screen.y / scale - (canvas.height - ScreenKit.H) / 2);
        return px.x >= 0 && px.x <= ScreenKit.W && px.y >= 0 && px.y <= ScreenKit.H;
    }

    /// <summary>Screen pixels of a window point (window pixels), for tests and the pad pointer.</summary>
    public static Vector2 ScreenOfPagePx(Vector2 px) => PanelKit.ScreenPointInWindow(px.x, px.y, ScreenKit.W, ScreenKit.H);

    /// <summary>The window's rectangle on screen (pixels, origin bottom-left).</summary>
    public static Rect PageScreenRect()
    {
        var a = ScreenOfPagePx(new Vector2(0, 0));
        var b = ScreenOfPagePx(new Vector2(ScreenKit.W, ScreenKit.H));
        return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
    }

    public static void LogState(string why) => RLog.Msg($"Champions of the Sons screen: {why} (open {IsOpen}, tab {Tab})");
}
