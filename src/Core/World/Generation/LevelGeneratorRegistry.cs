using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

public interface ILevelGenerator
{
    /// <summary>在全墙地图中生成本层；map.Depth 是配置中的绝对层数。</summary>
    void Generate(LevelMap map, RegionDef region, IRandomSource random);
}

public sealed class LevelGeneratorRegistry
{
    private readonly Dictionary<string, ILayoutStrategy> _layouts = new(StringComparer.Ordinal)
    {
        [GenerationIds.Vanilla] = new GridRoomsLayoutStrategy(RoomLayout.Vanilla),
        [GenerationIds.Sewer] = new GridRoomsLayoutStrategy(RoomLayout.Sewer),
        [GenerationIds.Prison] = new GridRoomsLayoutStrategy(RoomLayout.Prison),
        [GenerationIds.Cave] = new GridRoomsLayoutStrategy(RoomLayout.Cave),
        [GenerationIds.Hall] = new GridRoomsLayoutStrategy(RoomLayout.Hall),
        [GenerationIds.GridRooms] = new GridRoomsLayoutStrategy(),
        [GenerationIds.LoopRooms] = new LoopRoomsLayoutStrategy(),
        [GenerationIds.Cavern] = new CavernLayoutStrategy()
    };

    private readonly Dictionary<string, IDecorationStrategy> _decorations = new(StringComparer.Ordinal)
    {
        [GenerationIds.StandardDecoration] = new StandardDecorationStrategy()
    };

    private readonly Dictionary<string, IPlacementStrategy> _placements = new(StringComparer.Ordinal)
    {
        [GenerationIds.StandardPlacement] = new StandardPlacementStrategy()
    };

    private readonly Dictionary<string, ILevelGenerator> _generators;

    public LevelGeneratorRegistry()
    {
        _layouts.Add(GenerationIds.Demon, _layouts[GenerationIds.Vanilla]);
        _generators = new(StringComparer.Ordinal);
        foreach (var (id, layout) in _layouts)
            _generators.Add(id, new ModularLevelGenerator(layout, _decorations[GenerationIds.StandardDecoration], _placements[GenerationIds.StandardPlacement]));
        _generators.Add(GenerationIds.StandardRooms, _generators[GenerationIds.GridRooms]);
        _generators.Add(GenerationIds.SewerBoss, new SewerBossLevelGenerator());
    }

    public void Register(string generatorId, ILevelGenerator generator)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(generatorId);
        ArgumentNullException.ThrowIfNull(generator);
        _generators.Add(generatorId, generator);
    }

    public void RegisterLayout(string strategyId, ILayoutStrategy strategy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(strategyId);
        ArgumentNullException.ThrowIfNull(strategy);
        _layouts.Add(strategyId, strategy);
    }

    public void RegisterDecoration(string strategyId, IDecorationStrategy strategy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(strategyId);
        ArgumentNullException.ThrowIfNull(strategy);
        _decorations.Add(strategyId, strategy);
    }

    public void RegisterPlacement(string strategyId, IPlacementStrategy strategy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(strategyId);
        ArgumentNullException.ThrowIfNull(strategy);
        _placements.Add(strategyId, strategy);
    }

    public LevelMap Generate(RegionDef region, int depth, long seed,
        IDefRegistry<FacilityDef>? facilities = null, IDefRegistry<TrapDef>? traps = null) =>
        Generate(region, depth, new SeededRandom(seed), facilities, traps);

    public LevelMap Generate(RegionDef region, int depth, IRandomSource source,
        IDefRegistry<FacilityDef>? facilities = null, IDefRegistry<TrapDef>? traps = null) =>
        Generate(region, depth, source, facilities, new RoomCatalog(), traps);

    internal LevelMap Generate(RegionDef region, int depth, IRandomSource source,
        IDefRegistry<FacilityDef>? facilities, RoomCatalog catalog, IDefRegistry<TrapDef>? traps = null)
    {
        if (depth < region.MinDepth || depth > region.MaxDepth) throw new ArgumentOutOfRangeException(nameof(depth));
        bool boss = depth == region.BossDepth;
        string key = boss ? RegionKeys.BossGeneratorId : RegionKeys.GeneratorId;
        string? id = region.Extra.TryGetValue(key, out var field) ? field.GetString()
            : boss ? GenerationIds.SewerBoss : GenerationIds.StandardRooms;
        ILevelGenerator strategy = id == GenerationIds.Modular
            ? ResolveModular(region)
            : (id != null && _generators.TryGetValue(id, out var registered)
                ? registered
                : throw new InvalidDataException($"{region.Id}: Unregistered {key} '{id}'."));

        var stream = source as SeededRandom ?? new SeededRandom(DrawSeed(source));
        long seed = stream.State;
        var random = new SeededRandom(unchecked(DrawSeed(stream) + depth * (long)0x9E3779B97F4A7C15UL));
        if (!boss && strategy is ModularLevelGenerator modular && modular.RegionalLayout is {} layout)
            return RegionalFloor.Generate(layout, region, depth, seed, random, facilities, catalog, traps);

        var size = region.MapSize ?? new MapSize(36, 44, 30, 38);
        int width = RollDimension(size.MinWidth, size.MaxWidth);
        int height = RollDimension(size.MinHeight, size.MaxHeight);
        var map = new LevelMap(width, height, region.Id, depth, seed, facilities, traps);
        strategy.Generate(map, region, random);
        return map;

        int RollDimension(int min, int max) => min > 0 && min <= max && max < int.MaxValue
            ? random.NextInt(min, max + 1) : throw new InvalidDataException($"{region.Id}: Invalid map dimension range.");
    }

    private ModularLevelGenerator ResolveModular(RegionDef region)
    {
        string layoutId = ReadExtraString(region, RegionKeys.LayoutStrategy, GenerationIds.GridRooms);
        string decorationId = ReadExtraString(region, RegionKeys.DecorationStrategy, GenerationIds.StandardDecoration);
        string placementId = ReadExtraString(region, RegionKeys.PlacementStrategy, GenerationIds.StandardPlacement);

        if (!_layouts.TryGetValue(layoutId, out var layout))
            throw new InvalidDataException($"{region.Id}: Unregistered layout_strategy '{layoutId}'.");
        if (!_decorations.TryGetValue(decorationId, out var decoration))
            throw new InvalidDataException($"{region.Id}: Unregistered decoration_strategy '{decorationId}'.");
        if (!_placements.TryGetValue(placementId, out var placement))
            throw new InvalidDataException($"{region.Id}: Unregistered placement_strategy '{placementId}'.");

        return new ModularLevelGenerator(layout, decoration, placement);
    }

    private static string ReadExtraString(RegionDef region, string key, string fallback) =>
        region.Extra.TryGetValue(key, out var field) ? field.GetString() ?? fallback : fallback;

    private static long DrawSeed(IRandomSource source) =>
        ((long)source.NextInt(1 << 30) << 30) | (uint)source.NextInt(1 << 30);
}
