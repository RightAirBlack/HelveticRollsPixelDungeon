using System.Text.Json;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;

namespace HelveticRolls.Core.Actors;

public enum HungerStage { Satiated, Hungry, Starving }

public sealed class Hero : Character
{
    public override HeroDef Def { get; }
    private JsonElement _rules;
    public Inventory Inventory { get; private set; } = null!;
    private string HungryBuffId => _rules.TryGetProperty(BehaviorParameters.HungryBuffId, out var id)
        ? id.GetString()! : BaseBuffIds.Hungry;
    private string StarvingBuffId => _rules.Text(BehaviorParameters.StarvingBuffId);

    /// <summary>状态栏、人物页与自动行动统一读取当前挂载的饥饿效果。</summary>
    public HungerStage HungerStage => ReadHungerBuffs().Stage;

    /// <summary>同时读取两档效果，阶段不变时保留现有效果的计时。</summary>
    /// <returns>当前阶段及两档效果的实例。</returns>
    private (HungerStage Stage, Buff? Mild, Buff? Severe) ReadHungerBuffs()
    {
        string hungry = HungryBuffId, starving = StarvingBuffId;
        Buff? mild = null, severe = null;
        foreach (var buff in Buffs)
        {
            if (buff.Def.Id == hungry) mild = buff;
            if (buff.Def.Id == starving) severe = buff;
        }
        var stage = severe != null ? HungerStage.Starving : mild != null ? HungerStage.Hungry : HungerStage.Satiated;
        return (stage, mild, severe);
    }

    public int AlchemyEnergy { get; internal set; }
    public int Level => (int)Stats.GetFinal(BaseStatIds.Level);
    public int ArmorTier => ArmorTierResolver.Resolve(Inventory.Equipped(EquipmentSlot.Armor));
    public int Experience => (int)Stats.GetFinal(BaseStatIds.Exp);
    public int ExperienceToNextLevel => _rules.Int(BehaviorParameters.XpBase) + Level * _rules.Int(BehaviorParameters.XpPerLevel);

    internal Hero(GameSession session, HeroDef def)
        : base(session, "hero", def, Faction.Player, HeroPriority)
    {
        Def = def;
        foreach (var (id, cfg) in Components.EffectiveComponents)
        {
            if (session.Components.TryResolve(id, out var comp) && comp is IHeroSetupComponent setup)
                setup.Configure(this, cfg);
        }
        if (Inventory == null) throw new InvalidDataException($"{def.Id}: Missing hero starting configuration.");
        foreach (string id in def.StartingKnownItems)
            session.IdentificationState.IdentifyType(id);
        foreach (string id in def.StartingEquipment.Concat(def.StartingInventory))
        {
            if (session.Database.Items[id].IsDeveloper) continue;
            var item = session.CreateItem(id);
            item.IsIdentified = session.IdentificationState.GetAppearanceKey(id) == null;
            if (!Inventory.Add(item)) throw new InvalidDataException("Starting items exceed inventory capacity.");
        }
        foreach (string id in def.StartingEquipment)
            if (!session.Database.Items[id].IsDeveloper && !Inventory.Equip(Inventory.Items.First(i => i.Def.Id == id && Inventory.EquippedSlotOf(i) == null)))
                throw new InvalidDataException($"Invalid starting equipment: {id}.");
        for (int i = 0; i < def.QuickSlots.Count; i++)
            if (def.QuickSlots[i] is {} id && !session.Database.Items[id].IsDeveloper)
                Inventory.Bind(i, Inventory.Items.First(item => item.Def.Id == id).Id);
        ChangeHunger(0);
    }

    internal void Configure(JsonElement rules)
    {
        _rules = rules;
        Inventory = new(rules.Int(BehaviorParameters.Capacity), Stats, Id, Session, Intrinsics, this);
        if (rules.TryGetProperty(BehaviorParameters.AlchemyEnergy, out var energy)) AlchemyEnergy = Math.Max(0, energy.GetInt32());
        ApplyBuff(rules.Text(BehaviorParameters.NaturalBuffId));
    }

    /// <summary>读档专用构造：只绑定模板规则与空背包，属性、装备与 Buff 由快照精确还原。</summary>
    internal Hero(GameSession session, HeroDef def, bool restoreMode)
        : base(session, "hero", def, Faction.Player, HeroPriority, restoreMode: restoreMode)
    {
        _ = restoreMode;
        Def = def;
        if (def.TryGetComponentConfig(ComponentIds.WarriorRules, out var rules))
        {
            _rules = rules;
            Inventory = new(rules.Int(BehaviorParameters.Capacity), Stats, Id, session, Intrinsics, this);
        }
        if (Inventory == null) throw new InvalidDataException($"{def.Id}: Missing hero starting configuration.");
    }

    /// <summary>按饱食度互斥挂载两档效果。</summary>
    /// <param name="amount">饱食度变化量，允许小数。</param>
    internal void ChangeHunger(double amount)
    {
        // 基础饱食度保留小数，快行动只扣实际耗时；面板的整数舍入不参与下一次扣减。
        // 先判最低阈值，再判饥饿阈值。只有跨越阈值才增删饥饿 Buff、发出提示。
        double value = Math.Clamp(Stats.GetBase(BaseStatIds.Hunger) + amount, 0, Stats.GetFinal(BaseStatIds.MaxHunger));
        Stats.SetBase(BaseStatIds.Hunger, value);
        var stage = value <= _rules.Number(BehaviorParameters.StarvingAt) ? HungerStage.Starving
            : value <= _rules.Number(BehaviorParameters.HungryAt) ? HungerStage.Hungry : HungerStage.Satiated;
        var (previous, mild, severe) = ReadHungerBuffs();
        if (mild != null && stage != HungerStage.Hungry) RemoveBuff(mild);
        if (severe != null && stage != HungerStage.Starving) RemoveBuff(severe);
        if (stage == HungerStage.Hungry && mild == null) ApplyBuff(HungryBuffId);
        if (stage == HungerStage.Starving && severe == null) ApplyBuff(StarvingBuffId);
        if (previous != stage)
            Session.PresentationEvents.Publish(new GameMessageEvent("hunger." + stage.ToString().ToLowerInvariant()));
    }

    /// <summary>净化不改变饱食度，也不应移除饥饿图标或重置饥饿伤害计时。</summary>
    internal void CleanseNegativeBuffs()
    {
        string hungry = HungryBuffId, starving = StarvingBuffId;
        foreach (var buff in Buffs.Where(b => b.Def.IsNegative && b.Def.Id != hungry && b.Def.Id != starving && b.Def.Id != BaseBuffIds.Wading).ToArray())
            RemoveBuff(buff);
    }

    internal void GainExperience(int amount)
    {
        int xp = Experience + amount;
        while (xp >= ExperienceToNextLevel)
        {
            xp -= ExperienceToNextLevel;
            Stats.SetBase(BaseStatIds.Level, Level + 1);
            foreach (var (id, growth) in Def.PerLevelStats) Stats.SetBase(id, Stats.GetBase(id) + growth);
            Heal(_rules.Int(BehaviorParameters.LevelHeal), "level_up");
            Session.GameplayEvents.Publish(new LevelUpEvent(Id, Level));
        }
        Stats.SetBase(BaseStatIds.Exp, xp);
    }

    public override ActorActResult Act(TurnContext context)
    {
        if (context.PlayerCommand == null) return ActorActResult.WaitingForPlayerInput;
        bool cancelled = Session.TurnCancelled(this);
        if (!IsAlive) return ActorActResult.Acted;
        // 取消角色回合仍流逝一个时间片，持续效果和其他角色可正常推进。
        double elapsed = cancelled ? 1 : Session.Act(context.PlayerCommand);
        if (elapsed <= 0) return ActorActResult.WaitingForPlayerInput;
        Spend(elapsed);
        if (Session.State == SessionState.Playing && !HasTag(DefTags.WellFed))
            ChangeHunger(-elapsed * _rules.Number(BehaviorParameters.HungerPerTime));
        Session.Recharge(elapsed);
        Session.AfterHeroAction();
        if (!cancelled && IsAlive)
            Session.GameplayEvents.Publish(new TurnEvent(Id, EventPhases.After));
        return ActorActResult.Acted;
    }
}
