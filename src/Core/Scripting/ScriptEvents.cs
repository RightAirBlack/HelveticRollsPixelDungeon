using HelveticRolls.Core.Events;

namespace HelveticRolls.Core.Scripting;

internal static class ScriptEvents
{
    /// <summary>为指定事件准备脚本订阅。快照保留定义 ID，并将实例 ID 映射为会话内的整数。</summary>
    /// <param name="name">脚本请求的核心事件名。</param>
    /// <param name="bus">会话的事件总线。</param>
    /// <param name="ids">当前会话的实例 ID 映射。</param>
    /// <param name="send">接收事件快照的回调。</param>
    /// <returns>调用后建立订阅并返回退订句柄的委托。</returns>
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
            nameof(ItemDroppedEvent) => On<ItemDroppedEvent>(e => new { instanceId = ids.ItemId(e.InstanceId), e.DefId, e.Position }),
            nameof(ItemEnergizedEvent) => On<ItemEnergizedEvent>(e => new { e.ItemDefId, e.EnergyGained, e.TotalEnergy }),
            nameof(MobKilledEvent) => On<MobKilledEvent>(e => new { e.MobDefId, e.Position }),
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
