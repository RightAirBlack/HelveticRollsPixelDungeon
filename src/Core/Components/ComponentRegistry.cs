using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;

namespace HelveticRolls.Core.Components;

/// <summary>线程安全/会话隔离的无状态组件注册表。</summary>
public sealed class ComponentRegistry : IComponentRegistry
{
    private readonly IComponentRegistry? _parent;
    private readonly Dictionary<string, IGameplayComponent> _components = new(StringComparer.Ordinal);

    public ComponentRegistry() { }
    internal ComponentRegistry(IComponentRegistry parent) => _parent = parent;

    public void Register(string id, IGameplayComponent component)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(component);
        _components.Add(id, component);
    }

    public void RegisterOrReplace(string id, IGameplayComponent component)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(component);
        _components[id] = component;
    }

    public bool TryResolve(string id, out IGameplayComponent component)
    {
        if (_components.TryGetValue(id, out component!)) return true;
        if (_parent != null && _parent.TryResolve(id, out component!)) return true;
        component = null!;
        return false;
    }

    public IGameplayComponent Resolve(string id) =>
        TryResolve(id, out var component)
            ? component
            : throw new InvalidDataException($"Unregistered gameplay component: {id}.");

    public T Resolve<T>(string id) where T : class, IGameplayComponent =>
        Resolve(id) as T
            ?? throw new InvalidDataException($"Component '{id}' does not implement {typeof(T).Name}.");

    /// <summary>注册全部内置数据组件、传感器组件、Buff、物品、怪物与附魔组件。</summary>
    public static ComponentRegistry CreateDefault()
    {
        var registry = new ComponentRegistry();

        // 数据与标记组件
        var dataOnly = new DataOnlyComponent();
        foreach (string id in new[]
        {
            ComponentIds.Stats, ComponentIds.PerLevelStats, ComponentIds.StartingLoadout,
            ComponentIds.ExperienceReward, ComponentIds.LootTable, ComponentIds.Halo,
            ComponentIds.StatModifiers, ComponentIds.Intrinsics, ComponentIds.Bag, ComponentIds.ItemStats,
            ComponentIds.FacilityState, ComponentIds.BossMarker
        })
            registry.Register(id, dataOnly);

        // 英雄初始化与传感器/内置规则组件
        registry.Register(ComponentIds.WarriorRules, new WarriorRulesComponent());
        registry.Register(ComponentIds.DamageSensor, new DamageSensorComponent());
        registry.Register(ComponentIds.HpThresholdSensor, new HpThresholdSensorComponent());
        registry.Register(ComponentIds.TerrainSensor, new TerrainSensorComponent());
        registry.Register(ComponentIds.TurnSensor, new TurnSensorComponent());
        registry.Register(ComponentIds.InteractSensor, new InteractSensorComponent());
        registry.Register(ComponentIds.FrozenShatter, new FrozenShatterComponent());
        registry.Register(ComponentIds.WadingTracker, new WadingTrackerComponent());
        registry.Register(ComponentIds.IntrinsicModifiers, new IntrinsicModifiersComponent());

        // 设施组件
        registry.Register(ComponentIds.OpenAlchemyPot, new OpenAlchemyPotComponent());

        // 怪物 AI 与特技组件
        registry.Register(ComponentIds.AiSleeping, new SleepingAiComponent());
        registry.Register(ComponentIds.AiPassive, new PassiveAiComponent());
        registry.Register(ComponentIds.AiFleeing, new FleeingAiComponent());
        registry.Register(ComponentIds.AiFleeLowHp, new FleeingAiComponent());
        registry.Register(ComponentIds.AiHunting, new HuntingAiComponent());
        registry.Register(ComponentIds.AiWandering, new WanderingAiComponent());
        registry.Register(ComponentIds.WaterHeal, new WaterHealAiComponent());
        registry.Register(ComponentIds.GooPumpCharge, new GooPumpChargeAiComponent());
        registry.Register(ComponentIds.UnlockExitOnDeath, new UnlockExitOnDeathComponent());
        registry.Register(ComponentIds.DropExitKey, new DropExitKeyComponent());
        registry.Register(ComponentIds.BoneBurst, new BoneBurstComponent());
        registry.Register(ComponentIds.Steal, new StealComponent());
        registry.Register(ComponentIds.EscapeWithLoot, new EscapeWithLootComponent());
        registry.Register(ComponentIds.ChainPull, new ChainPullComponent());
        registry.Register(ComponentIds.LightningZap, new LightningZapComponent());
        registry.Register(ComponentIds.RaiseSkeleton, new RaiseSkeletonComponent());
        registry.Register(ComponentIds.ChanceApplyBuffOnHit, new InflictBuffComponent());
        registry.Register(ComponentIds.SplitOnHit, new SplitOnHitComponent());

        // Buff 组件
        registry.Register(ComponentIds.DeferredDamage, new DeferredDamageComponent());
        registry.Register(ComponentIds.BurningDot, new WashableDamageOverTimeComponent());
        registry.Register(ComponentIds.OozeDot, new WashableDamageOverTimeComponent());
        registry.Register(ComponentIds.PoisonDot, new PoisonComponent());
        registry.Register(ComponentIds.MagicSleep, new EnforcedSleepComponent());
        registry.Register(ComponentIds.Frighten, new FrightenComponent());
        registry.Register(ComponentIds.SenseMobs, new SenseMobsComponent());
        registry.Register(ComponentIds.Apparition, new ApparitionComponent());
        registry.Register(ComponentIds.BleedingDot, new MissileBleeding());
        registry.Register(ComponentIds.StarvingDot, new StarvationComponent());
        registry.Register(ComponentIds.Regeneration, new RegenerationComponent());
        registry.Register(ComponentIds.Frozen, new FrozenBuffComponent());
        registry.Register(ComponentIds.Drowsy, new DrowsyBuffComponent());
        registry.Register(ComponentIds.WellFed, new WellFedBuffComponent());

        // 武器与护甲附魔组件（事件驱动）
        foreach (string weaponEnchant in new[]
        {
            ComponentIds.Blazing, ComponentIds.Chilling, ComponentIds.Shocking,
            ComponentIds.Vampiric, ComponentIds.Grim, ComponentIds.Elastic,
            ComponentIds.Lucky, ComponentIds.Annoying, ComponentIds.Sacrificial, ComponentIds.Polarized
        })
            registry.Register(weaponEnchant, new EnchantmentProcComponent(weaponEnchant, isArmor: false));

        foreach (string armorGlyph in new[]
        {
            ComponentIds.Brimstone, ComponentIds.Camouflage, ComponentIds.Viscosity,
            ComponentIds.Thorns, ComponentIds.AntiMagic, ComponentIds.Swiftness,
            ComponentIds.Metabolism, ComponentIds.Displacement, ComponentIds.Stench
        })
            registry.Register(armorGlyph, new EnchantmentProcComponent(armorGlyph, isArmor: true));

        // 物品/魔杖/卷轴/药水/神器组件
        ItemComponents.Register(registry);

        return registry;
    }
}
