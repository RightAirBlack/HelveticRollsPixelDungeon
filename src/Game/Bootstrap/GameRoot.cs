using Godot;
using HelveticRolls.Core.Events;

namespace HelveticRollsPixelDungeon.Bootstrap;

/// <summary>每个游戏根节点持有自己的双总线实例（玩法总线 + 表现层总线）。</summary>
public partial class GameRoot : Node
{
    public IGameplayEventBus GameplayEvents { get; } = new GameplayEventBus(ex => GD.PushError($"[GameplayEventBus] Unhandled listener error: {ex}"));
    public IPresentationEventBus PresentationEvents { get; } = new PresentationEventBus(ex => GD.PushError($"[PresentationEventBus] Unhandled listener error: {ex}"));
}
