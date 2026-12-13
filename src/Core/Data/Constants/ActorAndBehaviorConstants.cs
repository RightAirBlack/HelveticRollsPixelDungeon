namespace HelveticRolls.Core.Data;

/// <summary>增益定义的叠加策略。</summary>
public static class BuffPolicies
{
    public const string Refresh = "refresh";
}

/// <summary>怪物定义的初始 AI 状态。</summary>
public static class MobAiTypes
{
    public const string Fleeing = "Fleeing";
    public const string Hunting = "Hunting";
    public const string Passive = "Passive";
    public const string Sleeping = "Sleeping";
    public const string Wandering = "Wandering";
}

/// <summary>行为绑定的触发时机。</summary>
public static class BehaviorTriggers
{
    public const string Activate = "activate";
    public const string Apply = "apply";
    public const string Attack = "attack";
    public const string Damaged = "damaged";
    public const string Death = "death";
    public const string Equip = "equip";
    public const string Hit = "hit";
    public const string Interact = "interact";
    public const string OnReload = "on_reload";
    public const string Proc = "proc";
    public const string Remove = "remove";
    public const string Setup = "setup";
    public const string Shatter = "shatter";
    public const string Terrain = "terrain";
    public const string ThrowHit = "throw_hit";
    public const string Tick = "tick";
    public const string Turn = "turn";
    public const string Use = "use";
    public const string Zap = "zap";
}
