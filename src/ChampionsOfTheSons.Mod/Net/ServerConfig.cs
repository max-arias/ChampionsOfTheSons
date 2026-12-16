using ChampionsOfTheSons.Core;
using ChampionsOfTheSons.Core.Networking;
using ChampionsOfTheSons.Core.Rules;
using RedLoader;
using Sons.Multiplayer;

namespace ChampionsOfTheSons.Mod.Net;

/// <summary>
/// COS-15: a dedicated server has nobody at the host settings panel, so it reads its world rules from
/// <c>UserData/ChampionsOfTheSonsServer.cfg</c> (created with defaults on first start) and applies them when the world loads.
/// The game's difficulty comes from the server's own game mode (COS-130); clients take whatever the host's <see cref="WorldSettings"/> says.
/// </summary>
public sealed class ServerConfig : IModFeature
{
    private static ConfigEntry<int>? _extraLevels;
    private static ConfigEntry<string>? _lootLevel;
    private static ConfigEntry<bool>? _personalLoot;

    /// <summary>True when this process is a dedicated server.</summary>
    public static bool IsDedicatedServer
    {
        get
        {
            try { return GameServerManager.IsDedicatedServer; }
            catch { return false; }
        }
    }

    /// <summary>True in the dedicated server's process (SonsOfTheForestDS), known from the start and cheap: for per-frame player patches,
    /// which must not run there (no local player stats, content may not be loaded yet).</summary>
    public static readonly bool OnDedicatedServer =
        System.Diagnostics.Process.GetCurrentProcess().ProcessName.StartsWith("SonsOfTheForestDS", StringComparison.OrdinalIgnoreCase);

    public void Init() => Setup();

    private static void Setup()
    {
        if (_extraLevels != null) return;
        var category = ConfigSystem.CreateFileCategory("ChampionsOfTheSonsServer", "Champions of the Sons (dedicated server)", "ChampionsOfTheSonsServer.cfg");
        _extraLevels = category.CreateEntry("extra_enemy_levels", 0, "Extra enemy levels",
            "Levels added to every enemy on top of the players' level and the game's difficulty (0-100).");
        // No friendly-fire entry since COS-213: the server's own PvP damage setting decides (PvpRule reads it).
        _lootLevel = category.CreateEntry("loot_level_policy", LootLevelPolicy.Highest.ToString(), "Loot level",
            "Level of dropped items: " + string.Join(", ", Enum.GetNames<LootLevelPolicy>()));
        _personalLoot = category.CreateEntry("personal_loot", true, "Personal loot",
            "Co-op: every player in range of a kill gets their own drops, seen and taken only by them. false = one shared pile, first come first served.");
        // COS-77: the host panel's multipliers and minimum loot rarity, for servers that have no host panel.
        _minRarity = category.CreateEntry("min_loot_rarity", 0, "Minimum loot rarity", "0 Common, 1 Magic, 2 Rare, 3 Legendary.");
        foreach (var (key, name) in Multipliers)
            _multipliers[key] = category.CreateEntry(key, 1f, name, "Multiplier, 1 = normal (0-10).");
    }

    private static ConfigEntry<int>? _minRarity;
    private static readonly Dictionary<string, ConfigEntry<float>> _multipliers = new();
    private static readonly (string Key, string Name)[] Multipliers =
    {
        ("drop_quantity", "Drop quantity"), ("drop_chance", "Drop chance"), ("xp", "XP"),
        ("enemy_damage", "Enemy damage"), ("enemy_health", "Enemy health"), ("enemy_armor", "Enemy armor"), ("enemy_speed", "Enemy speed"),
    };

    public void OnGameStart()
    {
        if (!IsDedicatedServer) return;
        _applied = true;
        _syncTimer = SyncSeconds;
        Apply();
    }

    private const float SyncSeconds = 10;
    private static float _syncTimer = SyncSeconds;
    private static bool _applied;

    /// <summary>The server creates the world's enemies before OnGameStart (COS-165): the config and the game's difficulty are read
    /// when the first one is rolled, or they would all be made by the default rules (COS-266).</summary>
    public static void BeforeFirstRoll()
    {
        if (_applied || !OnDedicatedServer) return;
        _applied = true;
        try
        {
            Setup();
            Apply();
        }
        catch (Exception e)
        {
            RLog.Error($"{CoopTestJoin.Tag} server config could not be applied before the first enemy: {e}");
        }
    }

    /// <summary>The server re-reads the game's difficulty and PvP setting now and then and repeats its settings to the clients, as
    /// a playing host does in <see cref="HostRules.WorldRulesFeature"/>, which is not loaded here (COS-266).</summary>
    public void Update(float dt, bool inWorld)
    {
        if (!OnDedicatedServer || !_applied || !CoopSession.IsHost) return;
        _syncTimer -= dt;
        if (_syncTimer > 0) return;
        _syncTimer = SyncSeconds;
        HostRules.WorldRulesFeature.ReadGameDifficulty();
        HostRules.PvpRule.Read();
        HostRules.WorldRulesFeature.Broadcast();
    }

    /// <summary>Applies the config to the world rules (dedicated server start).</summary>
    public static void Apply()
    {
        int extra = Math.Clamp(_extraLevels?.Value ?? 0, 0, 100);
        WorldState.Update(r => r with { ExtraEnemyLevels = extra });
        HostRules.WorldRulesFeature.ReadGameDifficulty();
        HostRules.PvpRule.Read();
        if (Enum.TryParse<LootLevelPolicy>(_lootLevel?.Value, true, out var policy))
            WorldState.Update(r => r with { LootLevel = policy });
        int minRarity = Math.Clamp(_minRarity?.Value ?? 0, 0, (int)Rarity.Legendary);
        double M(string key, double min) => _multipliers.TryGetValue(key, out var e) && float.IsFinite(e.Value) ? Math.Clamp(e.Value, min, 10) : 1;
        WorldState.Update(r => r with
        {
            MinLootRarity = minRarity,
            PersonalLoot = _personalLoot?.Value ?? true,
            DropQuantity = M("drop_quantity", 0),
            DropChance = M("drop_chance", 0),
            Xp = M("xp", 0),
            EnemyDamage = M("enemy_damage", 0),
            EnemyHealth = M("enemy_health", 0.25),
            EnemyArmor = M("enemy_armor", 0),
            EnemySpeed = M("enemy_speed", 0.25),
        });
        RLog.Msg($"{CoopTestJoin.Tag} server config applied: extra enemy levels {extra}, game difficulty {WorldState.Rules.GameDifficulty.Mode}, PvP {WorldState.Pvp}, loot level {WorldState.Rules.LootLevel}");
    }
}
