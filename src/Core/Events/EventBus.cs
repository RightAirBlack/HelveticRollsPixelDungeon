namespace HelveticRolls.Core.Events;

/// <summary>每个游戏会话持有独立的总线。所有回调都在发布者所在线程执行。</summary>
public sealed class EventBus : IEventBus
{
    private readonly Dictionary<Type, List<Action<IGameEvent>>> _handlers = new();

    public IDisposable Subscribe<T>(Action<T> handler) where T : IGameEvent
    {
        ArgumentNullException.ThrowIfNull(handler);
        var type = typeof(T);
        // 每次订阅创建独立条目，同一个回调多次订阅时也能分别取消。
        Action<IGameEvent> entry = gameEvent => handler((T)gameEvent);
        lock (_handlers)
        {
            if (!_handlers.TryGetValue(type, out var listeners))
                _handlers[type] = listeners = new();
            listeners.Add(entry);
        }

        return new Subscription(() =>
        {
            lock (_handlers)
            {
                var listeners = _handlers[type];
                listeners.Remove(entry);
                if (listeners.Count == 0) _handlers.Remove(type);
            }
        });
    }

    public IReadOnlyList<Exception> Publish(IGameEvent gameEvent)
    {
        ArgumentNullException.ThrowIfNull(gameEvent);
        Action<IGameEvent>[] snapshot;
        lock (_handlers)
        {
            if (!_handlers.TryGetValue(gameEvent.GetType(), out var listeners)) return [];
            snapshot = listeners.ToArray();
        }

        // 先取快照再释放锁。回调内的订阅变更从下一次发布（包括嵌套发布）生效。
        List<Exception>? errors = null;
        foreach (var notify in snapshot)
        {
            try { notify(gameEvent); }
            catch (Exception error) { (errors ??= new()).Add(error); }
        }
        return errors is null ? Array.Empty<Exception>() : errors;
    }

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        private Action? _unsubscribe = unsubscribe;
        public void Dispose() => Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
    }
}
