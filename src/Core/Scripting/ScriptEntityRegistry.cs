using System.Runtime.CompilerServices;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Scripting;

/// <summary>
/// 在会话内为角色、物品实例与设施分配单调递增的整数脚本句柄，隔离真实内部字符串 ID；
/// 支持从整数句柄安全反查当前楼层/背包中仍有效的 <see cref="ComponentHost"/>。
/// </summary>
public sealed class ScriptEntityRegistry
{
    private readonly Dictionary<string, int> _actors = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _actorNames = [];
    private readonly Dictionary<string, int> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _rawIds = [];
    private readonly Dictionary<string, int> _rawToId = new(StringComparer.Ordinal);
    private sealed record Handle(int Id);
    private readonly ConditionalWeakTable<FacilityInstance, Handle> _facilities = new();
    private int _last;

    internal int ActorId(string instance)
    {
        if (_actors.TryGetValue(instance, out var id)) return id;
        id = checked(++_last);
        _actors.Add(instance, id);
        _actorNames.Add(id, instance);
        _rawIds[id] = instance;
        _rawToId[instance] = id;
        return id;
    }

    internal int FacilityId(FacilityInstance facility) =>
        _facilities.GetValue(facility, f =>
        {
            int id = checked(++_last);
            _rawIds[id] = f.Id;
            _rawToId[f.Id] = id;
            return new(id);
        }).Id;

    internal int ItemId(string instance)
    {
        if (_items.TryGetValue(instance, out int id)) return id;
        id = checked(++_last);
        _items.Add(instance, id);
        _rawIds[id] = instance;
        _rawToId[instance] = id;
        return id;
    }

    internal int EntityIdForHost(ComponentHost host)
    {
        if (_rawToId.TryGetValue(host.EntityId, out int existing)) return existing;
        int id = checked(++_last);
        _rawIds[id] = host.EntityId;
        _rawToId[host.EntityId] = id;
        return id;
    }

    internal bool TryGetRawEntityId(int id, out string entityId) =>
        _rawIds.TryGetValue(id, out entityId!);

    internal Character? Actor(GameSession session, int id)
    {
        if (!_actorNames.TryGetValue(id, out var name) || session.Hero?.Map == null) return null;
        return session.Hero.Id == name ? session.Hero : session.Mobs.FirstOrDefault(m => m.Id == name);
    }

    internal ComponentHost? ResolveHost(GameSession session, int id)
    {
        if (session.Hero?.Map == null || !_rawIds.TryGetValue(id, out string? rawId)) return null;
        return session.FindComponentHost(rawId);
    }
}
