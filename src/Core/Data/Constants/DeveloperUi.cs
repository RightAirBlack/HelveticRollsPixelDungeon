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
