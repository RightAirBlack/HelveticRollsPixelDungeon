using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

public sealed class StandardRoomLevelGenerator : ILevelGenerator
{
    private static readonly ModularLevelGenerator Pipeline = new(
        new GridRoomsLayoutStrategy(),
        new StandardDecorationStrategy(),
        new StandardPlacementStrategy());

    public void Generate(LevelMap map, RegionDefinition region, IRandomSource random) =>
        Pipeline.Generate(map, region, random);
}
