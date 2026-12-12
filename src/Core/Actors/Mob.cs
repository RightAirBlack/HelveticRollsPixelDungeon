using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Actors;

public enum MobState { Sleeping, Wandering, Hunting, Fleeing, Passive }

public enum MobAlignment { Enemy, Ally, Neutral }

public sealed record MobNoticedEnemyEvent(string MobId, GridPoint Position) : IGameEvent;

public sealed class Mob : Character
{
    public override MobDef Def { get; }
    public MobState State { get; internal set; }
    public MobAlignment Alignment => Faction switch
    {
        Faction.Player => MobAlignment.Ally,
        Faction.Neutral => MobAlignment.Neutral,
        _ => MobAlignment.Enemy
    };
    public Character? CurrentTarget { get; private set; }
    public GridPoint? LastKnownTarget { get; internal set; }
    public GridPoint? WanderTarget { get; internal set; }
    public Character? RecentlyAttackedBy { get; private set; }
    // Existing combat and save callers use the original name.
    public GridPoint? LastKnownHero { get => LastKnownTarget; internal set => LastKnownTarget = value; }
    public bool SeesHero { get; internal set; }
    public bool Alerted { get; internal set; }
    internal bool DoorAmbush { get; set; }
    internal bool GivesRewards { get; set; } = true;
    internal int ChargeRemaining { get; set; }
    public bool IsCharging => ChargeRemaining > 0;
    internal int ChargeCooldown { get; set; }
    internal double ActionCost { get; set; } = 1;
    public List<Items.ItemInstance> AttachedMissiles { get; } = [];

    internal Mob(GameSession session, MobDef def, string id)
        : base(session, id, def, def.Tags.Contains(DefTags.Ally) ? Faction.Player
            : def.Tags.Contains(DefTags.Neutral) ? Faction.Neutral : Faction.Enemy, MobPriority)
    {
        Def = def;
        State = Enum.Parse<MobState>(def.AiType ?? MobAiTypes.Sleeping, true);
    }

    public override ActorActResult Act(TurnContext context)
    {
        if (Session.TurnCancelled(this))
        {
            if (IsAlive) Spend(1);
            return ActorActResult.Acted;
        }
        RefreshVision();
        var visibleEnemy = ChooseEnemy();
        if (visibleEnemy != null || CurrentTarget is not { IsAlive: true } prior || prior.Map != Map || !Opposes(prior))
            CurrentTarget = visibleEnemy;
        SeesHero = CanSee(Session.Hero);
        DoorAmbush = false;
        ActionCost = 1;
        foreach (var (behavior, p) in Session.Behaviors.Bind<IMobBehavior>(Def.Behaviors, BehaviorTriggers.Turn))
            if (behavior.TakeTurn(this, p)) break;
        Spend(ActionCost);
        return ActorActResult.Acted;
    }

    public bool CanSee(Character target) => target.IsAlive && target.Map == Map
        && FieldOfView.Contains(target.Position) && !target.HasTag(DefTags.Invisible);

    private bool Opposes(Character other) => Faction == Faction.Neutral
        ? other == RecentlyAttackedBy
        : other.Faction != Faction.Neutral && Faction != other.Faction;

    public Character? ChooseEnemy() => Session.Mobs.Cast<Character>().Prepend(Session.Hero)
        .Where(c => Opposes(c) && CanSee(c))
        .MinBy(c => (Position.ChebyshevDistance(c.Position), c == RecentlyAttackedBy ? 0 : 1));

    public void Beckon(GridPoint position)
    {
        if (State is not (MobState.Sleeping or MobState.Wandering)) return;
        WanderTarget = position;
        Alerted = true;
    }

    public void AlertOnDamage(Character attacker)
    {
        if (attacker == this || attacker.Map != Map) return;
        RecentlyAttackedBy = attacker;
        if (State == MobState.Passive || !Opposes(attacker)) return;
        LastKnownTarget = attacker.Position;
        if (State == MobState.Sleeping) Alerted = true;
        else if (State != MobState.Fleeing) State = MobState.Hunting;
        CurrentTarget = attacker;
    }

    internal Character? VisibleTarget => CurrentTarget is { } target && CanSee(target) ? target : null;

    internal bool Notices(double distanceFactor)
    {
        if (VisibleTarget is not { } enemy) return false;
        double stealth = Session.Database.Stats.TryGet(BaseStatIds.Stealth, out _) ? enemy.Stats.GetFinal(BaseStatIds.Stealth) : 0;
        return Alerted || Session.Random.NextFloat() * (Position.ChebyshevDistance(enemy.Position) * distanceFactor + stealth) < 1;
    }

    internal void Notice()
    {
        if (VisibleTarget is { } target) LastKnownTarget = target.Position;
        WanderTarget = null;
        State = MobState.Hunting;
        Session.Events.Publish(new MobNoticedEnemyEvent(Id, Position));
    }

    internal bool Walk(GridPoint to)
    {
        if (!Session.TryStep(this, to)) return false;
        ActionCost = 1 / Stats.GetFinal(BaseStatIds.MoveSpeed);
        return true;
    }

    internal bool GetCloser(GridPoint goal)
    {
        var map = Map!;
        bool occupied = map.BlockingActorAt(goal) != null;
        IReadOnlyList<GridPoint> Route(bool avoidActors) => occupied
            ? AStarPathfinder.FindPathToAdjacent(map, Position, goal, new(AvoidActors: avoidActors))
            : AStarPathfinder.FindPath(map, Position, goal, new(AvoidActors: avoidActors));

        var direct = Route(false);
        if (direct.Count == 0) return false;
        if (direct.All(p => map.BlockingActorAt(p) == null))
            return Walk(direct[0]);
        var detour = Route(true);
        var route = detour.Count > 0 && detour.Count <= 2 * direct.Count ? detour : direct;
        return Walk(route[0]);
    }

    internal GridPoint? ChooseWanderTarget()
    {
        var map = Map!;
        var distances = AStarPathfinder.BuildDistanceMap(map, [Position], p => p == Position ||
            ((map.IsPassable(p) || map.CanOpenDoor(p)) && map.BlockingActorAt(p) == null));
        var cells = Enumerable.Range(0, distances.Length).Where(i => distances[i] is > 0 and < int.MaxValue).ToArray();
        if (cells.Length == 0) return null;
        int index = cells[Session.Random.NextInt(cells.Length)];
        return new(index % map.Width, index / map.Width);
    }

    internal bool GetFurther(GridPoint threat)
    {
        var map = Map!;
        var distances = AStarPathfinder.BuildDistanceMap(map, [threat], p => p == threat || p == Position ||
            ((map.IsPassable(p) || map.CanOpenDoor(p)) && map.BlockingActorAt(p) == null));
        var escape = Position.Neighbors8().Where(p => Session.CanStep(this, p)
            && distances[map.Index(p)] != int.MaxValue && distances[map.Index(p)] > distances[map.Index(Position)])
            .OrderByDescending(p => p.EuclideanDistanceSquared(threat));
        foreach (var step in escape) return Walk(step);
        return false;
    }
}
