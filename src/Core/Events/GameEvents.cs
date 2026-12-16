using HelveticRolls.Core.Common;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Events;

/// <summary>展示层按本地化键查找消息文本。</summary>
public sealed record GameMessageEvent(string MessageKey) : IGameEvent;

/// <summary>调度器已推进至给定回合。</summary>
public sealed record TurnAdvancedEvent(long Turn) : IGameEvent;

/// <summary>步行保留踩踏前的地形，用于区分高草与草地。浮空、传送和强制位移没有脚步。</summary>
public sealed record EntityMovedEvent(string EntityId, GridPoint From, GridPoint To, TerrainType? StepTerrain = null) : IGameEvent;

/// <summary>一次搜索或法术实际发现的格子，整批共用一次发现音效。</summary>
public sealed record SecretsRevealedEvent(IReadOnlyList<GridPoint> Cells) : IGameEvent;

public sealed record SearchPerformedEvent(GridPoint Origin, IReadOnlyList<GridPoint> CheckedCells,
    IReadOnlyList<GridPoint> DiscoveredCells) : IGameEvent;

/// <summary>通过状态标识描述切换，允许后续阶段扩展状态集合。</summary>
public sealed record GameStateChangedEvent(string PreviousState, string CurrentState) : IGameEvent;

public sealed record PlayerInputRequestedEvent(string ActorId, double Time) : IGameEvent;
