using HelveticRolls.Core.Events;

namespace HelveticRolls.Core.Scripting;

internal static class ScriptEvents
{
    // 显式投影核心事件，新增事件必须先定义安全快照；字符串实例 ID 转换为会话整数 ID。
    internal static Func<IDisposable> Prepare(string name, IEventBus bus, ScriptEntityRegistry ids, Action<object> send)
    {
        int Id(string value) => ids.ActorId(value);
        Func<IDisposable> On<T>(Func<T, object> project) where T : IGameEvent =>
            () => bus.Subscribe<T>(e => send(project(e)));
        return name switch
        {
            nameof(CombatEvent) => On<CombatEvent>(e => new { attackerId = Id(e.AttackerId), targetId = Id(e.TargetId),
                e.Hit, e.SurpriseAttack, e.Damage, e.MessageKey, e.AttackKind }),
            nameof(BuffChangedEvent) => On<BuffChangedEvent>(e => new { actorId = Id(e.ActorId), e.BuffId, e.Applied }),
            nameof(HealthChangedEvent) => On<HealthChangedEvent>(e => new { actorId = Id(e.ActorId), e.Delta, e.Cause }),
            nameof(LevelUpEvent) => On<LevelUpEvent>(e => new { heroId = Id(e.HeroId), e.Level }),
            nameof(ItemDroppedEvent) => On<ItemDroppedEvent>(e => new { instanceId = ids.ItemId(e.InstanceId), e.DefinitionId, e.Position }),
            nameof(BossChargeEvent) => On<BossChargeEvent>(e => new { mobId = Id(e.MobId), e.Center, e.Radius, e.Turns, e.MessageKey }),
            nameof(RegionClearedEvent) => On<RegionClearedEvent>(e => new { e.RegionId, e.Depth }),
            nameof(FloorChangedEvent) => On<FloorChangedEvent>(e => new { e.Depth }),
            nameof(GameMessageEvent) => On<GameMessageEvent>(e => new { e.MessageKey }),
            nameof(TurnAdvancedEvent) => On<TurnAdvancedEvent>(e => new { e.Turn }),
            nameof(EntityMovedEvent) => On<EntityMovedEvent>(e => new { entityId = Id(e.EntityId), e.From, e.To }),
            nameof(GameStateChangedEvent) => On<GameStateChangedEvent>(e => new { e.PreviousState, e.CurrentState }),
            nameof(PlayerInputRequestedEvent) => On<PlayerInputRequestedEvent>(e => new { actorId = Id(e.ActorId), e.Time }),
            _ => throw new ArgumentException($"Unknown core event: {name}.")
        };
    }
}
