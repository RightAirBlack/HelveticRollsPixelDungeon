using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Intrinsics;
using HelveticRolls.Core.Stats;

namespace HelveticRolls.Core.Items;

public sealed class ItemInstance
{
    public ItemInstance(string id, ItemDef def, int quantity = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        if (!def.Stackable && quantity != 1) throw new ArgumentException("Non-stackable items require separate instances.");
        (Id, Def, Quantity) = (id, def, quantity);
        Components = new ComponentHost(id, def);
        if (def.Bag != null) Bag = new Bag(def.Bag, this);
        IsIdentified = def.Identified;
        EnchantmentId = string.IsNullOrWhiteSpace(def.DefaultEnchantmentId) ? null : def.DefaultEnchantmentId;
        MaxCharges = def.BaseCharges > 0 ? def.BaseCharges : (int)ExtraNumber(ItemValueKeys.BaseCap);
        if (def.Id == BaseItemIds.Waterskin && MaxCharges <= 0) MaxCharges = 20;
        Charges = def.Id == BaseItemIds.Waterskin ? 0 : MaxCharges;
        Durability = MaxDurability = IsMissile ? 100f : def.BaseDurability;
        foreach (var (key, value) in def.Aspects)
            Aspects[AspectExtensions.Parse(key)] = value;
    }

    public string Id { get; private set; }
    public ItemDef Def { get; }
    public ComponentHost Components { get; private set; }
    internal ComponentHost? EnchantmentComponents { get; private set; }
    private string? _boundActorId;
    private GameSession? _boundSession;
    private bool _enchantmentActive = true;
    public Bag? Bag { get; internal set; }
    public int Quantity { get; internal set; }
    private int _upgradeLevel;
    internal Action<ItemInstance>? RefreshBonuses { get; set; }
    public int UpgradeLevel
    {
        get => _upgradeLevel;
        internal set
        {
            if (value == _upgradeLevel) return;
            if (IsGun) MaxCharges = Math.Max(0, MaxCharges + value - _upgradeLevel);
            Charges = Math.Min(Charges, MaxCharges);
            _upgradeLevel = value;
            RefreshBonuses?.Invoke(this);
        }
    }
    private bool _identified;
    internal RunIdentificationState? Identification { get; set; }
    public bool IsIdentified
    {
        get => _identified || Identification?.IsTypeIdentified(Def.Id) == true;
        internal set => _identified = value;
    }
    public string? AppearanceKey => Identification?.ResolveIconKey(Def, IsIdentified) ?? Def.IconKey;
    public BlessedType BlessedType { get; internal set; }
    public bool BlessedTypeKnown { get; internal set; }
    private string? _enchantmentId;
    public string? EnchantmentId
    {
        get => _enchantmentId;
        internal set
        {
            if (string.Equals(_enchantmentId, value, StringComparison.Ordinal)) return;
            _enchantmentId = value;
            RefreshEnchantmentBinding(restoreMode: false);
        }
    }
    public int Charges { get; internal set; }
    public int MaxCharges { get; internal set; }
    public double PartialCharge { get; internal set; }
    public float Durability { get; internal set; }
    public float MaxDurability { get; internal set; }
    public string? Augment { get; internal set; }
    public int FuseRemaining { get; internal set; }
    public Dictionary<Aspect, int> Aspects { get; private set; } = [];
    public bool IsCursed => BlessedType == BlessedType.Cursed;
    internal bool IsMissile => Def.Category == ItemCategories.Missile;
    public float MaxUses => Def.BaseDurability * MathF.Pow(2f, UpgradeLevel);
    public float DurabilityPerUse => IsMissile && MaxUses is > 0 and < 100 ? 100f / MaxUses : 0f;
    public int StrengthRequirement => IsMissile
        ? (Def.StrengthRequirement > 0 ? Def.StrengthRequirement : 10 + 2 * (Def.Tier - 1))
          - (int)((Math.Sqrt(8d * Math.Max(0, UpgradeLevel) + 1) - 1) / 2)
        : Def.StrengthRequirement;

    internal bool ExtraFlag(string key, bool fallback = false) =>
        Def.Extra.TryGetValue(key, out var value) ? value.ValueKind == System.Text.Json.JsonValueKind.True : fallback;

    public bool IsGun => Def.Category == ItemCategories.Gun || Def.Subcategory == ItemCategories.Gun
        || string.Equals(Def.EquipSlot, EquipSlots.SecondaryWeapon, StringComparison.OrdinalIgnoreCase);
    internal ItemInstance SplitOne(string id)
    {
        if (Quantity <= 1) throw new InvalidOperationException("Splitting requires at least two items.");
        var detached = (ItemInstance)MemberwiseClone();
        detached.Id = id;
        detached.Quantity = 1;
        detached.Aspects = new(Aspects);
        detached.RefreshBonuses = null;
        detached._boundActorId = null;
        detached._enchantmentActive = true;
        detached.EnchantmentComponents = null;
        detached.Components = new ComponentHost(id, Def, _boundSession);
        detached.Components.RestoreState(Components.ActiveGroups, Components.Blackboard.Snapshot);
        Quantity--;
        if (IsMissile) Durability = 100f;
        return detached;
    }

    internal void BindSession(GameSession session)
    {
        if (_boundSession == session) return;
        _boundSession = session;
        var host = new ComponentHost(Id, Def, session);
        host.RestoreState(Components.ActiveGroups, Components.Blackboard.Snapshot);
        Components = host;
    }

    internal void BindEquipped(string actorId, GameSession? session, bool restoreMode = false, bool allowEnchantment = true)
    {
        if (session != null) BindSession(session);
        _boundActorId = actorId;
        _enchantmentActive = allowEnchantment;
        Components.BindScope(actorId, fireLifecycle: !restoreMode);
        RefreshEnchantmentBinding(restoreMode);
    }

    internal void SetEnchantmentActive(bool active, bool restoreMode = false)
    {
        if (_enchantmentActive == active) return;
        _enchantmentActive = active;
        RefreshEnchantmentBinding(restoreMode);
    }

    internal void UnbindEquipped()
    {
        _boundActorId = null;
        _enchantmentActive = true;
        Components.UnbindScope();
        EnchantmentComponents?.UnbindScope();
        EnchantmentComponents = null;
    }

    private void RefreshEnchantmentBinding(bool restoreMode)
    {
        EnchantmentComponents?.UnbindScope();
        EnchantmentComponents = null;
        if (!_enchantmentActive || _boundActorId == null || _boundSession == null || string.IsNullOrWhiteSpace(_enchantmentId)) return;
        if (!_boundSession.Database.Enchantments.TryGet(_enchantmentId, out var enchantDef)) return;
        EnchantmentComponents = new ComponentHost($"enchant:{Id}:{_enchantmentId}", enchantDef, _boundSession);
        EnchantmentComponents.BindScope(_boundActorId, fireLifecycle: !restoreMode);
        if (!restoreMode)
            EnchantmentComponents.TriggerEvent(EntityEventIds.OnSpawn);
    }

    internal bool CanStackWith(ItemInstance other) =>
        Def.Stackable && other.Def.Stackable && Def.Id == other.Def.Id && UpgradeLevel == other.UpgradeLevel && IsIdentified == other.IsIdentified
        && BlessedType == other.BlessedType && BlessedTypeKnown == other.BlessedTypeKnown && EnchantmentId == other.EnchantmentId
        && Augment == other.Augment && FuseRemaining == other.FuseRemaining
        && Charges == other.Charges && MaxCharges == other.MaxCharges && PartialCharge == other.PartialCharge
        && (IsMissile || Durability == other.Durability) && MaxDurability == other.MaxDurability && Aspects.Count == other.Aspects.Count
        && Aspects.All(pair => other.Aspects.TryGetValue(pair.Key, out int value) && pair.Value == value);

    /// <summary>背包与箱内合并共用耐久折算。投掷武器仅栈顶可能磨损，合并时按总耐久计算件数。</summary>
    internal void MergeStack(ItemInstance item)
    {
        if (!IsMissile) { Quantity += item.Quantity; return; }
        double total = (Quantity + item.Quantity - 2) * 100d + Durability + item.Durability;
        Quantity = Math.Max(1, (int)Math.Ceiling((total - 0.001) / 100));
        Durability = (float)Math.Clamp(total - (Quantity - 1) * 100d, 0.001, 100);
    }

    internal double ExtraNumber(string key, double fallback = 0) =>
        Def.Extra.TryGetValue(key, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.Number
            ? value.GetDouble() : fallback;
}

public enum EquipmentSlot { Weapon, SecondaryWeapon, Armor, Artifact, Misc, Ring }

public sealed class Inventory(int capacity, StatSet stats, string? ownerId = null, GameSession? session = null,
    IntrinsicSet? intrinsics = null, Character? owner = null) : Belongings(capacity)
{
    private readonly Dictionary<EquipmentSlot, ItemInstance> _equipment = [];
    public const int QuickSlotsPerPage = 4;
    public const int QuickSlotCount = 2 * QuickSlotsPerPage;
    private readonly string?[] _quickSlots = new string?[QuickSlotCount];
    private readonly string?[] _quickSlotPlaceholders = new string?[QuickSlotCount];
    public IReadOnlyList<string?> QuickSlotPlaceholders => Array.AsReadOnly(_quickSlotPlaceholders);
    public IReadOnlyList<string?> QuickSlots => Array.AsReadOnly(_quickSlots);
    public ItemInstance? Equipped(EquipmentSlot slot) => _equipment.GetValueOrDefault(slot);

    /// <summary>合并时保留原堆叠的实例编号，拾取新袋时只移动整叠以保留所有绑定。</summary>
    /// <param name="item">尚未持有的物品。</param>
    /// <returns>没有可用位置时返回 false，原物品不变。</returns>
    internal bool Add(ItemInstance item)
    {
        if (Find(item.Id) != null) return false;
        var (destination, stack) = Locate(item);
        if (destination == null) return false;
        if (stack != null)
        {
            stack.MergeStack(item);
            item = stack;
        }
        else
        {
            destination.Insert(item);
            if (item.Bag is { Rules.AutoCollect: true } bag)
            {
                var matches = Backpack.Items.Where(i => bag.Accepts(i.Def)).Take(bag.FreeSlots).ToArray();
                foreach (var match in matches)
                {
                    bag.Insert(match);
                    Backpack.Remove(match);
                }
            }
        }
        if (item.Def.CanQuickSlot)
            for (int i = 0; i < _quickSlots.Length; i++)
                if (_quickSlots[i] == null && _quickSlotPlaceholders[i] == item.Def.Id)
                    _quickSlots[i] = item.Id;
        return true;
    }

    public bool Bind(int slot, string? id)
    {
        if ((uint)slot >= _quickSlots.Length) return false;
        var item = id == null ? null : Find(id);
        if (id != null && item?.Def.CanQuickSlot != true) return false;
        if (item != null)
            for (int i = 0; i < _quickSlots.Length; i++)
                if (_quickSlotPlaceholders[i] == item.Def.Id)
                    _quickSlots[i] = _quickSlotPlaceholders[i] = null;
        _quickSlots[slot] = item?.Id;
        _quickSlotPlaceholders[slot] = item?.Def.Id;
        return true;
    }

    public IReadOnlyDictionary<EquipmentSlot, ItemInstance> AllEquipped => _equipment.AsReadOnly();
    public EquipmentSlot? EquippedSlotOf(ItemInstance item)
    {
        foreach (var (slot, equipped) in _equipment)
            if (equipped == item) return slot;
        return null;
    }

    public bool Equip(ItemInstance item, EquipmentSlot? preferredSlot = null)
    {
        if (Find(item.Id) != item || !TrySlot(item, out var natural)) return false;
        var current = EquippedSlotOf(item);
        if (current != null && preferredSlot == null) return false;
        var slot = preferredSlot ?? natural;
        if (preferredSlot == null && natural is EquipmentSlot.Artifact or EquipmentSlot.Ring &&
            Equipped(natural) != null && Equipped(EquipmentSlot.Misc) == null)
            slot = EquipmentSlot.Misc;
        if (preferredSlot == null && natural == EquipmentSlot.SecondaryWeapon
            && Equipped(natural) != null && Equipped(EquipmentSlot.Weapon) == null)
            slot = EquipmentSlot.Weapon;
        bool compatible = natural == slot || natural switch
        {
            EquipmentSlot.Weapon or EquipmentSlot.SecondaryWeapon => slot is EquipmentSlot.Weapon or EquipmentSlot.SecondaryWeapon,
            EquipmentSlot.Artifact or EquipmentSlot.Ring => slot == EquipmentSlot.Misc,
            _ => false
        };
        var old = Equipped(slot);
        if (!compatible || current == slot || old?.IsCursed == true || current != null && item.IsCursed) return false;
        if (current != null) Unequip(item);
        if (old != null) Unequip(old);
        _equipment[slot] = item;
        item.RefreshBonuses = ApplyBonuses;
        ApplyBonuses(item);
        SyncItemIntrinsics(item, active: slot != EquipmentSlot.SecondaryWeapon);
        if (!string.IsNullOrEmpty(ownerId))
            item.BindEquipped(ownerId, session, restoreMode: false, allowEnchantment: slot != EquipmentSlot.SecondaryWeapon);
        return true;
    }

    private void ApplyBonuses(ItemInstance item)
    {
        stats.RemoveSource(item.Id);
        int factor = TrySlot(item, out var slot) && slot == EquipmentSlot.Ring ? Math.Max(1, 1 + item.UpgradeLevel) : 1;
        foreach (var (stat, value) in item.Def.StatBonuses)
            stats.AddModifier(new(item.Id, stat, StatOperation.Flat, value * factor));
    }

    private void SyncItemIntrinsics(ItemInstance item, bool active)
    {
        if (intrinsics == null) return;
        bool hadEyes = owner?.HasEyes ?? false;
        bool wasFlying = owner?.IsFlying ?? false;
        string sourceId = IntrinsicSourcePrefixes.Item + item.Id;
        intrinsics.RemoveSource(sourceId);
        if (active)
        {
            foreach (var modifier in item.Def.IntrinsicModifiers)
                intrinsics.AddModifier(modifier with { SourceId = sourceId });
        }
        owner?.SyncIntrinsicSideEffects(hadEyes, wasFlying);
    }

    public bool CanSwitchWeapon()
    {
        var main = Equipped(EquipmentSlot.Weapon);
        var secondary = Equipped(EquipmentSlot.SecondaryWeapon);
        return (main != null || secondary != null) && main?.IsCursed != true && secondary?.IsCursed != true;
    }

    public bool SwitchWeapon()
    {
        if (!CanSwitchWeapon()) return false;
        _equipment.Remove(EquipmentSlot.Weapon, out var main);
        _equipment.Remove(EquipmentSlot.SecondaryWeapon, out var secondary);
        if (main != null)
        {
            _equipment[EquipmentSlot.SecondaryWeapon] = main;
            SyncItemIntrinsics(main, active: false);
            main.SetEnchantmentActive(false);
        }
        if (secondary != null)
        {
            _equipment[EquipmentSlot.Weapon] = secondary;
            SyncItemIntrinsics(secondary, active: true);
            secondary.SetEnchantmentActive(true);
        }
        return true;
    }

    public static bool TrySlot(ItemInstance item, out EquipmentSlot slot) =>
        Enum.TryParse(item.Def.EquipSlot, true, out slot) && Enum.IsDefined(slot);

    public bool Unequip(ItemInstance item)
    {
        if (item.IsCursed || EquippedSlotOf(item) is not {} slot) return false;
        item.RefreshBonuses = null;
        stats.RemoveSource(item.Id);
        SyncItemIntrinsics(item, active: false);
        item.UnbindEquipped();
        return _equipment.Remove(slot);
    }

    /// <summary>整袋丢弃前先检查所有成员，防止部分卸装后才发现受保护的物品。</summary>
    /// <param name="item">要丢弃的物品或容器。</param>
    /// <returns>物品仍属于英雄，且没有禁止丢弃的成员或已装备的诅咒物品时返回真。</returns>
    public bool CanDrop(ItemInstance item)
    {
        bool Removable(ItemInstance member) =>
            !member.Def.IsDeveloper && member.Def.CanDrop && !(member.IsCursed && EquippedSlotOf(member) != null);
        return Find(item.Id) == item && Removable(item) && (item.Bag == null || item.Bag.Items.All(Removable));
    }

    /// <summary>扔出同样会使物品离开背包，不能绕过放下限制或借袋子扔出受保护的成员。</summary>
    /// <param name="item">要扔出的物品或容器。</param>
    /// <returns>允许整件或整袋离开并且没有禁止投掷的成员时返回真。</returns>
    public bool CanThrow(ItemInstance item) => item.Def.CanThrow && CanDrop(item)
        && (item.Bag == null || item.Bag.Items.All(child => child.Def.CanThrow));

    /// <summary>只从所属容器移除外层实例。袋内物品原样随袋离开，同时解除英雄对它们的引用。</summary>
    /// <param name="item">离开背包的物品。</param>
    /// <param name="preserveQuickSlotPlaceholder">消耗或投掷后是否保留类型占位。</param>
    internal void Remove(ItemInstance item, bool preserveQuickSlotPlaceholder = false)
    {
        var source = Bags.First(b => b.Items.Contains(item));
        if (item.Bag != null)
            foreach (var child in item.Bag.Items)
                ClearBindings(child, false);
        ClearBindings(item, preserveQuickSlotPlaceholder);
        source.Remove(item);
    }

    private void ClearBindings(ItemInstance item, bool preserveQuickSlotPlaceholder)
    {
        Unequip(item);
        for (int i = 0; i < _quickSlots.Length; i++)
            if (_quickSlots[i] == item.Id)
            {
                _quickSlots[i] = null;
                if (!preserveQuickSlotPlaceholder) _quickSlotPlaceholders[i] = null;
            }
    }

    internal void Consume(ItemInstance item)
    {
        if (--item.Quantity == 0) Remove(item, preserveQuickSlotPlaceholder: true);
        else if (item.IsMissile) item.Durability = 100f;
    }

    /// <summary>读档还原：直接装入背包并绑定指定装备槽（属性修正已由 StatSet 快照一并恢复，不再重复叠加）。</summary>
    /// <param name="destination">存档指定的所属袋。</param>
    /// <param name="item">按快照重建的物品实例。</param>
    /// <param name="equippedSlot">原装备槽，未装备时为空。</param>
    internal void RestoreItem(Bag destination, ItemInstance item, EquipmentSlot? equippedSlot = null)
    {
        if (Find(item.Id) != null) throw new InvalidDataException($"Duplicate inventory item {item.Id}.");
        destination.Insert(item);
        if (equippedSlot is {} slot)
        {
            _equipment[slot] = item;
            item.RefreshBonuses = ApplyBonuses;
            if (!string.IsNullOrEmpty(ownerId))
                item.BindEquipped(ownerId, session, restoreMode: true, allowEnchantment: slot != EquipmentSlot.SecondaryWeapon);
        }
    }

    /// <summary>所有袋子装载完毕后，按实例编号恢复绑定，耗尽物品只保留类型占位。</summary>
    /// <param name="slot">快捷栏位置。</param>
    /// <param name="itemInstanceId">仍持有的实例编号。</param>
    /// <param name="placeholder">等待重新获得的物品定义编号。</param>
    internal void RestoreQuickSlot(int slot, string? itemInstanceId, string? placeholder)
    {
        if (itemInstanceId != null) Bind(slot, itemInstanceId);
        else if ((uint)slot < _quickSlots.Length && placeholder != null && !_quickSlotPlaceholders.Contains(placeholder))
            _quickSlotPlaceholders[slot] = placeholder;
    }
}
