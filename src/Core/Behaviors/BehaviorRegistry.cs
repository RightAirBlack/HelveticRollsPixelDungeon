using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Behaviors;

public interface IItemUseBehavior
{
    bool CanUse(ItemUse context, JsonElement parameters) => true;
    void Use(ItemUse context, JsonElement parameters);
}

public sealed record ItemUse(GameSession Session, ItemInstance Item, ItemInstance? TargetItem, Mob? TargetMob)
{
    internal bool ProjectileHit { get; set; }
    public Common.GridPoint? TargetPosition { get; init; }
    public string? ChoiceParam { get; init; }
}

public interface IMobBehavior
{
    bool TakeTurn(Mob mob, JsonElement parameters) => false;
    void OnHit(Mob mob, Character target, JsonElement parameters) { }
    void OnDamaged(Mob mob, Character attacker, JsonElement parameters) { }
    void OnDeath(Mob mob, JsonElement parameters) { }
}

public interface IBuffBehavior
{
    void Apply(Character owner, Buff buff, JsonElement parameters) { }
    void Tick(Character owner, Buff buff, JsonElement parameters) { }
    void OnTerrain(Character owner, Buff buff, TerrainType terrain, JsonElement parameters) { }
    void Remove(Character owner, Buff buff, JsonElement parameters) { }
}

public interface IHeroSetupBehavior
{
    void Configure(Hero hero, JsonElement parameters);
}

public interface IFacilityBehavior
{
    void OnInteract(Character actor, FacilityInstance facility, JsonElement parameters);
}

/// <summary>按契约与 behavior_id 解析处理器；每次调用传入绑定自身的 JSON 参数对象。
/// 脚本适配器按同一契约注册，显式覆盖仅替换相同类型和标识的行为。</summary>
public interface IBehaviorRegistry
{
    void Register<T>(string id, T behavior) where T : class;
    void RegisterOrReplace<T>(string id, T behavior) where T : class => Register(id, behavior);
    T Resolve<T>(string id) where T : class;
}

public sealed class BehaviorRegistry : IBehaviorRegistry
{
    private readonly IBehaviorRegistry? _parent;
    public BehaviorRegistry() { }
    internal BehaviorRegistry(IBehaviorRegistry parent) => _parent = parent;
    private readonly Dictionary<(Type, string), object> _handlers = [];
    public void Register<T>(string id, T behavior) where T : class =>
        _handlers.Add((typeof(T), id), behavior ?? throw new ArgumentNullException(nameof(behavior)));

    public T Resolve<T>(string id) where T : class =>
        _handlers.TryGetValue((typeof(T), id), out var handler) ? (T)handler
            : _parent?.Resolve<T>(id) ?? throw new InvalidDataException($"Unregistered {typeof(T).Name} behavior: {id}.");

    public void RegisterOrReplace<T>(string id, T behavior) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        _handlers[(typeof(T), id)] = behavior ?? throw new ArgumentNullException(nameof(behavior));
    }

    public static BehaviorRegistry CreateDefault()
    {
        var registry = new BehaviorRegistry();
        registry.Register<IHeroSetupBehavior>(BehaviorIds.WarriorRules, new HeroSetup());
        ItemBehaviors.Register(registry);
        registry.Register<IFacilityBehavior>(BehaviorIds.OpenAlchemyPot, new OpenAlchemyPot());
        registry.Register<IMobBehavior>(BehaviorIds.AiSleeping, new SleepingAi());
        registry.Register<IMobBehavior>(BehaviorIds.AiPassive, new PassiveAi());
        registry.Register<IMobBehavior>(BehaviorIds.AiFleeing, new FleeingAi());
        registry.Register<IMobBehavior>(BehaviorIds.AiFleeLowHp, new FleeingAi());
        registry.Register<IMobBehavior>(BehaviorIds.AiHunting, new HuntingAi());
        registry.Register<IMobBehavior>(BehaviorIds.AiWandering, new WanderingAi());
        registry.Register<IMobBehavior>(BehaviorIds.WaterHeal, new WaterHealAi());
        registry.Register<IMobBehavior>(BehaviorIds.GooPumpCharge, new GooPumpChargeAi());
        registry.Register<IMobBehavior>(BehaviorIds.UnlockExitOnDeath, new UnlockExitOnDeath());
        registry.Register<IMobBehavior>(BehaviorIds.DropExitKey, new DropExitKey());
        registry.Register<IMobBehavior>(BehaviorIds.BoneBurst, new BoneBurst());
        registry.Register<IMobBehavior>(BehaviorIds.Steal, new Steal());
        registry.Register<IMobBehavior>(BehaviorIds.EscapeWithLoot, new EscapeWithLoot());
        registry.Register<IMobBehavior>(BehaviorIds.ChainPull, new ChainPull());
        registry.Register<IMobBehavior>(BehaviorIds.LightningZap, new LightningZap());
        registry.Register<IMobBehavior>(BehaviorIds.RaiseSkeleton, new RaiseSkeleton());
        registry.Register<IBuffBehavior>(BehaviorIds.DeferredDamage, new DeferredDamage());
        registry.Register<IBuffBehavior>(BehaviorIds.BurningDot, new WashableDamageOverTime());
        registry.Register<IBuffBehavior>(BehaviorIds.PoisonDot, new Poison());
        registry.Register<IBuffBehavior>(BehaviorIds.MagicSleep, new EnforcedSleep());
        registry.Register<IBuffBehavior>(BehaviorIds.Frighten, new Frighten());
        registry.Register<IBuffBehavior>(BehaviorIds.SenseMobs, new SenseMobs());
        registry.Register<IBuffBehavior>(BehaviorIds.Apparition, new Apparition());
        registry.Register<IBuffBehavior>(BehaviorIds.OozeDot, new WashableDamageOverTime());
        registry.Register<IBuffBehavior>(BehaviorIds.BleedingDot, new MissileBleeding());
        registry.Register<IBuffBehavior>(BehaviorIds.StarvingDot, new Starvation());
        registry.Register<IBuffBehavior>(BehaviorIds.Regeneration, new Regeneration());
        registry.Register<IBuffBehavior>(BehaviorIds.Frozen, new FrozenBuff());
        registry.Register<IBuffBehavior>(BehaviorIds.Drowsy, new DrowsyBuff());
        registry.Register<IBuffBehavior>(BehaviorIds.WellFed, new WellFedBuff());
        registry.Register<IMobBehavior>(BehaviorIds.ChanceApplyBuffOnHit, new InflictBuff());
        registry.Register<IMobBehavior>(BehaviorIds.SplitOnHit, new SplitOnHit());
        return registry;
    }
}

internal static class Parameters
{
    internal static int Int(this JsonElement p, string key) => p.GetProperty(key).GetInt32();
    internal static double Number(this JsonElement p, string key) => p.GetProperty(key).GetDouble();
    internal static string Text(this JsonElement p, string key) => p.GetProperty(key).GetString()!;
    internal static IEnumerable<(T Behavior, JsonElement Params)> Bind<T>(this IBehaviorRegistry registry,
        IEnumerable<BehaviorBinding> bindings, string? trigger = null) where T : class =>
        bindings.Where(b => b.Trigger == null || b.Trigger == trigger)
            .Select(b => (registry.Resolve<T>(b.BehaviorId), b.Params.GetValueOrDefault()));
}
