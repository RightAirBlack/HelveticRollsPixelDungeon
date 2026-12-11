using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Actors;

public enum ActorActResult { Acted, WaitingForPlayerInput }
public sealed record TurnContext(TurnScheduler Scheduler, IGameCommand? PlayerCommand);

/// <summary>
/// 严格对照原版 Actor.kt 的时间片调度基类：
/// - 所有参与回合时间调度的对象（Hero、Mob、Buff、Blob 等）均继承此类
/// - 同一时刻按 Priority 从高到低依次执行（Vfx 100 > Hero 0 > Blob -10 > Mob -20 > Buff -30 > Default -100）
/// </summary>
public abstract class Actor(string id, int priority = Actor.DefaultPriority, bool blocksMovement = true)
{
    public const double Tick = 1.0;

    public const int VfxPriority = 100;
    public const int HeroPriority = 0;
    public const int BlobPriority = -10;
    public const int MobPriority = -20;
    public const int BuffPriority = -30;
    public const int DefaultPriority = -100;

    public string Id { get; } = id;
    public int Priority { get; } = priority;
    public bool BlocksMovement { get; } = blocksMovement;
    public bool IsAlive { get; protected set; } = true;
    public GridPoint Position { get; internal set; }
    public LevelMap? Map { get; internal set; }
    public double Time { get; internal set; }
    internal TurnScheduler? Scheduler { get; set; }

    /// <summary>严格消耗指定时间，不受速度修正影响（对应原版 spendConstant），并消除浮点尾差。</summary>
    public void SpendConstant(double time)
    {
        double next = Time + Duration(time);
        double frac = Math.Abs(next % 1.0);
        if (frac < 0.001 || 1.0 - frac < 0.001)
            next = Math.Round(next);
        SetTime(next);
    }

    /// <summary>消耗行动时间（子类可按速度/倍率重写，默认等同于 SpendConstant）。</summary>
    public virtual void Spend(double time) => SpendConstant(time);

    /// <summary>将行动时刻向上取整到下一个整数回合刻度。</summary>
    public void SpendToWhole() => SetTime(Math.Ceiling(Time));

    /// <summary>延迟到至少当前时刻 + delay，绝不把已经排得更晚的行动提前。</summary>
    public void Postpone(double delay)
    {
        double target = (Scheduler?.Time ?? 0) + Duration(delay);
        if (Time < target)
        {
            double frac = Math.Abs(target % 1.0);
            if (frac < 0.001 || 1.0 - frac < 0.001)
                target = Math.Round(target);
            SetTime(target);
        }
    }

    public double Cooldown() => Time - (Scheduler?.Time ?? 0);

    public void TimeToNow() => SetTime(Scheduler?.Time ?? 0);

    public void Deactivate() => SetTime(double.MaxValue);

    protected internal virtual void OnAdd() { }

    protected internal virtual void OnRemove() { }

    private static double Duration(double value) => double.IsFinite(value) && value >= 0
        ? value : throw new ArgumentOutOfRangeException(nameof(value));

    private void SetTime(double value)
    {
        if (double.IsNaN(value) || double.IsNegativeInfinity(value))
            throw new ArgumentOutOfRangeException(nameof(value));
        if (Scheduler is { } scheduler) scheduler.Reschedule(this, value);
        else Time = value;
    }

    public abstract ActorActResult Act(TurnContext context);
}
