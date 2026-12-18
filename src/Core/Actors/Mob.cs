using System.Text.Json;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Actors;

public enum MobState { Sleeping, Wandering, Hunting, Fleeing, Passive }

public enum MobAlignment { Enemy, Ally, Neutral }

/// <summary>怪物本次行动的短暂反应，不参与索敌和存档。</summary>
public enum MobReaction { None, Alert, Lost }

public sealed class Mob : Character
{
    private readonly int _attackRange;
    private bool _alertNextAction;
    private IReadOnlyList<GridPoint> _route = [];
    private int _nextStep;
    private GridPoint _routeGoal;
    public override MobDef Def { get; }
    public MobState State { get; internal set; }
    /// <summary>自然睡眠由 AI 状态决定，魔法睡眠可暂时覆盖追猎等状态。</summary>
    public bool IsSleeping => State == MobState.Sleeping || HasTag(DefTags.Asleep);
    public MobReaction Reaction { get; private set; }
    public MobAlignment Alignment => Faction switch
    {
        Faction.Player => MobAlignment.Ally,
        Faction.Neutral => MobAlignment.Neutral,
        _ => MobAlignment.Enemy
    };
    public Character? CurrentTarget { get; internal set; }
    public GridPoint? LastKnownTarget { get; internal set; }
    public GridPoint? WanderTarget { get; internal set; }
    public Character? RecentlyAttackedBy { get; internal set; }
    /// <summary>保留旧接口名称，实际记录当前敌人的最后已知位置。</summary>
    public GridPoint? LastKnownHero { get => LastKnownTarget; internal set => LastKnownTarget = value; }
    public bool SeesHero { get; internal set; }
    public bool Alerted { get; internal set; }
    internal bool DoorAmbush { get; set; }
    internal bool GivesRewards { get; set; } = true;
    internal int ChargeRemaining { get; set; }
    public bool IsCharging => ChargeRemaining > 0;
    internal int ChargeCooldown { get; set; }
    public bool ChainUsed { get; internal set; }
    public string? SummonerId { get; internal set; }
    public GridPoint? SummonAt { get; internal set; }
    public int SummonDelay { get; internal set; }
    public bool HasSummoned { get; internal set; }
    internal double ActionCost { get; set; } = 1;
    public List<Items.ItemInstance> AttachedMissiles { get; } = [];
    internal List<Items.ItemInstance>? CarriedLoot { get; set; }

    internal Mob(GameSession session, MobDef def, string id, bool restoreMode = false)
        : base(session, id, def, def.Tags.Contains(DefTags.Ally) ? Faction.Player
            : def.Tags.Contains(DefTags.Neutral) ? Faction.Neutral : Faction.Enemy, MobPriority, restoreMode: restoreMode)
    {
        Def = def;
        State = Enum.Parse<MobState>(def.AiType ?? MobAiTypes.Sleeping, true);
        _attackRange = Components.TryGetConfig(ComponentIds.AiHunting, out var huntCfg)
            ? huntCfg.TryGetInt(BehaviorParameters.AttackRange, 1) : 1;
    }

    public override ActorActResult Act(TurnContext context)
    {
        Reaction = Alerted || _alertNextAction ? MobReaction.Alert : MobReaction.None;
        _alertNextAction = false;
        if (Session.TurnCancelled(this) || HasTag(DefTags.Paralysis) || HasTag(DefTags.Asleep))
        {
            SeesHero = false;
            if (IsAlive) Spend(1);
            return ActorActResult.Acted;
        }
        RefreshVision();
        CurrentTarget = ChooseEnemy();
        SeesHero = State is (MobState.Hunting or MobState.Fleeing or MobState.Passive) && CanSee(Session.Hero);
        DoorAmbush = false;
        ActionCost = 1;
        foreach (var (turnComp, cfg) in OrderedTurnComponents())
            if (turnComp.TakeTurn(this, cfg)) break;
        Alerted = false;
        RecentlyAttackedBy = null;
        Spend(Math.Max(0.001, ActionCost));
        if (IsAlive)
            Session.GameplayEvents.Publish(new TurnEvent(Id, EventPhases.After));
        return ActorActResult.Acted;
    }

    internal IEnumerable<(IMobTurnComponent Component, JsonElement Config)> OrderedTurnComponents()
    {
        static int DefaultOrder(string id) => id switch
        {
            ComponentIds.WaterHeal => 10,
            ComponentIds.EscapeWithLoot => 20,
            ComponentIds.AiFleeing or ComponentIds.AiFleeLowHp => 30,
            ComponentIds.AiPassive => 40,
            ComponentIds.AiSleeping => 50,
            ComponentIds.AiWandering => 60,
            ComponentIds.GooPumpCharge or ComponentIds.ChainPull or ComponentIds.LightningZap or ComponentIds.RaiseSkeleton => 70,
            ComponentIds.AiHunting => 90,
            _ => 80
        };

        return Components.EffectiveComponents
            .Select(pair => (pair.Key, pair.Value, Comp: Session.Components.TryResolve(pair.Key, out var c) ? c as IMobTurnComponent : null))
            .Where(x => x.Comp != null)
            .OrderBy(x => x.Value.TryGetInt("order", DefaultOrder(x.Key)))
            .ThenBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => (x.Comp!, x.Value));
    }

    public bool CanSee(Character target) => target.IsAlive && target.Map == Map
        && FieldOfView.Contains(target.Position) && !target.HasTag(DefTags.Invisible);

    internal bool Afraid => HasTag(DefTags.Terror) || HasTag(DefTags.Terrified) || HasTag(DefTags.Dread);

    private bool Opposes(Character other) => Faction == Faction.Neutral
        ? other == RecentlyAttackedBy || other == CurrentTarget
        : other.Faction != Faction.Neutral && Faction != other.Faction
          && !(Faction == Faction.Player && other is Mob { State: MobState.Passive });

    private IEnumerable<Character> VisibleEnemies()
    {
        if (Opposes(Session.Hero) && CanSee(Session.Hero)) yield return Session.Hero;
        foreach (var mob in Session.Mobs)
            if (Opposes(mob) && CanSee(mob)) yield return mob;
    }

    /// <summary>追猎时保留原目标，只有无法立即攻击才考虑更近的可见袭击者。</summary>
    /// <returns>当前敌人。失去视野后追踪只使用已知坐标。</returns>
    public Character? ChooseEnemy()
    {
        if (State is (MobState.Hunting or MobState.Fleeing) && CurrentTarget is { IsAlive: true } prior
            && prior.Map == Map && Opposes(prior))
        {
            if (State == MobState.Hunting && RecentlyAttackedBy is { } attacker && attacker != prior
                && Opposes(attacker) && CanSee(attacker) && !(CanSee(prior) && CanReach(prior, _attackRange))
                && (!CanSee(prior) || CanReach(attacker, _attackRange)
                    || Position.ChebyshevDistance(attacker.Position) < Position.ChebyshevDistance(prior.Position)))
                return attacker;
            return prior;
        }
        return FindVisibleEnemy();
    }

    /// <summary>多目标共用一次距离场，优先能攻击的敌人，再比较走到相邻格的步数。同距保留先枚举的英雄。</summary>
    /// <param name="except">本回合已尝试接近但受阻的敌人。</param>
    /// <returns>最合适的可见敌人，没有时返回空。</returns>
    private Character? FindVisibleEnemy(Character? except = null)
    {
        var map = Map!;
        int[]? distances = null;
        int Distance(Character enemy)
        {
            if (CanReach(enemy, _attackRange)) return 0;
            distances ??= AStarPathfinder.BuildDistanceMap(map, [Position], q => q == Position ||
                ((map.IsPassable(q) || map.CanOpenDoor(q)) && map.BlockingActorAt(q) == null));
            int steps = int.MaxValue;
            foreach (var q in enemy.Position.Neighbors8())
                if (map.Contains(q)) steps = Math.Min(steps, distances[map.Index(q)]);
            return steps;
        }

        Character? best = null;
        int? bestDistance = null;
        foreach (var candidate in VisibleEnemies())
        {
            if (candidate == except) continue;
            if (best == null) { best = candidate; continue; }
            bestDistance ??= Distance(best);
            if (bestDistance == 0) break;
            int distance = Distance(candidate);
            if (distance >= bestDistance) continue;
            best = candidate;
            bestDistance = distance;
        }
        return best;
    }

    internal bool TryRetarget()
    {
        if (FindVisibleEnemy(CurrentTarget) is not { } next) return false;
        CurrentTarget = next;
        return true;
    }

    /// <summary>长距离近战与蓄力重击双向检查射线，避免在柱角因取整方向不同而穿墙命中。</summary>
    /// <param name="enemy">已确认可见的目标。</param>
    /// <param name="range">最大攻击距离。</param>
    /// <returns>目标在攻击范围内且没有实体地形阻隔。</returns>
    internal bool CanReach(Character enemy, int range)
    {
        long distance = Position.ChebyshevDistance(enemy.Position);
        if (distance > range) return false;
        if (distance == 1) return true;
        const BallisticaFlags flags = BallisticaFlags.StopSolid | BallisticaFlags.StopTarget;
        return new Ballistica(Map!, Position, enemy.Position, flags).CollisionPos == enemy.Position
            && new Ballistica(Map!, enemy.Position, Position, flags).CollisionPos == Position;
    }

    public void Beckon(GridPoint position)
    {
        if (State is not (MobState.Sleeping or MobState.Wandering)) return;
        State = MobState.Wandering;
        WanderTarget = position;
        Alerted = true;
        Reaction = MobReaction.Alert;
    }

    /// <summary>攻击尝试消耗门口伏击机会。被动怪仅在实际受伤后由其行为决定是否反击。</summary>
    /// <param name="attacker">发起攻击的角色。</param>
    internal void AlertOnAttack(Character attacker)
    {
        if (attacker == Session.Hero)
        {
            DoorAmbush = false;
            SeesHero = true;
        }
        if (State != MobState.Passive && Opposes(attacker)) RecordAttacker(attacker);
    }

    /// <summary>直接伤害会惊动尚未追猎的怪物。普通攻击已在命中判定前锁定目标，伏击另有命中反馈。</summary>
    /// <param name="attacker">伤害来源。</param>
    public void AlertOnDamage(Character attacker)
    {
        bool unaware = State is MobState.Sleeping or MobState.Wandering;
        RecordAttacker(attacker);
        if (unaware && State == MobState.Hunting) _alertNextAction = true;
    }

    /// <summary>记录袭击来源，保留被动和逃跑状态。追猎途中遭第三方攻击，等本怪行动时再决定是否换敌。</summary>
    /// <param name="attacker">伤害来源。</param>
    private void RecordAttacker(Character attacker)
    {
        if (attacker == this || attacker.Map != Map) return;
        if (Faction != Faction.Neutral && !Opposes(attacker)) return;
        RecentlyAttackedBy = attacker;
        if (State == MobState.Passive)
        {
            LastKnownTarget = attacker.Position;
            return;
        }
        if (State == MobState.Fleeing || State == MobState.Hunting && CurrentTarget is { IsAlive: true } current
            && current != attacker && current.Map == Map) return;
        StartHunting(attacker, attacker.Position);
    }

    internal void StartHunting(Character target, GridPoint position)
    {
        CurrentTarget = target;
        LastKnownTarget = position;
        WanderTarget = null;
        State = MobState.Hunting;
        Alerted = false;
    }

    internal void LoseTarget()
    {
        if (State == MobState.Hunting) Reaction = MobReaction.Lost;
        CurrentTarget = null;
        LastKnownTarget = null;
        WanderTarget = null;
        State = MobState.Wandering;
        SeesHero = false;
    }

    internal Character? VisibleTarget => CurrentTarget is { } target && CanSee(target) ? target : null;

    /// <summary>睡眠按最容易察觉的可见敌人掷一次骰，游荡只判定选中的敌人。</summary>
    /// <param name="distanceFactor">距离对察觉难度的权重。</param>
    /// <returns>本回合是否成功察觉敌人。</returns>
    internal bool Notices(double distanceFactor)
    {
        if (VisibleTarget is not { } enemy) return false;
        if (Alerted) return true;
        bool hasStealth = Session.Database.Stats.TryGet(BaseStatIds.Stealth, out _);
        double Difficulty(Character c) => Position.ChebyshevDistance(c.Position) * distanceFactor
            + (hasStealth ? c.Stats.GetFinal(BaseStatIds.Stealth) : 0);
        double difficulty = Difficulty(enemy);
        if (State == MobState.Sleeping)
            foreach (var candidate in VisibleEnemies())
                difficulty = Math.Min(difficulty, Difficulty(candidate));
        return Session.Random.NextFloat() * difficulty < 1;
    }

    internal void Notice()
    {
        // 游荡中发现敌人会将警觉延续到下一次行动，睡眠中惊醒只占当前行动。
        _alertNextAction = State == MobState.Wandering;
        Reaction = MobReaction.Alert;
        if (VisibleTarget is { } target) StartHunting(target, target.Position);
        else if (LastKnownTarget != null) State = MobState.Hunting;
        else State = MobState.Wandering;
        SeesHero = CanSee(Session.Hero);
        Session.GameplayEvents.Publish(new MobNoticedEnemyEvent(Id, Position));
    }

    internal bool Walk(GridPoint to)
    {
        if (!Session.TryStep(this, to)) return false;
        ActionCost = 1 / Stats.GetFinal(BaseStatIds.MoveSpeed);
        return true;
    }

    /// <summary>沿用上一步的路径，目标移动、被推离或下一格受阻时重算。仅在即将被挡住时搜索有界绕路。</summary>
    /// <param name="goal">可见敌人的位置或最后掌握的坐标。</param>
    /// <returns>本回合是否走出一步。</returns>
    internal bool GetCloser(GridPoint goal)
    {
        var map = Map!;
        if (!map.Contains(goal) || Position == goal || HasTag(DefTags.Rooted) || HasTag(DefTags.Roots)) return false;
        if (Position.ChebyshevDistance(goal) == 1)
            return Session.CanStep(this, goal) && Walk(goal);

        if (_routeGoal == goal && _nextStep > 0 && _nextStep < _route.Count
            && _route[_nextStep - 1] == Position && Session.CanStep(this, _route[_nextStep]))
            return Walk(_route[_nextStep++]);

        bool occupied = map.BlockingActorAt(goal) != null;
        IReadOnlyList<GridPoint> Route(PathOptions options) => occupied
            ? AStarPathfinder.FindPathToAdjacent(map, Position, goal, options)
            : AStarPathfinder.FindPath(map, Position, goal, options);

        _routeGoal = goal;
        _nextStep = 0;
        _route = Route(new(AvoidActors: false));
        if (_route.Count == 0) return false;
        if (!Session.CanStep(this, _route[0]))
            _route = Route(new(MaxSteps: 2 * _route.Count));
        return _route.Count != 0 && Walk(_route[_nextStep++]);
    }

    /// <summary>从可到达的空格中等概率选择游荡终点。</summary>
    /// <returns>可达坐标，被困时为空。</returns>
    internal GridPoint? ChooseWanderTarget()
    {
        var map = Map!;
        var distances = AStarPathfinder.BuildDistanceMap(map, [Position], p => p == Position ||
            ((map.IsPassable(p) || map.CanOpenDoor(p)) && map.BlockingActorAt(p) == null));
        // 复用距离数组前段存放候选下标，保持每次选点只消耗一次随机数。
        int count = 0;
        for (int i = 0; i < distances.Length; i++)
            if (distances[i] is > 0 and < int.MaxValue) distances[count++] = i;
        if (count == 0) return null;
        int index = distances[Session.Random.NextInt(count)];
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
