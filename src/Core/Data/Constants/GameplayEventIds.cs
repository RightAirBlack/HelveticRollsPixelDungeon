namespace HelveticRolls.Core.Data;

/// <summary>统一玩法事件管道使用的命名空间化事件标识。</summary>
public static class GameplayEventIds
{
    public const string Turn = "base:turn";
    public const string TurnAdvanced = "base:turn_advanced";
    public const string Move = "base:move";
    public const string Damage = "base:damage";
    public const string HealthChanged = "base:health_changed";
    public const string Combat = "base:combat";
    public const string ItemUse = "base:item_use";
    public const string ItemUsed = "base:item_used";
    public const string ItemPickedUp = "base:item_picked_up";
    public const string ItemDropped = "base:item_dropped";
    public const string ItemIdentified = "base:item_identified";
    public const string ItemEnergized = "base:item_energized";
    public const string BuffChanged = "base:buff_changed";
    public const string LevelUp = "base:level_up";
    public const string MobKilled = "base:mob_killed";
    public const string BossCharge = "base:boss_charge";
    public const string RegionCleared = "base:region_cleared";
    public const string LockOpened = "base:lock_opened";
    public const string MimicRevealed = "base:mimic_revealed";
    public const string TrapTriggered = "base:trap_triggered";
    public const string DoorOpened = "base:door_opened";
    public const string CellBlockChanged = "base:cell_block_changed";
    public const string HeroFalling = "base:hero_falling";
    public const string FloorChanged = "base:floor_changed";
    public const string EnchantmentTriggered = "base:enchantment_triggered";
    public const string AlchemyCrafted = "base:alchemy_crafted";
    public const string SearchPerformed = "base:search_performed";
    public const string SecretsRevealed = "base:secrets_revealed";
    public const string GameStateChanged = "base:game_state_changed";
    public const string PlayerInputRequested = "base:player_input_requested";
    public const string EntityInteract = "base:entity_interact";
    public const string MobNoticedEnemy = "base:mob_noticed_enemy";

    private static readonly HashSet<string> CoreIds = new(StringComparer.Ordinal)
    {
        Turn, TurnAdvanced, Move, Damage, HealthChanged, Combat,
        ItemUse, ItemUsed, ItemPickedUp, ItemDropped, ItemIdentified, ItemEnergized,
        BuffChanged, LevelUp, MobKilled, BossCharge, RegionCleared,
        LockOpened, MimicRevealed, TrapTriggered, DoorOpened, CellBlockChanged,
        HeroFalling, FloorChanged, EnchantmentTriggered, AlchemyCrafted,
        SearchPerformed, SecretsRevealed, GameStateChanged, PlayerInputRequested,
        EntityInteract, MobNoticedEnemy
    };

    /// <summary>判断事件 ID 是否属于受保护的内置核心玩法事件（禁止脚本伪造派发）。</summary>
    public static bool IsCoreEvent(string eventId) => CoreIds.Contains(eventId);
}
