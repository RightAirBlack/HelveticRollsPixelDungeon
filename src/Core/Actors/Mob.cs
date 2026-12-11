using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Actors;

public enum MobState { Sleeping, Wandering, Hunting, Fleeing, Passive }

public sealed class Mob : Character
{
    public MobDefinition Template { get; }
    public MobState State { get; internal set; }
    public GridPoint? LastKnownHero { get; internal set; }
    public bool SeesHero { get; internal set; }
    public bool Alerted { get; internal set; }
    internal bool DoorAmbush { get; set; }
    internal bool GivesRewards { get; set; } = true;
    internal int ChargeRemaining { get; set; }
    public bool IsCharging => ChargeRemaining > 0;
    internal int ChargeCooldown { get; set; }
    internal double ActionCost { get; set; } = 1;
    public List<Items.ItemInstance> AttachedMissiles { get; } = [];

    internal Mob(GameSession session, MobDefinition definition, string id)
        : base(session, id, definition, Faction.Enemy, MobPriority)
    {
        Template = definition;
        State = Enum.Parse<MobState>(definition.AiType ?? "Sleeping", true);
    }

    public override ActorActResult Act(TurnContext context)
    {
        if (Session.TurnCancelled(this))
        {
            if (IsAlive) Spend(1);
            return ActorActResult.Acted;
        }
        RefreshVision();
        SeesHero = FieldOfView.Contains(Session.Hero.Position) && !Session.Hero.HasTag("invisible");
        DoorAmbush = false;
        ActionCost = 1;
        foreach (var (behavior, p) in Session.Behaviors.Bind<IMobBehavior>(Template.Behaviors, "turn"))
            if (behavior.TakeTurn(this, p)) break;
        Spend(ActionCost);
        return ActorActResult.Acted;
    }

    internal void Walk(GridPoint to)
    {
        if (Session.TryStep(this, to)) ActionCost = 1 / Stat("move_speed");
    }

    internal void Pursue(GridPoint goal)
    {
        // 英雄占据终点，寻路目标改为能近战的邻格；对齐原版允许斜向切角。
        var map = Map!;
        IEnumerable<GridPoint> goals = map.BlockingActorAt(goal) == null ? [goal]
            : goal.Neighbors8().Where(map.Contains);
        var path = goals.Select(p => AStarPathfinder.FindPath(map, Position, p))
            .Where(route => route.Count > 0).OrderBy(route => route.Count)
            .ThenBy(route => route[0].EuclideanDistanceSquared(goal)).FirstOrDefault();
        if (path != null) Walk(path[0]);
        else if (!SeesHero) { LastKnownHero = null; State = MobState.Wandering; }
    }
}
