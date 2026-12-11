using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Actors;

public enum BuffType { Positive, Negative, Neutral }

/// <summary>
/// 严格对照原版 Buff.kt：Buff 本身也是 Actor（ActPriority = BuffPriority = -30），
/// 挂载到宿主后纳入 TurnScheduler 独立按时间片 Tick，宿主移除/死亡时同步注销。
/// </summary>
public sealed class Buff : Actor
{
    public BuffDefinition Definition { get; }
    public Character? Target { get; private set; }
    public BuffType Type { get; set; } = BuffType.Neutral;
    public bool Announced { get; set; }
    public int Remaining { get; internal set; }
    public int Age { get; internal set; }

    /// <summary>Buff 在回合末行动，UI 展示剩余回合通常使用 cooldown + 1（对应 visualcooldown）。</summary>
    public double VisualCooldown => Cooldown() + 1.0;

    internal Buff(string id, BuffDefinition definition, int duration)
        : base(id, BuffPriority, blocksMovement: false)
    {
        Definition = definition;
        Remaining = duration;
        Type = definition.IsNegative ? BuffType.Negative
            : definition.Tags.Contains("positive", StringComparer.OrdinalIgnoreCase) ? BuffType.Positive
            : BuffType.Neutral;
    }

    internal void BindTargetForRestore(Character target)
    {
        Target = target;
    }

    public bool AttachTo(Character target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!target.IsAlive) return false;
        Target = target;
        if (!target.AttachBuffInternal(this))
        {
            Target = null;
            return false;
        }
        return true;
    }

    public void Detach()
    {
        var target = Target;
        if (target == null) return;
        Target = null;
        IsAlive = false;
        target.DetachBuffInternal(this);
    }

    public override ActorActResult Act(TurnContext context)
    {
        if (!IsAlive || Target == null || !Target.IsAlive)
        {
            IsAlive = false;
            return ActorActResult.Acted;
        }

        Spend(Tick);
        Age++;
        Target.TickBuff(this);

        if (IsAlive && Target != null && Target.IsAlive && Remaining > 0 && --Remaining == 0)
            Detach();

        return ActorActResult.Acted;
    }
}
