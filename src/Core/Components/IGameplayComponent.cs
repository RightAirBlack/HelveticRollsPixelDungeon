using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Components;

/// <summary>组件声明的玩法事件监听描述符，用于作用域精准建索引。</summary>
public readonly record struct ComponentEventSubscription(
    string EventId,
    string Phase = EventPhases.After,
    string Role = EventRoles.Any,
    int Priority = EventPriority.Normal);

/// <summary>玩法事件到达无状态组件时的上下文。</summary>
public sealed record ComponentEventContext(
    GameSession Session,
    ComponentHost Host,
    string ScopeEntityId,
    JsonElement Config,
    IGameplayEvent Event);

/// <summary>无状态玩法组件统一契约（C# 与 JS 同构注册）。</summary>
public interface IGameplayComponent
{
    IReadOnlyList<ComponentEventSubscription> EventSubscriptions => [];

    void OnAttach(ComponentHost host, JsonElement config) { }
    void OnDetach(ComponentHost host, JsonElement config) { }
    void OnEvent(ComponentEventContext context) { }
}

/// <summary>物品主动使用/投掷/激活/装填/碎裂能力契约。</summary>
public interface IItemUseComponent : IGameplayComponent
{
    bool MatchesTrigger(string trigger, JsonElement config) => true;
    bool CanUse(ItemUse context, JsonElement config) => true;
    void Use(ItemUse context, JsonElement config);
}

/// <summary>怪物回合 AI 行动能力契约。</summary>
public interface IMobTurnComponent : IGameplayComponent
{
    bool TakeTurn(Mob mob, JsonElement config) => false;
    void OnHit(Mob mob, Character target, JsonElement config) { }
    void OnDamaged(Mob mob, Character attacker, JsonElement config) { }
    void OnDeath(Mob mob, JsonElement config) { }
}

/// <summary>Buff 周期 Tick 与地形交互能力契约。</summary>
public interface IBuffTickComponent : IGameplayComponent
{
    void Apply(Character owner, Buff buff, JsonElement config) { }
    void Tick(Character owner, Buff buff, JsonElement config) { }
    void OnTerrain(Character owner, Buff buff, TerrainType terrain, JsonElement config) { }
    void Remove(Character owner, Buff buff, JsonElement config) { }
}

/// <summary>设施交互能力契约。</summary>
public interface IFacilityInteractComponent : IGameplayComponent
{
    void OnInteract(Character actor, FacilityInstance facility, JsonElement config);
}

/// <summary>英雄初始规则配置契约。</summary>
public interface IHeroSetupComponent : IGameplayComponent
{
    void Configure(Hero hero, JsonElement config);
}

/// <summary>按命名空间化组件 ID 解析组件实现；支持会话级父子继承覆盖。</summary>
public interface IComponentRegistry
{
    void Register(string id, IGameplayComponent component);
    void RegisterOrReplace(string id, IGameplayComponent component);
    bool TryResolve(string id, out IGameplayComponent component);
    IGameplayComponent Resolve(string id);
    T Resolve<T>(string id) where T : class, IGameplayComponent;
}
