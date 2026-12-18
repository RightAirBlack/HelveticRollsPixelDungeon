using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Events;

namespace HelveticRolls.Core.Actors;

public enum TurnState { WaitingForPlayerInput, NoActors, GameOver, StepLimitReached, PendingWorldTurns }

public sealed class TurnScheduler(IGameplayEventBus? events = null, int maxSteps = 10000)
{
    // 有序集合充当可改键的优先队列：最早的绝对时刻先行动，同刻高 Priority
    // 先行（Hero 0 > Blob -10 > Mob -20 > Buff -30），最后按唯一实例 ID 的序数保证回放稳定。
    private readonly SortedSet<Actor> _queue = new(Comparer<Actor>.Create((a, b) =>
    {
        int order = a.Time.CompareTo(b.Time);
        if (order == 0) order = b.Priority.CompareTo(a.Priority);
        return order == 0 ? string.CompareOrdinal(a.Id, b.Id) : order;
    }));
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly int _maxSteps = maxSteps > 0 ? maxSteps : throw new ArgumentOutOfRangeException(nameof(maxSteps));
    private bool _stepping;
    public bool IsGameOver { get; private set; }
    public double Time { get; private set; }
    public Actor? WaitingActor { get; private set; }
    public Actor? CurrentActor { get; private set; }
    public int CurrentPriority => CurrentActor?.Priority ?? Actor.HeroPriority;
    public bool HasPendingWorldTurns => !IsGameOver && WaitingActor == null && _queue.Count > 0;

    public bool Contains(Actor actor) => actor.Scheduler == this;

    public void Add(Actor actor)
    {
        if (actor.Scheduler != null || !_ids.Add(actor.Id)) throw new InvalidOperationException("Actor is already registered.");
        actor.Time = Math.Max(Time, actor.Time);
        actor.Scheduler = this;
        _queue.Add(actor);
        actor.OnAdd();
    }

    public void AddDelayed(Actor actor, double delay)
    {
        if (delay > 0)
            actor.Time = Math.Max(actor.Time, Time + delay);
        Add(actor);
    }

    public bool Remove(Actor actor)
    {
        if (actor.Scheduler != this) return false;
        _queue.Remove(actor);
        _ids.Remove(actor.Id);
        if (WaitingActor == actor) WaitingActor = null;
        if (CurrentActor == actor) CurrentActor = null;
        actor.Scheduler = null;
        actor.OnRemove();
        return true;
    }

    internal void Reschedule(Actor actor, double time)
    {
        if (actor.Time == time) return;
        // 包括别的 Actor 施加延迟的情况：必须先按旧键摘除，再按新键入队。
        _queue.Remove(actor);
        actor.Time = time;
        _queue.Add(actor);
        if (WaitingActor == actor) WaitingActor = null;
    }

    /// <summary>对应原版 Actor.fixTime()：按整回合回拉全局时钟，避免长时间运行后浮点精度劣化。</summary>
    public void FixTime()
    {
        if (_queue.Count == 0) return;

        double min = double.MaxValue;
        foreach (var a in _queue)
        {
            if (a.Time < min) min = a.Time;
        }
        if (min == double.MaxValue) return;

        double whole = Math.Floor(min);
        if (whole <= 0) return;

        var snapshot = _queue.ToArray();
        _queue.Clear();
        foreach (var a in snapshot)
        {
            if (a.Time < double.MaxValue)
                a.Time = Math.Max(0, a.Time - whole);
            _queue.Add(a);
        }
        Time = Math.Max(0, Time - whole);
    }

    public void EndGame()
    {
        IsGameOver = true;
        WaitingActor = null;
    }

    /// <summary>读档时恢复世界时钟并等待玩家下一步输入。</summary>
    internal void RestoreTime(double time)
    {
        if (!double.IsFinite(time) || time < 0) throw new ArgumentOutOfRangeException(nameof(time));
        Time = time;
    }

    public TurnState StepUntilPlayerTurn() => Run(null, stopAfterFirstActor: false);

    public TurnState SubmitPlayerCommand(IGameCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (WaitingActor is not { IsAlive: true }) throw new InvalidOperationException("No actor is waiting for input.");
        return Run(command, stopAfterFirstActor: false);
    }

    /// <summary>
    /// 仅执行当前等待输入的玩家角色一步行动而不推进后续怪物与环境回合，
    /// 供表现层在 Hero 动作及投射物飞行动画播放完毕后再调用 <see cref="StepUntilPlayerTurn"/> 推进世界回合。
    /// </summary>
    /// <param name="command">玩家提交的指令。</param>
    /// <returns>若指令无效或未消耗时间则返回 WaitingForPlayerInput，否则返回 PendingWorldTurns 等后续状态。</returns>
    public TurnState SubmitPlayerCommandOnly(IGameCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (WaitingActor is not { IsAlive: true }) throw new InvalidOperationException("No actor is waiting for input.");
        return Run(command, stopAfterFirstActor: true);
    }

    private TurnState Run(IGameCommand? command, bool stopAfterFirstActor = false)
    {
        if (_stepping) throw new InvalidOperationException("Scheduler reentry is not allowed.");
        _stepping = true;
        try
        {
            if (WaitingActor is { IsAlive: false } dead) Remove(dead);
            if (WaitingActor != null && command == null) return TurnState.WaitingForPlayerInput;
            var recipient = WaitingActor;
            WaitingActor = null;
            // 即使某个 Act 忘了 Spend，也只占用有限时间片，然后把控制权交还调用方。
            // 队列保留现场，正常但很长的模拟也可以在下一次 Step 中继续。
            for (int i = 0; i < _maxSteps && !IsGameOver; i++)
            {
                var actor = recipient ?? _queue.Min;
                recipient = null;
                if (actor == null) return TurnState.NoActors;
                if (!actor.IsAlive) { Remove(actor); continue; }
                Time = actor.Time;
                CurrentActor = actor;
                var result = actor.Act(new(this, command));
                CurrentActor = null;
                command = null;
                if (!actor.IsAlive) Remove(actor);
                if (result == ActorActResult.WaitingForPlayerInput && actor.Scheduler == this && !IsGameOver)
                {
                    if (actor.Time != Time) throw new InvalidOperationException("Waiting for input must not consume time.");
                    WaitingActor = actor;
                    events?.Publish(new PlayerInputRequestedEvent(actor.Id, Time));
                    if (WaitingActor != null) return TurnState.WaitingForPlayerInput;
                }
                if (stopAfterFirstActor && i == 0)
                    return IsGameOver ? TurnState.GameOver : _queue.Count == 0 ? TurnState.NoActors : TurnState.PendingWorldTurns;
            }
            return IsGameOver ? TurnState.GameOver : _queue.Count == 0 ? TurnState.NoActors : TurnState.StepLimitReached;
        }
        finally
        {
            CurrentActor = null;
            _stepping = false;
        }
    }
}
