using Godot;
using HelveticRolls.Core.Events;

namespace HelveticRollsPixelDungeon.Bootstrap;

/// <summary>每个游戏根节点持有自己的核心事件总线，后续在这里接入表现层。</summary>
public partial class GameRoot : Node
{
    public IEventBus Events { get; } = new EventBus();
}
