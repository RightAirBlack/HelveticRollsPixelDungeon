namespace HelveticRolls.Core.Events;

/// <summary>单向表现层演出事件（视觉特效、粒子、音频与纯 UI 消息），与确定性玩法总线物理隔离。</summary>
public interface IPresentationEvent { }

/// <summary>单向表现层事件总线，仅通知渲染、音频与 UI 层。</summary>
public interface IPresentationEventBus
{
    IDisposable Subscribe<T>(Action<T> handler) where T : IPresentationEvent;

    /// <summary>同步广播演出事件；监听器抛出的异常交由错误回调记录并继续通知后续监听者。</summary>
    IReadOnlyList<Exception> Publish(IPresentationEvent presentationEvent);
}

/// <summary>默认表现层事件总线实现。每个会话独立持有，先取快照再通知以支持回调内安全退订。</summary>
public sealed class PresentationEventBus(Action<Exception>? onError = null) : IPresentationEventBus
{
    private readonly Dictionary<Type, List<Action<IPresentationEvent>>> _handlers = new();

    public IDisposable Subscribe<T>(Action<T> handler) where T : IPresentationEvent
    {
        ArgumentNullException.ThrowIfNull(handler);
        var type = typeof(T);
        Action<IPresentationEvent> entry = e => handler((T)e);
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
                if (_handlers.TryGetValue(type, out var listeners))
                {
                    listeners.Remove(entry);
                    if (listeners.Count == 0) _handlers.Remove(type);
                }
            }
        });
    }

    public IReadOnlyList<Exception> Publish(IPresentationEvent presentationEvent)
    {
        ArgumentNullException.ThrowIfNull(presentationEvent);
        Action<IPresentationEvent>[] snapshot;
        lock (_handlers)
        {
            if (!_handlers.TryGetValue(presentationEvent.GetType(), out var listeners))
                return [];
            snapshot = listeners.ToArray();
        }

        List<Exception>? errors = null;
        foreach (var notify in snapshot)
        {
            try
            {
                notify(presentationEvent);
            }
            catch (Exception error)
            {
                (errors ??= new()).Add(error);
                onError?.Invoke(error);
            }
        }
        return errors is null ? Array.Empty<Exception>() : errors;
    }

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        private Action? _unsubscribe = unsubscribe;
        public void Dispose() => Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
    }
}
