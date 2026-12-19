using System.Text.Json;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Intrinsics;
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
    protected Character(GameSession session, string id, ActorDef def, Faction faction, int priority, bool restoreMode = false)
        : base(id, priority)
    {
        Session = session;
        Faction = faction;
        Stats = new(session.Database.Stats);
        foreach (var (stat, value) in def.BaseStats) Stats.SetBase(stat, value);
        Intrinsics = new(session.Database.Intrinsics);
        foreach (var (intrinsic, value) in def.BaseIntrinsics) Intrinsics.InitializeBase(intrinsic, value);
        Components = new(id, def, session);
        if (!restoreMode)
        {
            Components.BindScope(id);
            Components.TriggerEvent(EntityEventIds.OnSpawn);
        }
    }

    public GameSession Session { get; }
    public abstract ActorDef Def { get; }
    public ComponentHost Components { get; }
    public Faction Faction { get; }
    public StatSet Stats { get; }
    public IntrinsicSet Intrinsics { get; }
    public int Hp => (int)Stats.GetFinal(BaseStatIds.Hp);
    public int MaxHp => (int)Stats.GetFinal(BaseStatIds.MaxHp);
    private IReadOnlySet<GridPoint> _fieldOfView = new HashSet<GridPoint>();
    public IReadOnlySet<GridPoint> FieldOfView => this is Hero && Map != null ? Map.CurrentView : _fieldOfView;
    private readonly List<Buff> _buffs = [];
    public IReadOnlyList<Buff> Buffs => _buffs.AsReadOnly();
    internal double Stat(string id) => Stats.GetFinal(DataCategories.BasePrefix + id);
    public bool IsFlying => Intrinsics.GetBool(BaseIntrinsicIds.Flyable);
    public bool CanWalk => Intrinsics.GetBool(BaseIntrinsicIds.Walkable);
    public bool CanSwim => Intrinsics.GetBool(BaseIntrinsicIds.Swimmable) || Intrinsics.GetBool(BaseIntrinsicIds.Aquatic);
    public bool IsAquatic => Intrinsics.GetBool(BaseIntrinsicIds.Aquatic);
    public bool IsPhasing => Intrinsics.GetBool(BaseIntrinsicIds.Phasing);
    public int Hands => Intrinsics.GetInt(BaseIntrinsicIds.Hand);
    public string BrainLevel => Intrinsics.GetEnum(BaseIntrinsicIds.Brain);
    public bool IsMindless => BrainLevel == BrainLevels.Mindless;
    public bool HasEyes => Intrinsics.GetInt(BaseIntrinsicIds.Eyes) > 0;
    public bool HasMouth => Intrinsics.GetBool(BaseIntrinsicIds.Mouth);
    public bool CanOpenDoors => Intrinsics.GetBool(BaseIntrinsicIds.CanOpenDoors);
    public bool IsLiving => Intrinsics.GetBool(BaseIntrinsicIds.Living);
    public bool IsUndead => Intrinsics.GetBool(BaseIntrinsicIds.Undead);
    public bool IsInorganic => Intrinsics.GetBool(BaseIntrinsicIds.Inorganic);
    public bool IsConstruct => Intrinsics.GetBool(BaseIntrinsicIds.Construct);
    public bool IsBreathless => Intrinsics.GetBool(BaseIntrinsicIds.Breathless);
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
        int radius = !HasEyes || HasTag(DefTags.Blind) ? 1 : (int)Stats.GetFinal(BaseStatIds.ViewDistance);
        var scan = (map, Position, radius, map.VisionRevision);
        if (_lastScan == scan) return;
        _fieldOfView = ShadowcastFov.Scan(map, Position, radius);
        _lastScan = scan;
    }

    private static bool AffectsVision(Buff buff) => buff.Def.Id is BaseBuffIds.Light or BaseBuffIds.Blindness
        || buff.Def.Tags.Any(t => t is DefTags.Illuminated or DefTags.Blind)
        || buff.Def.Modifiers.Any(m => m.StatId == BaseStatIds.ViewDistance)
        || buff.Def.IntrinsicModifiers.Any(m => m.IntrinsicId == BaseIntrinsicIds.Eyes);

    /// <summary>黑暗层只压缩英雄的基础视距，先按原版四舍五入，再应用照明保底。失明或无眼优先。</summary>
    /// <returns>当前楼层与状态共同决定的视距。</returns>
    public int HeroVisionRadius()
    {
        if (!HasEyes || HasTag(DefTags.Blind) || Buffs.Any(b => b.Def.Id == BaseBuffIds.Blindness)) return 1;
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

    /// <summary>按角色当前心智与生理内在能力判定是否免疫指定 Buff。</summary>
    internal bool IsImmuneToBuff(BuffDef def)
    {
        if (IsMindless)
        {
            if (def.Id is BaseBuffIds.Terror or BaseBuffIds.Sleep or BaseBuffIds.Drowsy or BaseBuffIds.Vertigo)
                return true;
            if (def.Tags.Any(t => t is DefTags.Terrified or DefTags.Terror or DefTags.Dread
                or DefTags.Asleep or DefTags.Drowsy or DefTags.Vertigo or DefTags.Confused))
                return true;
        }
        if (IsUndead || IsInorganic || IsConstruct)
        {
            if (def.Id is BaseBuffIds.Bleeding or BaseBuffIds.Poison || def.Tags.Contains(DefTags.Poisoned))
                return true;
        }
        return false;
    }

    /// <summary>内在能力（如眼数、飞行）变动后同步视野、涉水与深渊/陷阱落地。</summary>
    internal void SyncIntrinsicSideEffects(bool hadEyes, bool wasFlying)
    {
        if (Map == null) return;
        if (this is Hero && hadEyes != HasEyes) RefreshVision();
        if (wasFlying != IsFlying)
        {
            if (IsAlive && wasFlying && !IsFlying) Session.LandActor(this);
            if (IsAlive) RefreshWading();
        }
    }

    /// <summary>从角色有效组件、Buff 与穿戴装备确定性重建所有内置来源的内在能力修改器（保留脚本域来源）。</summary>
    internal void RebuildDerivedIntrinsics()
    {
        Intrinsics.RemoveSourcesWithPrefix(IntrinsicSourcePrefixes.Component, IntrinsicSourcePrefixes.Buff, IntrinsicSourcePrefixes.Item);

        if (Components.TryGetConfig(ComponentIds.IntrinsicModifiers, out var compCfg))
        {
            string sourceId = IntrinsicSourcePrefixes.Component + Id;
            foreach (var mod in ComponentConfigReader.ReadIntrinsicModifiersFromConfig(compCfg))
                Intrinsics.AddModifier(mod with { SourceId = sourceId });
        }

        foreach (var buff in _buffs)
        {
            string sourceId = IntrinsicSourcePrefixes.Buff + buff.Id;
            foreach (var mod in buff.Def.IntrinsicModifiers)
                Intrinsics.AddModifier(mod with { SourceId = sourceId });
        }

        if (this is Hero hero && hero.Inventory != null)
        {
            foreach (var (slot, item) in hero.Inventory.AllEquipped)
            {
                if (slot == EquipmentSlot.SecondaryWeapon) continue;
                string sourceId = IntrinsicSourcePrefixes.Item + item.Id;
                foreach (var mod in item.Def.IntrinsicModifiers)
                    Intrinsics.AddModifier(mod with { SourceId = sourceId });
            }
        }
    }

    internal void ApplyBuff(string id, int? duration)
    {
        if (!IsAlive) return;
        var def = Session.Database.Buffs[id];
        if (IsImmuneToBuff(def)) return;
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
        bool hadEyes = HasEyes;
        bool wasFlying = IsFlying;
        _buffs.Add(buff);
        foreach (var modifier in buff.Def.Modifiers)
            Stats.AddModifier(modifier with { SourceId = buff.Def.Id });
        string buffSourceId = IntrinsicSourcePrefixes.Buff + buff.Id;
        foreach (var modifier in buff.Def.IntrinsicModifiers)
            Intrinsics.AddModifier(modifier with { SourceId = buffSourceId });

        if (Scheduler is { } scheduler && buff.Scheduler == null)
            scheduler.Add(buff);

        buff.BindComponents(this, restoreMode: false);
        Session.GameplayEvents.Publish(new BuffChangedEvent(Id, buff.Def.Id, true));
        foreach (var (handler, p) in BuffComponents(buff)) handler.Apply(this, buff, p);
        if (Map != null)
        {
            TerrainInteraction(buff, Map[Position]);
            if (this is Hero && (AffectsVision(buff) || hadEyes != HasEyes)) RefreshVision();
            if (wasFlying != IsFlying) RefreshWading();
        }
        return true;
    }

    internal void DetachBuffInternal(Buff buff)
    {
        if (!_buffs.Remove(buff)) return;
        bool hadEyes = HasEyes;
        bool wasFlying = IsFlying;
        buff.UnbindComponents();
        buff.Scheduler?.Remove(buff);
        Stats.RemoveSource(buff.Def.Id);
        Intrinsics.RemoveSource(IntrinsicSourcePrefixes.Buff + buff.Id);
        if (Map != null && this is Hero && (AffectsVision(buff) || hadEyes != HasEyes)) RefreshVision();
        Session.GameplayEvents.Publish(new BuffChangedEvent(Id, buff.Def.Id, false));
        // 移除回调可重新施加同一 Buff，先结清旧修正与事件，保留新实例的修正。
        foreach (var (handler, p) in BuffComponents(buff)) handler.Remove(this, buff, p);
        if (Map != null && IsAlive && wasFlying && !IsFlying)
        {
            Session.LandActor(this);
            if (IsAlive) RefreshWading();
        }
    }

    internal void RemoveBuff(Buff buff) => buff.Detach();

    internal void TickBuff(Buff buff)
    {
        if (!IsAlive || !_buffs.Contains(buff)) return;
        foreach (var (handler, p) in BuffComponents(buff))
            if (IsAlive && buff.IsAlive) handler.Tick(this, buff, p);
    }

    internal void OnTerrain(TerrainType terrain)
    {
        foreach (var buff in _buffs.ToArray()) TerrainInteraction(buff, terrain);
    }

    /// <summary>涉水是环境状态，离开深水、飞行或会游泳时立即移除，避免叠加到下一次移动。</summary>
    internal void RefreshWading()
    {
        var current = _buffs.Find(b => b.Def.Id == BaseBuffIds.Wading);
        if (Map != null && Map[Position] == TerrainType.DeepWater && !IsFlying && !CanSwim)
        {
            if (current == null) ApplyBuff(BaseBuffIds.Wading);
        }
        else current?.Detach();
    }

    private void TerrainInteraction(Buff buff, TerrainType terrain)
    {
        foreach (var (handler, p) in BuffComponents(buff)) handler.OnTerrain(this, buff, terrain, p);
    }

    private IEnumerable<(IBuffTickComponent Component, JsonElement Config)> BuffComponents(Buff buff)
    {
        var map = buff.Components?.EffectiveComponents ?? buff.Def.Components;
        foreach (var (id, cfg) in map)
        {
            if (Session.Components.TryResolve(id, out var comp) && comp is IBuffTickComponent tickComp)
                yield return (tickComp, cfg);
        }
    }

    /// <summary>读档时直接还原 Buff 实例列表（不重复触发 Apply 回调，避免二次伤害或重置冷却）。</summary>
    internal void RestoreBuff(BuffDef def, int remaining, int age)
    {
        var buff = new Buff($"buff:{Id}:{def.Id}:{Session.NextSerial()}", def, remaining)
        {
            Age = age,
            Time = Time
        };
        buff.BindTargetForRestore(this);
        buff.BindComponents(this, restoreMode: true);
        _buffs.Add(buff);
    }

    internal void MarkDeadForRestore() => IsAlive = Hp > 0;

    public void Heal(int amount, string cause)
    {
        if (!IsAlive || amount <= 0) return;
        int delta = Math.Min(amount, MaxHp - Hp);
        if (delta <= 0) return;
        Stats.SetBase(BaseStatIds.Hp, Hp + delta);
        Session.GameplayEvents.Publish(new HealthChangedEvent(Id, delta, cause));
    }

    internal void Damage(int amount, string cause, Character? source = null)
    {
        if (IsAlive && amount > 0 && Session.Combat.FinalDamage(source, this, amount, cause) is int damage)
            ApplyDamage(damage, cause, source);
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
        Session.GameplayEvents.Publish(new HealthChangedEvent(Id, -delta, cause));
        Session.GameplayEvents.Publish(new DamageEvent(source?.Id, Id, delta, cause, Data.EventPhases.After, rawDamage: amount, killed: died));
        if (died && this is Hero) Session.RecordHeroDeathCause(cause, source);
        // 监听器可能同步造成第二次伤害；只由真正扣尽 HP 的那次调用结算死亡。
        if (died) Session.OnDeath(this);
    }
}
