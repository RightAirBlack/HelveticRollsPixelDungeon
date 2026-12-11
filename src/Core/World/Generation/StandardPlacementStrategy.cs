namespace HelveticRolls.Core.World.Generation;

public sealed class StandardPlacementStrategy : IPlacementStrategy
{
    public void PopulatePlacements(LevelGenerationContext context) =>
        LevelFeatures.FindPlacements(context.Map, context.Region);
}
