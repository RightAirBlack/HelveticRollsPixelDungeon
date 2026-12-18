using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;
using Jint;
using Jint.Native;

namespace HelveticRolls.Core.Scripting;

/// <summary>脚本加载失败时安装的降级占位组件：保持只读无副作用，物品不可用、怪物不行动。</summary>
internal sealed class UnavailableComponent
    : IGameplayComponent, IItemUseComponent, IMobTurnComponent, IBuffTickComponent, IFacilityInteractComponent
{
    public bool CanUse(ItemUse context, JsonElement config) => false;
    public void Use(ItemUse context, JsonElement config) { }
    public void OnInteract(Character actor, FacilityInstance facility, JsonElement config) { }
}

/// <summary>
/// 新版无状态 JS 玩法组件适配器：一个 <c>mod.registerComponent(id, spec)</c> 同时桥接
/// 声明式 <c>events</c> 订阅与 <see cref="IItemUseComponent"/>/<see cref="IMobTurnComponent"/>/<see cref="IBuffTickComponent"/>/<see cref="IFacilityInteractComponent"/> 能力契约。
/// </summary>
internal sealed class JsComponentAdapter(
    ScriptCallback callback,
    IReadOnlyList<ComponentEventSubscription> subscriptions,
    HashSet<string> methods)
    : IGameplayComponent, IItemUseComponent, IMobTurnComponent, IBuffTickComponent, IFacilityInteractComponent
{
    private static object ConfigOrEmpty(JsonElement value) =>
        value.ValueKind == JsonValueKind.Undefined ? new { } : value;

    private static int ActorId(Character actor) =>
        actor.Session.ScriptEntities.ActorId(actor.Id);

    public IReadOnlyList<ComponentEventSubscription> EventSubscriptions { get; } = subscriptions;

    public void OnAttach(ComponentHost host, JsonElement config)
    {
        if (!methods.Contains("onAttach") || host.OwnerSession is not { } session) return;
        callback.Invoke("onAttach", new
        {
            entityId = session.ScriptEntities.EntityIdForHost(host),
            defId = host.Def.Id,
            config = ConfigOrEmpty(config)
        });
    }

    public void OnDetach(ComponentHost host, JsonElement config)
    {
        if (!methods.Contains("onDetach") || host.OwnerSession is not { } session) return;
        callback.Invoke("onDetach", new
        {
            entityId = session.ScriptEntities.EntityIdForHost(host),
            defId = host.Def.Id,
            config = ConfigOrEmpty(config)
        });
    }

    public void OnEvent(ComponentEventContext context)
    {
        var ids = context.Session.ScriptEntities;
        var result = callback.Invoke("onEvent", new
        {
            eventId = context.Event.EventId,
            phase = context.Event.Phase,
            entityId = ids.EntityIdForHost(context.Host),
            defId = context.Host.Def.Id,
            config = ConfigOrEmpty(context.Config),
            @event = context.Event.ToScriptSnapshot(ids)
        });
        if (context.Event.Phase == EventPhases.Before && result.IsString())
        {
            using var doc = JsonDocument.Parse(result.AsString());
            context.Event.ApplyScriptMutation(doc.RootElement);
        }
    }

    public bool MatchesTrigger(string trigger, JsonElement config)
    {
        if (!methods.Contains("use")) return false;
        bool explicitMatch = ItemComponents.MatchesConfiguredTriggers(config, trigger, out bool hasExplicit);
        if (hasExplicit) return explicitMatch;
        return string.Equals(trigger, BehaviorTriggers.Use, StringComparison.Ordinal);
    }

    public bool CanUse(ItemUse ctx, JsonElement config) =>
        !methods.Contains("canUse") || callback.Invoke("canUse", ItemContext(ctx, config)).AsBooleanTrue();

    public void Use(ItemUse ctx, JsonElement config)
    {
        if (methods.Contains("use"))
            callback.Invoke("use", ItemContext(ctx, config));
    }

    private static object ItemContext(ItemUse u, JsonElement config) => new
    {
        actorId = ActorId(u.Session.Hero),
        itemId = u.Item.Def.Id,
        itemInstanceId = u.Session.ScriptEntities.ItemId(u.Item.Id),
        targetItemId = u.TargetItem?.Def.Id,
        targetItemInstanceId = u.TargetItem == null ? (int?)null : u.Session.ScriptEntities.ItemId(u.TargetItem.Id),
        targetMobId = u.TargetMob == null ? (int?)null : ActorId(u.TargetMob),
        config = ConfigOrEmpty(config)
    };

    public bool TakeTurn(Mob mob, JsonElement config) =>
        methods.Contains("takeTurn") && callback.Invoke("takeTurn", MobContext(mob, config)).AsBooleanTrue();

    public void OnHit(Mob mob, Character target, JsonElement config)
    {
        if (methods.Contains("onHit"))
            callback.Invoke("onHit", MobContext(mob, config, target: target));
    }

    public void OnDamaged(Mob mob, Character attacker, JsonElement config)
    {
        if (methods.Contains("onDamaged"))
            callback.Invoke("onDamaged", MobContext(mob, config, attacker: attacker));
    }

    public void OnDeath(Mob mob, JsonElement config)
    {
        if (methods.Contains("onDeath"))
            callback.Invoke("onDeath", MobContext(mob, config));
    }

    private static object MobContext(Mob mob, JsonElement config, Character? target = null, Character? attacker = null) => new
    {
        actorId = ActorId(mob),
        mobId = ActorId(mob),
        targetId = target == null ? (int?)null : ActorId(target),
        attackerId = attacker == null ? (int?)null : ActorId(attacker),
        config = ConfigOrEmpty(config)
    };

    public void Apply(Character owner, Buff buff, JsonElement config)
    {
        if (methods.Contains("apply"))
            callback.Invoke("apply", BuffContext(owner, buff, config));
    }

    public void Tick(Character owner, Buff buff, JsonElement config)
    {
        if (methods.Contains("tick"))
            callback.Invoke("tick", BuffContext(owner, buff, config));
    }

    public void OnTerrain(Character owner, Buff buff, TerrainType terrain, JsonElement config)
    {
        if (methods.Contains("onTerrain"))
            callback.Invoke("onTerrain", BuffContext(owner, buff, config, terrain));
    }

    public void Remove(Character owner, Buff buff, JsonElement config)
    {
        if (methods.Contains("remove"))
            callback.Invoke("remove", BuffContext(owner, buff, config));
    }

    private static object BuffContext(Character owner, Buff buff, JsonElement config, TerrainType? terrain = null) => new
    {
        actorId = ActorId(owner),
        ownerId = ActorId(owner),
        buffId = buff.Def.Id,
        buff.Age,
        buff.Remaining,
        terrain = terrain?.ToString(),
        config = ConfigOrEmpty(config)
    };

    public void OnInteract(Character actor, FacilityInstance facility, JsonElement config)
    {
        if (!methods.Contains("onInteract")) return;
        callback.Invoke("onInteract", new
        {
            actorId = ActorId(actor),
            facilityId = actor.Session.ScriptEntities.FacilityId(facility),
            defId = facility.Def.Id,
            facility.Position.X,
            facility.Position.Y,
            config = ConfigOrEmpty(config)
        });
    }
}

file static class JsValueBoolExtensions
{
    internal static bool AsBooleanTrue(this JsValue value) =>
        value.IsBoolean() && value.AsBoolean();
}
