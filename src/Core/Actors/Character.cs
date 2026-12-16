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
    protected Character(GameSession session, string id, ActorDef def, Faction faction, int priority)
        : base(id, priority)
    {
        Session = session;
        Faction = faction;
        Stats = new(session.Database.Stats);
        foreach (var (stat, value) in def.BaseStats) Stats.SetBase(stat, value);
    }

    public GameSession Session { get; }
    public abstract ActorDef Def { get; }
    public Faction Faction { get; }
    public StatSet Stats { get; }
    public int Hp => (int)Stats.GetFinal(BaseStatIds.Hp);
    public int MaxHp => (int)Stats.GetFinal(BaseStatIds.MaxHp);
    private IReadOnlySet<GridPoint> _fieldOfView = new HashSet<GridPoint>();
    public IReadOnlySet<GridPoint> FieldOfView => this is Hero && Map != null ? Map.CurrentView : _fieldOfView;
    private readonly List<Buff> _buffs = [];
    public IReadOnlyList<Buff> Buffs => _buffs.AsReadOnly();
    internal double Stat(string id) => Stats.GetFinal(DataCategories.BasePrefix + id);
    public bool IsLevitating => HasTag(DefTags.Levitating);
    internal bool HasTag(string tag) => _buffs.Any(b => b.Def.Tags.Contains(tag));
    private (LevelMap Map, GridPoint Origin, int Radius, long Revision)? _lastScan;

    /// <summary>英雄视野同步探索记录。怪物静止且遮挡未变时复用可见格，角色位置和隐身仍逐回合判定。</summary>
    internal void RefreshVision()
    {
        var map = Map!;
        if (this is Hero)
        {
            _fieldOfView = ShadowcastFov.Compute(map, Position, HeroVisionRadius());
            return;
        }
        int radius = HasTag(DefTags.Blind) ? 1 : (int)Stats.GetFinal(BaseStatIds.ViewDistance);
        var scan = (map, Position, radius, map.VisionRevision);
        if (_lastScan == scan) return;
        _fieldOfView = ShadowcastFov.Scan(map, Position, radius);
        _lastScan = scan;
    }

    private static bool AffectsVision(Buff buff) => buff.Def.Id is BaseBuffIds.Light or BaseBuffIds.Blindness
        || buff.Def.Tags.Any(t => t is DefTags.Illuminated or DefTags.Blind)
        || buff.Def.Modifiers.Any(m => m.StatId == BaseStatIds.ViewDistance);

    /// <summary>黑暗层只压缩英雄的基础视距，先按原版四舍五入，再应用照明保底。失明优先。</summary>
    /// <returns>当前楼层与状态共同决定的视距。</returns>
    public int HeroVisionRadius()
    {
        if (HasTag(DefTags.Blind) || Buffs.Any(b => b.Def.Id == BaseBuffIds.Blindness)) return 1;
        int radius = (int)Stats.GetFinal(BaseStatIds.ViewDistance);
        if (Map is { RegionId: BaseRegionIds.Halls, HasRoomSchedule: true } halls)
            radius = Math.Min(radius, 26 - halls.Depth);
        if (Map?.Feeling == LevelFeeling.Dark) radius = Math.Max(1, (radius * 5 + 4) / 8);
        return HasTag(DefTags.Illuminated) || Buffs.Any(b => b.Def.Id == BaseBuffIds.Light) ? Math.Max(6, radius) : radius;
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
        var def = Session.Database.Buffs[id];
        var existing = _buffs.Find(b => b.Def.Id == id);
        if (existing != null)
        {
            existing.Remaining = duration ?? def.DefaultDuration;
            existing.Age = 0;
            return;
        }
        var buff = new Buff($"buff:{Id}:{id}:{Session.NextSerial()}", def, duration ?? def.DefaultDuration);
        buff.AttachTo(this);
    }

    internal bool AttachBuffInternal(Buff buff)
    {
        if (!IsAlive || _buffs.Contains(buff)) return false;
        _buffs.Add(buff);
        foreach (var modifier in buff.Def.Modifiers)
            Stats.AddModifier(modifier with { SourceId = buff.Def.Id });

        if (Scheduler is { } scheduler && buff.Scheduler == null)
            scheduler.Add(buff);

        Session.Events.Publish(new BuffChangedEvent(Id, buff.Def.Id, true));
        foreach (var (handler, p) in Hooks(buff, BehaviorTriggers.Apply)) handler.Apply(this, buff, p);
        if (Map != null)
        {
            if (buff.Def.Tags.Contains(DefTags.Levitating)) RefreshWading();
            TerrainInteraction(buff, Map[Position]);
            if (this is Hero && AffectsVision(buff)) RefreshVision();
        }
        return true;
    }

    internal void DetachBuffInternal(Buff buff)
    {
        if (!_buffs.Remove(buff)) return;
        buff.Scheduler?.Remove(buff);
        Stats.RemoveSource(buff.Def.Id);
        if (Map != null && this is Hero && AffectsVision(buff)) RefreshVision();
        Session.Events.Publish(new BuffChangedEvent(Id, buff.Def.Id, false));
        // 移除回调可重新施加同一 Buff，先结清旧修正与事件，保留新实例的修正。
        foreach (var (handler, p) in Hooks(buff, BehaviorTriggers.Remove)) handler.Remove(this, buff, p);
        if (Map != null && IsAlive && buff.Def.Tags.Contains(DefTags.Levitating) && !IsLevitating)
        {
            RefreshWading();
            if (this is Hero) Session.LandHero();
        }
    }

    internal void RemoveBuff(Buff buff) => buff.Detach();

    internal void TickBuff(Buff buff)
    {
        if (!IsAlive || !_buffs.Contains(buff)) return;
        foreach (var (handler, p) in Hooks(buff, BehaviorTriggers.Tick))
            if (IsAlive && buff.IsAlive) handler.Tick(this, buff, p);
    }

    internal void OnTerrain(TerrainType terrain)
    {
        RefreshWading();
        foreach (var buff in _buffs.ToArray()) TerrainInteraction(buff, terrain);
    }

    /// <summary>涉水是环境状态，离开深水或浮空时立即移除，避免叠加到下一次移动。</summary>
    internal void RefreshWading()
    {
        var current = _buffs.Find(b => b.Def.Id == BaseBuffIds.Wading);
        if (Map != null && Map[Position] == TerrainType.DeepWater && !IsLevitating)
        {
            if (current == null) ApplyBuff(BaseBuffIds.Wading);
        }
        else current?.Detach();
    }

    private void TerrainInteraction(Buff buff, TerrainType terrain)
    {
        foreach (var (handler, p) in Hooks(buff, BehaviorTriggers.Terrain)) handler.OnTerrain(this, buff, terrain, p);
    }

    private IEnumerable<(IBuffBehavior, JsonElement)> Hooks(Buff buff, string trigger) =>
        Session.Behaviors.Bind<IBuffBehavior>(buff.Def.Behaviors, trigger);

    /// <summary>读档时直接还原 Buff 实例列表（不重复触发 Apply 回调，避免二次伤害或重置冷却）。</summary>
    internal void RestoreBuff(BuffDef def, int remaining, int age)
    {
        var buff = new Buff($"buff:{Id}:{def.Id}:{Session.NextSerial()}", def, remaining)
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
        Stats.SetBase(BaseStatIds.Hp, Hp + delta);
        Session.Events.Publish(new HealthChangedEvent(Id, delta, cause));
    }

    internal void Damage(int amount, string cause, Character? source = null)
    {
        if (IsAlive && amount > 0 && Session.Combat.FinalDamage(source, this, amount, cause) is int damage)
        {
            if (damage > 0 && this is Hero hero && cause is "magic" or "wand" or "lightning" or "fire" or "burning" or BaseBuffIds.Burning or "frost" or "light")
                damage = EnchantmentBehaviors.Trigger(Session, hero.Inventory.Equipped(EquipmentSlot.Armor),
                    source ?? this, this, damage, cause, armor: true);
            ApplyDamage(damage, cause, source);
        }
    }

    internal void ApplyDamage(int amount, string cause) => ApplyDamage(amount, cause, null);

    internal void ApplyDamage(int amount, string cause, Character? source)
    {
        // 直接扣血也必须经过此处，覆盖饥饿、持续伤害及绕过战斗结算的致死效果。
        if (!IsAlive || amount <= 0 || this is Hero && Session.IsInvincible) return;
        int delta = Math.Min(Hp, amount);
        Stats.SetBase(BaseStatIds.Hp, Hp - delta);
        IsAlive = Hp > 0;
        bool died = !IsAlive;
        if (!died && this is Mob mob)
        {
            if (source != null) mob.AlertOnDamage(source);
            else if (mob.State == MobState.Sleeping) mob.Alerted = true;
        }
        Session.Events.Publish(new HealthChangedEvent(Id, -delta, cause));
        // Break frost encasement on physical hits and leave brief chill behind.
        if (delta > 0 && IsAlive && cause is "melee" or "throw" or "gun" or "blast" or "trap")
        {
            if (Buffs.FirstOrDefault(b => b.Def.Id == BaseBuffIds.Frozen) is { } frozen)
            {
                RemoveBuff(frozen);
                if (Session.Database.Buffs.TryGet(BaseBuffIds.Chilled, out _))
                    ApplyBuff(BaseBuffIds.Chilled, 4);
            }
        }
        if (died && this is Hero) Session.RecordHeroDeathCause(cause, source);
        // 监听器可能同步造成第二次伤害；只由真正扣尽 HP 的那次调用结算死亡。
        if (died) Session.OnDeath(this);
    }
}
