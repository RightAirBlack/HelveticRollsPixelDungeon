namespace HelveticRolls.Core.Events;

/// <summary>领域事件表示已发生的变化。Mod 可定义自己的事件类型。</summary>
public interface IGameEvent { }

/// <summary>按事件的实际类型同步分发，订阅者通过令牌控制监听的生命周期。</summary>
public interface IEventBus
{
    IDisposable Subscribe<T>(Action<T> handler) where T : IGameEvent;

    /// <summary>按订阅顺序通知所有监听器，并将回调异常交还发布者以供记录。</summary>
    IReadOnlyList<Exception> Publish(IGameEvent gameEvent);
}
