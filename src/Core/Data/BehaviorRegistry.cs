using System.Text.Json;

namespace HelveticRolls.Core.Data;

/// <summary>Trigger 可指定 use/equip/hit 等调用时机；行为参数由对应处理器解释。</summary>
public sealed record BehaviorBinding(string BehaviorId, JsonElement? Params = null, string? Trigger = null);

public delegate void BehaviorHandler<in TContext>(TContext context, JsonElement? parameters);

/// <summary>游戏层提供具体的上下文类型；脚本适配器也可以实现同一解析接口。</summary>
public interface IBehaviorRegistry<TContext>
{
    BehaviorHandler<TContext> Resolve(string behaviorId);
}

public sealed class BehaviorRegistry<TContext> : IBehaviorRegistry<TContext>
{
    private readonly Dictionary<string, BehaviorHandler<TContext>> _handlers = new(StringComparer.Ordinal);

    public void Register(string behaviorId, BehaviorHandler<TContext> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(behaviorId);
        ArgumentNullException.ThrowIfNull(handler);
        _handlers.Add(behaviorId, handler);
    }

    public BehaviorHandler<TContext> Resolve(string behaviorId) => _handlers[behaviorId];
}
