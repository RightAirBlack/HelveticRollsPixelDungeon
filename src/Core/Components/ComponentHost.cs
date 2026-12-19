using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;

namespace HelveticRolls.Core.Components;

/// <summary>
/// 实体的组合式组件宿主：
/// 1) 维护有序 <see cref="ActiveGroups"/>，按 base components + active_groups 顺序分层合成有效组件（移除自动无损回退）；
/// 2) 管理有效组件对 <see cref="IGameplayEventBus"/> 的作用域自动绑定与解绑；
/// 3) 执行五段式 JSON 中的 <c>events</c> 状态机编排。
/// </summary>
public sealed class ComponentHost
{
    private const int MaxEventDepth = 16;

    private readonly List<string> _activeGroups = [];
    private readonly Dictionary<string, JsonElement> _effective = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<IDisposable>> _subscriptions = new(StringComparer.Ordinal);
    private readonly GameSession? _session;
    private string? _boundScopeEntityId;

    public string EntityId { get; }
    public EntityDef Def { get; }
    internal GameSession? OwnerSession => _session;
    public EntityBlackboard Blackboard { get; } = new();
    public IReadOnlyList<string> ActiveGroups => _activeGroups.AsReadOnly();
    public IReadOnlyDictionary<string, JsonElement> EffectiveComponents => _effective;
    public bool IsBound => _boundScopeEntityId != null;
    internal string? BoundScopeEntityId => _boundScopeEntityId;

    public ComponentHost(string entityId, EntityDef def, GameSession? session = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityId);
        ArgumentNullException.ThrowIfNull(def);
        EntityId = entityId;
        Def = def;
        _session = session;
        RecomputeEffective(notifyLifecycle: false);
    }

    public bool HasGroup(string groupId) => _activeGroups.Contains(groupId, StringComparer.Ordinal);

    public bool TryGetConfig(string componentId, out JsonElement config) =>
        _effective.TryGetValue(componentId, out config);

    /// <summary>激活一个组件组；若已在列表末尾则不重复，若在中间则移到栈顶并重新分层合成有效组件。</summary>
    public bool AddGroup(string groupId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        if (!Def.ComponentGroups.ContainsKey(groupId)) return false;
        int idx = _activeGroups.FindIndex(g => string.Equals(g, groupId, StringComparison.Ordinal));
        if (idx == _activeGroups.Count - 1 && idx >= 0) return false;
        if (idx >= 0) _activeGroups.RemoveAt(idx);
        _activeGroups.Add(groupId);
        RecomputeEffective(notifyLifecycle: _boundScopeEntityId != null);
        return true;
    }

    /// <summary>移除一个已激活组件组，自动按剩余组栈与基础组件表无损回退。</summary>
    public bool RemoveGroup(string groupId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        int idx = _activeGroups.FindIndex(g => string.Equals(g, groupId, StringComparison.Ordinal));
        if (idx < 0) return false;
        _activeGroups.RemoveAt(idx);
        RecomputeEffective(notifyLifecycle: _boundScopeEntityId != null);
        return true;
    }

    /// <summary>绑定宿主作用域（例如将装备/Buff 组件绑定到穿戴者/宿主角色 ID），自动注册全部有效组件的事件监听。</summary>
    public void BindScope(string scopeEntityId, bool fireLifecycle = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeEntityId);
        if (_boundScopeEntityId == scopeEntityId) return;
        UnbindScope();
        _boundScopeEntityId = scopeEntityId;
        foreach (var (componentId, cfg) in _effective)
            AttachComponent(componentId, cfg, fireLifecycle);
    }

    /// <summary>解除当前作用域的所有事件订阅并触发有效组件的 <c>OnDetach</c>。</summary>
    public void UnbindScope()
    {
        if (_boundScopeEntityId == null) return;
        foreach (var (componentId, cfg) in _effective)
            DetachComponent(componentId, cfg, fireLifecycle: true);
        foreach (var list in _subscriptions.Values)
            foreach (var sub in list)
                sub.Dispose();
        _subscriptions.Clear();
        _boundScopeEntityId = null;
    }

    /// <summary>读档专用：静默恢复激活组与黑板，重新绑定事件监听而不重复触发 OnAttach 或 on_spawn。</summary>
    public void RestoreState(IEnumerable<string>? activeGroups, IReadOnlyDictionary<string, JsonElement>? properties,
        string? scopeEntityId = null)
    {
        UnbindScope();
        _activeGroups.Clear();
        if (activeGroups != null)
        {
            foreach (var g in activeGroups)
                if (!string.IsNullOrWhiteSpace(g) && Def.ComponentGroups.ContainsKey(g) && !HasGroup(g))
                    _activeGroups.Add(g);
        }
        Blackboard.RestoreSnapshot(properties);
        RecomputeEffective(notifyLifecycle: false);

        if (!string.IsNullOrWhiteSpace(scopeEntityId))
        {
            _boundScopeEntityId = scopeEntityId;
            foreach (var (componentId, cfg) in _effective)
                AttachComponent(componentId, cfg, fireLifecycle: false);
        }
    }

    /// <summary>执行实体 JSON <c>events</c> 段定义的命名状态机事件。</summary>
    public bool TriggerEvent(string eventId) => TriggerEvent(eventId, depth: 0);

    private bool TriggerEvent(string eventId, int depth)
    {
        if (depth >= MaxEventDepth)
            throw new InvalidOperationException($"Entity event recursion limit ({MaxEventDepth}) exceeded on {Def.Id}:{eventId}.");
        if (!Def.Events.TryGetValue(eventId, out var handler)) return false;
        ExecuteEventNode(handler, depth + 1);
        return true;
    }

    private void ExecuteEventNode(EntityEventDef node, int depth)
    {
        if (node.Remove is { ComponentGroups.Count: > 0 } remove)
            foreach (var group in remove.ComponentGroups)
                RemoveGroup(group);

        if (node.Add is { ComponentGroups.Count: > 0 } add)
            foreach (var group in add.ComponentGroups)
                AddGroup(group);

        foreach (var step in node.Sequence)
            ExecuteEventNode(step, depth);

        if (node.Randomize.Count > 0)
        {
            var picked = PickRandomBranch(node.Randomize);
            if (picked != null)
            {
                ExecuteEventNode(new EntityEventDef
                {
                    Add = picked.Add,
                    Remove = picked.Remove,
                    Sequence = picked.Sequence,
                    Emit = picked.Emit,
                    Trigger = picked.Trigger,
                    PlaySound = picked.PlaySound,
                    Log = picked.Log
                }, depth);
            }
        }

        if (node.Emit is { } emit && _session != null)
        {
            var payload = emit.Payload ?? default;
            _session.GameplayEvents.Publish(new CustomGameplayEvent(
                emit.EventId, payload, EventPhases.After, [new(_boundScopeEntityId ?? EntityId, EventRoles.Actor)]));
        }

        if (!string.IsNullOrWhiteSpace(node.PlaySound) && _session != null)
            _session.PresentationEvents.Publish(new PlaySoundEvent(node.PlaySound));

        if (!string.IsNullOrWhiteSpace(node.Log) && _session != null)
            _session.PresentationEvents.Publish(new GameMessageEvent(node.Log));

        if (!string.IsNullOrWhiteSpace(node.Trigger))
            TriggerEvent(node.Trigger, depth);
    }

    private EntityRandomEventBranch? PickRandomBranch(IReadOnlyList<EntityRandomEventBranch> branches)
    {
        double total = 0;
        foreach (var b in branches)
            if (b.Weight > 0) total += b.Weight;
        if (total <= 0) return null;
        double roll = (_session?.Random.NextFloat() ?? Random.Shared.NextDouble()) * total;
        double acc = 0;
        foreach (var b in branches)
        {
            if (b.Weight <= 0) continue;
            acc += b.Weight;
            if (roll <= acc) return b;
        }
        return branches[^1];
    }

    private void RecomputeEffective(bool notifyLifecycle)
    {
        var previous = new Dictionary<string, JsonElement>(_effective, StringComparer.Ordinal);
        _effective.Clear();
        foreach (var (id, cfg) in Def.Components)
            _effective[id] = cfg;
        foreach (var groupId in _activeGroups)
        {
            if (!Def.ComponentGroups.TryGetValue(groupId, out var groupMap)) continue;
            foreach (var (id, cfg) in groupMap)
            {
                if (cfg.ValueKind == JsonValueKind.Null)
                    _effective.Remove(id);
                else
                    _effective[id] = cfg;
            }
        }

        if (_boundScopeEntityId == null) return;

        // 移除已不在有效表中的组件，以及配置发生变化的组件（先解绑旧配置再挂载新配置）。
        foreach (var (id, oldCfg) in previous)
        {
            if (!_effective.TryGetValue(id, out var newCfg) || !JsonElementEquals(oldCfg, newCfg))
                DetachComponent(id, oldCfg, notifyLifecycle);
        }
        foreach (var (id, newCfg) in _effective)
        {
            if (!previous.TryGetValue(id, out var oldCfg) || !JsonElementEquals(oldCfg, newCfg))
                AttachComponent(id, newCfg, notifyLifecycle);
        }
    }

    private void AttachComponent(string componentId, JsonElement config, bool fireLifecycle)
    {
        if (_session == null || _boundScopeEntityId == null) return;
        if (!_session.Components.TryResolve(componentId, out var component)) return;

        string boundScope = _boundScopeEntityId;
        if (component.EventSubscriptions.Count > 0)
        {
            List<IDisposable> subs = new(component.EventSubscriptions.Count);
            foreach (var sub in component.EventSubscriptions)
            {
                var scope = new EventScope(boundScope, sub.Role);
                subs.Add(_session.GameplayEvents.Subscribe(
                    sub.EventId,
                    evt => component.OnEvent(new(_session, this, boundScope, config, evt)),
                    sub.Phase,
                    sub.Priority,
                    scope));
            }
            _subscriptions[componentId] = subs;
        }

        if (fireLifecycle)
            component.OnAttach(this, config);
    }

    private void DetachComponent(string componentId, JsonElement config, bool fireLifecycle)
    {
        if (_subscriptions.Remove(componentId, out var subs))
        {
            foreach (var sub in subs) sub.Dispose();
        }
        if (fireLifecycle && _session != null && _session.Components.TryResolve(componentId, out var component))
            component.OnDetach(this, config);
    }

    private static bool JsonElementEquals(JsonElement a, JsonElement b) =>
        a.ValueKind == b.ValueKind && string.Equals(a.GetRawText(), b.GetRawText(), StringComparison.Ordinal);
}
