namespace HelveticRollsPixelDungeon.Rendering.Effects;

/// <summary>
/// 演出时间轴同步队列：
/// 当投射物、法杖飞弹、光束或锁链发射时，记录本次飞行耗时（上限 0.45s），
/// 使同一回合内同步派发的命中伤害飘字、受击/死亡动画、爆炸粒子与命中音效
/// 延迟至弹道抵达目标时再触发；普通移动与近战回合延迟为 0，不引入任何卡顿。
/// </summary>
public sealed class VisualSequenceQueue
{
    public const float MaxLockDuration = 0.60f;

    private sealed class ScheduledEntry
    {
        public float Remaining;
        public required Action Callback;
    }

    private readonly List<ScheduledEntry> _pending = [];
    private float _busyRemaining;
    private float _heroAnimRemaining;
    private float _turnFlightDelay;

    public float CurrentFlightDelay => _turnFlightDelay;
    public bool IsHeroAnimating => _heroAnimRemaining > 0.001f;
    public bool IsBusy => _busyRemaining > 0.001f || _heroAnimRemaining > 0.001f;

    public void BeginFlight(float durationSec)
    {
        float clamped = Math.Clamp(durationSec, 0.05f, MaxLockDuration);
        if (clamped > _turnFlightDelay)
            _turnFlightDelay = clamped;
        if (clamped > _busyRemaining)
            _busyRemaining = clamped;
        if (clamped > _heroAnimRemaining)
            _heroAnimRemaining = clamped;
    }

    /// <summary>记录不涉及弹道飞行的英雄自身动作时长（如近战突刺、移动、搜索或使用物品），不引入命中延迟。</summary>
    /// <param name="durationSec">动作持续时间（秒）。</param>
    public void BeginHeroAnimation(float durationSec)
    {
        float clamped = Math.Clamp(durationSec, 0f, MaxLockDuration);
        if (clamped <= 0.001f) return;
        if (clamped > _heroAnimRemaining)
            _heroAnimRemaining = clamped;
        if (clamped > _busyRemaining)
            _busyRemaining = clamped;
    }

    public void EndTurnCapture()
    {
        _turnFlightDelay = 0f;
    }

    public void ScheduleImpact(float delaySec, Action callback)
    {
        if (delaySec <= 0.005f)
        {
            callback();
            return;
        }
        float clamped = Math.Clamp(delaySec, 0.01f, MaxLockDuration);
        _pending.Add(new ScheduledEntry { Remaining = clamped, Callback = callback });
        if (clamped > _busyRemaining)
            _busyRemaining = clamped;
    }

    public void Tick(double delta)
    {
        float dt = (float)delta;
        if (_busyRemaining > 0f)
            _busyRemaining = MathF.Max(0f, _busyRemaining - dt);
        if (_heroAnimRemaining > 0f)
            _heroAnimRemaining = MathF.Max(0f, _heroAnimRemaining - dt);

        if (_pending.Count == 0)
            return;

        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            var entry = _pending[i];
            entry.Remaining -= dt;
            if (entry.Remaining <= 0f)
            {
                _pending.RemoveAt(i);
                entry.Callback();
            }
        }
    }

    public void Clear()
    {
        _pending.Clear();
        _busyRemaining = 0f;
        _heroAnimRemaining = 0f;
        _turnFlightDelay = 0f;
    }
}
