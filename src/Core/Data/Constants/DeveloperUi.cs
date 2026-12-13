namespace HelveticRolls.Core.Data;

public static class DeveloperUi
{
    public const string ChooseMob = "dev.choose_mob";
    public const string ChooseTerrain = "dev.choose_terrain";
    public const string Spawn = "dev.spawn";
    public const string Paint = "dev.paint";
    public const string Current = "dev.current";
    public const string Category = "dev.category";
    public const string Item = "dev.item";
    public const string Count = "dev.count";
    public const string Upgrade = "dev.upgrade";
    public const string Identified = "dev.identified";
    public const string Cursed = "dev.cursed";
    public const string Blessing = "dev.blessing";
    public const string Enchantment = "dev.enchantment";
    public const string EnchantmentNone = "dev.enchantment_none";
    public const string SearchPlaceholder = "dev.search_placeholder";
    public const string AllCategories = "dev.category.all";
    public const string KeepOpen = "dev.keep_open";
    public const string TabStats = "dev.tab.stats";
    public const string TabBuffs = "dev.tab.buffs";
    public const string FillHunger = "dev.fill_hunger";
    public const string AddGold = "dev.add_gold";
    public const string RevealMap = "dev.reveal_map";
    public const string RevealMapDone = "dev.reveal_map_done";
    public const string IdentifyAll = "dev.identify_all";
    public const string IdentifyAllDone = "dev.identify_all_done";
    public const string ClearMobs = "dev.clear_mobs";
    public const string ClearMobsDone = "dev.clear_mobs_done";
    public const string ActiveBuffs = "dev.active_buffs";
    public const string NoActiveBuffs = "dev.no_active_buffs";
    public const string BuffDuration = "dev.buff_duration";
    public const string BuffApplied = "dev.buff_applied";
    public const string BuffRemoved = "dev.buff_removed";
    public const string Remove = "dev.remove";
    public const string SwitchTarget = "dev.switch_target";
    public const string BossFloor = "dev.boss_floor";
    public const string Packed = "dev.packed";
    public const string Dropped = "dev.dropped";
    public const string InvalidItem = "dev.invalid_item";
    public const string InvalidMob = "dev.invalid_mob";
    public const string InvalidTerrain = "dev.invalid_terrain";
    public const string TargetMob = "dev.target_mob";
    public const string TargetTerrain = "dev.target_terrain";
    public const string Empty = "dev.empty";
    public const string CategoryPrefix = "dev.category.";
    public const string TerrainPrefix = "ui.examine.terrain.";

    private static string TerrainKey(World.TerrainType tile) =>
        TerrainPrefix + System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(tile.ToString());

    public static string TerrainName(World.TerrainType tile) => TerrainKey(tile) + ".name";
    public static string TerrainDescription(World.TerrainType tile) => TerrainKey(tile) + ".desc";
}
