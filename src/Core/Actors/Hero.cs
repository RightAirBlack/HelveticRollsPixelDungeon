using System.Text.Json;
using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;

namespace HelveticRolls.Core.Actors;

public enum HungerStage { Satiated, Hungry, Starving }

internal sealed class HeroSetup : IHeroSetupBehavior
{
    public void Configure(Hero hero, JsonElement p) => hero.Configure(p);
}

public sealed class Hero : Character
{
    private readonly HeroDefinition _template;
    private JsonElement _rules;
    public Inventory Inventory { get; private set; } = null!;
    public HungerStage HungerStage { get; private set; }
    public int AlchemyEnergy { get; internal set; }
    public int Level => (int)Stat("level");
    public int ArmorTier => ArmorTierResolver.Resolve(Inventory.Equipped(EquipmentSlot.Armor));
    public int Experience => (int)Stat("exp");
    public int ExperienceToNextLevel => _rules.Int("xp_base") + Level * _rules.Int("xp_per_level");

    internal Hero(GameSession session, HeroDefinition definition)
        : base(session, "hero", definition, Faction.Player, HeroPriority)
    {
        _template = definition;
        foreach (var (behavior, p) in session.Behaviors.Bind<IHeroSetupBehavior>(definition.Behaviors, "setup"))
            behavior.Configure(this, p);
        if (Inventory == null) throw new InvalidDataException($"{definition.Id}: Missing hero starting configuration.");
        foreach (string id in definition.StartingEquipment.Concat(definition.StartingInventory))
        {
            var item = session.CreateItem(id);
            item.IsIdentified = session.IdentificationState.GetAppearanceKey(id) == null;
            if (!Inventory.Add(item)) throw new InvalidDataException("Starting items exceed inventory capacity.");
        }
        foreach (string id in definition.StartingEquipment)
            if (!Inventory.Equip(Inventory.Items.First(i => i.Definition.Id == id && Inventory.EquippedSlotOf(i) == null)))
                throw new InvalidDataException($"Invalid starting equipment: {id}.");
        for (int i = 0; i < definition.QuickSlots.Count; i++)
            if (definition.QuickSlots[i] is {} id)
                Inventory.Bind(i, Inventory.Items.First(item => item.Definition.Id == id).Id);
        ChangeHunger(0);
    }

    internal void Configure(JsonElement rules)
    {
        _rules = rules;
        Inventory = new(rules.Int("capacity"), Stats);
        if (rules.TryGetProperty("alchemy_energy", out var energy)) AlchemyEnergy = Math.Max(0, energy.GetInt32());
        ApplyBuff(rules.Text("natural_buff_id"));
    }

    /// <summary>读档专用构造：只绑定模板规则与空背包，属性、装备与 Buff 由快照精确还原。</summary>
    internal Hero(GameSession session, HeroDefinition definition, bool restoreMode)
        : base(session, "hero", definition, Faction.Player, HeroPriority)
    {
        _ = restoreMode;
        _template = definition;
        foreach (var (behavior, p) in session.Behaviors.Bind<IHeroSetupBehavior>(definition.Behaviors, "setup"))
            if (behavior is HeroSetup)
            {
                _rules = p;
                Inventory = new(p.Int("capacity"), Stats);
            }
        if (Inventory == null) throw new InvalidDataException($"{definition.Id}: Missing hero starting configuration.");
    }

    internal void RestoreHungerStage(HungerStage stage) => HungerStage = stage;

    internal void ChangeHunger(double amount)
    {
        // 基础饱食度保留小数，快行动只扣实际耗时；面板的整数舍入不参与下一次扣减。
        // 先判最低阈值，再判饥饿阈值。只有跨越阈值才增删饥饿 Buff、发出提示。
        double value = Math.Clamp(Stats.GetBase("base:hunger") + amount, 0, Stat("max_hunger"));
        Stats.SetBase("base:hunger", value);
        var stage = value <= _rules.Number("starving_at") ? HungerStage.Starving
            : value <= _rules.Number("hungry_at") ? HungerStage.Hungry : HungerStage.Satiated;
        if (HungerStage == stage) return;
        HungerStage = stage;
        string id = _rules.Text("starving_buff_id");
        if (stage == HungerStage.Starving) ApplyBuff(id);
        else if (Buffs.FirstOrDefault(b => b.Definition.Id == id) is {} buff) RemoveBuff(buff);
        Session.Events.Publish(new GameMessageEvent("hunger." + stage.ToString().ToLowerInvariant()));
    }

    internal void GainExperience(int amount)
    {
        int xp = Experience + amount;
        while (xp >= ExperienceToNextLevel)
        {
            xp -= ExperienceToNextLevel;
            Stats.SetBase("base:level", Level + 1);
            foreach (var (id, growth) in _template.PerLevelStats) Stats.SetBase(id, Stats.GetBase(id) + growth);
            Heal(_rules.Int("level_heal"), "level_up");
            Session.Events.Publish(new LevelUpEvent(Id, Level));
        }
        Stats.SetBase("base:exp", xp);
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
        if (Session.State == SessionState.Playing && !HasTag("well_fed"))
            ChangeHunger(-elapsed * _rules.Number("hunger_per_time"));
        Session.Recharge(elapsed);
        Session.AfterHeroAction();
        return ActorActResult.Acted;
    }
}
