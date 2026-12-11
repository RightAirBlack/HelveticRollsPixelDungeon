using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.Events;

/// <summary>展示层按本地化键查找消息文本。</summary>
public sealed record GameMessageEvent(string MessageKey) : IGameEvent;

/// <summary>调度器已推进至给定回合。</summary>
public sealed record TurnAdvancedEvent(long Turn) : IGameEvent;

/// <summary>实体完成移动后发出，展示层可以据此播放补间动画。</summary>
public sealed record EntityMovedEvent(string EntityId, GridPoint From, GridPoint To) : IGameEvent;

public sealed record SearchPerformedEvent(GridPoint Origin, IReadOnlyList<GridPoint> CheckedCells,
    IReadOnlyList<GridPoint> DiscoveredCells) : IGameEvent;

/// <summary>通过状态标识描述切换，允许后续阶段扩展状态集合。</summary>
public sealed record GameStateChangedEvent(string PreviousState, string CurrentState) : IGameEvent;

public sealed record PlayerInputRequestedEvent(string ActorId, double Time) : IGameEvent;
