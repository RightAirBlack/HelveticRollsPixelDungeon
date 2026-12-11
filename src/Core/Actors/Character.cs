using System.Text.Json;
using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Stats;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Fov;

namespace HelveticRolls.Core.Actors;

public enum Faction { Player, Enemy, Neutral }

/// <summary>
/// 对照原版 Char.kt 的角色基类：
/// - 统一管理属性集、视野、Buff 列表（Buff 本身作为独立 Actor 由 Scheduler 调度）以及生命/伤害/移动钩子
/// </summary>
public abstract class Character : Actor
{
    protected Character(GameSession session, string id, ActorDefinition definition, Faction faction, int priority)
        : base(id, priority)
    {
        Session = session;
        Definition = definition;
        Faction = faction;
        Stats = new(session.Database.Stats);
        foreach (var (stat, value) in definition.BaseStats) Stats.SetBase(stat, value);
    }

    public GameSession Session { get; }
    public ActorDefinition Definition { get; }
    public Faction Faction { get; }
    public StatSet Stats { get; }
    public int Hp => (int)Stat("hp");
    public int MaxHp => (int)Stat("max_hp");
    private IReadOnlySet<GridPoint> _fieldOfView = new HashSet<GridPoint>();
    public IReadOnlySet<GridPoint> FieldOfView => this is Hero && Map != null ? Map.CurrentView : _fieldOfView;
    private readonly List<Buff> _buffs = [];
    public IReadOnlyList<Buff> Buffs => _buffs.AsReadOnly();
    internal double Stat(string id) => Stats.GetFinal("base:" + id);
    internal bool HasTag(string tag) => _buffs.Any(b => b.Definition.Tags.Contains(tag));
    internal void RefreshVision() => _fieldOfView = this is Hero
        ? ShadowcastFov.Compute(Map!, Position, HeroVisionRadius())
        : ShadowcastFov.Scan(Map!, Position, (int)Stat("view_distance"));

    private static bool AffectsVision(Buff buff) => buff.Definition.Id is "base:light" or "base:blindness"
        || buff.Definition.Tags.Any(t => t is "illuminated" or "blind")
        || buff.Definition.Modifiers.Any(m => m.StatId == "base:view_distance");

    private int HeroVisionRadius()
    {
        if (HasTag("blind") || Buffs.Any(b => b.Definition.Id == "base:blindness")) return 1;
        int radius = (int)Stat("view_distance");
        return HasTag("illuminated") || Buffs.Any(b => b.Definition.Id == "base:light") ? Math.Max(8, radius) : radius;
    }

    internal double TickRemainder { get; set; }

    protected internal override void OnAdd()
    {
        if (Scheduler == null) return;
        foreach (var buff in _buffs.ToArray())
        {
            if (buff.IsAlive && buff.Scheduler == null)
                Scheduler.Add(buff);
        }
    }

    protected internal override void OnRemove()
    {
        // 楼层冻结/切换时，怪物被移出调度器，挂载的 Buff 同步挂起但不清除状态。
        foreach (var buff in _buffs.ToArray())
            buff.Scheduler?.Remove(buff);
    }

    public bool Move(GridPoint step, bool travelling = true)
    {
        _ = travelling;
        return Session.TryStep(this, step);
    }

    public void ApplyBuff(string id) => ApplyBuff(id, null);

    internal void ApplyBuff(string id, int? duration)
    {
        if (!IsAlive) return;
        var definition = Session.Database.Buffs[id];
        var existing = _buffs.Find(b => b.Definition.Id == id);
        if (existing != null)
        {
            existing.Remaining = duration ?? definition.DefaultDuration;
            existing.Age = 0;
            return;
        }
        var buff = new Buff($"buff:{Id}:{id}:{Session.NextSerial()}", definition, duration ?? definition.DefaultDuration);
        buff.AttachTo(this);
    }

    internal bool AttachBuffInternal(Buff buff)
    {
        if (!IsAlive || _buffs.Contains(buff)) return false;
        _buffs.Add(buff);
        foreach (var modifier in buff.Definition.Modifiers)
            Stats.AddModifier(modifier with { SourceId = buff.Definition.Id });

        if (Scheduler is { } scheduler && buff.Scheduler == null)
            scheduler.Add(buff);

        Session.Events.Publish(new BuffChangedEvent(Id, buff.Definition.Id, true));
        foreach (var (handler, p) in Hooks(buff, "apply")) handler.Apply(this, buff, p);
        if (Map != null)
        {
            TerrainInteraction(buff, Map[Position]);
            if (this is Hero && AffectsVision(buff)) RefreshVision();
        }
        return true;
    }

    internal void DetachBuffInternal(Buff buff)
    {
        if (!_buffs.Remove(buff)) return;
        buff.Scheduler?.Remove(buff);
        Stats.RemoveSource(buff.Definition.Id);
        if (Map != null && this is Hero && AffectsVision(buff)) RefreshVision();
        Session.Events.Publish(new BuffChangedEvent(Id, buff.Definition.Id, false));
        // 移除回调可重新施加同一 Buff，先结清旧修正与事件，保留新实例的修正。
        foreach (var (handler, p) in Hooks(buff, "remove")) handler.Remove(this, buff, p);
    }

    internal void RemoveBuff(Buff buff) => buff.Detach();

    internal void TickBuff(Buff buff)
    {
        if (!IsAlive || !_buffs.Contains(buff)) return;
        foreach (var (handler, p) in Hooks(buff, "tick"))
            if (IsAlive && buff.IsAlive) handler.Tick(this, buff, p);
    }

    internal void OnTerrain(TerrainType terrain)
    {
        foreach (var buff in _buffs.ToArray()) TerrainInteraction(buff, terrain);
    }

    private void TerrainInteraction(Buff buff, TerrainType terrain)
    {
        foreach (var (handler, p) in Hooks(buff, "terrain")) handler.OnTerrain(this, buff, terrain, p);
    }

    private IEnumerable<(IBuffBehavior, JsonElement)> Hooks(Buff buff, string trigger) =>
        Session.Behaviors.Bind<IBuffBehavior>(buff.Definition.Behaviors, trigger);

    /// <summary>读档时直接还原 Buff 实例列表（不重复触发 Apply 回调，避免二次伤害或重置冷却）。</summary>
    internal void RestoreBuff(BuffDefinition definition, int remaining, int age)
    {
        var buff = new Buff($"buff:{Id}:{definition.Id}:{Session.NextSerial()}", definition, remaining)
        {
            Age = age,
            Time = Time
        };
        buff.BindTargetForRestore(this);
        _buffs.Add(buff);
    }

    internal void MarkDeadForRestore() => IsAlive = Hp > 0;

    public void Heal(int amount, string cause)
    {
        if (!IsAlive || amount <= 0) return;
        int delta = Math.Min(amount, MaxHp - Hp);
        if (delta <= 0) return;
        Stats.SetBase("base:hp", Hp + delta);
        Session.Events.Publish(new HealthChangedEvent(Id, delta, cause));
    }

    internal void Damage(int amount, string cause, Character? source = null)
    {
        if (IsAlive && amount > 0 && Session.Combat.FinalDamage(source, this, amount, cause) is int damage)
        {
            if (damage > 0 && this is Hero hero && cause is "magic" or "wand" or "lightning" or "fire" or "burning" or "base:burning" or "frost" or "light")
                damage = EnchantmentBehaviors.Trigger(Session, hero.Inventory.Equipped(EquipmentSlot.Armor),
                    source ?? this, this, damage, cause, armor: true);
            ApplyDamage(damage, cause, source);
        }
    }

    internal void ApplyDamage(int amount, string cause) => ApplyDamage(amount, cause, null);

    internal void ApplyDamage(int amount, string cause, Character? source)
    {
        if (!IsAlive || amount <= 0) return;
        int delta = Math.Min(Hp, amount);
        Stats.SetBase("base:hp", Hp - delta);
        IsAlive = Hp > 0;
        bool died = !IsAlive;
        if (!died && this is Mob mob && source != null) mob.AlertOnDamage(source);
        Session.Events.Publish(new HealthChangedEvent(Id, -delta, cause));
        // Break frost encasement on physical hits and leave brief chill behind.
        if (delta > 0 && IsAlive && cause is "melee" or "throw" or "gun" or "blast" or "trap")
        {
            if (Buffs.FirstOrDefault(b => b.Definition.Id == "base:frozen") is { } frozen)
            {
                RemoveBuff(frozen);
                if (Session.Database.Buffs.TryGet("base:chilled", out _))
                    ApplyBuff("base:chilled", 4);
            }
        }
        if (died && this is Hero) Session.RecordHeroDeathCause(cause, source);
        // 监听器可能同步造成第二次伤害；只由真正扣尽 HP 的那次调用结算死亡。
        if (died) Session.OnDeath(this);
    }
}
