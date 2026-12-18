using System.Text.Json;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Scripting;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Events;

/// <summary>建立强类型玩法事件 CLR 类型与命名空间事件 ID 的映射，供强类型 Subscribe&lt;T&gt; 使用。</summary>
internal static class GameplayEventTypeMap
{
    private static readonly Dictionary<Type, string> Map = new()
    {
        [typeof(TurnEvent)] = GameplayEventIds.Turn,
        [typeof(TurnAdvancedEvent)] = GameplayEventIds.TurnAdvanced,
        [typeof(MoveEvent)] = GameplayEventIds.Move,
        [typeof(DamageEvent)] = GameplayEventIds.Damage,
        [typeof(HealthChangedEvent)] = GameplayEventIds.HealthChanged,
        [typeof(CombatEvent)] = GameplayEventIds.Combat,
        [typeof(ItemUseEvent)] = GameplayEventIds.ItemUse,
        [typeof(ItemPickedUpEvent)] = GameplayEventIds.ItemPickedUp,
        [typeof(ItemDroppedEvent)] = GameplayEventIds.ItemDropped,
        [typeof(ItemUsedEvent)] = GameplayEventIds.ItemUsed,
        [typeof(ItemIdentifiedEvent)] = GameplayEventIds.ItemIdentified,
        [typeof(ItemEnergizedEvent)] = GameplayEventIds.ItemEnergized,
        [typeof(BuffChangedEvent)] = GameplayEventIds.BuffChanged,
        [typeof(LevelUpEvent)] = GameplayEventIds.LevelUp,
        [typeof(MobKilledEvent)] = GameplayEventIds.MobKilled,
        [typeof(BossChargeEvent)] = GameplayEventIds.BossCharge,
        [typeof(RegionClearedEvent)] = GameplayEventIds.RegionCleared,
        [typeof(LockOpenedEvent)] = GameplayEventIds.LockOpened,
        [typeof(MimicRevealedEvent)] = GameplayEventIds.MimicRevealed,
        [typeof(TrapTriggeredEvent)] = GameplayEventIds.TrapTriggered,
        [typeof(DoorOpenedEvent)] = GameplayEventIds.DoorOpened,
        [typeof(CellBlockChangedEvent)] = GameplayEventIds.CellBlockChanged,
        [typeof(HeroFallingEvent)] = GameplayEventIds.HeroFalling,
        [typeof(FloorChangedEvent)] = GameplayEventIds.FloorChanged,
        [typeof(EnchantmentTriggeredEvent)] = GameplayEventIds.EnchantmentTriggered,
        [typeof(AlchemyCraftedEvent)] = GameplayEventIds.AlchemyCrafted,
        [typeof(SearchPerformedEvent)] = GameplayEventIds.SearchPerformed,
        [typeof(SecretsRevealedEvent)] = GameplayEventIds.SecretsRevealed,
        [typeof(GameStateChangedEvent)] = GameplayEventIds.GameStateChanged,
        [typeof(PlayerInputRequestedEvent)] = GameplayEventIds.PlayerInputRequested,
        [typeof(EntityInteractEvent)] = GameplayEventIds.EntityInteract,
        [typeof(MobNoticedEnemyEvent)] = GameplayEventIds.MobNoticedEnemy
    };

    internal static bool TryGetId(Type type, out string eventId) => Map.TryGetValue(type, out eventId!);
}

/// <summary>所有玩法事件记录基类，提供统一取消语义与参与表辅助方法。</summary>
public abstract class GameplayEventBase(string eventId, string phase, bool cancelable = false) : IGameplayEvent
{
    public string EventId { get; } = eventId;
    public string Phase { get; } = phase;
    public bool Cancelable { get; } = cancelable;
    public bool Cancelled { get; protected set; }
    public abstract IReadOnlyList<EventParticipant> Participants { get; }

    public void Cancel()
    {
        if (Cancelable && Phase == EventPhases.Before)
            Cancelled = true;
    }

    public abstract object ToScriptSnapshot(ScriptEntityRegistry ids);

    public virtual void ApplyScriptMutation(JsonElement mutated)
    {
        if (Cancelable && Phase == EventPhases.Before
            && mutated.ValueKind == JsonValueKind.Object
            && mutated.TryGetProperty("cancelled", out var c) && c.ValueKind == JsonValueKind.True)
            Cancelled = true;
    }

    protected static int OptActorId(ScriptEntityRegistry ids, string? actorId) =>
        string.IsNullOrEmpty(actorId) ? 0 : ids.ActorId(actorId);
}

/// <summary>角色回合事件（Before 阶段可取消本回合行动）。</summary>
public sealed class TurnEvent : GameplayEventBase
{
    public string ActorId { get; }
    public override IReadOnlyList<EventParticipant> Participants { get; }

    public TurnEvent(string actorId, string phase = EventPhases.Before)
        : base(GameplayEventIds.Turn, phase, cancelable: phase == EventPhases.Before)
    {
        ActorId = actorId;
        Participants = [new(actorId, EventRoles.Actor)];
    }

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        actorId = ids.ActorId(ActorId),
        cancelled = Cancelled
    };
}

/// <summary>伤害结算事件（Before 阶段可修改 Damage/DamageType 或 Cancel；After 阶段只读汇报实际扣血与致死结果）。</summary>
public sealed class DamageEvent : GameplayEventBase
{
    public string? AttackerId { get; }
    public string TargetId { get; }
    public int Damage { get; set; }
    public int RawDamage { get; }
    public string DamageType { get; set; }
    public bool Killed { get; }
    public override IReadOnlyList<EventParticipant> Participants { get; }

    public DamageEvent(string? attackerId, string targetId, int damage, string damageType,
        string phase = EventPhases.Before, int? rawDamage = null, bool killed = false)
        : base(GameplayEventIds.Damage, phase, cancelable: phase == EventPhases.Before)
    {
        AttackerId = attackerId;
        TargetId = targetId;
        Damage = damage;
        RawDamage = rawDamage ?? damage;
        DamageType = damageType;
        Killed = killed;
        Participants = string.IsNullOrEmpty(attackerId)
            ? [new(targetId, EventRoles.Target)]
            : [new(attackerId, EventRoles.Attacker), new(targetId, EventRoles.Target)];
    }

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        attackerId = OptActorId(ids, AttackerId),
        targetId = ids.ActorId(TargetId),
        damage = Damage,
        rawDamage = RawDamage,
        damageType = DamageType,
        killed = Killed,
        cancelled = Cancelled
    };

    public override void ApplyScriptMutation(JsonElement mutated)
    {
        base.ApplyScriptMutation(mutated);
        if (Phase != EventPhases.Before || mutated.ValueKind != JsonValueKind.Object) return;
        if (mutated.TryGetProperty("damage", out var dmg) && dmg.TryGetDouble(out double raw) && double.IsFinite(raw))
            Damage = Math.Clamp((int)Math.Truncate(raw), 0, int.MaxValue);
        if (mutated.TryGetProperty("damageType", out var kind) && kind.ValueKind == JsonValueKind.String)
        {
            string? next = kind.GetString();
            if (!string.IsNullOrWhiteSpace(next)) DamageType = next;
        }
    }
}

/// <summary>使用/投掷物品事件（Before 阶段可取消）。</summary>
public sealed class ItemUseEvent : GameplayEventBase
{
    public string ActorId { get; }
    public string ItemInstanceId { get; }
    public string ItemDefId { get; }
    public string? TargetMobId { get; }
    public override IReadOnlyList<EventParticipant> Participants { get; }

    public ItemUseEvent(string actorId, string itemInstanceId, string itemDefId, string? targetMobId = null,
        string phase = EventPhases.Before)
        : base(GameplayEventIds.ItemUse, phase, cancelable: phase == EventPhases.Before)
    {
        ActorId = actorId;
        ItemInstanceId = itemInstanceId;
        ItemDefId = itemDefId;
        TargetMobId = targetMobId;
        List<EventParticipant> list = [new(actorId, EventRoles.Actor), new(itemInstanceId, EventRoles.Item)];
        if (!string.IsNullOrEmpty(targetMobId)) list.Add(new(targetMobId, EventRoles.Target));
        Participants = list;
    }

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        actorId = ids.ActorId(ActorId),
        itemInstanceId = ids.ItemId(ItemInstanceId),
        itemId = ItemDefId,
        targetMobId = string.IsNullOrEmpty(TargetMobId) ? (int?)null : ids.ActorId(TargetMobId),
        cancelled = Cancelled
    };
}

/// <summary>角色或实体的物理/强制位移事件。</summary>
public sealed class MoveEvent : GameplayEventBase
{
    public string EntityId { get; }
    public GridPoint From { get; }
    public GridPoint To { get; set; }
    public TerrainType? StepTerrain { get; }
    public override IReadOnlyList<EventParticipant> Participants { get; }

    public MoveEvent(string entityId, GridPoint from, GridPoint to, TerrainType? stepTerrain = null,
        string phase = EventPhases.After)
        : base(GameplayEventIds.Move, phase, cancelable: phase == EventPhases.Before)
    {
        EntityId = entityId;
        From = from;
        To = to;
        StepTerrain = stepTerrain;
        Participants = [new(entityId, EventRoles.Actor)];
    }

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        entityId = ids.ActorId(EntityId),
        from = From,
        to = To,
        stepTerrain = StepTerrain?.ToString(),
        cancelled = Cancelled
    };
}

public sealed class TurnAdvancedEvent(long turn) : GameplayEventBase(GameplayEventIds.TurnAdvanced, EventPhases.After)
{
    public long Turn { get; } = turn;
    public override IReadOnlyList<EventParticipant> Participants => [];
    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new { eventId = EventId, phase = Phase, turn = Turn };
}

public sealed class CombatEvent(string attackerId, string targetId, bool hit, bool surpriseAttack,
    int damage, string messageKey, string attackKind)
    : GameplayEventBase(GameplayEventIds.Combat, EventPhases.After)
{
    public string AttackerId { get; } = attackerId;
    public string TargetId { get; } = targetId;
    public bool Hit { get; } = hit;
    public bool SurpriseAttack { get; } = surpriseAttack;
    public int Damage { get; } = damage;
    public string MessageKey { get; } = messageKey;
    public string AttackKind { get; } = attackKind;
    public override IReadOnlyList<EventParticipant> Participants { get; } =
        [new(attackerId, EventRoles.Attacker), new(targetId, EventRoles.Target)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        attackerId = ids.ActorId(AttackerId),
        targetId = ids.ActorId(TargetId),
        hit = Hit,
        surpriseAttack = SurpriseAttack,
        damage = Damage,
        messageKey = MessageKey,
        attackKind = AttackKind
    };
}

public sealed class BuffChangedEvent(string actorId, string buffId, bool applied)
    : GameplayEventBase(GameplayEventIds.BuffChanged, EventPhases.After)
{
    public string ActorId { get; } = actorId;
    public string BuffId { get; } = buffId;
    public bool Applied { get; } = applied;
    public override IReadOnlyList<EventParticipant> Participants { get; } = [new(actorId, EventRoles.Actor)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        actorId = ids.ActorId(ActorId),
        buffId = BuffId,
        applied = Applied
    };
}

public sealed class HealthChangedEvent(string actorId, int delta, string cause)
    : GameplayEventBase(GameplayEventIds.HealthChanged, EventPhases.After)
{
    public string ActorId { get; } = actorId;
    public int Delta { get; } = delta;
    public string Cause { get; } = cause;
    public override IReadOnlyList<EventParticipant> Participants { get; } = [new(actorId, EventRoles.Actor)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        actorId = ids.ActorId(ActorId),
        delta = Delta,
        cause = Cause
    };
}

public sealed class LevelUpEvent(string heroId, int level)
    : GameplayEventBase(GameplayEventIds.LevelUp, EventPhases.After)
{
    public string HeroId { get; } = heroId;
    public int Level { get; } = level;
    public override IReadOnlyList<EventParticipant> Participants { get; } = [new(heroId, EventRoles.Actor)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        heroId = ids.ActorId(HeroId),
        level = Level
    };
}

public sealed class ItemDroppedEvent(string instanceId, string defId, GridPoint position)
    : GameplayEventBase(GameplayEventIds.ItemDropped, EventPhases.After)
{
    public string InstanceId { get; } = instanceId;
    public string DefId { get; } = defId;
    public GridPoint Position { get; } = position;
    public override IReadOnlyList<EventParticipant> Participants { get; } = [new(instanceId, EventRoles.Item)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        instanceId = ids.ItemId(InstanceId),
        defId = DefId,
        position = Position
    };
}

public sealed class ItemPickedUpEvent(string instanceId, string defId, string? actorId = null)
    : GameplayEventBase(GameplayEventIds.ItemPickedUp, EventPhases.After)
{
    public string InstanceId { get; } = instanceId;
    public string DefId { get; } = defId;
    public string? ActorId { get; } = actorId;
    public override IReadOnlyList<EventParticipant> Participants { get; } = string.IsNullOrEmpty(actorId)
        ? [new(instanceId, EventRoles.Item)]
        : [new(actorId, EventRoles.Actor), new(instanceId, EventRoles.Item)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        instanceId = ids.ItemId(InstanceId),
        defId = DefId,
        actorId = OptActorId(ids, ActorId)
    };
}

public sealed class ItemUsedEvent(string instanceId, string defId, string? actorId = null)
    : GameplayEventBase(GameplayEventIds.ItemUsed, EventPhases.After)
{
    public string InstanceId { get; } = instanceId;
    public string DefId { get; } = defId;
    public string? ActorId { get; } = actorId;
    public override IReadOnlyList<EventParticipant> Participants { get; } = string.IsNullOrEmpty(actorId)
        ? [new(instanceId, EventRoles.Item)]
        : [new(actorId, EventRoles.Actor), new(instanceId, EventRoles.Item)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        instanceId = ids.ItemId(InstanceId),
        defId = DefId,
        actorId = OptActorId(ids, ActorId)
    };
}

public sealed class ItemIdentifiedEvent(string instanceId, string defId)
    : GameplayEventBase(GameplayEventIds.ItemIdentified, EventPhases.After)
{
    public string InstanceId { get; } = instanceId;
    public string DefId { get; } = defId;
    public override IReadOnlyList<EventParticipant> Participants { get; } = [new(instanceId, EventRoles.Item)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        instanceId = ids.ItemId(InstanceId),
        defId = DefId
    };
}

public sealed class ItemEnergizedEvent(string itemDefId, int energyGained, int totalEnergy)
    : GameplayEventBase(GameplayEventIds.ItemEnergized, EventPhases.After)
{
    public string ItemDefId { get; } = itemDefId;
    public int EnergyGained { get; } = energyGained;
    public int TotalEnergy { get; } = totalEnergy;
    public override IReadOnlyList<EventParticipant> Participants => [];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        itemDefId = ItemDefId,
        energyGained = EnergyGained,
        totalEnergy = TotalEnergy
    };
}

public sealed class MobKilledEvent(string mobDefId, GridPoint position, string mobId = "", string? killerId = null)
    : GameplayEventBase(GameplayEventIds.MobKilled, EventPhases.After)
{
    public string MobDefId { get; } = mobDefId;
    public GridPoint Position { get; } = position;
    public string MobId { get; } = mobId;
    public string? KillerId { get; } = killerId;
    public override IReadOnlyList<EventParticipant> Participants { get; } = BuildParticipants(mobId, killerId);

    private static IReadOnlyList<EventParticipant> BuildParticipants(string mobId, string? killerId)
    {
        if (string.IsNullOrEmpty(mobId) && string.IsNullOrEmpty(killerId)) return [];
        List<EventParticipant> list = [];
        if (!string.IsNullOrEmpty(mobId)) list.Add(new(mobId, EventRoles.Target));
        if (!string.IsNullOrEmpty(killerId)) list.Add(new(killerId, EventRoles.Attacker));
        return list;
    }

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        mobId = OptActorId(ids, MobId),
        mobDefId = MobDefId,
        killerId = OptActorId(ids, KillerId),
        position = Position
    };
}

public sealed class BossChargeEvent(string mobId, GridPoint center, int radius, int turns, string messageKey)
    : GameplayEventBase(GameplayEventIds.BossCharge, EventPhases.After)
{
    public string MobId { get; } = mobId;
    public GridPoint Center { get; } = center;
    public int Radius { get; } = radius;
    public int Turns { get; } = turns;
    public string MessageKey { get; } = messageKey;
    public override IReadOnlyList<EventParticipant> Participants { get; } = [new(mobId, EventRoles.Actor)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        mobId = ids.ActorId(MobId),
        center = Center,
        radius = Radius,
        turns = Turns,
        messageKey = MessageKey
    };
}

public sealed class RegionClearedEvent(string regionId, int depth)
    : GameplayEventBase(GameplayEventIds.RegionCleared, EventPhases.After)
{
    public string RegionId { get; } = regionId;
    public int Depth { get; } = depth;
    public override IReadOnlyList<EventParticipant> Participants => [];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        regionId = RegionId,
        depth = Depth
    };
}

public sealed class LockOpenedEvent(GridPoint position, bool isChest = false, bool playUnlockSound = true)
    : GameplayEventBase(GameplayEventIds.LockOpened, EventPhases.After)
{
    public GridPoint Position { get; } = position;
    public bool IsChest { get; } = isChest;
    public bool PlayUnlockSound { get; } = playUnlockSound;
    public override IReadOnlyList<EventParticipant> Participants => [];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        position = Position,
        isChest = IsChest,
        playUnlockSound = PlayUnlockSound
    };
}

public sealed class MimicRevealedEvent(GridPoint position)
    : GameplayEventBase(GameplayEventIds.MimicRevealed, EventPhases.After)
{
    public GridPoint Position { get; } = position;
    public override IReadOnlyList<EventParticipant> Participants => [];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        position = Position
    };
}

public sealed class TrapTriggeredEvent(GridPoint position, string trapId)
    : GameplayEventBase(GameplayEventIds.TrapTriggered, EventPhases.After)
{
    public GridPoint Position { get; } = position;
    public string TrapId { get; } = trapId;
    public override IReadOnlyList<EventParticipant> Participants => [];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        position = Position,
        trapId = TrapId
    };
}

public sealed class DoorOpenedEvent(GridPoint position)
    : GameplayEventBase(GameplayEventIds.DoorOpened, EventPhases.After)
{
    public GridPoint Position { get; } = position;
    public override IReadOnlyList<EventParticipant> Participants => [];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        position = Position
    };
}

public sealed class CellBlockChangedEvent(GridPoint position, bool open)
    : GameplayEventBase(GameplayEventIds.CellBlockChanged, EventPhases.After)
{
    public GridPoint Position { get; } = position;
    public bool Open { get; } = open;
    public override IReadOnlyList<EventParticipant> Participants => [];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        position = Position,
        open = Open
    };
}

public sealed class HeroFallingEvent() : GameplayEventBase(GameplayEventIds.HeroFalling, EventPhases.After)
{
    public override IReadOnlyList<EventParticipant> Participants => [];
    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new { eventId = EventId, phase = Phase };
}

public sealed class FloorChangedEvent(int depth, bool descending = false, bool firstVisit = false)
    : GameplayEventBase(GameplayEventIds.FloorChanged, EventPhases.After)
{
    public int Depth { get; } = depth;
    public bool Descending { get; } = descending;
    public bool FirstVisit { get; } = firstVisit;
    public override IReadOnlyList<EventParticipant> Participants => [];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        depth = Depth,
        descending = Descending,
        firstVisit = FirstVisit
    };
}

public sealed class EnchantmentTriggeredEvent(string attackerId, string targetId, string enchantmentId, string kind)
    : GameplayEventBase(GameplayEventIds.EnchantmentTriggered, EventPhases.After)
{
    public string AttackerId { get; } = attackerId;
    public string TargetId { get; } = targetId;
    public string EnchantmentId { get; } = enchantmentId;
    public string Kind { get; } = kind;
    public override IReadOnlyList<EventParticipant> Participants { get; } =
        [new(attackerId, EventRoles.Attacker), new(targetId, EventRoles.Target)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        attackerId = ids.ActorId(AttackerId),
        targetId = ids.ActorId(TargetId),
        enchantmentId = EnchantmentId,
        kind = Kind
    };
}

public sealed class AlchemyCraftedEvent(string recipeId, string outputItemId, int outputCount, int remainingEnergy)
    : GameplayEventBase(GameplayEventIds.AlchemyCrafted, EventPhases.After)
{
    public string RecipeId { get; } = recipeId;
    public string OutputItemId { get; } = outputItemId;
    public int OutputCount { get; } = outputCount;
    public int RemainingEnergy { get; } = remainingEnergy;
    public override IReadOnlyList<EventParticipant> Participants => [];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        recipeId = RecipeId,
        outputItemId = OutputItemId,
        outputCount = OutputCount,
        remainingEnergy = RemainingEnergy
    };
}

public sealed class SearchPerformedEvent(GridPoint origin, IReadOnlyList<GridPoint> checkedCells,
    IReadOnlyList<GridPoint> discoveredCells)
    : GameplayEventBase(GameplayEventIds.SearchPerformed, EventPhases.After)
{
    public GridPoint Origin { get; } = origin;
    public IReadOnlyList<GridPoint> CheckedCells { get; } = checkedCells;
    public IReadOnlyList<GridPoint> DiscoveredCells { get; } = discoveredCells;
    public override IReadOnlyList<EventParticipant> Participants => [];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        origin = Origin,
        checkedCells = CheckedCells,
        discoveredCells = DiscoveredCells
    };
}

public sealed class SecretsRevealedEvent(IReadOnlyList<GridPoint> cells)
    : GameplayEventBase(GameplayEventIds.SecretsRevealed, EventPhases.After)
{
    public IReadOnlyList<GridPoint> Cells { get; } = cells;
    public override IReadOnlyList<EventParticipant> Participants => [];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        cells = Cells
    };
}

public sealed class GameStateChangedEvent(string previousState, string currentState)
    : GameplayEventBase(GameplayEventIds.GameStateChanged, EventPhases.After)
{
    public string PreviousState { get; } = previousState;
    public string CurrentState { get; } = currentState;
    public override IReadOnlyList<EventParticipant> Participants => [];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        previousState = PreviousState,
        currentState = CurrentState
    };
}

public sealed class PlayerInputRequestedEvent(string actorId, double time)
    : GameplayEventBase(GameplayEventIds.PlayerInputRequested, EventPhases.After)
{
    public string ActorId { get; } = actorId;
    public double Time { get; } = time;
    public override IReadOnlyList<EventParticipant> Participants { get; } = [new(actorId, EventRoles.Actor)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        actorId = ids.ActorId(ActorId),
        time = Time
    };
}

public sealed class EntityInteractEvent(string actorId, string facilityId, string facilityDefId, GridPoint position)
    : GameplayEventBase(GameplayEventIds.EntityInteract, EventPhases.After)
{
    public string ActorId { get; } = actorId;
    public string FacilityId { get; } = facilityId;
    public string FacilityDefId { get; } = facilityDefId;
    public GridPoint Position { get; } = position;
    public override IReadOnlyList<EventParticipant> Participants { get; } =
        [new(actorId, EventRoles.Actor), new(facilityId, EventRoles.Facility)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        actorId = ids.ActorId(ActorId),
        facilityId = FacilityId,
        facilityDefId = FacilityDefId,
        position = Position
    };
}

public sealed class MobNoticedEnemyEvent(string mobId, GridPoint position)
    : GameplayEventBase(GameplayEventIds.MobNoticedEnemy, EventPhases.After)
{
    public string MobId { get; } = mobId;
    public GridPoint Position { get; } = position;
    public override IReadOnlyList<EventParticipant> Participants { get; } = [new(mobId, EventRoles.Actor)];

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        mobId = ids.ActorId(MobId),
        position = Position
    };
}

/// <summary>供 C# 模块或 JS Mod 派发的自定义命名空间玩法事件。</summary>
public sealed class CustomGameplayEvent : GameplayEventBase
{
    public JsonElement Payload { get; }
    public override IReadOnlyList<EventParticipant> Participants { get; }

    public CustomGameplayEvent(string eventId, JsonElement payload = default, string phase = EventPhases.After,
        IReadOnlyList<EventParticipant>? participants = null)
        : base(eventId, phase, cancelable: phase == EventPhases.Before)
    {
        Payload = payload;
        Participants = participants ?? [];
    }

    public override object ToScriptSnapshot(ScriptEntityRegistry ids) => new
    {
        eventId = EventId,
        phase = Phase,
        payload = Payload.ValueKind == JsonValueKind.Undefined ? (object?)null : Payload,
        cancelled = Cancelled
    };
}
