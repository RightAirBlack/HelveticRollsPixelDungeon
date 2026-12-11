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
            : _parent?.Resolve<T>(id) ?? throw new InvalidDataException($"未注册的 {typeof(T).Name} 行为 {id}。");

    public void RegisterOrReplace<T>(string id, T behavior) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        _handlers[(typeof(T), id)] = behavior ?? throw new ArgumentNullException(nameof(behavior));
    }

    public static BehaviorRegistry CreateDefault()
    {
        var registry = new BehaviorRegistry();
        registry.Register<IHeroSetupBehavior>("warrior_rules", new HeroSetup());
        ItemBehaviors.Register(registry);
        registry.Register<IFacilityBehavior>("open_alchemy_pot", new OpenAlchemyPot());
        registry.Register<IMobBehavior>("standard_ai", new StandardAi());
        registry.Register<IMobBehavior>("ai_sleeping", new SleepingAi());
        registry.Register<IMobBehavior>("ai_passive", new PassiveAi());
        registry.Register<IMobBehavior>("ai_flee_low_hp", new FleeLowHpAi());
        registry.Register<IMobBehavior>("ai_hunting", new HuntingAi());
        registry.Register<IMobBehavior>("ai_wandering", new WanderingAi());
        registry.Register<IMobBehavior>("water_heal", new WaterHealAi());
        registry.Register<IMobBehavior>("goo_pump_charge", new GooPumpChargeAi());
        registry.Register<IMobBehavior>("unlock_exit_on_death", new UnlockExitOnDeath());
        registry.Register<IBuffBehavior>("deferred_damage", new DeferredDamage());
        registry.Register<IBuffBehavior>("burning_dot", new WashableDamageOverTime());
        registry.Register<IBuffBehavior>("poison_dot", new Poison());
        registry.Register<IBuffBehavior>("magic_sleep", new EnforcedSleep());
        registry.Register<IBuffBehavior>("frighten", new Frighten());
        registry.Register<IBuffBehavior>("sense_mobs", new SenseMobs());
        registry.Register<IBuffBehavior>("apparition", new Apparition());
        registry.Register<IBuffBehavior>("ooze_dot", new WashableDamageOverTime());
        registry.Register<IBuffBehavior>("bleeding_dot", new Bleeding());
        registry.Register<IBuffBehavior>("starving_dot", new Starvation());
        registry.Register<IBuffBehavior>("regeneration", new Regeneration());
        registry.Register<IBuffBehavior>("frozen", new FrozenBuff());
        registry.Register<IBuffBehavior>("drowsy", new DrowsyBuff());
        registry.Register<IBuffBehavior>("well_fed", new WellFedBuff());
        registry.Register<IMobBehavior>("chance_apply_buff_on_hit", new InflictBuff());
        registry.Register<IMobBehavior>("split_on_hit", new SplitOnHit());
        registry.Register<IMobBehavior>("goo_boss_ai", new GooBoss());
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
