using HelveticRolls.Core.Data;
using HelveticRolls.Core.Stats;

namespace HelveticRolls.Core.Items;

public sealed class ItemInstance
{
    public ItemInstance(string id, ItemDefinition definition, int quantity = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        if (!definition.Stackable && quantity != 1) throw new ArgumentException("非堆叠物品需要独立实例。");
        (Id, Definition, Quantity) = (id, definition, quantity);
        IsIdentified = definition.Identified;
        EnchantmentId = string.IsNullOrWhiteSpace(definition.DefaultEnchantmentId) ? null : definition.DefaultEnchantmentId;
        MaxCharges = definition.BaseCharges > 0 ? definition.BaseCharges : (int)ExtraNumber("base_cap");
        if (definition.Id == "base:waterskin" && MaxCharges <= 0) MaxCharges = 20;
        Charges = definition.Id == "base:waterskin" ? 0 : MaxCharges;
        Durability = MaxDurability = definition.BaseDurability;
        foreach (var (key, value) in definition.Aspects)
            Aspects[AspectExtensions.Parse(key)] = value;
    }

    public string Id { get; }
    public ItemDefinition Definition { get; }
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
        get => _identified || Identification?.IsTypeIdentified(Definition.Id) == true;
        internal set => _identified = value;
    }
    public string? AppearanceKey => IsIdentified ? Definition.IconKey : Identification?.GetAppearanceKey(Definition.Id) ?? Definition.IconKey;
    public BlessedType BlessedType { get; internal set; }
    public bool BlessedTypeKnown { get; internal set; }
    public string? EnchantmentId { get; internal set; }
    public int Charges { get; internal set; }
    public int MaxCharges { get; internal set; }
    public double PartialCharge { get; internal set; }
    public int Durability { get; internal set; }
    public int MaxDurability { get; internal set; }
    public string? Augment { get; internal set; }
    public int FuseRemaining { get; internal set; }
    public Dictionary<Aspect, int> Aspects { get; } = [];
    public bool IsCursed => BlessedType == BlessedType.Cursed;
    public bool IsGun => Definition.Category == "gun" || Definition.Subcategory == "gun"
        || string.Equals(Definition.EquipSlot, "SecondaryWeapon", StringComparison.OrdinalIgnoreCase);
    internal bool CanStackWith(ItemInstance other) =>
        Definition.Id == other.Definition.Id && UpgradeLevel == other.UpgradeLevel && IsIdentified == other.IsIdentified
        && BlessedType == other.BlessedType && BlessedTypeKnown == other.BlessedTypeKnown && EnchantmentId == other.EnchantmentId
        && Augment == other.Augment && FuseRemaining == other.FuseRemaining
        && Charges == other.Charges && MaxCharges == other.MaxCharges && PartialCharge == other.PartialCharge
        && Durability == other.Durability && MaxDurability == other.MaxDurability && Aspects.Count == other.Aspects.Count
        && Aspects.All(pair => other.Aspects.TryGetValue(pair.Key, out int value) && pair.Value == value);

    internal double ExtraNumber(string key, double fallback = 0) =>
        Definition.Extra.TryGetValue(key, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.Number
            ? value.GetDouble() : fallback;
}

public enum EquipmentSlot { Weapon, SecondaryWeapon, Armor, Artifact, Misc, Ring }

public sealed class Inventory(int capacity, StatSet stats)
{
    private readonly List<ItemInstance> _items = [];
    private readonly Dictionary<EquipmentSlot, ItemInstance> _equipment = [];
    private readonly string?[] _quickSlots = new string?[4];
    public IReadOnlyList<ItemInstance> Items => _items.AsReadOnly();
    public IReadOnlyList<string?> QuickSlots => Array.AsReadOnly(_quickSlots);
    public int Capacity { get; } = capacity;
    public ItemInstance? Equipped(EquipmentSlot slot) => _equipment.GetValueOrDefault(slot);
    public ItemInstance? Find(string id) => _items.Find(i => i.Id == id);

    // 装备仍占背包一格；兼容堆叠在满包时也可拾取，快捷栏始终绑定保留下来的实例。
    internal bool Add(ItemInstance item)
    {
        if (item.Definition.Stackable && _items.Find(item.CanStackWith) is {} stack)
        {
            if (stack.Quantity > int.MaxValue - item.Quantity) return false;
            stack.Quantity += item.Quantity;
        }
        else if (_items.Count < Capacity) _items.Add(item);
        else return false;
        return true;
    }

    public bool Bind(int slot, string? id)
    {
        if ((uint)slot >= _quickSlots.Length || id != null && Find(id) == null) return false;
        _quickSlots[slot] = id;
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
        if (!_items.Contains(item) || !TrySlot(item, out var natural)) return false;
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
        return true;
    }

    private void ApplyBonuses(ItemInstance item)
    {
        stats.RemoveSource(item.Id);
        int factor = TrySlot(item, out var slot) && slot == EquipmentSlot.Ring ? Math.Max(1, 1 + item.UpgradeLevel) : 1;
        foreach (var (stat, value) in item.Definition.StatBonuses)
            stats.AddModifier(new(item.Id, stat, StatOperation.Flat, value * factor));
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
        if (main != null) _equipment[EquipmentSlot.SecondaryWeapon] = main;
        if (secondary != null) _equipment[EquipmentSlot.Weapon] = secondary;
        return true;
    }

    public static bool TrySlot(ItemInstance item, out EquipmentSlot slot) =>
        Enum.TryParse(item.Definition.EquipSlot, true, out slot) && Enum.IsDefined(slot);

    public bool Unequip(ItemInstance item)
    {
        if (item.IsCursed || EquippedSlotOf(item) is not {} slot) return false;
        item.RefreshBonuses = null;
        stats.RemoveSource(item.Id);
        return _equipment.Remove(slot);
    }

    internal void Remove(ItemInstance item)
    {
        Unequip(item);
        _items.Remove(item);
        for (int i = 0; i < _quickSlots.Length; i++)
            if (_quickSlots[i] == item.Id) _quickSlots[i] = null;
    }

    internal void Consume(ItemInstance item)
    {
        if (--item.Quantity == 0) Remove(item);
    }

    /// <summary>读档还原：直接装入背包并绑定指定装备槽（属性修正已由 StatSet 快照一并恢复，不再重复叠加）。</summary>
    internal void RestoreItem(ItemInstance item, EquipmentSlot? equippedSlot = null)
    {
        _items.Add(item);
        if (equippedSlot is {} slot)
        {
            _equipment[slot] = item;
            item.RefreshBonuses = ApplyBonuses;
        }
    }

    internal void RestoreQuickSlot(int slot, string? itemInstanceId)
    {
        if ((uint)slot < _quickSlots.Length) _quickSlots[slot] = itemInstanceId;
    }
}
