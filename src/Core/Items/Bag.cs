using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Items;

/// <summary>主包没有宿主物品。子袋只接受普通物品，因此容器树最多两层。</summary>
public sealed class Bag
{
    private readonly List<ItemInstance> _items = [];

    internal Bag(BagDef rules, ItemInstance? owner = null)
    {
        if (rules.Capacity <= 0 || owner?.Def.Stackable == true)
            throw new InvalidDataException("Bags require positive capacity and cannot stack.");
        Rules = rules;
        Owner = owner;
        Items = _items.AsReadOnly();
    }

    public ItemInstance? Owner { get; }
    public BagDef Rules { get; }
    public IReadOnlyList<ItemInstance> Items { get; }
    public int Capacity => Rules.Capacity;
    public int FreeSlots => Capacity - Items.Count;

    /// <summary>收纳规则与剩余容量分开判断，满袋仍可合并已有堆叠。</summary>
    /// <param name="def">待放入的物品定义。</param>
    /// <returns>主包接收所有物品，子袋按白名单判断。</returns>
    public bool Accepts(ItemDef def) => Owner == null || def.Bag == null && (
        Rules.Categories.Count + Rules.Subcategories.Count + Rules.Tags.Count == 0
        || Rules.Categories.Contains(def.Category)
        || def.Subcategory != null && Rules.Subcategories.Contains(def.Subcategory)
        || def.Tags.Any(Rules.Tags.Contains));

    internal void Insert(ItemInstance item)
    {
        if (FreeSlots <= 0 || !Accepts(item.Def))
            throw new InvalidDataException($"Invalid bag placement for {item.Id}.");
        _items.Add(item);
    }

    internal void Remove(ItemInstance item) => _items.Remove(item);
}

/// <summary>统一持有主包和子袋；物品只存于所属袋，查询视图不复制实例。</summary>
public abstract class Belongings(int capacity)
{
    public Bag Backpack { get; private set; } = new(new BagDef { Capacity = capacity });
    public int Capacity => Backpack.Capacity;
    internal Bag? DeveloperBag { get; private set; }

    /// <summary>开发者袋独立挂载，不占主包格位。读档时按固定实例编号重建，再恢复快捷栏。</summary>
    /// <param name="bag">本局唯一的开发者袋。</param>
    internal void AttachDeveloperBag(Bag bag)
    {
        if (DeveloperBag != null || bag.Owner?.Def.IsDeveloper != true)
            throw new InvalidDataException("Invalid developer bag.");
        DeveloperBag = bag;
    }

    public IEnumerable<Bag> SubBags => Backpack.Items.Select(i => i.Bag).Append(DeveloperBag).OfType<Bag>().OrderBy(b => b.Rules.TabOrder);
    public IEnumerable<Bag> Bags => SubBags.Prepend(Backpack);
    public IReadOnlyList<ItemInstance> Items => Bags.SelectMany(b => b.Items).ToArray();

    /// <summary>快捷栏频繁按编号查找，直接遍历两层存储以避免排序和创建快照。</summary>
    /// <param name="id">物品实例编号。</param>
    /// <returns>仍持有的实例，已移除则为空。</returns>
    public ItemInstance? Find(string id)
    {
        if (DeveloperBag is { } tools)
        {
            if (tools.Owner?.Id == id) return tools.Owner;
            foreach (var tool in tools.Items)
                if (tool.Id == id) return tool;
        }
        foreach (var item in Backpack.Items)
        {
            if (item.Id == id) return item;
            if (item.Bag == null) continue;
            foreach (var child in item.Bag.Items)
                if (child.Id == id) return child;
        }
        return null;
    }

    internal void RestoreBackpack(int savedCapacity)
    {
        if (Backpack.Items.Count != 0) throw new InvalidOperationException("Restore requires an empty backpack.");
        Backpack = new(new BagDef { Capacity = savedCapacity });
    }

    /// <summary>开发者工具只能进入独立袋，无袋或满袋时不能回退到主包。</summary>
    /// <param name="def">候选物品定义。</param>
    /// <returns>按自动收纳顺序排列的合法容器。</returns>
    private IEnumerable<Bag> Destinations(ItemDef def)
    {
        if (def.IsDeveloper)
        {
            if (DeveloperBag is { Rules.AutoCollect: true } bag && bag.Accepts(def)) yield return bag;
            yield break;
        }
        foreach (var bag in SubBags)
            if (bag != DeveloperBag && bag.Rules.AutoCollect && bag.Accepts(def)) yield return bag;
        yield return Backpack;
    }

    /// <summary>批量发放非堆叠物品前，按实际路由累计空位。</summary>
    /// <param name="def">整批物品的定义。</param>
    /// <returns>自动收纳的子袋与主包可用格数之和。</returns>
    internal long FreeSlotsFor(ItemDef def) => Destinations(def).Sum(b => (long)b.FreeSlots);

    /// <summary>先在所有候选容器中找兼容堆叠，再按页签顺序选空格，最后回退主包。</summary>
    /// <param name="item">准备入包的实例。</param>
    /// <param name="consumed">嬗变时即将消耗一件的目标，整叠耗尽才释放格位。</param>
    /// <returns>目标袋和可选的现有堆叠，均为空时无法收纳。</returns>
    protected (Bag? Bag, ItemInstance? Stack) Locate(ItemInstance item, ItemInstance? consumed = null)
    {
        Bag? free = null;
        foreach (var bag in Destinations(item.Def))
        {
            if (item.Def.Stackable)
                foreach (var stack in bag.Items)
                    if (stack != consumed && stack.Quantity <= int.MaxValue - item.Quantity && item.CanStackWith(stack))
                        return (bag, stack);
            if (bag.FreeSlots > 0 || consumed is { Quantity: 1 } && bag.Items.Contains(consumed))
                free ??= bag;
        }
        return (free, null);
    }

    public bool CanAdd(ItemInstance item, ItemInstance? consumed = null) => Locate(item, consumed).Bag != null;

    public bool CanSell(ItemInstance item) =>
        !item.Def.IsDeveloper && item.Def.CanSell && Find(item.Id) == item && item.Bag is not { Items.Count: > 0 };
}
