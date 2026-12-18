using System.Text.Json;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Scripting;

namespace HelveticRolls.Core.Events;

/// <summary>标准玩法事件执行优先级档位，数值越小越先执行。</summary>
public static class EventPriority
{
    public const int Early = -100;
    public const int Normal = 0;
    public const int Late = 100;
    public const int Monitor = 500;
    public const int Presentation = 1000;
}

/// <summary>事件与实体之间的参与关系，用于作用域路由匹配。</summary>
public readonly record struct EventParticipant(string EntityId, string Role);

/// <summary>实体作用域过滤条件：指定宿主实体 ID 与期望角色（为空或 <see cref="EventRoles.Any"/> 匹配任意角色）。</summary>
public readonly record struct EventScope(string EntityId, string Role = EventRoles.Any);

/// <summary>
/// 统一玩法领域事件契约。支持 Before（可改写/可取消）与 After（只读结果）两阶段，
/// 并通过参与者表支持实体级作用域路由，通过快照/回写方法统一对接脚本沙箱。
/// </summary>
public interface IGameplayEvent
{
    string EventId { get; }
    string Phase { get; }
    bool Cancelable { get; }
    bool Cancelled { get; }
    IReadOnlyList<EventParticipant> Participants { get; }

    /// <summary>请求取消当前 Before 阶段动作（仅当 <see cref="Cancelable"/> 为 true 且处于 Before 阶段时生效）。</summary>
    void Cancel();

    /// <summary>生成跨 JS 边界的只读/可改写快照对象（实体实例 ID 统一映射为会话内整数 ID）。</summary>
    object ToScriptSnapshot(ScriptEntityRegistry ids);

    /// <summary>在 Before 阶段脚本执行成功后将允许改写的字段同步回事件对象。</summary>
    void ApplyScriptMutation(JsonElement mutated) { }
}

/// <summary>统一玩法事件总线：支持按命名空间事件 ID + 阶段 + 参与者实体索引派发，与优先级排序。</summary>
public interface IGameplayEventBus
{
    IDisposable Subscribe<T>(Action<T> handler, string phase = EventPhases.After, int priority = EventPriority.Normal,
        EventScope? scope = null, bool once = false) where T : IGameplayEvent;

    IDisposable Subscribe(string eventId, Action<IGameplayEvent> handler, string phase = EventPhases.After,
        int priority = EventPriority.Normal, EventScope? scope = null, bool once = false);

    /// <summary>同步派发玩法事件，合并命中的全局监听器与作用域监听器按优先级执行。</summary>
    IReadOnlyList<Exception> Publish(IGameplayEvent gameEvent);
}

/// <summary>默认玩法事件总线实现，包含递归深度保护与异常上报。</summary>
public sealed class GameplayEventBus(Action<Exception>? onError = null, int maxDispatchDepth = 32) : IGameplayEventBus
{
    private sealed class ListenerEntry
    {
        public required long Id { get; init; }
        public required string EventId { get; init; }
        public required string Phase { get; init; }
        public required int Priority { get; init; }
        public required long Sequence { get; init; }
        public required EventScope? Scope { get; init; }
        public required bool Once { get; init; }
        public required Action<IGameplayEvent> Callback { get; init; }
        public bool Active = true;
    }

    private readonly object _gate = new();
    private readonly Dictionary<(string EventId, string Phase), List<ListenerEntry>> _global = new();
    private readonly Dictionary<(string EventId, string Phase, string EntityId), List<ListenerEntry>> _scoped = new();
    private long _nextSequence;
    private int _dispatchDepth;

    public IDisposable Subscribe<T>(Action<T> handler, string phase = EventPhases.After, int priority = EventPriority.Normal,
        EventScope? scope = null, bool once = false) where T : IGameplayEvent
    {
        ArgumentNullException.ThrowIfNull(handler);
        string eventId = ResolveEventId<T>();
        return Subscribe(eventId, e =>
        {
            if (e is T typed) handler(typed);
        }, phase, priority, scope, once);
    }

    public IDisposable Subscribe(string eventId, Action<IGameplayEvent> handler, string phase = EventPhases.After,
        int priority = EventPriority.Normal, EventScope? scope = null, bool once = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        ArgumentNullException.ThrowIfNull(handler);
        if (phase is not (EventPhases.Before or EventPhases.After))
            throw new ArgumentException($"Invalid event phase: {phase}.", nameof(phase));
        if (scope is { EntityId: var eid } && string.IsNullOrWhiteSpace(eid))
            throw new ArgumentException("Scoped listener requires a non-empty EntityId.", nameof(scope));

        ListenerEntry entry;
        lock (_gate)
        {
            long seq = ++_nextSequence;
            entry = new ListenerEntry
            {
                Id = seq,
                EventId = eventId,
                Phase = phase,
                Priority = priority,
                Sequence = seq,
                Scope = scope,
                Once = once,
                Callback = handler
            };

            if (scope is { } s)
            {
                var key = (eventId, phase, s.EntityId);
                if (!_scoped.TryGetValue(key, out var list))
                    _scoped[key] = list = new();
                list.Add(entry);
            }
            else
            {
                var key = (eventId, phase);
                if (!_global.TryGetValue(key, out var list))
                    _global[key] = list = new();
                list.Add(entry);
            }
        }

        return new Subscription(() => RemoveEntry(entry));
    }

    public IReadOnlyList<Exception> Publish(IGameplayEvent gameEvent)
    {
        ArgumentNullException.ThrowIfNull(gameEvent);
        if (_dispatchDepth >= maxDispatchDepth)
            throw new InvalidOperationException($"GameplayEventBus recursion limit ({maxDispatchDepth}) exceeded on {gameEvent.EventId}.");

        List<ListenerEntry> matched = CollectMatchedEntries(gameEvent);
        if (matched.Count == 0) return [];

        // 按 Priority 升序、注册顺序升序稳定排序，保证不同系统与 Mod 之间的执行确定性。
        matched.Sort(static (a, b) =>
        {
            int p = a.Priority.CompareTo(b.Priority);
            return p != 0 ? p : a.Sequence.CompareTo(b.Sequence);
        });

        List<Exception>? errors = null;
        _dispatchDepth++;
        try
        {
            foreach (var entry in matched)
            {
                if (!entry.Active) continue;
                if (gameEvent.Phase == EventPhases.Before && gameEvent.Cancelable && gameEvent.Cancelled)
                    break;

                if (entry.Once)
                    RemoveEntry(entry);

                try
                {
                    entry.Callback(gameEvent);
                }
                catch (Exception error)
                {
                    (errors ??= new()).Add(error);
                    onError?.Invoke(error);
                }
            }
        }
        finally
        {
            _dispatchDepth--;
        }

        return errors is null ? Array.Empty<Exception>() : errors;
    }

    private List<ListenerEntry> CollectMatchedEntries(IGameplayEvent gameEvent)
    {
        var result = new List<ListenerEntry>();
        HashSet<long>? seen = null;
        lock (_gate)
        {
            if (_global.TryGetValue((gameEvent.EventId, gameEvent.Phase), out var globalList))
            {
                foreach (var e in globalList)
                {
                    if (!e.Active) continue;
                    result.Add(e);
                }
            }

            if (gameEvent.Participants.Count > 0)
            {
                foreach (var participant in gameEvent.Participants)
                {
                    if (string.IsNullOrEmpty(participant.EntityId)) continue;
                    if (!_scoped.TryGetValue((gameEvent.EventId, gameEvent.Phase, participant.EntityId), out var scopedList))
                        continue;

                    foreach (var entry in scopedList)
                    {
                        if (!entry.Active || entry.Scope is not { } scope) continue;
                        if (scope.Role != EventRoles.Any && !string.Equals(scope.Role, participant.Role, StringComparison.Ordinal))
                            continue;
                        seen ??= new();
                        if (seen.Add(entry.Id))
                            result.Add(entry);
                    }
                }
            }
        }
        return result;
    }

    private void RemoveEntry(ListenerEntry entry)
    {
        lock (_gate)
        {
            if (!entry.Active) return;
            entry.Active = false;
            if (entry.Scope is { } s)
            {
                var key = (entry.EventId, entry.Phase, s.EntityId);
                if (_scoped.TryGetValue(key, out var list))
                {
                    list.Remove(entry);
                    if (list.Count == 0) _scoped.Remove(key);
                }
            }
            else
            {
                var key = (entry.EventId, entry.Phase);
                if (_global.TryGetValue(key, out var list))
                {
                    list.Remove(entry);
                    if (list.Count == 0) _global.Remove(key);
                }
            }
        }
    }

    private static string ResolveEventId<T>() where T : IGameplayEvent =>
        GameplayEventTypeMap.TryGetId(typeof(T), out var id)
            ? id
            : throw new InvalidOperationException($"Gameplay event type {typeof(T).Name} does not define a static EventId mapping.");

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        private Action? _unsubscribe = unsubscribe;
        public void Dispose() => Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
    }
}
