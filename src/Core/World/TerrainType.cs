namespace HelveticRolls.Core.World;

public enum TerrainType
{
    Wall, Chasm, Floor, ClosedDoor, OpenDoor, HighGrass, Grass, Water,
    Entrance, Exit, Barricade, TrapHidden, TrapVisible, Pedestal, Statue, SecretDoor, DeepWater, WoodenBridge, CellFloor, Cage
}

public static class TerrainProperties
{
    public static bool IsPassable(this TerrainType tile) => tile is TerrainType.Floor or TerrainType.OpenDoor
        or TerrainType.HighGrass or TerrainType.Grass or TerrainType.Water or TerrainType.DeepWater or TerrainType.Entrance
        or TerrainType.Exit or TerrainType.TrapHidden or TerrainType.TrapVisible or TerrainType.Pedestal
        or TerrainType.WoodenBridge or TerrainType.CellFloor;
    public static bool BlocksVision(this TerrainType tile) => tile is TerrainType.Wall or TerrainType.ClosedDoor
        or TerrainType.HighGrass or TerrainType.Barricade or TerrainType.Statue or TerrainType.SecretDoor;
    public static bool IsFlammable(this TerrainType tile) => tile.IsDoor()
        || tile is TerrainType.HighGrass or TerrainType.Grass or TerrainType.Barricade;
    public static bool IsWater(this TerrainType tile) => tile is TerrainType.Water or TerrainType.DeepWater;
    public static bool IsDoor(this TerrainType tile) => tile is TerrainType.OpenDoor or TerrainType.ClosedDoor;
    public static bool IsTrap(this TerrainType tile) => tile is TerrainType.TrapVisible or TerrainType.TrapHidden;
}
