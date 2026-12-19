using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Components;

/// <summary>数据容器型组件（仅承载配置参数，由引擎按需读取）。</summary>
internal sealed class DataOnlyComponent : IGameplayComponent { }

/// <summary>英雄配置与规则组件（承载背包容量、升级经验公式、饥饿阈值与自动回复 Buff 等配置）。</summary>
internal sealed class WarriorRulesComponent : IHeroSetupComponent
{
    public void Configure(Hero hero, JsonElement config) => hero.Configure(config);
}

/// <summary>
/// 通用伤害传感器组件（base:damage_sensor）：
/// 监听实体受击（base:damage After, role: Target），满足伤害/类型条件后触发目标状态机事件（如唤醒或激怒）。
/// </summary>
internal sealed class DamageSensorComponent : IGameplayComponent
{
    public IReadOnlyList<ComponentEventSubscription> EventSubscriptions { get; } =
        [new(GameplayEventIds.Damage, EventPhases.After, EventRoles.Target, EventPriority.Early)];

    public void OnEvent(ComponentEventContext context)
    {
        if (context.Event is not DamageEvent dmg) return;
        var cfg = context.Config;
        if (cfg.ValueKind != JsonValueKind.Object) return;

        int minDamage = cfg.TryGetInt("min_damage", 1);
        if (dmg.Damage < minDamage) return;
        if (cfg.TryGetBool("require_alive", false) && dmg.Killed) return;
        if (cfg.TryGetProperty("damage_types", out var types) && types.ValueKind == JsonValueKind.Array)
        {
            bool matched = false;
            foreach (var item in types.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && string.Equals(item.GetString(), dmg.DamageType, StringComparison.Ordinal))
                { matched = true; break; }
            if (!matched) return;
        }

        string? evt = cfg.TryGetString("event");
        if (string.IsNullOrWhiteSpace(evt) && cfg.TryGetProperty("on_damage", out var nested) && nested.ValueKind == JsonValueKind.Object)
            evt = nested.TryGetString("event");
        if (!string.IsNullOrWhiteSpace(evt))
            context.Host.TriggerEvent(evt);
    }
}

/// <summary>血量比例阈值传感器（base:hp_threshold_sensor）：血量低于/高于指定比例时触发实体事件。</summary>
internal sealed class HpThresholdSensorComponent : IGameplayComponent
{
    public IReadOnlyList<ComponentEventSubscription> EventSubscriptions { get; } =
        [new(GameplayEventIds.HealthChanged, EventPhases.After, EventRoles.Actor, EventPriority.Early)];

    public void OnEvent(ComponentEventContext context)
    {
        if (context.Event is not HealthChangedEvent evt) return;
        if (context.Session.FindCharacter(evt.ActorId) is not { IsAlive: true, MaxHp: > 0 } actor) return;
        var cfg = context.Config;
        if (cfg.ValueKind != JsonValueKind.Object) return;

        double fraction = cfg.TryGetNumber("fraction", 0.5);
        double ratio = (double)actor.Hp / actor.MaxHp;
        string mode = cfg.TryGetString("mode", "lte")!;
        bool triggered = mode == "gt" ? ratio > fraction : ratio <= fraction;
        if (triggered && cfg.TryGetString("event") is { } targetEvt)
            context.Host.TriggerEvent(targetEvt);
    }
}

/// <summary>地形步入传感器（base:terrain_sensor）：角色进入指定地形后触发实体状态机事件。</summary>
internal sealed class TerrainSensorComponent : IGameplayComponent
{
    public IReadOnlyList<ComponentEventSubscription> EventSubscriptions { get; } =
        [new(GameplayEventIds.Move, EventPhases.After, EventRoles.Actor, EventPriority.Early)];

    public void OnEvent(ComponentEventContext context)
    {
        if (context.Event is not MoveEvent move || move.StepTerrain is not { } terrain) return;
        var cfg = context.Config;
        if (cfg.ValueKind != JsonValueKind.Object) return;
        if (cfg.TryGetString("terrain") is { } expected
            && !string.Equals(terrain.ToString(), expected, StringComparison.OrdinalIgnoreCase))
            return;
        if (cfg.TryGetString("event") is { } targetEvt)
            context.Host.TriggerEvent(targetEvt);
    }
}

/// <summary>回合传感器（base:turn_sensor）：角色开始回合后触发实体状态机事件。</summary>
internal sealed class TurnSensorComponent : IGameplayComponent
{
    public IReadOnlyList<ComponentEventSubscription> EventSubscriptions { get; } =
        [new(GameplayEventIds.Turn, EventPhases.After, EventRoles.Actor, EventPriority.Early)];

    public void OnEvent(ComponentEventContext context)
    {
        if (context.Event is not TurnEvent) return;
        if (context.Config.TryGetString("event") is { } targetEvt)
            context.Host.TriggerEvent(targetEvt);
    }
}

/// <summary>设施交互传感器（base:interact_sensor）：玩家与设施交互后触发实体状态机事件。</summary>
internal sealed class InteractSensorComponent : IGameplayComponent
{
    public IReadOnlyList<ComponentEventSubscription> EventSubscriptions { get; } =
        [new(GameplayEventIds.EntityInteract, EventPhases.After, EventRoles.Facility, EventPriority.Normal)];

    public void OnEvent(ComponentEventContext context)
    {
        if (context.Event is not EntityInteractEvent) return;
        if (context.Config.TryGetString("event") is { } targetEvt)
            context.Host.TriggerEvent(targetEvt);
    }
}

/// <summary>冰冻受物理伤害碎裂规则组件（从 Character.ApplyDamage 迁出）。</summary>
internal sealed class FrozenShatterComponent : IGameplayComponent
{
    public IReadOnlyList<ComponentEventSubscription> EventSubscriptions { get; } =
        [new(GameplayEventIds.Damage, EventPhases.After, EventRoles.Target, EventPriority.Early)];

    public void OnEvent(ComponentEventContext context)
    {
        if (context.Event is not DamageEvent dmg || dmg.Killed || dmg.Damage <= 0) return;
        if (dmg.DamageType is not ("melee" or "throw" or "gun" or "blast" or "trap")) return;
        if (context.Session.FindCharacter(dmg.TargetId) is not { IsAlive: true } actor) return;

        if (actor.Buffs.FirstOrDefault(b => b.Def.Id == BaseBuffIds.Frozen) is { } frozen)
        {
            actor.RemoveBuff(frozen);
            if (context.Session.Database.Buffs.TryGet(BaseBuffIds.Chilled, out _))
                actor.ApplyBuff(BaseBuffIds.Chilled, context.Config.TryGetInt("chill_duration", 4));
        }
    }
}

/// <summary>涉水环境状态自动同步组件（从 Character.RefreshWading 迁出）。</summary>
internal sealed class WadingTrackerComponent : IGameplayComponent
{
    public IReadOnlyList<ComponentEventSubscription> EventSubscriptions { get; } =
    [
        new(GameplayEventIds.Move, EventPhases.After, EventRoles.Actor, EventPriority.Early),
        new(GameplayEventIds.BuffChanged, EventPhases.After, EventRoles.Actor, EventPriority.Early)
    ];

    public void OnEvent(ComponentEventContext context)
    {
        switch (context.Event)
        {
            case MoveEvent move when context.Session.FindCharacter(move.EntityId) is { } moved:
                moved.RefreshWading();
                break;
            case BuffChangedEvent buffEvt when buffEvt.BuffId != BaseBuffIds.Wading
                && context.Session.FindCharacter(buffEvt.ActorId) is { } actor
                && context.Session.Database.Buffs.TryGet(buffEvt.BuffId, out var def)
                && (def.IntrinsicModifiers.Any(m => m.IntrinsicId is BaseIntrinsicIds.Flyable or BaseIntrinsicIds.Swimmable or BaseIntrinsicIds.Aquatic)
                    || def.Tags.Contains(DefTags.Levitating)):
                actor.RefreshWading();
                break;
        }
    }
}

/// <summary>将角色自身及激活组件组中的内在能力修改器动态同步到 <see cref="Character.Intrinsics"/>。</summary>
internal sealed class IntrinsicModifiersComponent : IGameplayComponent
{
    public void OnAttach(ComponentHost host, JsonElement config)
    {
        // Buff 与 Item 的内在能力修改器由 AttachBuffInternal / Inventory 单独管理，避免重复注入。
        if (host.Def is not ActorDef || host.OwnerSession is not { } session
            || host.BoundScopeEntityId is not { } actorId
            || session.FindCharacter(actorId) is not { } actor)
            return;

        string sourceId = IntrinsicSourcePrefixes.Component + host.EntityId;
        bool hadEyes = actor.HasEyes;
        bool wasFlying = actor.IsFlying;
        actor.Intrinsics.RemoveSource(sourceId);
        foreach (var modifier in ComponentConfigReader.ReadIntrinsicModifiersFromConfig(config))
            actor.Intrinsics.AddModifier(modifier with { SourceId = sourceId });
        actor.SyncIntrinsicSideEffects(hadEyes, wasFlying);
    }

    public void OnDetach(ComponentHost host, JsonElement config)
    {
        if (host.Def is not ActorDef || host.OwnerSession is not { } session
            || host.BoundScopeEntityId is not { } actorId
            || session.FindCharacter(actorId) is not { } actor)
            return;

        bool hadEyes = actor.HasEyes;
        bool wasFlying = actor.IsFlying;
        if (actor.Intrinsics.RemoveSource(IntrinsicSourcePrefixes.Component + host.EntityId).Count > 0)
            actor.SyncIntrinsicSideEffects(hadEyes, wasFlying);
    }
}
