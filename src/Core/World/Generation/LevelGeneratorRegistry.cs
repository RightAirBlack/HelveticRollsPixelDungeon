using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

public interface ILevelGenerator
{
    /// <summary>在全墙地图中生成本层；map.Depth 是配置中的绝对层数。</summary>
    void Generate(LevelMap map, RegionDefinition region, IRandomSource random);
}

public sealed class LevelGeneratorRegistry
{
    private readonly Dictionary<string, ILayoutStrategy> _layouts = new(StringComparer.Ordinal)
    {
        ["vanilla"] = new GridRoomsLayoutStrategy(RoomLayout.Vanilla),
        ["sewer"] = new GridRoomsLayoutStrategy(RoomLayout.Sewer),
        ["prison"] = new GridRoomsLayoutStrategy(RoomLayout.Prison),
        ["cave"] = new GridRoomsLayoutStrategy(RoomLayout.Cave),
        ["hall"] = new GridRoomsLayoutStrategy(RoomLayout.Hall),
        ["grid_rooms"] = new GridRoomsLayoutStrategy(),
        ["loop_rooms"] = new LoopRoomsLayoutStrategy(),
        ["cavern"] = new CavernLayoutStrategy()
    };

    private readonly Dictionary<string, IDecorationStrategy> _decorations = new(StringComparer.Ordinal)
    {
        ["standard_decoration"] = new StandardDecorationStrategy()
    };

    private readonly Dictionary<string, IPlacementStrategy> _placements = new(StringComparer.Ordinal)
    {
        ["standard_placement"] = new StandardPlacementStrategy()
    };

    private readonly Dictionary<string, ILevelGenerator> _generators;

    public LevelGeneratorRegistry()
    {
        _layouts.Add("demon", _layouts["vanilla"]);
        _generators = new(StringComparer.Ordinal);
        foreach (var (id, layout) in _layouts)
            _generators.Add(id, new ModularLevelGenerator(layout, _decorations["standard_decoration"], _placements["standard_placement"]));
        _generators.Add("standard_rooms", _generators["grid_rooms"]);
        _generators.Add("sewer_boss", new SewerBossLevelGenerator());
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

    public LevelMap Generate(RegionDefinition region, int depth, long seed,
        IDataRegistry<FacilityDefinition>? facilities = null) =>
        Generate(region, depth, new SeededRandom(seed), facilities);

    public LevelMap Generate(RegionDefinition region, int depth, IRandomSource source,
        IDataRegistry<FacilityDefinition>? facilities = null)
    {
        if (depth < region.MinDepth || depth > region.MaxDepth) throw new ArgumentOutOfRangeException(nameof(depth));
        bool boss = depth == region.BossDepth;
        string key = boss ? "boss_generator_id" : "generator_id";
        string? id = region.Extra.TryGetValue(key, out var field) ? field.GetString()
            : boss ? "sewer_boss" : "standard_rooms";
        ILevelGenerator strategy = id == "modular"
            ? ResolveModular(region)
            : (id != null && _generators.TryGetValue(id, out var registered)
                ? registered
                : throw new InvalidDataException($"{region.Id}: Unregistered {key} '{id}'."));

        var stream = source as SeededRandom ?? new SeededRandom(DrawSeed(source));
        long seed = stream.State;
        var random = new SeededRandom(unchecked(DrawSeed(stream) + depth * (long)0x9E3779B97F4A7C15UL));
        var size = region.MapSize ?? new MapSize(36, 44, 30, 38);
        int width = RollDimension(size.MinWidth, size.MaxWidth);
        int height = RollDimension(size.MinHeight, size.MaxHeight);
        var map = new LevelMap(width, height, region.Id, depth, seed, facilities);
        strategy.Generate(map, region, random);
        return map;

        int RollDimension(int min, int max) => min > 0 && min <= max && max < int.MaxValue
            ? random.NextInt(min, max + 1) : throw new InvalidDataException($"{region.Id}: Invalid map dimension range.");
    }

    private ModularLevelGenerator ResolveModular(RegionDefinition region)
    {
        string layoutId = ReadExtraString(region, "layout_strategy", "grid_rooms");
        string decorationId = ReadExtraString(region, "decoration_strategy", "standard_decoration");
        string placementId = ReadExtraString(region, "placement_strategy", "standard_placement");

        if (!_layouts.TryGetValue(layoutId, out var layout))
            throw new InvalidDataException($"{region.Id}: Unregistered layout_strategy '{layoutId}'.");
        if (!_decorations.TryGetValue(decorationId, out var decoration))
            throw new InvalidDataException($"{region.Id}: Unregistered decoration_strategy '{decorationId}'.");
        if (!_placements.TryGetValue(placementId, out var placement))
            throw new InvalidDataException($"{region.Id}: Unregistered placement_strategy '{placementId}'.");

        return new ModularLevelGenerator(layout, decoration, placement);
    }

    private static string ReadExtraString(RegionDefinition region, string key, string fallback) =>
        region.Extra.TryGetValue(key, out var field) ? field.GetString() ?? fallback : fallback;

    private static long DrawSeed(IRandomSource source) =>
        ((long)source.NextInt(1 << 30) << 30) | (uint)source.NextInt(1 << 30);
}
