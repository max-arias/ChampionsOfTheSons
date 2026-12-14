using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Bridge;
using Sons.Ai.Vail;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;

namespace ChampionsOfTheSons.Mod;

/// <summary>Helpers for self-test steps: spawn, hit, kill, give items, screenshots.</summary>
public static class TestKit
{
    private static readonly Rng Rng = new(12345);

    /// <summary>
    /// The test save is an early-access save: the game opens a "Game Loaded" warning over the pause menu and stays
    /// paused, so bindings that need a controllable player do nothing until it is closed (COS-62).
    /// </summary>
    public static void Unpause()
    {
        foreach (var w in UnityEngine.Object.FindObjectsOfType<Sons.Gui.VersionUpgrade.ShowLegacySaveWarning>()) w.gameObject.SetActive(false);
        Sons.Gui.PauseMenu._instance?.Close();
    }

    /// <summary>Points the camera level, straight ahead. Earlier phases and the test save can leave it pitched, which puts
    /// enemies spawned in front off the screen (COS-175).</summary>
    public static void LookLevel() => LocalPlayer.CamRotator?.SetTargetAngles(0, 0);

    /// <summary>Takes the selected quickbar weapon out of the bag (COS-212: what removing the weapon slot item used to do).</summary>
    public static void Unwield()
    {
        var pc = PlayerState.Character;
        if (pc.SelectedSlot is { } slot) pc.Inventory.Remove(slot);
    }

    /// <summary>The quickbar key of the selected weapon, or -1.</summary>
    public static int SelectedKey()
    {
        var pc = PlayerState.Character;
        return pc.SelectedSlot is { } slot ? pc.WeaponBar.KeyOf(slot) : -1;
    }

    /// <summary>Spawns an enemy <paramref name="distance"/> m in front of the player, optionally under temporary rules.</summary>
    public static VailActor? Spawn(VailActorTypeId type = VailActorTypeId.Carl, float distance = 6, float sideways = 0, WorldRules? rules = null,
        bool inView = false)
    {
        var t = LocalPlayer.Transform;
        // inView: along where the camera looks, not the body's facing. They can differ by tens of degrees after a phase turned
        // the body (the game keeps the camera's own heading), which puts spawns off the screen (COS-175).
        var cam = inView && Camera.main != null ? Camera.main.transform : null;
        var fwd = cam != null ? Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized : t.forward;
        var right = cam != null ? Vector3.Cross(Vector3.up, fwd) : t.right;
        var saved = WorldState.Rules;
        if (rules != null) WorldState.SetRulesForTest(rules);
        try
        {
            return ActorTools.Spawn(type, t.position + fwd * distance + right * sideways);
        }
        finally
        {
            WorldState.SetRulesForTest(saved);
        }
    }

    /// <summary>
    /// Turns (and if needed moves) the player so every spot, given as (forward, sideways) metres, has ground under it and a
    /// clear line from the eye through nothing of the world. Earlier phases leave the player anywhere, so tests that need
    /// open ground call this before <see cref="Spawn"/> (COS-152). Tries 12 headings here, then the same at four places
    /// 25 m away. False (player left where it was) if no heading works.
    /// </summary>
    public static bool FaceOpenGround(IReadOnlyList<(float Forward, float Side)> spots)
    {
        var t = LocalPlayer.Transform;
        if (t == null) return false;
        var start = t.position;
        var startRot = t.rotation;
        var places = new List<Vector3> { start };
        float floor = GroundAt(start)?.y ?? start.y;
        foreach (var d in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
            if (GroundAt(start + d * 25f) is { } g && Mathf.Abs(g.y - floor) < 6f) places.Add(g);
        foreach (var place in places)
        {
            if (place != start) Spells.SpellCaster.TeleportPlayer(place + Vector3.up * 0.05f);
            Physics.SyncTransforms();
            float here = GroundAt(t.position)?.y ?? t.position.y;
            var eye = (Camera.main != null ? Camera.main.transform.position.y - t.position.y : 1.6f) + t.position.y;
            for (int i = 0; i < 12; i++)
            {
                var rot = Quaternion.Euler(0, startRot.eulerAngles.y + i * 30f, 0);
                if (!spots.All(s => Clear(t.position, eye, here, rot * new Vector3(s.Side, 0, s.Forward)))) continue;
                t.rotation = rot;
                Physics.SyncTransforms();
                SelfTest.Log($"open ground: heading +{i * 30} deg at {t.position}");
                return true;
            }
        }
        Spells.SpellCaster.TeleportPlayer(start);
        t.rotation = startRot;
        Physics.SyncTransforms();
        SelfTest.Log("open ground: no clear heading found");
        return false;
    }

    private static bool Clear(Vector3 player, float eyeY, float floor, Vector3 offset)
    {
        var g = GroundAt(player + offset);
        if (g == null || Mathf.Abs(g.Value.y - floor) > 3f) return false; // a drop, a cliff or no ground
        var eye = new Vector3(player.x, eyeY, player.z);
        var to = g.Value + Vector3.up * 1f;
        var dir = to - eye;
        float dist = dir.magnitude;
        foreach (var hit in Physics.RaycastAll(eye, dir / dist, dist))
        {
            if (hit.transform == null || hit.collider.isTrigger) continue;
            if (LocalPlayer.Transform != null && hit.transform.IsChildOf(LocalPlayer.Transform)) continue;
            if (hit.transform.GetComponentInParent<VailActor>() != null) continue;
            return false;
        }
        return true;
    }

    /// <summary>The way the camera looks, flat. The camera keeps its own heading whatever the body does (COS-175).</summary>
    public static Vector3 ViewForward()
    {
        var cam = Camera.main != null ? Camera.main.transform : LocalPlayer.Transform;
        return Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
    }

    /// <summary>Nothing of the world between an eye and a point (the player and enemies do not count).</summary>
    public static bool Sees(Vector3 eye, Vector3 point)
    {
        var dir = point - eye;
        float dist = dir.magnitude;
        foreach (var hit in Physics.RaycastAll(eye, dir / dist, dist))
        {
            if (hit.transform == null || hit.collider.isTrigger) continue;
            if (LocalPlayer.Transform != null && hit.transform.IsChildOf(LocalPlayer.Transform)) continue;
            if (hit.transform.GetComponentInParent<VailActor>() != null) continue;
            return false;
        }
        return true;
    }

    /// <summary>Water over or under a spot: any collider on a column through it whose name or layer says so.</summary>
    public static bool Wet(Vector3 p)
    {
        foreach (var hit in Physics.RaycastAll(p + Vector3.up * 8f, Vector3.down, 20f, ~0, QueryTriggerInteraction.Collide))
        {
            if (hit.collider == null) continue;
            string what = (hit.collider.name + " " + LayerMask.LayerToName(hit.collider.gameObject.layer)).ToLowerInvariant();
            if (what.Contains("water") || what.Contains("river") || what.Contains("stream") || what.Contains("lake") || what.Contains("ocean")) return true;
        }
        return false;
    }

    /// <summary>Standing trees within a radius of a spot (each tree once, by its trunk colliders).</summary>
    public static int TreesNear(Vector3 spot, float radius)
    {
        var trees = new HashSet<int>();
        foreach (var c in Physics.OverlapSphere(spot, radius, ~0, QueryTriggerInteraction.Collide))
            if (c != null && c.GetComponentInParent<Sons.Gameplay.TreeCutting.TreeSwapper>() is { } tree) trees.Add(tree.GetInstanceID());
        return trees.Count;
    }

    /// <summary>
    /// A place to watch a spell from (COS-220): the player is moved (up to 90 m) to where the spot <paramref name="distance"/> m
    /// along the camera's view, the air above it and both sides of it are in plain sight and dry. First choice is a place that
    /// also sees <paramref name="sky"/> (an offset from the spot, given the view direction: where the spell comes from).
    /// False, with the spot straight ahead, when no such place is found. <paramref name="maxTrees"/> (0 or more): only a
    /// clearing will do, with at most that many standing trees near the spot and near the viewer (open sky overhead).
    /// </summary>
    public static bool FindVantage(float distance, Func<Vector3, Vector3>? sky, out Vector3 target, int maxTrees = -1)
    {
        var fwd = ViewForward();
        var right = Vector3.Cross(Vector3.up, fwd);
        var start = LocalPlayer.Transform.position;
        float eyeHeight = Camera.main != null ? Camera.main.transform.position.y - start.y : 1.6f;
        var above = sky?.Invoke(fwd);
        for (int pass = above != null ? 0 : 1; pass < 2; pass++)
            for (int ring = 0; ring <= (maxTrees >= 0 ? 12 : 6); ring++)
                for (int k = 0; k < (ring == 0 ? 1 : 12); k++)
                {
                    var offset = Quaternion.Euler(0, k * 30f, 0) * Vector3.forward * (ring * 15f);
                    if (GroundAt(start + offset) is not { } stand || Mathf.Abs(stand.y - start.y) > 12) continue;
                    if (GroundAt(stand + fwd * distance) is not { } spot || Mathf.Abs(spot.y - stand.y) > 3) continue;
                    if (Wet(stand) || Wet(spot) || Wet(spot + right * 6f) || Wet(spot - right * 6f)) continue; // flames under water show nothing
                    var eye = stand + Vector3.up * eyeHeight;
                    if (!Sees(eye, spot + Vector3.up * 0.4f) || !Sees(eye, spot + Vector3.up * 7f)
                        || !Sees(eye, spot + right * 7f + Vector3.up) || !Sees(eye, spot - right * 7f + Vector3.up)) continue;
                    if (pass == 0 && !Sees(eye, spot + above!.Value)) continue;
                    if (maxTrees >= 0 && (TreesNear(spot, 13f) > maxTrees || TreesNear(stand, 9f) > maxTrees)) continue;
                    Spells.SpellCaster.TeleportPlayer(stand + Vector3.up * 0.05f);
                    Physics.SyncTransforms();
                    target = spot;
                    SelfTest.Log($"vantage: watching from {stand}, {ring * 15} m from the start{(pass == 0 ? ", the sky it comes from in sight" : "")}");
                    return true;
                }
        target = GroundAt(start + fwd * distance) ?? start + fwd * distance;
        return false;
    }

    /// <summary>The world surface under a point (player and enemies ignored), or null.</summary>
    public static Vector3? GroundAt(Vector3 at)
    {
        foreach (var h in Physics.RaycastAll(at + Vector3.up * 6f, Vector3.down, 16f).OrderBy(h => h.distance))
        {
            if (h.transform == null || h.collider.isTrigger) continue;
            if (LocalPlayer.Transform != null && h.transform.IsChildOf(LocalPlayer.Transform)) continue;
            if (h.transform.GetComponentInParent<VailActor>() != null) continue;
            return h.point;
        }
        return null;
    }

    /// <summary>A plain hit from the local player through the game's damage path (our hooks apply).</summary>
    public static void Hit(VailActor actor, float amount, ImpactType type = ImpactType.Melee) =>
        actor.ReceivedDamage(null, type, 0, null, amount, true, false, false, Vector3.forward);

    /// <summary>Kills an enemy as the local player: lethal hits, then the game's death sequence
    /// (calling ReceivedDamage directly skips the caller that normally starts it).</summary>
    public static void Kill(VailActor actor)
    {
        // Hell elites have ~1e10 health, steadfast caps a hit at a few percent, Shielding eats a hit and Undead revives:
        // drop health to 1 before each hit.
        for (int i = 0; i < 6 && actor.GetHealth() > 0; i++)
        {
            EnemyRegistry.HealthOf(actor)?.SetCurrentValue(1);
            Hit(actor, 1e9f);
        }
        if (!actor.IsDead() && actor.GetHealth() <= 0) actor.OnDeath();
    }

    public static EnemyRuntime? Profile(VailActor? actor) => EnemyRegistry.Get(actor);

    /// <summary>
    /// Puts one of the game's items (by item id) into the player's inventory if it is not there yet. Self-tests must not
    /// depend on what the test save happens to own (COS-129: the fresh save owns no weapons).
    /// </summary>
    public static bool EnsureGameItem(int itemId)
    {
        var inv = LocalPlayer.Inventory;
        return inv != null && (inv.AmountOf(itemId, true, false) > 0 || inv.AddItem(itemId, 1, true, false, null));
    }

    /// <summary>
    /// Empties the hands for an equip: the game refuses to equip a weapon while a held-only item (something carried in the
    /// hands without being in the inventory, as earlier test phases can leave behind) is in hand (COS-129).
    /// </summary>
    public static void FreeHands()
    {
        var inv = LocalPlayer.Inventory;
        if (inv != null && inv.HeldOnlyItemController != null) inv.StashHeldItems(false, true);
    }

    /// <summary>Owns and holds one of the game's items: adds it if needed, frees the hands, equips it. False if the game refused.</summary>
    public static bool EquipGameItem(int itemId)
    {
        var inv = LocalPlayer.Inventory;
        if (inv == null || !EnsureGameItem(itemId)) return false;
        FreeHands();
        if (inv.TryEquip(itemId, false, true, false)) return true;
        inv.StashHeldItems(false, true); // whatever else is in hand
        return inv.TryEquip(itemId, false, true, false);
    }

    /// <summary>Rolls an item into the bag. Null base id = random item of the given rarity.</summary>
    public static ItemInstance Give(string? baseId = null, int rarity = 2, int level = 20)
    {
        var loot = new LootRoller(ModContent.Db);
        var def = baseId != null ? ModContent.Db.Items[baseId] : loot.PickBase(rarity, level, Rng)!;
        var item = loot.RollItem(def, level, Rng);
        PlayerState.Character.Inventory.AddToBag(item, def.StackSize);
        return item;
    }

    private static int _releaseAtFrame = -1;

    /// <summary>
    /// A tap of the attack button: the mouse's left button down now and up a few frames later, through the game's own
    /// input. Holding it charges an attack and calling the controller's AttackButtonDown alone never lets go, so neither
    /// starts a plain swing (COS-158).
    /// </summary>
    public static void TapAttack()
    {
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (mouse == null) { SelfTest.Log("tap attack: no mouse"); return; }
        MouseButton(mouse, true);
        _releaseAtFrame = Time.frameCount + 3;
        _releaseAtTime = -1;
    }

    private static float _releaseAtTime = -1;

    /// <summary>A charged attack: the attack button held for <paramref name="seconds"/>, then released.</summary>
    public static void HoldAttack(float seconds)
    {
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (mouse == null) { SelfTest.Log("hold attack: no mouse"); return; }
        MouseButton(mouse, true);
        _releaseAtFrame = -1;
        _releaseAtTime = Time.realtimeSinceStartup + seconds;
    }

    private static UnityEngine.InputSystem.Key _keyDown = UnityEngine.InputSystem.Key.None;
    private static int _keyReleaseAtFrame = -1;

    /// <summary>A tap of a keyboard key through the game's own input: down now, up a few frames later.</summary>
    public static void TapKey(UnityEngine.InputSystem.Key key)
    {
        var kb = EnsureKeyboard();
        if (kb == null) { SelfTest.Log("tap key: no keyboard"); return; }
        KeyEvent(kb, key, true);
        _keyDown = key;
        _keyReleaseAtFrame = Time.frameCount + 3;
    }

    /// <summary>The keyboard; headless runs have none, so one is added the way a plugged-in keyboard appears.</summary>
    public static UnityEngine.InputSystem.Keyboard? EnsureKeyboard()
    {
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null) return kb;
        try { UnityEngine.InputSystem.InputSystem.AddDevice("Keyboard", null, null); }
        catch (Exception e) { SelfTest.Log("keyboard: add failed " + e.Message); }
        return UnityEngine.InputSystem.Keyboard.current;
    }

    private static void KeyEvent(UnityEngine.InputSystem.Keyboard kb, UnityEngine.InputSystem.Key key, bool down)
    {
        try
        {
            var buffer = UnityEngine.InputSystem.LowLevel.StateEvent.From(kb, out var ev, Unity.Collections.Allocator.Temp);
            UnityEngine.InputSystem.InputControlExtensions.WriteValueIntoEvent(kb[key], down ? 1f : 0f, ev);
            UnityEngine.InputSystem.InputSystem.QueueEvent(ev);
            buffer.Dispose();
        }
        catch (Exception e)
        {
            SelfTest.Log("tap key: keyboard event failed " + e.Message);
        }
    }

    /// <summary>Per frame while self-tests run: releases a tapped button.</summary>
    public static void Tick()
    {
        if (_keyReleaseAtFrame >= 0 && Time.frameCount >= _keyReleaseAtFrame)
        {
            _keyReleaseAtFrame = -1;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null) KeyEvent(kb, _keyDown, false);
        }
        bool due = (_releaseAtFrame >= 0 && Time.frameCount >= _releaseAtFrame) || (_releaseAtTime >= 0 && Time.realtimeSinceStartup >= _releaseAtTime);
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (_aimReleaseAt >= 0 && Time.realtimeSinceStartup >= _aimReleaseAt)
        {
            _aimReleaseAt = -1;
            if (mouse != null) MouseButton(mouse, false, right: true);
        }
        if (!due) return;
        _releaseAtFrame = -1;
        _releaseAtTime = -1;
        if (mouse != null) MouseButton(mouse, false);
    }

    private static float _aimReleaseAt = -1;

    /// <summary>The aim/block button (right mouse) held for <paramref name="seconds"/>, then released.</summary>
    public static void HoldAim(float seconds)
    {
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (mouse == null) { SelfTest.Log("hold aim: no mouse"); return; }
        MouseButton(mouse, true, right: true);
        _aimReleaseAt = Time.realtimeSinceStartup + seconds;
    }

    private static void MouseButton(UnityEngine.InputSystem.Mouse mouse, bool down, bool right = false)
    {
        try
        {
            var buffer = UnityEngine.InputSystem.LowLevel.StateEvent.From(mouse, out var ev, Unity.Collections.Allocator.Temp);
            UnityEngine.InputSystem.InputControlExtensions.WriteValueIntoEvent(right ? mouse.rightButton : mouse.leftButton, down ? 1f : 0f, ev);
            UnityEngine.InputSystem.InputSystem.QueueEvent(ev);
            buffer.Dispose();
        }
        catch (Exception e)
        {
            SelfTest.Log("tap attack: mouse event failed " + e.Message);
        }
    }

    /// <summary>Saves a screenshot to %TEMP%\cots-ui\<name>.png and logs the path. Null if capture failed.</summary>
    public static string? Screenshot(string name)
    {
        var path = UI.UiCapture.SaveScreen(name);
        SelfTest.Log(path != null ? $"screenshot {path}" : $"screenshot {name} failed: {UI.UiCapture.LastError}");
        return path;
    }
}
