using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

public sealed class LevelGenerationContext(LevelMap map, RegionDefinition region, IRandomSource random)
{
    public LevelMap Map { get; } = map ?? throw new ArgumentNullException(nameof(map));
    public RegionDefinition Region { get; } = region ?? throw new ArgumentNullException(nameof(region));
    public IRandomSource Random { get; } = random ?? throw new ArgumentNullException(nameof(random));
    internal double DefaultWaterDensity { get; set; } = 0.12;
    public GridRect? EntranceRoom { get; set; }
    public GridRect? ExitRoom { get; set; }
}

public interface ILayoutStrategy
{
    void GenerateLayout(LevelGenerationContext context);
}

public interface IDecorationStrategy
{
    void Decorate(LevelGenerationContext context);
}

public interface IPlacementStrategy
{
    void PopulatePlacements(LevelGenerationContext context);
}
