using System.Runtime.CompilerServices;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Scripting;

// ID 在会话内单调分配，0 表示无来源。角色、物品实例与设施共用编号空间。
// 反查只接受当前楼层角色；旧楼层的编号保留，回到该层时继续有效。
public sealed class ScriptEntityRegistry
{
    private readonly Dictionary<string, int> _actors = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _actorNames = [];
    private readonly Dictionary<string, int> _items = new(StringComparer.Ordinal);
    private sealed record Handle(int Id);
    private readonly ConditionalWeakTable<FacilityInstance, Handle> _facilities = new();
    private int _last;
    internal int ActorId(string instance)
    {
        if (_actors.TryGetValue(instance, out var id)) return id;
        id = checked(++_last);
        _actors.Add(instance, id);
        _actorNames.Add(id, instance);
        return id;
    }
    internal int FacilityId(FacilityInstance facility) =>
        _facilities.GetValue(facility, _ => new(checked(++_last))).Id;

    internal int ItemId(string instance)
    {
        if (!_items.TryGetValue(instance, out int id)) _items.Add(instance, id = checked(++_last));
        return id;
    }

    internal Character? Actor(GameSession session, int id)
    {
        if (!_actorNames.TryGetValue(id, out var name) || session.Hero?.Map == null) return null;
        return session.Hero.Id == name ? session.Hero : session.Mobs.FirstOrDefault(m => m.Id == name);
    }
}
