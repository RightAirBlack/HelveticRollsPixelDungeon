using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

/// <summary>
/// 策略模式组合管线：依次执行布局（ILayoutStrategy）、装饰（IDecorationStrategy）与投放点计算（IPlacementStrategy）。
/// </summary>
public sealed class ModularLevelGenerator(
    ILayoutStrategy layout,
    IDecorationStrategy decoration,
    IPlacementStrategy placement) : ILevelGenerator
{
    private readonly ILayoutStrategy _layout = layout ?? throw new ArgumentNullException(nameof(layout));
    private readonly IDecorationStrategy _decoration = decoration ?? throw new ArgumentNullException(nameof(decoration));
    private readonly IPlacementStrategy _placement = placement ?? throw new ArgumentNullException(nameof(placement));

    // 自定义装饰或投放策略仍由原组合管线执行，保留 Mod 的调用顺序。
    internal RoomLayout? RegionalLayout =>
        _layout is GridRoomsLayoutStrategy { Kind: RoomLayout.Sewer or RoomLayout.Prison or RoomLayout.Cave } grid
        && _decoration is StandardDecorationStrategy && _placement is StandardPlacementStrategy ? grid.Kind : null;

    public void Generate(LevelMap map, RegionDef region, IRandomSource random)
    {
        var context = new LevelGenerationContext(map, region, random);
        _layout.GenerateLayout(context);
        _decoration.Decorate(context);
        if (_layout is GridRoomsLayoutStrategy && _decoration is StandardDecorationStrategy &&
            !MapConnectivityValidator.IsConnected(map))
            throw new InvalidDataException($"{region.Id}: The decorated room graph contains unreachable tiles.");
        _placement.PopulatePlacements(context);
    }
}
