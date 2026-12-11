using HelveticRolls.Core.Data;
using HelveticRolls.Core.Stats;

namespace HelveticRolls.Core.Items;

public sealed class ItemInstance
{
    public ItemInstance(string id, ItemDefinition definition, int quantity = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        if (!definition.Stackable && quantity != 1) throw new ArgumentException("Non-stackable items require separate instances.");
        (Id, Definition, Quantity) = (id, definition, quantity);
        IsIdentified = definition.Identified;
        EnchantmentId = string.IsNullOrWhiteSpace(definition.DefaultEnchantmentId) ? null : definition.DefaultEnchantmentId;
        MaxCharges = definition.BaseCharges > 0 ? definition.BaseCharges : (int)ExtraNumber("base_cap");
        if (definition.Id == "base:waterskin" && MaxCharges <= 0) MaxCharges = 20;
        Charges = definition.Id == "base:waterskin" ? 0 : MaxCharges;
        Durability = MaxDurability = IsMissile ? 100f : definition.BaseDurability;
        foreach (var (key, value) in definition.Aspects)
            Aspects[AspectExtensions.Parse(key)] = value;
    }

    public string Id { get; private set; }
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
    public float Durability { get; internal set; }
    public float MaxDurability { get; internal set; }
    public string? Augment { get; internal set; }
    public int FuseRemaining { get; internal set; }
    public Dictionary<Aspect, int> Aspects { get; private set; } = [];
    public bool IsCursed => BlessedType == BlessedType.Cursed;
    internal bool IsMissile => Definition.Category == "missile";
    public float MaxUses => Definition.BaseDurability * MathF.Pow(2f, UpgradeLevel);
    public float DurabilityPerUse => IsMissile && MaxUses is > 0 and < 100 ? 100f / MaxUses : 0f;
    public int StrengthRequirement => IsMissile
        ? (Definition.StrengthRequirement > 0 ? Definition.StrengthRequirement : 10 + 2 * (Definition.Tier - 1))
          - (int)((Math.Sqrt(8d * Math.Max(0, UpgradeLevel) + 1) - 1) / 2)
        : Definition.StrengthRequirement;

    internal bool ExtraFlag(string key, bool fallback = false) =>
        Definition.Extra.TryGetValue(key, out var value) ? value.ValueKind == System.Text.Json.JsonValueKind.True : fallback;

    public bool IsGun => Definition.Category == "gun" || Definition.Subcategory == "gun"
        || string.Equals(Definition.EquipSlot, "SecondaryWeapon", StringComparison.OrdinalIgnoreCase);
    internal ItemInstance SplitOne(string id)
    {
        if (Quantity <= 1) throw new InvalidOperationException("Splitting requires at least two items.");
        var detached = (ItemInstance)MemberwiseClone();
        detached.Id = id;
        detached.Quantity = 1;
        detached.Aspects = new(Aspects);
        detached.RefreshBonuses = null;
        Quantity--;
        if (IsMissile) Durability = 100f;
        return detached;
    }

    internal bool CanStackWith(ItemInstance other) =>
        Definition.Stackable && other.Definition.Stackable && Definition.Id == other.Definition.Id && UpgradeLevel == other.UpgradeLevel && IsIdentified == other.IsIdentified
        && BlessedType == other.BlessedType && BlessedTypeKnown == other.BlessedTypeKnown && EnchantmentId == other.EnchantmentId
        && Augment == other.Augment && FuseRemaining == other.FuseRemaining
        && Charges == other.Charges && MaxCharges == other.MaxCharges && PartialCharge == other.PartialCharge
        && (IsMissile || Durability == other.Durability) && MaxDurability == other.MaxDurability && Aspects.Count == other.Aspects.Count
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
    private readonly string?[] _quickSlotPlaceholders = new string?[4];
    public IReadOnlyList<string?> QuickSlotPlaceholders => Array.AsReadOnly(_quickSlotPlaceholders);
    public IReadOnlyList<ItemInstance> Items => _items.AsReadOnly();
    public IReadOnlyList<string?> QuickSlots => Array.AsReadOnly(_quickSlots);
    public int Capacity { get; } = capacity;
    public ItemInstance? Equipped(EquipmentSlot slot) => _equipment.GetValueOrDefault(slot);
    public ItemInstance? Find(string id) => _items.Find(i => i.Id == id);

    // 装备仍占背包一格；兼容堆叠在满包时也可拾取，快捷栏始终绑定保留下来的实例。
    internal bool Add(ItemInstance item)
    {
        if (_items.Find(item.CanStackWith) is {} stack)
        {
            if (stack.Quantity > int.MaxValue - item.Quantity) return false;
            if (stack.IsMissile)
            {
                // Every missile below the top of a stack has full durability.
                double total = (stack.Quantity + item.Quantity - 2) * 100d + stack.Durability + item.Durability;
                stack.Quantity = Math.Max(1, (int)Math.Ceiling((total - 0.001) / 100));
                stack.Durability = (float)Math.Clamp(total - (stack.Quantity - 1) * 100d, 0.001, 100);
            }
            else stack.Quantity += item.Quantity;
            item = stack;
        }
        else if (_items.Count < Capacity) _items.Add(item);
        else return false;
        if (item.Definition.CanQuickSlot)
            for (int i = 0; i < _quickSlots.Length; i++)
                if (_quickSlots[i] == null && _quickSlotPlaceholders[i] == item.Definition.Id)
                    _quickSlots[i] = item.Id;
        return true;
    }

    public bool Bind(int slot, string? id)
    {
        if ((uint)slot >= _quickSlots.Length) return false;
        var item = id == null ? null : Find(id);
        if (id != null && item?.Definition.CanQuickSlot != true) return false;
        if (item != null)
            for (int i = 0; i < _quickSlots.Length; i++)
                if (_quickSlotPlaceholders[i] == item.Definition.Id)
                    _quickSlots[i] = _quickSlotPlaceholders[i] = null;
        _quickSlots[slot] = item?.Id;
        _quickSlotPlaceholders[slot] = item?.Definition.Id;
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

    internal void Remove(ItemInstance item, bool preserveQuickSlotPlaceholder = false)
    {
        Unequip(item);
        _items.Remove(item);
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
    internal void RestoreItem(ItemInstance item, EquipmentSlot? equippedSlot = null)
    {
        _items.Add(item);
        if (equippedSlot is {} slot)
        {
            _equipment[slot] = item;
            item.RefreshBonuses = ApplyBonuses;
        }
    }

    internal void RestoreQuickSlot(int slot, string? itemInstanceId, string? placeholder)
    {
        if (itemInstanceId != null) Bind(slot, itemInstanceId);
        else if ((uint)slot < _quickSlots.Length && placeholder != null && !_quickSlotPlaceholders.Contains(placeholder))
            _quickSlotPlaceholders[slot] = placeholder;
    }
}
