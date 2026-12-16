using HarmonyLib;
using Sons;
using Sons.Gameplay;
using Sons.Gameplay.Traps;
using TheForest.Items.Inventory;

namespace ChampionsOfTheSons.Mod.Bridge;

/// <summary>
/// COS-257: game objects the mod needs, recorded by the game's own lifecycle calls instead of scene searches
/// (FindObjectsOfType walks every object: tens of ms per call). Lookups are O(1) (or O(count) for the few sleds and traps).
/// The hooks only record: game objects are never changed from setup methods.
/// </summary>
[HarmonyPatch]
internal static class GameObjectHooks
{
    /// <summary>The game's vitals ring (null until its Start ran, or after it was destroyed).</summary>
    public static VitalsGui? Vitals { get; private set; }

    /// <summary>The local player's item hotkey controller (the last one enabled).</summary>
    public static ItemHotkeyController? Hotkeys { get; private set; }

    private static readonly Dictionary<IntPtr, LogSledController> SledsByPtr = new();
    private static readonly Dictionary<IntPtr, BaseTrapController> TrapsByPtr = new();

    /// <summary>Log sleds enabled in the scene now.</summary>
    public static IEnumerable<LogSledController> Sleds => SledsByPtr.Values;

    /// <summary>Traps alive in the scene (built or placed).</summary>
    public static Dictionary<IntPtr, BaseTrapController>.ValueCollection Traps => TrapsByPtr.Values;

    [HarmonyPatch(typeof(VitalsGui), nameof(VitalsGui.Start))]
    [HarmonyPostfix]
    private static void AfterVitalsStart(VitalsGui __instance) { if (Is<VitalsGui>(__instance)) Vitals = __instance; }

    [HarmonyPatch(typeof(VitalsGui), nameof(VitalsGui.OnDestroy))]
    [HarmonyPrefix]
    private static void BeforeVitalsDestroy(VitalsGui __instance)
    {
        if (Vitals != null && Vitals.Pointer == __instance.Pointer) Vitals = null;
    }

    [HarmonyPatch(typeof(ItemHotkeyController), nameof(ItemHotkeyController.OnEnable))]
    [HarmonyPostfix]
    private static void AfterHotkeysEnable(ItemHotkeyController __instance) { if (Is<ItemHotkeyController>(__instance)) Hotkeys = __instance; }

    [HarmonyPatch(typeof(LogSledController), nameof(LogSledController.OnEnable))]
    [HarmonyPostfix]
    private static void AfterSledEnable(LogSledController __instance) { if (Is<LogSledController>(__instance)) SledsByPtr[__instance.Pointer] = __instance; }

    [HarmonyPatch(typeof(LogSledController), nameof(LogSledController.OnDisable))]
    [HarmonyPrefix]
    private static void BeforeSledDisable(LogSledController __instance) => SledsByPtr.Remove(__instance.Pointer);

    // Awake and Start both record: a trap type may override one of them without calling the base.
    [HarmonyPatch(typeof(BaseTrapController), nameof(BaseTrapController.Awake))]
    [HarmonyPostfix]
    private static void AfterTrapAwake(BaseTrapController __instance) { if (Is<BaseTrapController>(__instance)) TrapsByPtr[__instance.Pointer] = __instance; }

    [HarmonyPatch(typeof(BaseTrapController), nameof(BaseTrapController.Start))]
    [HarmonyPostfix]
    private static void AfterTrapStart(BaseTrapController __instance) { if (Is<BaseTrapController>(__instance)) TrapsByPtr[__instance.Pointer] = __instance; }

    [HarmonyPatch(typeof(BaseTrapController), nameof(BaseTrapController.OnDestroy))]
    [HarmonyPrefix]
    private static void BeforeTrapDestroy(BaseTrapController __instance) => TrapsByPtr.Remove(__instance.Pointer);

    /// <summary>IL2CPP may fold identical methods of different types into one, so a hook can run for an unrelated object:
    /// record only real instances of the hooked type.</summary>
    private static bool Is<T>(Il2CppSystem.Object? o) where T : Il2CppSystem.Object
    {
        try { return o != null && o.TryCast<T>() != null; } catch { return false; }
    }
}
