using HelveticRolls.Core.Combat;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Localization;
using HelveticRolls.Core.Mods;
using HelveticRolls.Core.Rankings;
using HelveticRolls.Core.Scripting;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Generation;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Actors;

public enum SessionState { Playing, Victory, GameOver }

public sealed partial class GameSession : IDisposable
{
    /// <summary>记录空中盘旋待返航的重型回旋镖快照：起点落点、投出时玩家原站位与剩余回合数。</summary>
    public sealed record PendingBoomerang(ItemInstance Item, GridPoint From, GridPoint ReturnPos, double TurnsLeft);

    private sealed class Floor(LevelMap map)
    {
        public LevelMap Map { get; } = map;
        public List<Mob> Mobs { get; } = [];
        public Dictionary<string, Blob> Blobs { get; } = new(StringComparer.Ordinal);
        public double PausedAt { get; set; }
        public List<PendingBoomerang> PendingBoomerangs { get; } = [];
    }

    private readonly Dictionary<int, Floor> _floors = [];
    private readonly Dictionary<string, ItemInstance> _ground = [];
    private readonly LevelGeneratorRegistry _generators;
    private readonly long _seed;
    private Floor _floor = null!;
    private long _serial;
    private bool _heroTurnCancelled;
    private bool _heroJustMoved;
    public RunIdentificationState IdentificationState { get; }
    public GameDatabase Database { get; }
    public ILocalizationService Localization { get; }
    public IComponentRegistry Components { get; }
    public IRandomSource Random { get; }
    public IGameplayEventBus GameplayEvents { get; }
    public IPresentationEventBus PresentationEvents { get; }
    public TurnScheduler Scheduler { get; }
    public CombatResolver Combat { get; }
    public Hero Hero { get; private set; } = null!;
    public RegionDef Region { get; private set; }
    /// <summary>跨区回程优先返回已访问的楼层，开发者直达区域首层时按区域连接反查入口。</summary>
    private RegionDef? PreviousRegion => Map.Depth > Region.MinDepth ? Region
        : _floors.TryGetValue(Map.Depth - 1, out var previous) ? Database.Regions[previous.Map.RegionId]
        : Database.Regions.FirstOrDefault(r => r.NextRegionId == Region.Id && r.MaxDepth == Map.Depth - 1);

    public bool CanAscend => PreviousRegion != null;
    public bool IsFinalFloor => Map.Depth == Region.MaxDepth && Region.NextRegionId == null;
    public bool IsSpecialExit => Map.Depth == Region.BossDepth || IsFinalFloor;

    public bool IsDeveloperMode { get; }
    public bool IsInvincible { get; private set; }
    public LevelMap Map => _floor.Map;
    public IReadOnlyList<Mob> Mobs => _floor.Mobs.AsReadOnly();
    public IReadOnlyDictionary<string, Blob> Blobs => _floor.Blobs;
    public IReadOnlyCollection<Blob> ActiveBlobs => _floor.Blobs.Values;
    internal long NextSerial() => ++_serial;
    public ItemInstance GroundItem(string id) => _ground[id];
    public long Seed => _seed;
    public RunStatistics RunStats { get; } = new();
    public SessionState State { get; private set; }
    public long Actions { get; private set; }
    public bool HasPendingWorldTurns => State == SessionState.Playing && Scheduler.HasPendingWorldTurns;
    public ModScriptHost? ScriptHost { get; }
    internal ScriptEntityRegistry ScriptEntities { get; } = new();

    internal Character? FindCharacter(string id)
    {
        if (Hero != null && Hero.Id == id) return Hero;
        return _floor?.Mobs.FirstOrDefault(m => m.Id == id);
    }

    internal ComponentHost? FindComponentHost(string entityId)
    {
        if (string.IsNullOrEmpty(entityId)) return null;
        if (Hero != null)
        {
            if (Hero.Id == entityId) return Hero.Components;
            if (Hero.Inventory.Find(entityId) is { } held) return held.Components;
            if (Hero.Buffs.FirstOrDefault(b => b.Id == entityId) is { } heroBuff) return heroBuff.Components;
        }
        if (_floor != null)
        {
            var mob = _floor.Mobs.FirstOrDefault(m => m.Id == entityId);
            if (mob != null) return mob.Components;
            foreach (var m in _floor.Mobs)
                if (m.Buffs.FirstOrDefault(b => b.Id == entityId) is { } mobBuff)
                    return mobBuff.Components;
            var fac = Map.Facilities.FirstOrDefault(f => f.Id == entityId);
            if (fac != null) return fac.Components;
            if (_ground.TryGetValue(entityId, out var groundItem)
                && Map.GroundItems.Any(g => g.ItemInstanceId == entityId))
                return groundItem.Components;
        }
        return null;
    }

    public GameSession(LoadedGameData data, long seed, string heroId = BaseActorIds.Warrior, string regionId = BaseRegionIds.Sewers,
        IGameplayEventBus? gameplayEvents = null, IPresentationEventBus? presentationEvents = null,
        LevelGeneratorRegistry? generators = null, ScriptSandboxOptions? sandbox = null, bool isDeveloperMode = false,
        IComponentRegistry? components = null)
        : this(data.Database, data.Localization, seed, heroId, regionId, gameplayEvents, presentationEvents, generators,
            data.ScriptFiles.Count == 0 ? null : new ModScriptHost(data, sandbox), isDeveloperMode, components) { }

    public GameSession(GameDatabase database, ILocalizationService localization, long seed,
        string heroId = BaseActorIds.Warrior, string regionId = BaseRegionIds.Sewers,
        IGameplayEventBus? gameplayEvents = null, IPresentationEventBus? presentationEvents = null,
        LevelGeneratorRegistry? generators = null, ModScriptHost? scriptHost = null,
        bool isDeveloperMode = false, IComponentRegistry? components = null)
        : this(restoreMode: false, database, localization, seed, regionId, gameplayEvents, presentationEvents, generators, scriptHost, isDeveloperMode, components)
    {
        try
        {
            ScriptHost?.Attach(this);
            Hero = new(this, database.Heroes[heroId]);
            if (IsDeveloperMode) GrantDeveloperTools();
            if (!EnterFloor(Region.MinDepth, descending: true))
                throw new InvalidOperationException("Missing initial landing.");
            Scheduler.Add(Hero);
            Scheduler.StepUntilPlayerTurn();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private GameSession(bool restoreMode, GameDatabase database, ILocalizationService localization, long seed, string regionId,
        IGameplayEventBus? gameplayEvents, IPresentationEventBus? presentationEvents,
        LevelGeneratorRegistry? generators, ModScriptHost? scriptHost, bool isDeveloperMode, IComponentRegistry? components = null)
    {
        _ = restoreMode;
        IsDeveloperMode = isDeveloperMode;
        Database = database;
        IdentificationState = new(database, seed);
        Localization = localization;
        _seed = seed;
        _generators = generators ?? new();
        // 调用方可复用原生组件表；每个脚本会话的覆盖只写入自己的表，避免闭包串到另一局。
        Components = components != null && scriptHost != null ? new ComponentRegistry(components)
            : components ?? ComponentRegistry.CreateDefault();
        GameplayEvents = gameplayEvents ?? new GameplayEventBus();
        PresentationEvents = presentationEvents ?? new PresentationEventBus();
        Scheduler = new(GameplayEvents);
        ScriptHost = scriptHost;
        Combat = new(this);
        Random = new SeededRandom(seed);
        Region = database.Regions[regionId];
    }

    public void Dispose()
    {
        ScriptHost?.Detach(this);
    }

    internal bool TurnCancelled(Character actor)
    {
        var before = new TurnEvent(actor.Id, EventPhases.Before);
        GameplayEvents.Publish(before);
        if (actor == Hero)
        {
            _heroTurnCancelled = before.Cancelled;
            if (before.Cancelled) _heroJustMoved = false;
        }
        return before.Cancelled || !actor.IsAlive || State != SessionState.Playing;
    }

    public bool Execute(IGameCommand command)
    {
        if (State != SessionState.Playing) return false;
        if (HasPendingWorldTurns) CompletePendingWorldTurns();
        if (command is MoveToCommand route) return WalkTo(route.Target);
        long before = Actions;
        var result = Scheduler.SubmitPlayerCommand(command);
        while (result == TurnState.StepLimitReached) result = Scheduler.StepUntilPlayerTurn();
        return Actions != before;
    }

    /// <summary>
    /// 仅执行英雄本步行动并暂停在世界回合之前，供表现层先播放英雄动作与弹道飞行动画；
    /// 动画完成后必须调用 <see cref="CompletePendingWorldTurns"/> 推进怪物与环境回合。
    /// </summary>
    /// <param name="command">英雄要执行的指令。</param>
    /// <returns>若英雄成功消耗时间执行了本步行动则为 true。</returns>
    public bool BeginHeroAction(IGameCommand command)
    {
        if (State != SessionState.Playing) return false;
        if (HasPendingWorldTurns) CompletePendingWorldTurns();
        if (command is MoveToCommand route) return WalkTo(route.Target);
        long before = Actions;
        Scheduler.SubmitPlayerCommandOnly(command);
        return Actions != before;
    }

    /// <summary>
    /// 推进之前由 <see cref="BeginHeroAction"/> 挂起的怪物、Buff 与环境回合，直到下一次等待英雄输入或游戏结束。
    /// </summary>
    public void CompletePendingWorldTurns()
    {
        if (!HasPendingWorldTurns) return;
        var result = Scheduler.StepUntilPlayerTurn();
        while (result == TurnState.StepLimitReached) result = Scheduler.StepUntilPlayerTurn();
    }

    private bool WalkTo(GridPoint goal)
    {
        if (!Map.Contains(goal)) return false;
        long start = Actions;
        var level = Map;
        var route = AStarPathfinder.FindPath(Map, Hero.Position, goal,
            new(AvoidKnownTraps: !Hero.IsFlying, PassablePredicate: p => CanTraverse(Hero, p)));
        // 自动行走逐步提交移动（原版逻辑步入门格即同步开门），遇到新敌人或回合取消时中断。
        foreach (var cell in route)
        {
            if (Map != level || !Hero.IsFlying && Map[cell] == TerrainType.TrapVisible
                || !Execute(new MoveCommand(cell - Hero.Position)) || Hero.Position != cell || _heroTurnCancelled || State != SessionState.Playing
                || Mobs.Any(m => Hero.FieldOfView.Contains(m.Position))) return Actions > start;
        }
        return Actions > start;
    }

    internal double Act(IGameCommand command)
    {
        var from = Hero.Position;
        double cost = ActCommand(command);
        if (cost > 0)
            _heroJustMoved = command is MoveCommand or InteractCommand && Hero.Position != from;
        return cost;
    }

    private double ActCommand(IGameCommand command)
    {
        switch (command)
        {
            case WaitCommand: return 1;
            case SearchCommand:
                var checkedCells = new List<GridPoint>();
                var discoveredCells = new List<GridPoint>();
                foreach (var q in Hero.Position.Neighbors8())
                {
                    if (!Map.Contains(q) || !Hero.FieldOfView.Contains(q)) continue;
                    checkedCells.Add(q);
                    if (Map.RevealSecret(q)) discoveredCells.Add(q);
                }
                GameplayEvents.Publish(new SearchPerformedEvent(Hero.Position, checkedCells, discoveredCells));
                if (discoveredCells.Count > 0) GameplayEvents.Publish(new SecretsRevealedEvent(discoveredCells));
                return 2;
            case ConfirmStepCommand step when step.Target.ChebyshevDistance(Hero.Position) == 1 && Map.Contains(step.Target):
                if (CanJump(step.Target)) return Fall(step.Target) ? 1 : 0;
                if (NeedsTrapStepConfirmation(step.Target))
                    return TryStep(Hero, step.Target) ? 1 / Math.Max(0.1, Hero.Stats.GetFinal(BaseStatIds.MoveSpeed)) : 0;
                if (Map.ChestAt(step.Target) is { State: FacilityStates.Crystal } crystal)
                    return OpenChest(crystal, confirmed: true);
                return Map.LockAt(step.Target) is { Kind: RoomLockKind.Crystal } gate && Unlock(gate) ? 1 : 0;
            case MoveCommand move when move.Direction.ChebyshevDistance(default) == 1:
                return MoveOrAttack(Hero.Position + move.Direction);
            case MeleeAttackCommand attack when Map.BlockingActorAt(attack.Target) is Mob mob && CanMelee(Hero, mob):
                return Combat.Melee(Hero, mob);
            case InteractCommand exit when Map.IsExitLocked && exit.Target == Map.ExitPos &&
                Hero.Position.ChebyshevDistance(exit.Target) <= 1:
                return UnlockExit();
            case CloseCellBlockCommand close:
                return ToggleBlock(close.Target, open: false);
            case InteractCommand interact:
                if (Map.TryGetFacilityAt(interact.Target, out var facility) && facility.Def.IsInteractable
                    && Hero.Position.ChebyshevDistance(interact.Target) <= 1)
                {
                    if (!RequireHands()) return 0;
                    facility.BindSession(this);
                    GameplayEvents.Publish(new EntityInteractEvent(Hero.Id, facility.Id, facility.Def.Id, facility.Position));
                    var handlers = facility.Components.EffectiveComponents
                        .Select(kv => (Comp: Components.TryResolve(kv.Key, out var c) ? c as IFacilityInteractComponent : null, Cfg: kv.Value))
                        .Where(x => x.Comp != null).ToArray();
                    foreach (var (handler, p) in handlers) handler!.OnInteract(Hero, facility, p);
                    bool implicitPot = (facility.Def.Tags.Contains(DefTags.Alchemy) || facility.Def.Id == BaseFacilityIds.AlchemyPot)
                        && !facility.Components.EffectiveComponents.ContainsKey(ComponentIds.OpenAlchemyPot);
                    if (implicitPot) PresentationEvents.Publish(new AlchemyPotOpenedEvent(facility.Position, Hero.AlchemyEnergy));
                    if (handlers.Length > 0 || implicitPot) return 1;
                }
                return interact.Target == Hero.Position ? PickUp(null) : MoveOrAttack(interact.Target);
            case PickUpCommand pickup: return PickUp(pickup.ItemInstanceId);
            case UseItemCommand use: return Use(use.ItemInstanceId, null, null);
            case UseItemOnCommand use: return Use(use.ItemInstanceId, use.TargetItemInstanceId, use.ChoiceParam);
            case CraftAlchemyCommand craft: return Craft(craft);
            case EnergizeItemCommand energize: return Energize(energize.ItemInstanceId);
            case ReloadGunCommand reload: return Reload(reload.ItemInstanceId);
            case ShootGunCommand shoot: return Fire(shoot.ItemInstanceId, shoot.Target, gun: true);
            case ZapWandCommand zap: return Fire(zap.ItemInstanceId, zap.Target, gun: false);
            case ActivateArtifactCommand activate: return Activate(activate);
            case SwitchWeaponCommand: return RequireHands() && Hero.Inventory.SwitchWeapon() ? 1 : 0;
            case EquipItemToSlotCommand equip when Hero.Inventory.Find(equip.ItemInstanceId) is {} gear:
                return Equip(gear, equip.Slot);
            case EquipItemCommand equip when Hero.Inventory.Find(equip.ItemInstanceId) is {} gear:
                return Equip(gear, null);
            case UnequipItemCommand unequip when Hero.Inventory.Find(unequip.ItemInstanceId) is {} gear:
                return RequireHands() && Hero.Inventory.Unequip(gear) ? 1 : 0;
            case DropItemCommand drop when Hero.Inventory.Find(drop.ItemInstanceId) is {} item:
                if (!Hero.Inventory.CanDrop(item)) return 0;
                Hero.Inventory.Remove(item);
                Drop(item, Hero.Position);
                return 1;
            case ThrowItemCommand toss: return Throw(toss);
            case AscendCommand when Hero.Position == Map.EntrancePos && PreviousRegion is { } previous:
                return EnterFloor(Map.Depth - 1, descending: false, previous) ? 1 : 0;
            case DescendCommand when Hero.Position == Map.ExitPos && Map.IsExitLocked:
                return UnlockExit();
            case DescendCommand when Hero.Position == Map.ExitPos && !Map.IsExitLocked:
                if (IsFinalFloor) Finish(SessionState.Victory);
                else
                {
                    var next = Map.Depth < Region.MaxDepth ? Region : Database.Regions[Region.NextRegionId!];
                    if (!EnterFloor(Map.Depth + 1, descending: true, next)) return 0;
                }
                return 1;
            default: return 0;
        }
    }

    private double MoveOrAttack(GridPoint target)
    {
        if (Map.BlockingActorAt(target) is Mob enemy && CanMelee(Hero, enemy))
        {
            return Combat.Melee(Hero, enemy);
        }
        if (Map.Contains(target) && Map[target] == TerrainType.ClosedDoor && Map.BlockAt(target) != null)
            return ToggleBlock(target, open: true);
        if (Hero.Position.ChebyshevDistance(target) == 1 && Map.ChestAt(target) is {} chest)
            return OpenChest(chest);
        if (Hero.Position.ChebyshevDistance(target) == 1 && Map.LockAt(target) is {} gate)
            return gate.Kind != RoomLockKind.Crystal && Unlock(gate) ? 1 : 0;
        bool moved = TryStep(Hero, target);
        return moved ? 1 / Math.Max(0.1, Hero.Stats.GetFinal(BaseStatIds.MoveSpeed)) : 0;
    }

    /// <summary>攻击指示器仅允许选择当前视野内可直接近战的敌人。</summary>
    /// <param name="mob">当前楼层的候选目标。</param>
    /// <returns>该目标是否可由英雄直接攻击。</returns>
    public bool CanHeroAttack(Mob mob) => mob.IsAlive && mob.Faction == Faction.Enemy
        && Hero.FieldOfView.Contains(mob.Position) && Map.BlockingActorAt(mob.Position) == mob && CanMelee(Hero, mob);

    internal bool CanMelee(Character attacker, Character target) =>
        attacker.Position.ChebyshevDistance(target.Position) == 1;

    private bool IsMapBorder(GridPoint q) =>
        q.X <= 0 || q.Y <= 0 || q.X >= Map.Width - 1 || q.Y >= Map.Height - 1;

    /// <summary>结合角色移动内在能力（步行、飞行、游泳、水栖、穿墙与开门）判定目标地形格是否可通行。</summary>
    internal bool CanTraverse(Character actor, GridPoint q, bool allowClosedDoors = true)
    {
        if (!Map.Contains(q)) return false;
        var terrain = Map[q];
        if (terrain == TerrainType.ClosedDoor)
            return (allowClosedDoors && actor.CanOpenDoors && Map.CanOpenDoor(q))
                || (actor.IsPhasing && !IsMapBorder(q));
        if (terrain == TerrainType.Chasm)
            return actor.IsFlying && (actor != Hero || (!Map.IsExitLocked && Map.Depth < Region.MaxDepth));
        if (!Map.IsPassable(q))
            return actor.IsPhasing && !IsMapBorder(q);

        if (actor.IsAquatic && !actor.IsFlying)
            return terrain.IsWater();
        if (terrain.IsWater())
            return actor.CanWalk || actor.CanSwim || actor.IsFlying;
        return actor.CanWalk || actor.IsFlying;
    }

    /// <summary>校验英雄是否具备至少一只可用手部；不足时向表现层输出本地化提示。</summary>
    internal bool RequireHands(string failKey = "ui.action.no_hands")
    {
        if (Hero.Hands > 0) return true;
        PresentationEvents.Publish(new GameMessageEvent(Localization.T(failKey)));
        return false;
    }

    internal bool CanStep(Character actor, GridPoint q) => Map.Contains(q)
        && actor.Position.ChebyshevDistance(q) == 1
        && CanTraverse(actor, q)
        && Map.BlockingActorAt(q) == null;

    internal bool TryStep(Character actor, GridPoint q)
    {
        if (actor.HasTag(DefTags.Rooted) || actor.HasTag(DefTags.Roots))
            return false;

        if (actor.HasTag(DefTags.Vertigo) || actor.HasTag(DefTags.Confused))
        {
            var randomNeighbors = actor.Position.Neighbors8()
                .Where(p => CanStep(actor, p))
                .ToArray();
            if (randomNeighbors.Length == 0)
                return false;
            q = randomNeighbors[Random.NextInt(randomNeighbors.Length)];
        }

        if (!CanStep(actor, q)) return false;
        var from = actor.Position;
        TerrainType? stepTerrain = actor.IsFlying ? null : Map[q];
        var beforeMove = new MoveEvent(actor.Id, from, q, stepTerrain, EventPhases.Before);
        GameplayEvents.Publish(beforeMove);
        if (beforeMove.Cancelled || !actor.IsAlive) return false;
        if (beforeMove.To != q)
        {
            if (!CanStep(actor, beforeMove.To)) return false;
            q = beforeMove.To;
            stepTerrain = actor.IsFlying ? null : Map[q];
        }
        if (actor.CanOpenDoors) OpenDoorAt(q);
        if (!Map.TryMoveActor(actor, q)) return false;
        CloseEmptyDoor(from);
        if (actor is Mob mob && IsDoorAt(q)) mob.DoorAmbush = true;
        if (stepTerrain == TerrainType.HighGrass &&
            (!Map.TryGetFacilityAt(q, out var grass) || grass.Def.IsInteractable))
            TrampleHighGrass(q);
        actor.OnTerrain(Map[q]);
        GameplayEvents.Publish(new MoveEvent(actor.Id, from, q, stepTerrain, EventPhases.After));
        if (!actor.IsFlying && Map[q].IsTrap()) LandActor(actor);
        return true;
    }

    /// <summary>被拉拽或强制位移后的落格交互：开门、踩草、结算地形效果并触发脚下陷阱。</summary>
    /// <param name="actor">被位移的角色。</param>
    /// <param name="from">位移前坐标，用于关闭离开后的普通门。</param>
    /// <param name="to">位移后目标坐标。</param>
    internal void OnRelocated(Character actor, GridPoint from, GridPoint to)
    {
        if (actor.CanOpenDoors) OpenDoorAt(to);
        CloseEmptyDoor(from);
        if (!actor.IsFlying && Map[to] == TerrainType.HighGrass &&
            (!Map.TryGetFacilityAt(to, out var grass) || grass.Def.IsInteractable))
            TrampleHighGrass(to);
        actor.OnTerrain(Map[to]);
        if (!actor.IsFlying && Map[to].IsTrap())
        {
            if (actor == Hero) LandHero();
            else TriggerTrap(to);
        }
    }

    private void TrampleHighGrass(GridPoint q)
    {
        if (Map.TryGetFacilityAt(q, out var grass))
            Map.SetFacilityState(q, grass.State == FacilityStates.IntactAlt ? FacilityStates.TrampledAlt : FacilityStates.Trampled);
        else
            Map[q] = TerrainType.Grass;
        if (Random.Chance(Region.Extra[RegionKeys.GrassDropChance].GetDouble()))
        {
            foreach (var item in CreateLoot(Region.Extra[RegionKeys.GrassTableId].GetString()!))
            {
                if (Map.Feeling == LevelFeeling.Grass && item.Def.Id == BaseItemIds.Dewdrop && Random.Chance(0.5)) continue;
                Drop(item, q);
            }
        }
    }

    private bool IsDoorAt(GridPoint p) =>
        Map[p] is TerrainType.ClosedDoor or TerrainType.OpenDoor
        || (Map.TryGetFacilityAt(p, out var f) && f.Def.Tags.Contains(DefTags.Door));

    private void OpenDoorAt(GridPoint position)
    {
        if (!Map.CanOpenDoor(position)) return;
        if (!Map.SetFacilityState(position, FacilityStates.Open)) Map[position] = TerrainType.OpenDoor;
        GameplayEvents.Publish(new DoorOpenedEvent(position));
    }

    private void CloseEmptyDoor(GridPoint position)
    {
        if (Map[position] != TerrainType.OpenDoor || Map.BlockAt(position) != null || Map.BlockingActorAt(position) != null
            || Map.GroundItems.Any(g => g.Position == position)) return;
        if (!Map.SetFacilityState(position, FacilityStates.Closed)) Map[position] = TerrainType.ClosedDoor;
    }

    internal void AfterHeroAction()
    {
        Hero.RefreshVision();
        TickArmedBombs();
        CheckPatrol();
        GameplayEvents.Publish(new TurnAdvancedEvent(++Actions));
    }

    /// <summary>先确定目标地图与落点，再卸载当前层。缓存层沿用原区域、怪物和环境时钟。</summary>
    /// <param name="depth">绝对楼层编号。</param>
    /// <param name="descending">下行优先落在入口，上行优先落在出口。</param>
    /// <param name="region">跨区跳转指定的生成配置。</param>
    /// <param name="falling">从裂隙坠入时结算落地伤害。</param>
    /// <param name="well">断井只通向配对的坑房。</param>
    /// <returns>无可用落点时保留原层并返回 false。</returns>
    private bool EnterFloor(int depth, bool descending, RegionDef? region = null, bool falling = false, bool well = false)
    {
        _floors.TryGetValue(depth, out var floor);
        region = floor == null ? region ?? Region : Database.Regions[floor.Map.RegionId];
        var map = floor?.Map ?? _generators.Generate(region, depth, new SeededRandom(_seed), Database.Facilities,
            new RoomCatalog(Database, ScriptHost), Database.Traps);
        var stair = descending ? map.EntrancePos : map.ExitPos;
        if (falling && depth != region.BossDepth)
        {
            if (well && map.FallTarget is {} pit) stair = pit.Center;
            else
            {
                var candidates = map.ItemPlacementCandidates.Where(p => map.IsPassable(p)
                    && !map.Sealed(p) && !map[p].IsTrap() && map.BlockingActorAt(p) == null).ToArray();
                if (candidates.Length > 0) stair = candidates[Random.NextInt(candidates.Length)];
            }
        }
        var landing = FindLanding(map, stair);
        if (landing == null) return false;
        if (falling) GameplayEvents.Publish(new HeroFallingEvent());
        RunStats.DeepestFloor = Math.Max(RunStats.DeepestFloor, depth);
        if (_floor != null)
        {
            _floor.PausedAt = Scheduler.Time;
            foreach (var mob in Mobs) Scheduler.Remove(mob);
            foreach (var blob in _floor.Blobs.Values) Scheduler.Remove(blob);
            Map.RemoveActor(Hero);
        }
        Region = region;
        bool firstVisit = floor == null;
        if (floor == null)
        {
            _floor = new(map);
            _floors.Add(depth, _floor);
            Populate(landing.Value);
            BindFloorFacilities(map);
        }
        else
        {
            _floor = floor;
            // 冻结非活动楼层的剩余时间片；返回时将怪物、其 Buff 与环境 Blob 的下一动作整体平移到当前时钟。
            double delta = Scheduler.Time - floor.PausedAt;
            map.PatrolTime += delta;
            foreach (var mob in Mobs)
            {
                mob.Time += delta;
                foreach (var buff in mob.Buffs)
                    buff.Time += delta;
                Scheduler.Add(mob);
            }
            foreach (var blob in _floor.Blobs.Values)
            {
                blob.Time += delta;
                Scheduler.Add(blob);
            }
        }
        if (!Map.TryPlaceActor(Hero, FindLanding(map, landing.Value) ?? landing.Value))
            throw new InvalidOperationException("Stair landing is unavailable.");
        Hero.RefreshVision();
        Hero.RefreshWading();
        if (falling) ApplyFallDamage();
        if (Hero.IsAlive) GameplayEvents.Publish(new FloorChangedEvent(depth, descending, firstVisit));
        return true;
    }

    /// <summary>楼梯被占时寻找最近的无陷阱空格，不挪动缓存层的怪物。</summary>
    /// <param name="map">待进入的地图。</param>
    /// <param name="stair">首选落点。</param>
    /// <returns>安全落点，整层无空位时为空。</returns>
    private static GridPoint? FindLanding(LevelMap map, GridPoint stair)
    {
        bool Safe(GridPoint p) => map.Contains(p) && map.IsPassable(p) && !map[p].IsTrap()
            && (!map.Sealed(p) || map.FallTarget is {} pit && pit.Contains(stair) && pit.Contains(p))
            && map.BlockingActorAt(p) == null;
        if (Safe(stair)) return stair;
        return Enumerable.Range(0, map.Terrain.Count).Select(i => new GridPoint(i % map.Width, i / map.Width))
            .Where(Safe).OrderBy(p => Math.Abs(p.X - stair.X) + Math.Abs(p.Y - stair.Y))
            .Select(p => (GridPoint?)p).FirstOrDefault();
    }

    private void Populate(GridPoint landing)
    {
        int depth = Map.Depth;
        var positions = Map.MonsterSpawnCandidates.Where(p => p != landing).ToList();
        Random.Shuffle(positions);
        if (depth == Region.BossDepth && Region.BossMobId is {} boss)
            SpawnMob(boss, positions.First());
        else
        {
            var pool = Region.SpawnTable.Where(e => depth >= e.MinDepth && depth <= e.MaxDepth)
                .Select(e => (e.MobId, e.Weight)).ToArray();
            int count = Region.Extra[RegionKeys.MobCounts][depth - Region.MinDepth].GetInt32();
            if (Map.HasRoomSchedule && Region.Id == BaseRegionIds.Prison)
                PopulatePrison(positions, count);
            else
            {
                int population = Map.LargeFloor ? (int)Math.Ceiling(count * 1.33) : Scale(count);
                foreach (var q in positions.Take(population)) SpawnMob(Random.PickWeighted(pool), q);
                if (Map.HasRoomSchedule && depth > 1)
                {
                    Map.MobLimit = population;
                    Map.PatrolSites.AddRange(positions.Where(p => !Map.Rooms.Any(r => r.Contains(Map.EntrancePos) && r.Contains(p))));
                }
            }
            Map.PatrolTime = Scheduler.Time + Map.PatrolInterval;
        }
        if (FloorLootTable is {} loot)
        {
            var cells = Map.ItemPlacementCandidates.Where(p => p != landing).ToList();
            Random.Shuffle(cells);
            if (Map.ReservedRoomCells.Count > 0)
                cells = cells.OrderByDescending(Map.ReservedRoomCells.Contains)
                    .ThenByDescending(p => Map[p] == TerrainType.Pedestal).ToList();
            int budget = Region.Extra[RegionKeys.ItemCounts][depth - Region.MinDepth].GetInt32();
            int count = Map.LargeFloor ? budget + 2 : Scale(budget);
            if (Map.HasRoomSchedule) PlaceFloorLoot(cells, count, loot);
            else foreach (var q in cells.Take(count)) RollLoot(loot, q);
        }
        foreach (var (pos, mobId) in Map.RoomMobs) SpawnMob(mobId, pos);
        foreach (var drop in Map.RoomDrops) PlaceRoomLoot(drop);
        foreach (var pos in Map.GasCells) SeedBlob(BaseBlobIds.ToxicGas, pos, 30);
        if (!Map.HasRoomSchedule) PlaceGuaranteedAlchemyPot(depth);

        int Scale(int count) => (int)Math.Min(int.MaxValue, Math.Round(count * Map.PopulationMultiplier));
    }

    private void PlaceGuaranteedAlchemyPot(int depth)
    {
        if (Region.BossDepth is not int bossDepth || depth >= bossDepth || bossDepth <= Region.MinDepth + 1) return;
        int span = Math.Max(1, bossDepth - (Region.MinDepth + 1));
        int alchemyDepth = Region.MinDepth + 1 + (int)(unchecked((ulong)_seed) % (ulong)span);
        if (depth != alchemyDepth) return;
        if (Map.GetFacilitiesByDef(BaseFacilityIds.AlchemyPot).Count > 0) return;
        if (!Database.Facilities.TryGet(BaseFacilityIds.AlchemyPot, out var potDef)) return;

        // Pick a room interior tile that does not block stairs/doors and leaves at least two passable neighbors.
        var candidates = Map.Rooms
            .Where(r => !r.Contains(Map.EntrancePos) && !r.Contains(Map.ExitPos))
            .SelectMany(r => r.Points())
            .Concat(Map.ItemPlacementCandidates)
            .Distinct()
            .Where(p => !Map.ReservedRoomCells.Contains(p) && Map.IsPassable(p) && !Map.HasFacilityAt(p) && Map.BlockingActorAt(p) == null
                && (Map.ReservedRoomCells.Count == 0 || p.Neighbors8().All(n => Map.IsPassable(n)))
                && !Map[p].IsTrap() && p != Map.EntrancePos && p != Map.ExitPos
                && !p.Neighbors8().Any(IsDoorAt)
                && p.Neighbors4().Count(n => Map.IsPassable(n) && !IsDoorAt(n)) >= 2)
            .ToList();
        if (candidates.Count == 0) return;

        Random.Shuffle(candidates);
        var potPos = candidates[0];
        var pot = new FacilityInstance($"fac-alchemy-{depth}", potDef, potPos);
        if (!Map.AddFacility(pot)) return;
        pot.BindSession(this);
        Map.MonsterSpawnCandidates.Remove(potPos);
        Map.ItemPlacementCandidates.Remove(potPos);

        if (Database.Items.TryGet(BaseItemIds.EnergyCrystal, out _))
        {
            var crystalCells = potPos.Neighbors8().Where(n => Map.IsPassable(n) && !Map.HasFacilityAt(n)).ToArray();
            if (crystalCells.Length > 0)
                Drop(CreateItem(BaseItemIds.EnergyCrystal), crystalCells[0]);
        }
    }

    public Blob SeedBlob(string blobTypeId, GridPoint position, int amount)
    {
        if (!_floor.Blobs.TryGetValue(blobTypeId, out var blob))
        {
            blob = new Blob($"blob:{Map.Depth}:{blobTypeId}:{NextSerial()}", blobTypeId, this);
            _floor.Blobs[blobTypeId] = blob;
            double delay = Scheduler.CurrentPriority < blob.Priority ? Actor.Tick : 0.0;
            Scheduler.AddDelayed(blob, delay);
        }
        blob.Seed(Map, position, amount);
        return blob;
    }

    internal void OnFireCellEvolved(GridPoint p)
    {
        if (Map.BlockingActorAt(p) is Character actor)
        {
            actor.Damage(1 + Map.Depth / 5, "fire");
            if (actor.IsAlive && Database.Buffs.TryGet(BaseBuffIds.Burning, out _))
                actor.ApplyBuff(BaseBuffIds.Burning, 6);
        }

        // Burn flammable scrolls on the floor.
        var toBurn = Map.GroundItems.Where(g => g.Position == p).ToArray();
        foreach (var gi in toBurn)
        {
            if (!_ground.TryGetValue(gi.ItemInstanceId, out var item)) continue;
            if (item.Def.Category == ItemCategories.Scroll && !item.IsIdentified)
            {
                _ground.Remove(gi.ItemInstanceId);
                Map.GroundItems.Remove(gi);
            }
            else if (item.Def.Id == BaseItemIds.MysteryMeat && Database.Items.TryGet(BaseItemIds.ChargrilledMeat, out _))
            {
                int qty = item.Quantity;
                _ground.Remove(gi.ItemInstanceId);
                Map.GroundItems.Remove(gi);
                Drop(CreateItem(BaseItemIds.ChargrilledMeat, qty), p);
            }
        }
    }

    internal void OnFreezingCellEvolved(GridPoint p)
    {
        if (Map.BlockingActorAt(p) is Character actor)
        {
            if (actor.Buffs.FirstOrDefault(b => b.Def.Id == BaseBuffIds.Burning) is { } burn)
                actor.RemoveBuff(burn);

            if (Map[p].IsWater() || actor.HasTag(DefTags.Chilled))
            {
                if (Database.Buffs.TryGet(BaseBuffIds.Frozen, out _))
                    actor.ApplyBuff(BaseBuffIds.Frozen, 5);
            }
            else if (Database.Buffs.TryGet(BaseBuffIds.Chilled, out _))
            {
                actor.ApplyBuff(BaseBuffIds.Chilled, 6);
            }
        }

        var itemsAtCell = Map.GroundItems.Where(g => g.Position == p).ToArray();
        foreach (var gi in itemsAtCell)
        {
            if (!_ground.TryGetValue(gi.ItemInstanceId, out var item)) continue;
            if (item.Def.Id == BaseItemIds.MysteryMeat && Database.Items.TryGet(BaseItemIds.FrozenCarpaccio, out _))
            {
                int qty = item.Quantity;
                _ground.Remove(gi.ItemInstanceId);
                Map.GroundItems.Remove(gi);
                Drop(CreateItem(BaseItemIds.FrozenCarpaccio, qty), p);
            }
            else if (item.Def.Category == ItemCategories.Potion)
            {
                _ground.Remove(gi.ItemInstanceId);
                Map.GroundItems.Remove(gi);
                var ctx = new ItemUse(this, item, null, Map.BlockingActorAt(p) as Mob) { TargetPosition = p };
                bool visible = Hero.FieldOfView.Contains(p);
                if (RunItemHooks(ctx, BehaviorTriggers.Shatter) && visible) Identify(item);
                PresentationEvents.Publish(new SplashVisualEvent(p, "#88EEFF", 8));
                PresentationEvents.Publish(new ItemVisualActionEvent("env", item.Def.Id, "shatter", p, BaseSoundIds.Shatter));
            }
        }
    }

    internal void OnGasCellEvolved(string blobTypeId, GridPoint p, int volume)
    {
        if (blobTypeId == BaseBlobIds.Blizzard)
        {
            SeedBlob(BaseBlobIds.Freezing, p, Math.Max(2, volume / 2));
            return;
        }
        if (blobTypeId == BaseBlobIds.Inferno)
        {
            SeedBlob(BaseBlobIds.Fire, p, Math.Max(2, volume / 2));
            return;
        }

        if (Map.BlockingActorAt(p) is not Character actor || actor.IsBreathless) return;

        switch (blobTypeId)
        {
            case BaseBlobIds.ToxicGas:
                actor.Damage(1 + Map.Depth / 5, "toxic_gas");
                break;
            case BaseBlobIds.ParalyticGas:
                if (Database.Buffs.TryGet(BaseBuffIds.Paralysis, out _))
                    actor.ApplyBuff(BaseBuffIds.Paralysis, 4);
                break;
            case BaseBlobIds.ConfusionGas:
                if (Database.Buffs.TryGet(BaseBuffIds.Vertigo, out _))
                    actor.ApplyBuff(BaseBuffIds.Vertigo, 5);
                break;
        }
    }

    private void TickArmedBombs()
    {
        // 普通箱也是落点。先记录地面快照，避免炸开后散落的物品在同一回合重复计时。
        var armed = Map.GroundItems
            .Where(g => _ground.TryGetValue(g.ItemInstanceId, out var item) && item.FuseRemaining > 0)
            .ToArray();
        foreach (var chest in Map.GetFacilitiesByDef(BaseFacilityIds.Chest))
        {
            if (chest.Contents is not {} contents || !contents.Exists(i => i.FuseRemaining > 0)) continue;
            List<ItemInstance> expired = [];
            foreach (var item in contents)
                if (item.FuseRemaining > 0 && --item.FuseRemaining == 0) expired.Add(item);
            if (expired.Count == 0) continue;
            foreach (var item in expired) contents.Remove(item);
            EmptyChest(chest);
            foreach (var item in expired) DetonateBomb(item, chest.Position);
        }
        foreach (var gi in armed)
        {
            if (!_ground.TryGetValue(gi.ItemInstanceId, out var bomb)) continue;
            bomb.FuseRemaining--;
            if (bomb.FuseRemaining <= 0)
            {
                _ground.Remove(gi.ItemInstanceId);
                Map.GroundItems.Remove(gi);
                DetonateBomb(bomb, gi.Position);
            }
        }
    }

    private void DetonateBomb(ItemInstance bomb, GridPoint center)
    {
        string kind = bomb.Def.Id switch
        {
            BaseItemIds.Firebomb => "firebomb",
            BaseItemIds.FrostBomb => "frost_bomb",
            _ => "bomb"
        };

        // Vanilla bomb destroys adjacent doors/barricades and deals 3x3 blast damage.
        foreach (var cell in center.Neighbors8().Prepend(center))
        {
            if (!Map.Contains(cell)) continue;
            if (Map.LockAt(cell) == null && Map.BlockAt(cell) == null && Map[cell] is TerrainType.ClosedDoor or TerrainType.Barricade)
            {
                if (Map.TryGetFacilityAt(cell, out var fac) && fac.Def.Tags.Contains(DefTags.Door))
                    Map.SetFacilityState(cell, FacilityStates.Open);
                Map[cell] = TerrainType.Floor;
            }
            if (Map.BlockingActorAt(cell) is Character actor)
            {
                int dmg = Random.NextInt(4 + Map.Depth, 10 + Map.Depth * 2);
                actor.Damage(dmg, "blast");
            }
        }

        if (kind == "firebomb")
        {
            foreach (var cell in center.Neighbors8().Prepend(center).Where(Map.Contains))
                SeedBlob(BaseBlobIds.Fire, cell, 6);
        }
        else if (kind == "frost_bomb")
        {
            foreach (var cell in center.Neighbors8().Prepend(center).Where(Map.Contains))
                SeedBlob(BaseBlobIds.Freezing, cell, 6);
        }

        foreach (var cell in center.Neighbors8().Prepend(center).Where(Map.Contains))
        {
            if (Map.TrapAt(cell) is { IsActive: true } trap && Database.Traps.TryGet(trap.TrapId, out var trapDef) && trapDef.IsHazard)
                TriggerTrap(cell, TrapTriggerKinds.Blast);
        }

        PresentationEvents.Publish(new ExplosionVisualEvent(center, 1, kind));
    }

    /// <summary>推进待返航回旋镖倒计时；归零时飞回投出时的 ReturnPos：玩家在原位免费接住，敌人在原位则触发返航一击（免贴脸惩罚），否则落地并检查原位陷阱。</summary>
    private void TickPendingBoomerangs(double elapsed)
    {
        if (_floor.PendingBoomerangs.Count == 0) return;
        for (int i = _floor.PendingBoomerangs.Count - 1; i >= 0; i--)
        {
            var entry = _floor.PendingBoomerangs[i];
            double next = entry.TurnsLeft - elapsed;
            if (next > 1e-9)
            {
                _floor.PendingBoomerangs[i] = entry with { TurnsLeft = next };
                continue;
            }

            _floor.PendingBoomerangs.RemoveAt(i);
            PresentationEvents.Publish(new ProjectileFiredEvent(
                Hero.Id, entry.Item.Def.Id, entry.From, entry.ReturnPos, ProjectileKinds.ThrowReturn, entry.Item.Def.Projectile));

            if (Hero.Position == entry.ReturnPos)
            {
                if (!Hero.Inventory.Add(entry.Item))
                    Drop(entry.Item, entry.ReturnPos);
            }
            else if (Map.BlockingActorAt(entry.ReturnPos) is Mob { IsAlive: true } returnMob)
            {
                var context = new ItemUse(this, entry.Item, null, returnMob)
                {
                    TargetPosition = entry.ReturnPos,
                    IsCircleBackHit = true
                };
                RunItemHooks(context, BehaviorTriggers.ThrowHit);
                if (context.ProjectileHit && entry.Item.IsMissile &&
                    (entry.Item.Durability -= entry.Item.DurabilityPerUse) <= 0.001f)
                {
                    PresentationEvents.Publish(new ItemVisualActionEvent(
                        Hero.Id, entry.Item.Def.Id, ItemActionKinds.Shatter, entry.ReturnPos, BaseSoundIds.Shatter));
                }
                else
                {
                    Drop(entry.Item, entry.ReturnPos);
                    TryTriggerTrapByThrow(entry.ReturnPos);
                }
            }
            else
            {
                Drop(entry.Item, entry.ReturnPos);
                TryTriggerTrapByThrow(entry.ReturnPos);
            }
        }
    }

    internal void BindFloorFacilities(LevelMap map, bool restoreMode = false)
    {
        foreach (var fac in map.Facilities)
            fac.BindSession(this, restoreMode);
    }

    internal Mob SpawnMob(string id, GridPoint position)
    {
        var mob = new Mob(this, Database.Mobs[id], $"mob-{++_serial:D8}");
        if (!Map.TryPlaceActor(mob, position)) throw new InvalidOperationException("Mob spawn cell is occupied.");
        _floor.Mobs.Add(mob);
        Scheduler.Add(mob);
        return mob;
    }

    internal void OnDeath(Character character)
    {
        foreach (var buff in character.Buffs.ToArray())
            buff.Detach();
        character.Components.UnbindScope();
        if (character is not Mob mob) { Finish(SessionState.GameOver); return; }
        if (mob.Faction == Faction.Enemy) RunStats.EnemiesSlain++;
        if (mob.Def.Tags.Contains(DefTags.Boss) || string.Equals(mob.Def.Id, Region.BossMobId, StringComparison.Ordinal))
            RunStats.BossesSlain++;
        GameplayEvents.Publish(new MobKilledEvent(mob.Def.Id, mob.Position, mob.Id, Hero?.Id));
        foreach (var (comp, cfg) in mob.OrderedTurnComponents()) comp.OnDeath(mob, cfg);
        if (mob.GivesRewards)
        {
            if (Hero != null && Hero.Level <= (mob.Def.MaxExperienceLevel ?? int.MaxValue)) Hero.GainExperience(mob.Def.Experience);
            if (mob.Def.LootTableId is {} loot) RollLoot(loot, mob.Position);
        }
        if (mob.CarriedLoot != null)
            foreach (var item in mob.CarriedLoot) Drop(item, mob.Position);
        foreach (var stuck in mob.AttachedMissiles)
            Drop(stuck, mob.Position);
        mob.AttachedMissiles.Clear();
        Scheduler.Remove(mob);
        Map.RemoveActor(mob);
        _floor.Mobs.Remove(mob);
    }

    /// <summary>日志只列出已访问的特殊楼层，直接读取各层存档，避免日志滚动后丢失地标。</summary>
    public IEnumerable<(int Depth, LevelFeeling Feeling)> VisitedFeelings =>
        _floors.Values.Where(f => f.Map.Feeling != LevelFeeling.None).OrderBy(f => f.Map.Depth)
            .Select(f => (f.Map.Depth, f.Map.Feeling));

    public IReadOnlyDictionary<int, double> GetFloorExploreRatios()
    {
        var ratios = new Dictionary<int, double>(_floors.Count);
        foreach (var (depth, floor) in _floors)
        {
            var map = floor.Map;
            int passable = 0;
            int explored = 0;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    var p = new GridPoint(x, y);
                    if (!map.IsPassable(p) && !map.CanOpenDoor(p)) continue;
                    passable++;
                    if (map.Explored[y * map.Width + x]) explored++;
                }
            ratios[depth] = passable == 0 ? 0.0 : Math.Clamp((double)explored / passable, 0.0, 1.0);
        }
        return ratios;
    }

    internal void RecordHeroDeathCause(string cause, Character? source)
    {
        if (source is Mob killer)
        {
            RunStats.DeathCauseId = killer.Def.Id;
            RunStats.DeathCauseKind = "mob";
            return;
        }
        if (Database.Buffs.TryGet(cause, out _))
        {
            RunStats.DeathCauseId = cause;
            RunStats.DeathCauseKind = "buff";
            return;
        }
        RunStats.DeathCauseId = string.IsNullOrWhiteSpace(cause) ? null : cause;
        RunStats.DeathCauseKind = RunStats.DeathCauseId == null ? null : "cause";
    }

    private void Finish(SessionState state)
    {
        if (State != SessionState.Playing) return;
        State = state;
        if (state == SessionState.Victory)
        {
            RunStats.DeathCauseId = "victory";
            RunStats.DeathCauseKind = "victory";
        }
        Scheduler.EndGame();
        GameplayEvents.Publish(new GameStateChangedEvent(nameof(SessionState.Playing), state.ToString()));
    }
}
