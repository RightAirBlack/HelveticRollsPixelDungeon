using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Scripting;

// 适配器只复制定义 ID、整数实例 ID 和绑定自己的 params。空参数对 JS 始终表现为 {}。
internal abstract class JsBehavior(ScriptCallback callback)
{
    protected ScriptCallback Callback => callback;
    protected static object Params(JsonElement value) => value.ValueKind == JsonValueKind.Undefined ? new { } : value;
    protected static int Id(Character actor) => actor.Session.ScriptEntities.ActorId(actor.Id);
}

internal sealed class UnavailableBehavior : IItemUseBehavior, IMobBehavior, IBuffBehavior, IFacilityBehavior
{
    public bool CanUse(ItemUse ctx, JsonElement p) => false;
    public void Use(ItemUse ctx, JsonElement p) { }
    public void OnInteract(Character actor, FacilityInstance facility, JsonElement p) { }
}

internal sealed class JsItemUseBehavior(ScriptCallback callback) : JsBehavior(callback), IItemUseBehavior
{
    private static object Context(ItemUse u, JsonElement p) => new { actorId = Id(u.Session.Hero),
        itemId = u.Item.Definition.Id, itemInstanceId = u.Session.ScriptEntities.ItemId(u.Item.Id),
        targetItemId = u.TargetItem?.Definition.Id, targetItemInstanceId = u.TargetItem == null
            ? (int?)null : u.Session.ScriptEntities.ItemId(u.TargetItem.Id),
        targetMobId = u.TargetMob == null ? (int?)null : Id(u.TargetMob), @params = Params(p) };
    public bool CanUse(ItemUse ctx, JsonElement p) => Callback.Invoke("canUse", Context(ctx, p)) == true;
    public void Use(ItemUse ctx, JsonElement p) => Callback.Invoke("use", Context(ctx, p));
}

internal sealed class JsMobBehavior(ScriptCallback callback) : JsBehavior(callback), IMobBehavior
{
    private static object Context(Mob mob, JsonElement p, Character? target = null, Character? attacker = null) =>
        new { actorId = Id(mob), mobId = Id(mob), targetId = target == null ? (int?)null : Id(target),
            attackerId = attacker == null ? (int?)null : Id(attacker), @params = Params(p) };
    public bool TakeTurn(Mob mob, JsonElement p) => Callback.Invoke("takeTurn", Context(mob, p)) == true;
    public void OnHit(Mob mob, Character target, JsonElement p) => Callback.Invoke("onHit", Context(mob, p, target));
    public void OnDamaged(Mob mob, Character attacker, JsonElement p) =>
        Callback.Invoke("onDamaged", Context(mob, p, attacker: attacker));
    public void OnDeath(Mob mob, JsonElement p) => Callback.Invoke("onDeath", Context(mob, p));
}

internal sealed class JsBuffBehavior(ScriptCallback callback) : JsBehavior(callback), IBuffBehavior
{
    private static object Context(Character owner, Buff b, JsonElement p, TerrainType? terrain = null) =>
        new { actorId = Id(owner), ownerId = Id(owner), buffId = b.Definition.Id, b.Age, b.Remaining,
            terrain = terrain?.ToString(), @params = Params(p) };
    public void Apply(Character a, Buff b, JsonElement p) => Callback.Invoke("apply", Context(a, b, p));
    public void Tick(Character a, Buff b, JsonElement p) => Callback.Invoke("tick", Context(a, b, p));
    public void OnTerrain(Character a, Buff b, TerrainType t, JsonElement p) => Callback.Invoke("onTerrain", Context(a, b, p, t));
    public void Remove(Character a, Buff b, JsonElement p) => Callback.Invoke("remove", Context(a, b, p));
}

internal sealed class JsFacilityBehavior(ScriptCallback callback) : JsBehavior(callback), IFacilityBehavior
{
    public void OnInteract(Character actor, FacilityInstance facility, JsonElement p) => Callback.Invoke("onInteract",
        new { actorId = Id(actor), facilityId = actor.Session.ScriptEntities.FacilityId(facility),
            defId = facility.Definition.Id, facility.Position.X, facility.Position.Y, @params = Params(p) });
}
