using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.Rendering;

namespace HelveticRollsPixelDungeon.Input;

/// <summary>
/// 桌面键鼠输入控制器，支持自定义键位、方向/等待/搜索长按与鼠标 A* 寻路。
/// </summary>
public partial class DungeonInputController : Node
{
    private const float DragThresholdPx = 8f;
    private const double MoveHoldInitialDelay = 0.25;
    private const double MoveHoldRepeatInterval = 0.10;
    private const double ActionLongPressSeconds = 0.45;
    private const double RestTickInterval = 0.075;
    private const double RestWarmupSeconds = 0.30;
    private const double RestFastTurnsPerSecond = 120.0;
    private const double AutoExploreStepInterval = 0.055;

    private enum PendingWalkAction
    {
        None,
        Move,
        AttackMob,
        PickUp,
        Stairs,
        InteractFacility,
        ConfirmTrapStep
    }

    private PendingWalkAction _pendingAction;
    private GridPoint? _walkGoal;
    private string? _pendingAttackMobId;
    private int _walkLastHp;
    private HashSet<string> _knownVisibleEnemyIds = new(StringComparer.Ordinal);
    private GameSession? _trackedSession;
    private int _trackedDepth = -1;
    private double _walkStepTimer;

    private string? _heldMoveAction;
    private GridPoint _heldMoveDir;
    private double _heldMoveTimer;
    private bool _advancingFromTurnComplete;

    private bool _waitKeyHeld;
    private double _waitKeyHoldTime;
    private bool _waitKeyTriggeredRest;

    private bool _searchKeyHeld;
    private double _searchKeyHoldTime;
    private bool _searchKeyTriggeredDirect;

    private double _restTickTimer;
    private double _restElapsed;
    private double _restFastBudget;
    private int _restLastHp;
    private bool _restStartedBelowFullHp;
    private HungerStage _restLastHungerStage;
    private MouseButton? _interruptButton;

    private double _exploreStepTimer;
    private int _exploreLastHp;
    private HungerStage _exploreLastHungerStage;
    private readonly HashSet<GridPoint> _exploreKnownTraps = [];
    private readonly HashSet<GridPoint> _exploreVisited = [];
    private readonly HashSet<GridPoint> _exploreIgnoredItems = [];


    private bool _leftButtonDown;
    private bool _leftDragging;
    private Vector2 _leftDownPos;
    private bool _rightOrMidDragging;
    private readonly Dictionary<int, Vector2> _touches = [];
    private float _pinchDistance;
    private bool _pinching;
    private double _touchHold;

    /// <summary>切后台时可能收不到抬手事件，清除手势以免恢复后误触。</summary>
    public void ResetTouch()
    {
        _touches.Clear();
        _pinching = _leftButtonDown = _leftDragging = false;
        _interruptButton = null;
    }

    /// <summary>单指沿用 Godot 合成鼠标事件。第二指按下后取消待处理的点击，直到所有手指离开。</summary>
    /// <param name="ev">进入 GUI 分发前的指针事件。</param>
    private void TrackTouch(InputEvent ev)
    {
        if (ev is InputEventScreenTouch touch)
        {
            if (touch.Pressed && !touch.Canceled) _touches[touch.Index] = touch.Position;
            else _touches.Remove(touch.Index);
            if (touch.Canceled) _leftButtonDown = false;
            if (_touches.Count == 0) _pinching = false;
            if (_touches.Count != 2 || IsUiBlocking || !_leftButtonDown && !_pinching) return;
            _pinching = true;
            _leftButtonDown = false;
            _pinchDistance = _touches.Values.First().DistanceTo(_touches.Values.Last());
        }
        else if (ev is InputEventScreenDrag drag && _touches.ContainsKey(drag.Index))
        {
            _touches[drag.Index] = drag.Position;
            if (!_pinching || _touches.Count != 2 || IsUiBlocking) return;
            float distance = _touches.Values.First().DistanceTo(_touches.Values.Last());
            if (Math.Abs(distance - _pinchDistance) < Math.Max(24, _pinchDistance * 0.18f)) return;
            Camera?.AdjustZoom(distance - _pinchDistance);
            _pinchDistance = distance;
        }
    }

    public GameSession? Session { get; set; }
    public DungeonRenderer? Renderer { get; set; }
    public DungeonCamera? Camera { get; set; }

    public event Action? InventoryToggleRequested;
    public event Action? HeroInfoToggleRequested;
    public event Action? JournalToggleRequested;
    public event Action? PauseMenuToggleRequested;
    public event Action? ShortWaitRequested;
    public event Action? SearchButtonRequested;
    public event Action? DirectSearchRequested;
    public event Action<GridPoint>? CellExamined;
    public event Action<string, string?, Action>? StepConfirmationRequested;
    public event Action<string>? DoorMessage;
    public event Action? ExamineCancelled;
    public event Action<GridPoint>? CellTargeted;
    public event Action? TargetCancelled;
    public event Action<int>? QuickSlotRequested;
    public event Action<ItemInstance, GridPoint>? ItemPickedUp;
    public event Action? CommandExecuted;
    public event Action<bool>? RestingChanged;
    public event Action<string>? RestingMessage;
    public event Action<string>? AutoExploreMessage;

    public bool IsUiBlocking { get; set; }
    public bool IsAnimationBlocking { get; set; }
    public bool IsExamineMode { get; set; }
    public bool IsTargetMode { get; set; }
    public bool IsResting { get; private set; }
    public bool IsAutoExploring { get; private set; }
    public bool IsBusy => IsResting || IsAutoExploring || _pendingAction != PendingWalkAction.None;

    public void CancelAutoWalk()
    {
        _pendingAction = PendingWalkAction.None;
        _walkGoal = null;
        _pendingAttackMobId = null;
    }

    public void ClearHeldInputs()
    {
        _heldMoveAction = null;
        _heldMoveDir = default;
        _waitKeyHeld = false;
        _waitKeyTriggeredRest = false;
        _searchKeyHeld = false;
        _searchKeyTriggeredDirect = false;
        StopResting();
        StopAutoExplore();
    }

    public bool StartResting()
    {
        if (Session == null || Session.State != SessionState.Playing || IsUiBlocking) return false;
        if (IsResting) return true;

        var hero = Session.Hero;
        if (HasVisibleEnemy())
            return false;

        if (hero.HungerStage == HungerStage.Starving)
        {
            RestingMessage?.Invoke("ui.rest.interrupted_starving");
            return false;
        }

        CancelAutoWalk();
        StopAutoExplore();
        ExamineCancelled?.Invoke();
        IsResting = true;
        _restLastHp = hero.Hp;
        _restStartedBelowFullHp = hero.Hp < hero.MaxHp;
        _restLastHungerStage = hero.HungerStage;
        _restTickTimer = 0;
        _restElapsed = 0;
        _restFastBudget = 0;
        RestingChanged?.Invoke(true);
        ProcessResting(0);
        return true;
    }

    public bool StartAutoExplore()
    {
        if (Session == null || Session.State != SessionState.Playing || IsUiBlocking) return false;
        if (IsAutoExploring)
        {
            StopAutoExplore();
            return false;
        }

        if (HasVisibleEnemy())
        {
            AutoExploreMessage?.Invoke("ui.auto_explore.blocked_enemy");
            return false;
        }

        CancelAutoWalk();
        StopResting();
        ExamineCancelled?.Invoke();

        var hero = Session.Hero;
        _exploreLastHp = hero.Hp;
        _exploreLastHungerStage = hero.HungerStage;
        _exploreKnownTraps.Clear();
        foreach (var p in Session.Map.Traps)
        {
            if (Session.Map[p] == TerrainType.TrapVisible && Session.Map.Explored[Session.Map.Index(p)])
                _exploreKnownTraps.Add(p);
        }
        _exploreVisited.Clear();
        _exploreIgnoredItems.Clear();
        _exploreStepTimer = 0;
        IsAutoExploring = true;
        ProcessAutoExplore(0);
        return true;
    }

    public void StopAutoExplore(string? messageKey = null)
    {
        if (!IsAutoExploring) return;
        IsAutoExploring = false;
        if (!string.IsNullOrEmpty(messageKey))
            AutoExploreMessage?.Invoke(messageKey);
    }

    public void StopResting(string? messageKey = null)
    {
        if (!IsResting) return;
        IsResting = false;
        RestingChanged?.Invoke(false);
        if (!string.IsNullOrEmpty(messageKey))
            RestingMessage?.Invoke(messageKey);
    }

    public override void _Process(double delta)
    {
        if (_leftButtonDown && !_leftDragging && _touches.Count == 1 && !_pinching &&
            !IsUiBlocking && !IsAnimationBlocking && !IsTargetMode && Renderer != null &&
            Session?.State == SessionState.Playing && (_touchHold += delta) >= ActionLongPressSeconds)
        {
            _leftButtonDown = false;
            CellExamined?.Invoke(Renderer.WorldToGrid(Renderer.GetGlobalMousePosition()));
        }
        if (IsUiBlocking || Session == null || Session.State != SessionState.Playing)
        {
            _heldMoveAction = null;
            _heldMoveDir = default;
            _waitKeyHeld = false;
            _searchKeyHeld = false;
            if (IsResting) StopResting();
            if (IsAutoExploring) StopAutoExplore();
            return;
        }

        var kb = GameApp.Instance.Settings.KeyBindings;

        if (_waitKeyHeld)
        {
            if (!kb.IsActionHeld("wait"))
            {
                _waitKeyHeld = false;
                if (!_waitKeyTriggeredRest && !IsResting)
                    ShortWaitRequested?.Invoke();
                _waitKeyTriggeredRest = false;
            }
            else if (!_waitKeyTriggeredRest)
            {
                _waitKeyHoldTime += delta;
                if (_waitKeyHoldTime >= ActionLongPressSeconds)
                {
                    _waitKeyTriggeredRest = true;
                    if (StartResting()) return;
                }
            }
        }

        if (_searchKeyHeld)
        {
            if (!kb.IsActionHeld("search"))
            {
                _searchKeyHeld = false;
                if (!_searchKeyTriggeredDirect)
                    SearchButtonRequested?.Invoke();
                _searchKeyTriggeredDirect = false;
            }
            else if (!_searchKeyTriggeredDirect)
            {
                _searchKeyHoldTime += delta;
                if (_searchKeyHoldTime >= ActionLongPressSeconds)
                {
                    _searchKeyTriggeredDirect = true;
                    DirectSearchRequested?.Invoke();
                }
            }
        }

        if (_heldMoveAction != null && _heldMoveDir != default)
        {
            if (!kb.IsActionHeld(_heldMoveAction))
            {
                _heldMoveAction = null;
                _heldMoveDir = default;
            }
            else if (_heldMoveTimer > 0)
            {
                _heldMoveTimer -= delta;
            }
        }

        if (IsAnimationBlocking || Session.HasPendingWorldTurns)
            return;

        if (IsResting)
        {
            ProcessResting(delta);
            return;
        }

        if (IsAutoExploring)
        {
            ProcessAutoExplore(delta);
            return;
        }

        if (_heldMoveAction != null && _heldMoveDir != default && _heldMoveTimer <= 0)
        {
            _heldMoveTimer = MoveHoldRepeatInterval;
            ExecuteAndNotify(new MoveCommand(_heldMoveDir));
        }

        if (_pendingAction != PendingWalkAction.None)
        {
            _walkStepTimer -= delta;
            if (_walkStepTimer > 0) return;
            _walkStepTimer = 0.085;
            ProcessAutoWalkStep();
        }
    }

    private void ProcessAutoWalkStep()
    {
        if (Session == null)
        {
            CancelAutoWalk();
            return;
        }

        var map = Session.Map;
        var hero = Session.Hero;

        if (hero.Hp < _walkLastHp || CheckSpottedNewEnemyAndUpdate())
        {
            CancelAutoWalk();
            return;
        }

        switch (_pendingAction)
        {
            case PendingWalkAction.AttackMob:
            {
                var mob = !string.IsNullOrEmpty(_pendingAttackMobId)
                    ? Session.Mobs.FirstOrDefault(m => m.Id == _pendingAttackMobId && m.IsAlive)
                    : null;
                if (mob == null || !hero.FieldOfView.Contains(mob.Position))
                {
                    CancelAutoWalk();
                    return;
                }
                if (hero.Position.ChebyshevDistance(mob.Position) == 1)
                {
                    CancelAutoWalk();
                    ExecuteAndNotify(new MeleeAttackCommand(mob.Position));
                    return;
                }
                var route = AStarPathfinder.FindPathToAdjacent(map, hero.Position, mob.Position, new(AvoidKnownTraps: true, AvoidActors: true));
                if (route.Count == 0 || !StepHeroToward(route[0]))
                {
                    CancelAutoWalk();
                    return;
                }
                if (Session.HasPendingWorldTurns) return;
                if (hero.Hp < _walkLastHp || CheckSpottedNewEnemyAndUpdate())
                {
                    CancelAutoWalk();
                    return;
                }
                _walkLastHp = hero.Hp;
                return;
            }
            case PendingWalkAction.InteractFacility:
            {
                if (_walkGoal is not { } facPos || !CanInteractAt(map, facPos))
                {
                    CancelAutoWalk();
                    return;
                }
                if (hero.Position.ChebyshevDistance(facPos) == 1)
                {
                    CancelAutoWalk();
                    ExecuteAndNotify(new InteractCommand(facPos));
                    return;
                }
                var route = AStarPathfinder.FindPathToAdjacent(map, hero.Position, facPos, new(AvoidKnownTraps: !hero.IsLevitating, AvoidActors: true));
                if (route.Count == 0 || !StepHeroToward(route[0]))
                {
                    CancelAutoWalk();
                    return;
                }
                if (Session.HasPendingWorldTurns) return;
                if (hero.Hp < _walkLastHp || CheckSpottedNewEnemyAndUpdate())
                {
                    CancelAutoWalk();
                    return;
                }
                _walkLastHp = hero.Hp;
                return;
            }
            case PendingWalkAction.ConfirmTrapStep:
            {
                if (_walkGoal is not { } trapPos || !Session.NeedsTrapStepConfirmation(trapPos))
                {
                    CancelAutoWalk();
                    return;
                }
                if (hero.Position.ChebyshevDistance(trapPos) == 1)
                {
                    CancelAutoWalk();
                    ExecuteAndNotify(new MoveCommand(trapPos - hero.Position));
                    return;
                }
                var route = AStarPathfinder.FindPathToAdjacent(map, hero.Position, trapPos, new(AvoidKnownTraps: true, AvoidActors: true));
                if (route.Count == 0 || !StepHeroToward(route[0]))
                {
                    CancelAutoWalk();
                    return;
                }
                if (Session.HasPendingWorldTurns) return;
                if (hero.Position.ChebyshevDistance(trapPos) == 1)
                {
                    CancelAutoWalk();
                    ExecuteAndNotify(new MoveCommand(trapPos - hero.Position));
                    return;
                }
                if (hero.Hp < _walkLastHp || CheckSpottedNewEnemyAndUpdate())
                {
                    CancelAutoWalk();
                    return;
                }
                _walkLastHp = hero.Hp;
                return;
            }
            case PendingWalkAction.Move:
            case PendingWalkAction.PickUp:
            case PendingWalkAction.Stairs:
            {
                if (_walkGoal is not { } goal)
                {
                    CancelAutoWalk();
                    return;
                }
                if (hero.Position == goal)
                {
                    CompleteArrivalAction(goal);
                    return;
                }
                var route = AStarPathfinder.FindPath(map, hero.Position, goal, new(AvoidKnownTraps: !hero.IsLevitating, AvoidActors: true));
                if (route.Count == 0 || !StepHeroToward(route[0]))
                {
                    CancelAutoWalk();
                    return;
                }
                if (Session.HasPendingWorldTurns) return;
                if (hero.Position == goal)
                {
                    CompleteArrivalAction(goal);
                    return;
                }
                if (hero.Hp < _walkLastHp || CheckSpottedNewEnemyAndUpdate())
                {
                    CancelAutoWalk();
                    return;
                }
                _walkLastHp = hero.Hp;
                return;
            }
            default:
                CancelAutoWalk();
                return;
        }
    }

    private bool StepHeroToward(GridPoint nextStep)
    {
        if (Session == null) return false;
        var deltaGrid = nextStep - Session.Hero.Position;
        return deltaGrid.ChebyshevDistance(default) == 1 && ExecuteAndNotify(new MoveCommand(deltaGrid))
            && Session.Hero.Position == nextStep;
    }

    private void CompleteArrivalAction(GridPoint goal)
    {
        var action = _pendingAction;
        int prevHp = _walkLastHp;
        CancelAutoWalk();
        if (Session == null) return;

        bool spottedNew = CheckSpottedNewEnemyAndUpdate();
        if (spottedNew || Session.Hero.Hp < prevHp || HasVisibleEnemy())
            return;

        if (action == PendingWalkAction.PickUp)
            TryPickUpAtHero(goal);
        else if (action == PendingWalkAction.Stairs)
            TryUseStairsAt(Session.Map, goal);
    }

    private void ProcessResting(double delta)
    {
        if (Session == null)
        {
            StopResting();
            return;
        }

        var hero = Session.Hero;
        bool Interrupted()
        {
            if (hero.HungerStage > _restLastHungerStage)
                StopResting(hero.HungerStage == HungerStage.Starving ? "ui.rest.interrupted_starving" : null);
            else if (hero.Hp < _restLastHp || (_restStartedBelowFullHp && hero.Hp >= hero.MaxHp) || HasVisibleEnemy())
                StopResting();
            _restLastHp = hero.Hp;
            _restLastHungerStage = hero.HungerStage;
            return !IsResting;
        }

        if (Interrupted()) return;

        // 严格对齐原版节奏：短暂起手 0.3s 后进入每帧多回合高速睡眠，任一打断事件立即醒来。
        _restElapsed += delta;
        int stepsToRun = 0;
        if (_restElapsed < RestWarmupSeconds)
        {
            _restTickTimer -= delta;
            if (_restTickTimer <= 0)
            {
                _restTickTimer = RestTickInterval;
                stepsToRun = 1;
            }
        }
        else
        {
            _restFastBudget += delta * RestFastTurnsPerSecond;
            stepsToRun = Math.Clamp((int)_restFastBudget, 0, 8);
            if (stepsToRun > 0)
                _restFastBudget -= stepsToRun;
        }

        if (stepsToRun <= 0) return;

        bool executedAny = false;
        for (int i = 0; i < stepsToRun && IsResting; i++)
        {
            if (!Session.Execute(new WaitCommand()))
            {
                StopResting();
                break;
            }
            executedAny = true;
            if (Interrupted()) break;
        }

        if (executedAny)
            NotifyBatchExecuted();
    }

    private void ProcessAutoExplore(double delta)
    {
        if (Session == null || Session.State != SessionState.Playing)
        {
            StopAutoExplore();
            return;
        }

        var hero = Session.Hero;
        if (CheckAutoExploreInterrupted()) return;

        _exploreStepTimer -= delta;
        if (_exploreStepTimer > 0) return;
        _exploreStepTimer = AutoExploreStepInterval;

        if (TryHandleGroundItemOnHero()) return;
        if (!IsAutoExploring) return;

        _exploreVisited.Add(hero.Position);
        bool bagFull = hero.Inventory.Backpack.FreeSlots == 0 && !HasCollectibleExploredGroundItem();
        var plan = AutoExplorer.ComputeNextStep(Session.Map, hero.Position, bagFull, _exploreVisited, _exploreIgnoredItems);
        if (plan == null || plan.TargetKind == AutoExploreTargetKind.None)
        {
            StopAutoExplore("ui.auto_explore.complete");
            return;
        }

        if (plan.NextStep == hero.Position && plan.TargetKind == AutoExploreTargetKind.GroundItem)
        {
            TryHandleGroundItemOnHero();
            return;
        }

        var deltaGrid = plan.NextStep - hero.Position;
        if (deltaGrid.ChebyshevDistance(default) != 1 || !ExecuteAndNotify(new MoveCommand(deltaGrid)))
        {
            StopAutoExplore();
            return;
        }

        if (Session.HasPendingWorldTurns) return;
        if (Session.State != SessionState.Playing)
        {
            StopAutoExplore();
            return;
        }

        if (CheckAutoExploreInterrupted()) return;
        TryHandleGroundItemOnHero();
    }

    private bool CheckAutoExploreInterrupted()
    {
        if (Session == null)
        {
            StopAutoExplore();
            return true;
        }

        var hero = Session.Hero;
        if (HasVisibleEnemy())
        {
            StopAutoExplore("ui.auto_explore.blocked_enemy");
            return true;
        }
        if (hero.Hp < _exploreLastHp)
        {
            _exploreLastHp = hero.Hp;
            StopAutoExplore();
            return true;
        }
        if (hero.HungerStage > _exploreLastHungerStage)
        {
            _exploreLastHungerStage = hero.HungerStage;
            StopAutoExplore(hero.HungerStage == HungerStage.Starving ? "ui.rest.interrupted_starving" : null);
            return true;
        }

        bool spottedNewTrap = false;
        foreach (var pos in hero.FieldOfView)
        {
            if (Session.Map[pos] == TerrainType.TrapVisible && _exploreKnownTraps.Add(pos))
                spottedNewTrap = true;
        }
        if (spottedNewTrap)
        {
            StopAutoExplore("ui.auto_explore.interrupted_trap");
            return true;
        }

        _exploreLastHp = hero.Hp;
        _exploreLastHungerStage = hero.HungerStage;
        return false;
    }

    private bool TryHandleGroundItemOnHero()
    {
        if (Session == null) return false;
        var pos = Session.Hero.Position;
        if (_exploreIgnoredItems.Contains(pos)) return false;
        if (!Session.Map.GroundItems.Any(g => g.Position == pos)) return false;

        if (!TryPickUpAtHero(pos))
        {
            _exploreIgnoredItems.Add(pos);
            StopAutoExplore("ui.auto_explore.inventory_full");
            return true;
        }
        return false;
    }

    private bool HasCollectibleExploredGroundItem()
    {
        if (Session == null) return false;
        var hero = Session.Hero;
        foreach (var ground in Session.Map.GroundItems)
        {
            if (_exploreIgnoredItems.Contains(ground.Position)) continue;
            if (!Session.Map.Explored[Session.Map.Index(ground.Position)]) continue;
            var item = Session.GroundItem(ground.ItemInstanceId);
            if (hero.Inventory.CanAdd(item))
                return true;
        }
        return false;
    }

    private void NotifyBatchExecuted()
    {
        if (Session == null) return;
        Renderer?.RefreshDynamicState();
        Camera?.UpdateHeroPosition(DungeonRenderer.GridToWorldCenter(Session.Hero.Position));
        CommandExecuted?.Invoke();
    }

    /// <summary>
    /// 在 HUD 和动画锁处理输入前中断连续行动，避免回合结束时同帧续走。
    /// 同时消费对应的鼠标释放事件，防止这次点击又触发新指令。
    /// </summary>
    /// <param name="event">当前输入事件。</param>
    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventScreenTouch or InputEventScreenDrag) TrackTouch(@event);
        if (@event is InputEventMouseButton mouse)
        {
            if (!mouse.Pressed && mouse.ButtonIndex == _interruptButton)
            {
                _interruptButton = null;
                GetViewport().SetInputAsHandled();
                return;
            }
            if (!IsBusy || !mouse.Pressed) return;
            if (!IsResting && mouse.ButtonIndex is not (MouseButton.Left or MouseButton.Right or MouseButton.Middle))
                return;
            _interruptButton = mouse.ButtonIndex;
        }
        else if (!IsBusy || @event is not InputEventKey { Pressed: true, Echo: false })
            return;

        CancelAutoWalk();
        ClearHeldInputs();
        GetViewport().SetInputAsHandled();
    }

    private bool HasVisibleEnemy() =>
        Session != null && Session.Mobs.Any(m => m.IsAlive && Session.Hero.FieldOfView.Contains(m.Position));

    private HashSet<string> GetVisibleEnemyIds()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (Session == null) return set;
        foreach (var m in Session.Mobs)
        {
            if (m.IsAlive && Session.Hero.FieldOfView.Contains(m.Position))
                set.Add(m.Id);
        }
        return set;
    }

    private void SyncSessionFloorTracking()
    {
        if (Session == null)
        {
            _trackedSession = null;
            _trackedDepth = -1;
            _knownVisibleEnemyIds.Clear();
            CancelAutoWalk();
            return;
        }
        if (!ReferenceEquals(Session, _trackedSession) || Session.Map.Depth != _trackedDepth)
        {
            _trackedSession = Session;
            _trackedDepth = Session.Map.Depth;
            _knownVisibleEnemyIds = GetVisibleEnemyIds();
            CancelAutoWalk();
        }
    }

    private bool CheckSpottedNewEnemyAndUpdate()
    {
        var current = GetVisibleEnemyIds();
        bool spottedNew = false;
        foreach (string id in current)
        {
            if (!_knownVisibleEnemyIds.Contains(id))
            {
                spottedNew = true;
                break;
            }
        }
        _knownVisibleEnemyIds = current;
        return spottedNew;
    }

    private void BeginWalkSnapshot()
    {
        if (Session == null) return;
        _knownVisibleEnemyIds = GetVisibleEnemyIds();
        _walkLastHp = Session.Hero.Hp;
        _walkStepTimer = 0;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (Session == null) return;

        var kb = GameApp.Instance.Settings.KeyBindings;
        if (kb.IsActionPressed(@event, "open_menu") || UI.PixelUiFactory.IsEscapePressed(@event))
        {
            StopAutoExplore();
            PauseMenuToggleRequested?.Invoke();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (IsUiBlocking || IsAnimationBlocking || Session.State != SessionState.Playing) return;

        if (kb.IsActionPressed(@event, "open_inventory"))
        {
            StopAutoExplore();
            InventoryToggleRequested?.Invoke();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (HandleKeyboardMoveOrAction(@event, kb))
        {
            CancelAutoWalk();
            GetViewport().SetInputAsHandled();
            return;
        }

        HandleMouseInput(@event);
    }

    private bool HandleKeyboardMoveOrAction(InputEvent @event, KeyBindingsConfig kb)
    {
        if (@event is not InputEventKey keyEv) return false;

        // 非 Pressed 事件在按键释放时同步清理连走状态。
        if (!keyEv.Pressed)
        {
            if (_heldMoveAction != null && !kb.IsActionHeld(_heldMoveAction))
            {
                _heldMoveAction = null;
                _heldMoveDir = default;
            }
            return false;
        }

        if (keyEv.Echo) return false;

        (string Action, GridPoint Dir)[] directions =
        [
            ("move_north", new(0, -1)),
            ("move_south", new(0, 1)),
            ("move_west", new(-1, 0)),
            ("move_east", new(1, 0)),
            ("move_northwest", new(-1, -1)),
            ("move_northeast", new(1, -1)),
            ("move_southwest", new(-1, 1)),
            ("move_southeast", new(1, 1))
        ];

        foreach (var (actionId, dir) in directions)
        {
            if (!kb.IsActionPressed(@event, actionId)) continue;
            StopAutoExplore();
            _heldMoveAction = actionId;
            _heldMoveDir = dir;
            _heldMoveTimer = MoveHoldInitialDelay;
            ExecuteAndNotify(new MoveCommand(dir));
            return true;
        }

        if (kb.IsActionPressed(@event, "auto_explore"))
        {
            if (IsAutoExploring)
                StopAutoExplore();
            else
                StartAutoExplore();
            return true;
        }

        if (kb.IsActionPressed(@event, "wait"))
        {
            StopAutoExplore();
            _waitKeyHeld = true;
            _waitKeyHoldTime = 0;
            _waitKeyTriggeredRest = false;
            return true;
        }

        if (kb.IsActionPressed(@event, "search"))
        {
            StopAutoExplore();
            _searchKeyHeld = true;
            _searchKeyHoldTime = 0;
            _searchKeyTriggeredDirect = false;
            return true;
        }

        if (kb.IsActionPressed(@event, "pickup"))
        {
            StopAutoExplore();
            TriggerInteractSelfOrStairs();
            return true;
        }

        if (kb.IsActionPressed(@event, "focus_hero") && Camera != null)
        {
            Camera.FocusHero(DungeonRenderer.GridToWorldCenter(Session!.Hero.Position));
            return true;
        }

        if (kb.IsActionPressed(@event, "hero_info"))
        {
            HeroInfoToggleRequested?.Invoke();
            return true;
        }

        if (kb.IsActionPressed(@event, "journal"))
        {
            JournalToggleRequested?.Invoke();
            return true;
        }

        for (int i = 0; i < Inventory.QuickSlotsPerPage; i++)
        {
            if (kb.IsActionPressed(@event, $"quickslot_{i + 1}"))
            {
                QuickSlotRequested?.Invoke(i);
                return true;
            }
        }
        return false;
    }

    private void HandleMouseInput(InputEvent @event)
    {
        if (Renderer == null || Camera == null || Session == null) return;

        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed)
            {
                Camera.AdjustZoom(1.0f);
                GetViewport().SetInputAsHandled();
                return;
            }
            if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed)
            {
                Camera.AdjustZoom(-1.0f);
                GetViewport().SetInputAsHandled();
                return;
            }
            if (mb.ButtonIndex is MouseButton.Right or MouseButton.Middle)
            {
                if (IsTargetMode && mb.ButtonIndex == MouseButton.Right && mb.Pressed)
                {
                    IsTargetMode = false;
                    TargetCancelled?.Invoke();
                    GetViewport().SetInputAsHandled();
                    return;
                }
                if (IsExamineMode && mb.ButtonIndex == MouseButton.Right && mb.Pressed)
                {
                    IsExamineMode = false;
                    ExamineCancelled?.Invoke();
                    GetViewport().SetInputAsHandled();
                    return;
                }
                _rightOrMidDragging = mb.Pressed;
                if (mb.DoubleClick && mb.ButtonIndex == MouseButton.Right)
                    Camera.FocusHero(DungeonRenderer.GridToWorldCenter(Session.Hero.Position));
                GetViewport().SetInputAsHandled();
                return;
            }
            if (mb.ButtonIndex == MouseButton.Left)
            {
                if (_pinching) return;
                if (mb.Pressed)
                {
                    _touchHold = 0;
                    _leftButtonDown = true;
                    _leftDragging = false;
                    _leftDownPos = mb.Position;
                }
                else if (_leftButtonDown)
                {
                    bool wasDrag = _leftDragging;
                    _leftButtonDown = false;
                    _leftDragging = false;
                    if (!wasDrag)
                    {
                        CancelAutoWalk();
                        StopAutoExplore();
                        var world = Renderer.GetGlobalMousePosition();
                        var cell = Renderer.WorldToGrid(world);
                        if (IsTargetMode)
                            CellTargeted?.Invoke(cell);
                        else if (IsExamineMode)
                            CellExamined?.Invoke(cell);
                        else
                            HandleCellClick(cell);
                    }
                }
                GetViewport().SetInputAsHandled();
            }
        }
        else if (@event is InputEventMouseMotion mm)
        {
            if (_leftButtonDown)
            {
                if (!_leftDragging && mm.Position.DistanceTo(_leftDownPos) >= DragThresholdPx)
                    _leftDragging = true;
                if (_leftDragging)
                {
                    Camera.PanByScreenDelta(mm.Relative);
                    GetViewport().SetInputAsHandled();
                    return;
                }
            }

            if (_rightOrMidDragging)
            {
                Camera.PanByScreenDelta(mm.Relative);
                GetViewport().SetInputAsHandled();
            }
        }
    }

    private static bool CanInteractAt(LevelMap map, GridPoint p) =>
        map.IsExitLocked && p == map.ExitPos || map.TryGetFacilityAt(p, out var facility) && facility.Def.IsInteractable;

    private void HandleCellClick(GridPoint target)
    {
        if (Session == null || !Session.Map.Contains(target)) return;
        SyncSessionFloorTracking();

        var map = Session.Map;
        var hero = Session.Hero;
        var heroPos = hero.Position;

        if (target == heroPos)
        {
            TriggerInteractSelfOrStairs(allowWaitFallback: true);
            return;
        }

        // 可见敌对生物：相邻则直接攻击，远距离则追踪并走近至相邻格后发起近战。
        if (hero.FieldOfView.Contains(target) && map.BlockingActorAt(target) is Mob mob && mob.IsAlive)
        {
            if (heroPos.ChebyshevDistance(target) == 1)
            {
                ExecuteAndNotify(new MeleeAttackCommand(target));
            }
            else if (AStarPathfinder.FindPathToAdjacent(map, heroPos, target, new(AvoidKnownTraps: true, AvoidActors: true)).Count > 0)
            {
                _pendingAction = PendingWalkAction.AttackMob;
                _pendingAttackMobId = mob.Id;
                _walkGoal = mob.Position;
                BeginWalkSnapshot();
            }
            return;
        }

        // 可交互设施：相邻则直接交互，已探索的远距离设施则走至相邻格后交互。
        if (CanInteractAt(map, target))
        {
            if (heroPos.ChebyshevDistance(target) == 1)
            {
                ExecuteAndNotify(new InteractCommand(target));
            }
            else if (map.Explored[map.Index(target)]
                && AStarPathfinder.FindPathToAdjacent(map, heroPos, target, new(AvoidKnownTraps: !hero.IsLevitating, AvoidActors: true)).Count > 0)
            {
                _pendingAction = PendingWalkAction.InteractFacility;
                _walkGoal = target;
                _pendingAttackMobId = null;
                BeginWalkSnapshot();
            }
            return;
        }

        bool enemiesVisible = HasVisibleEnemy();

        if (heroPos.ChebyshevDistance(target) == 1)
        {
            bool hasGroundItem = map.GroundItems.Any(i => i.Position == target);
            bool isStairs = IsUsableStairsAt(map, target);
            if (ExecuteAndNotify(new MoveCommand(target - heroPos)) && hero.Position == target && !enemiesVisible)
            {
                if (hasGroundItem)
                    TryPickUpAtHero(target);
                else if (isStairs)
                    TryUseStairsAt(map, target);
            }
            return;
        }

        if (!map.Explored[map.Index(target)]) return;
        if (Session.NeedsTrapStepConfirmation(target))
        {
            if (AStarPathfinder.FindPathToAdjacent(map, heroPos, target, new(AvoidKnownTraps: true, AvoidActors: true)).Count > 0)
            {
                _pendingAction = PendingWalkAction.ConfirmTrapStep;
                _walkGoal = target;
                _pendingAttackMobId = null;
                BeginWalkSnapshot();
            }
            return;
        }
        var route = AStarPathfinder.FindPath(map, heroPos, target, new(AvoidKnownTraps: !hero.IsLevitating, AvoidActors: true));
        if (route.Count == 0) return;

        // 严格对齐原版 Hero.handle：视野内有敌人时仍允许点击远处行走，但到达地面物品或楼梯时只停在脚下而不自动拾取或下楼。
        if (!enemiesVisible && map.GroundItems.Any(i => i.Position == target))
            _pendingAction = PendingWalkAction.PickUp;
        else if (!enemiesVisible && IsUsableStairsAt(map, target))
            _pendingAction = PendingWalkAction.Stairs;
        else
            _pendingAction = PendingWalkAction.Move;

        _walkGoal = target;
        _pendingAttackMobId = null;
        BeginWalkSnapshot();
    }

    private bool IsUsableStairsAt(LevelMap map, GridPoint cell) =>
        Session != null
        && ((cell == map.ExitPos && (!map.IsExitLocked || map.SkeletonKeys > 0))
            || (cell == map.EntrancePos && Session.CanAscend));

    private bool TryUseStairsAt(LevelMap map, GridPoint cell)
    {
        if (Session == null) return false;
        if (cell == map.ExitPos)
            return ExecuteAndNotify(new DescendCommand());
        if (cell == map.EntrancePos && Session.CanAscend)
            return ExecuteAndNotify(new AscendCommand());
        return false;
    }

    /// <summary>标签、键盘和自身格共用交互顺序，拾取失败时也不继续触发楼梯。</summary>
    /// <param name="allowWaitFallback">点击没有物品和可用楼梯的自身格时允许等待。</param>
    public void TriggerInteractSelfOrStairs(bool allowWaitFallback = false)
    {
        if (Session == null) return;
        var map = Session.Map;
        var pos = Session.Hero.Position;
        if (map.GroundItems.Any(i => i.Position == pos))
        {
            TryPickUpAtHero(pos);
            return;
        }
        if (pos == map.ExitPos)
            ExecuteAndNotify(new DescendCommand());
        else if (pos == map.EntrancePos && Session.CanAscend)
            ExecuteAndNotify(new AscendCommand());
        else if (allowWaitFallback)
            ExecuteAndNotify(new WaitCommand());
    }

    private bool TryPickUpAtHero(GridPoint cell)
    {
        if (Session == null) return false;
        var gi = Session.Map.GroundItems.FirstOrDefault(i => i.Position == cell);
        if (gi == null) return false;
        var pickedItem = Session.GroundItem(gi.ItemInstanceId);
        if (!ExecuteAndNotify(new PickUpCommand())) return false;
        ItemPickedUp?.Invoke(pickedItem, cell);
        return true;
    }

    public void CloseCellBlock(GridPoint door) => ExecuteAndNotify(new CloseCellBlockCommand(door));

    private bool ExecuteAndNotify(IGameCommand command)
    {
        if (Session == null || Session.HasPendingWorldTurns || (Renderer?.IsVisualTimelineBusy ?? false)) return false;
        if (Session.Map.IsExitLocked && Session.Map.SkeletonKeys == 0 &&
            (command is DescendCommand || command is InteractCommand exit && exit.Target == Session.Map.ExitPos))
        {
            DoorMessage?.Invoke("ui.room.need_skeleton");
            return false;
        }
        GridPoint? destination = command switch
        {
            MoveCommand move => Session.Hero.Position + move.Direction,
            InteractCommand interact => interact.Target,
            _ => null
        };
        if (destination is {} p && Session.Hero.Position.ChebyshevDistance(p) == 1)
        {
            var map = Session.Map;
            var gate = map.LockAt(p);
            string? blocked = gate?.Kind switch
            {
                RoomLockKind.Crystal when map.CrystalKeys == 0 => "ui.room.need_crystal",
                RoomLockKind.Iron when map.IronKeys == 0 => "ui.room.need_iron",
                RoomLockKind.Inside when !gate.Interior.Contains(Session.Hero.Position) => "ui.room.inside",
                _ => null
            };
            var chest = map.ChestAt(p);
            if (chest is { State: FacilityStates.Locked, MimicId: null } && map.GoldenKeys == 0)
                blocked = "ui.room.need_golden";
            if (chest?.State == FacilityStates.Crystal && map.CrystalKeys == 0)
                blocked = "ui.room.need_crystal_chest";
            if (blocked != null)
            {
                CancelAutoWalk();
                DoorMessage?.Invoke(blocked);
                return false;
            }
            string? prompt = chest?.State == FacilityStates.Crystal ? "ui.room.choose_chest" :
                gate?.Kind == RoomLockKind.Crystal ? "ui.room.choose" :
                Session.CanJump(p) ? (map.Well?.Contains(p) == true ? "ui.room.well" : "ui.room.jump") : null;
            string? trapNameKey = null;
            if (prompt == null && Session.NeedsTrapStepConfirmation(p))
            {
                prompt = "ui.trap.confirm_step";
                trapNameKey = map.TrapAt(p) is { } trap && Session.Database.Traps.TryGet(trap.TrapId, out var trapDef)
                    ? trapDef.NameKey : null;
            }
            if (prompt != null)
            {
                CancelAutoWalk();
                _heldMoveDir = default;
                StepConfirmationRequested?.Invoke(prompt, trapNameKey, () =>
                {
                    if (Session?.Map == map) ExecuteAndNotify(new ConfirmStepCommand(p));
                });
                return false;
            }
        }
        int prevDepth = Session.Map.Depth;
        bool ok = Session.BeginHeroAction(command);
        if (ok)
        {
            Camera?.UpdateHeroPosition(DungeonRenderer.GridToWorldCenter(Session.Hero.Position));
            if ((Renderer == null || !Renderer.IsHeroAnimating) && Session.HasPendingWorldTurns)
            {
                Session.CompletePendingWorldTurns();
                if (!ReferenceEquals(Session, _trackedSession) || Session.Map.Depth != prevDepth || _pendingAction == PendingWalkAction.None)
                {
                    _trackedSession = Session;
                    _trackedDepth = Session.Map.Depth;
                    _knownVisibleEnemyIds = GetVisibleEnemyIds();
                }
                Renderer?.RefreshDynamicState();
                Camera?.UpdateHeroPosition(DungeonRenderer.GridToWorldCenter(Session.Hero.Position));
            }
            CommandExecuted?.Invoke();
        }
        return ok;
    }

    /// <summary>
    /// 在英雄动画结束并推进完挂起的世界回合后，刷新视野敌情，
    /// 并同帧无缝衔接自动探索、长距离寻路或长按连续移动，消除每步之间的空等停顿。
    /// </summary>
    public void NotifyWorldTurnCompleted()
    {
        if (Session == null) return;
        if (!ReferenceEquals(Session, _trackedSession) || Session.Map.Depth != _trackedDepth || _pendingAction == PendingWalkAction.None)
        {
            _trackedSession = Session;
            _trackedDepth = Session.Map.Depth;
            _knownVisibleEnemyIds = GetVisibleEnemyIds();
        }
        else if (Session.Hero.Hp < _walkLastHp || CheckSpottedNewEnemyAndUpdate())
        {
            CancelAutoWalk();
        }

        if (_advancingFromTurnComplete || IsUiBlocking || Session.State != SessionState.Playing
            || Session.HasPendingWorldTurns || (Renderer?.IsVisualTimelineBusy ?? false))
            return;

        _advancingFromTurnComplete = true;
        try
        {
            if (IsAutoExploring)
            {
                _exploreStepTimer = 0;
                ProcessAutoExplore(0);
                return;
            }

            if (_pendingAction != PendingWalkAction.None)
            {
                _walkStepTimer = 0;
                ProcessAutoWalkStep();
                return;
            }

            if (_heldMoveAction != null && _heldMoveDir != default)
            {
                var kb = GameApp.Instance.Settings.KeyBindings;
                if (!kb.IsActionHeld(_heldMoveAction))
                {
                    _heldMoveAction = null;
                    _heldMoveDir = default;
                }
                else if (_heldMoveTimer <= 0)
                {
                    _heldMoveTimer = MoveHoldRepeatInterval;
                    ExecuteAndNotify(new MoveCommand(_heldMoveDir));
                }
            }
        }
        finally
        {
            _advancingFromTurnComplete = false;
        }
    }
}
