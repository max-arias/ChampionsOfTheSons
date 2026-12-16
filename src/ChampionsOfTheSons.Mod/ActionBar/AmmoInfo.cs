using ChampionsOfTheSons.Core.Rules;
using ChampionsOfTheSons.Mod.Weapons;
using Sons.Items.Core;
using Sons.Weapon;
using TheForest.Utils;

namespace ChampionsOfTheSons.Mod.ActionBar;

/// <summary>
/// Ammo counts for the action bar (COS-250), read from the game: a weapon item's compatible ammo ids come from its item data
/// (<c>ItemData.CompatibleAmmo</c>; the mod's bows copy the base bow's data), counts from the game inventory, and the drawn
/// weapon's loaded rounds from its <c>RangedWeapon.Ammo</c>. Main thread only; the bar reads this 10 times a second.
/// </summary>
internal static class AmmoInfo
{
    private static readonly Dictionary<int, int[]> AmmoIds = new();
    private static RangedWeapon? _ranged;
    private static int _rangedFor = -1;
    private static float _searchedAt;

    /// <summary>The game ammo item ids a weapon item fires; empty for a weapon without ammo.</summary>
    public static int[] AmmoOf(int itemId)
    {
        if (itemId <= 0) return Array.Empty<int>();
        if (AmmoIds.TryGetValue(itemId, out var ids)) return ids;
        var list = new List<int>();
        try
        {
            var data = ItemDatabaseManager.ItemById(itemId);
            if (data == null) return Array.Empty<int>(); // not registered yet (mod items): ask again later
            // Melee weapons can list compatible ammo too (Max: a melee cell showed a count): only items whose held model fires
            // (a RangedWeapon: guns, bows, crossbows) count.
            var held = data._heldPrefab;
            if (held == null) return Array.Empty<int>(); // not loaded yet: ask again later
            if (held.GetComponentInChildren<RangedWeapon>(true) == null) return AmmoIds[itemId] = Array.Empty<int>();
            // Max (2026-12-15): spears can be thrown (a RangedWeapon too) but are melee weapons: no ammo count on them.
            if (held.GetComponentInChildren<MeleeWeaponController>(true) != null || held.GetComponentInChildren<SpearWeaponController>(true) != null)
                return AmmoIds[itemId] = Array.Empty<int>();
            var compatible = data.CompatibleAmmo;
            if (compatible != null)
                for (int i = 0; i < compatible.Count; i++)
                    if (compatible[i]?._itemId is int id && id > 0 && !list.Contains(id)) list.Add(id);
        }
        catch (Exception) { /* item data not ready: try again next time */ return Array.Empty<int>(); }
        return AmmoIds[itemId] = list.ToArray();
    }

    /// <summary>The game item id a bound mod weapon stands on (its registered item), 0 when none.</summary>
    public static int GameItemOf(ChampionsOfTheSons.Core.ItemInstance item) => RealWeapons.ByType(WeaponTypes.TypeOf(item, ModContent.Db)?.Id)?.Id ?? 0;

    /// <summary>Rounds of every ammo the weapon fires in the game inventory; -1 when the weapon has no ammo.</summary>
    public static int Reserve(int itemId)
    {
        var ids = AmmoOf(itemId);
        var inv = LocalPlayer.Inventory;
        if (ids.Length == 0 || inv == null) return -1;
        int n = 0;
        foreach (int id in ids) n += Math.Max(0, inv.AmountOf(id, true, false));
        return n;
    }

    /// <summary>The drawn ranged weapon's ammo: rounds loaded (-1 for a weapon without a magazine, like a bow), rounds of the
    /// loaded ammo type in the inventory, and of every ammo type it fires. Null when no ranged weapon is drawn.</summary>
    public static (int Loaded, int Reserve, int Total, int Capacity)? Held()
    {
        var inv = LocalPlayer.Inventory;
        var player = LocalPlayer.Transform;
        if (inv == null || player == null) return null;
        int held = inv.RightHandItem?._itemID ?? -1;
        if (held <= 0) { _ranged = null; _rangedFor = -1; return null; }
        // COS-257: melee weapons (most of the time) never search the player hierarchy below.
        if (AmmoOf(held).Length == 0) { _ranged = null; _rangedFor = -1; return null; }
        // The player hierarchy is large: search again only when the item in hand changes, its weapon went away, or (once a
        // second) while a fresh draw has not shown its weapon yet.
        float now = UnityEngine.Time.unscaledTime;
        bool gone = _ranged != null && !_ranged.gameObject.activeInHierarchy;
        if (held != _rangedFor || gone || (_ranged == null && now - _searchedAt > 1f))
        {
            _rangedFor = held;
            _searchedAt = now;
            _ranged = player.GetComponentInChildren<RangedWeapon>(false);
        }
        var ammo = _ranged?.GetAmmo();
        if (ammo == null) return null;
        int type = ammo._type;
        int total = Math.Max(0, Reserve(held));
        int reserve = type > 0 ? Math.Max(0, inv.AmountOf(type, true, false)) : total;
        total = Math.Max(total, reserve);
        return ammo.UsesInternalAmmoStorage() ? (ammo.GetRemainingAmmo(), reserve, total, ammo.GetCapacity()) : (-1, reserve, total, 0);
    }

    public static void Reset()
    {
        _ranged = null;
        _rangedFor = -1;
    }
}
