using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Actors;

public sealed partial class GameSession
{
    public string? DeveloperMobId { get; private set; }
    public TerrainType? DeveloperTerrain { get; private set; }
    public string? DeveloperTrapId { get; private set; }
    public bool DeveloperTrapHidden { get; private set; }

    public string? DeveloperSelectionKey(DeveloperTool tool) => tool switch
    {
        DeveloperTool.MobSpawner when DeveloperMobId is { } id => Database.Mobs[id].NameKey,
        DeveloperTool.TerrainEditor when DeveloperTrapId is { } trapId && Database.Traps.TryGet(trapId, out var trap) => trap.NameKey,
        DeveloperTool.TerrainEditor when DeveloperTerrain is { } tile => DeveloperUi.TerrainName(tile),
        _ => null
    };

    public static bool CanGenerate(ItemDef def) => !def.IsDeveloper && def.Category != ItemCategories.DeveloperTool
        && (def.Category != ItemCategories.Bag || def.Bag != null);

    public bool CanChooseIdentification(ItemDef def) =>
        def.Identifiable != false && !IdentificationState.IsTypeIdentified(def.Id);

    /// <summary>返回指定物品定义可挂载的所有兼容附魔或刻印定义（良性在前，诅咒在后）。</summary>
    /// <param name="def">目标物品定义。</param>
    /// <returns>兼容的附魔或刻印定义列表。</returns>
    public IReadOnlyList<EnchantmentDef> GetCompatibleEnchantments(ItemDef def)
    {
        bool armor = def.Category == ItemCategories.Armor;
        bool weaponLike = def.Category is ItemCategories.Weapon or ItemCategories.Gun or ItemCategories.Missile or ItemCategories.Wand;
        if (!armor && !weaponLike) return Array.Empty<EnchantmentDef>();
        return Database.Enchantments
            .Where(e => armor
                ? e.Kind is EnchantmentKinds.ArmorGlyph or EnchantmentKinds.ArmorCurse
                : e.Kind is EnchantmentKinds.Weapon or EnchantmentKinds.WeaponEnchant or EnchantmentKinds.WeaponCurse)
            .OrderBy(e => e.IsCurse)
            .ThenBy(e => e.Id, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>按定义复核面板参数。药水与卷轴按类型鉴定，其他物品只修改实例；整叠无法收纳时走普通掉落流程。</summary>
    /// <param name="id">生成器实例编号。</param>
    /// <param name="defId">目标定义编号。</param>
    /// <param name="count">生成数量。</param>
    /// <param name="level">强化等级。</param>
    /// <param name="identified">实例是否已鉴定。</param>
    /// <param name="blessedType">四态祝福状态。</param>
    /// <param name="enchantmentId">附魔或刻印定义编号，空值表示无附魔。</param>
    /// <param name="dropped">是否回退到脚下掉落。</param>
    /// <returns>是否成功生成。</returns>
    public bool GenerateDeveloperItem(
        string id,
        string defId,
        int count,
        int level,
        bool identified,
        BlessedType blessedType,
        string? enchantmentId,
        out bool dropped)
    {
        dropped = false;
        if (ResolveDeveloperTool(id) != DeveloperTool.ItemSpawner || !Database.Items.TryGet(defId, out var def)
            || !CanGenerate(def) || count is < 1 or > 9999 || !def.Stackable && count != 1
            || level is < 0 or > 30 || !def.CanUpgrade && level != 0
            || !Enum.IsDefined(blessedType) || !def.CanBeCursed && blessedType != BlessedType.Normal) return false;

        string? normalizedEnchant = string.IsNullOrEmpty(enchantmentId) ? null : enchantmentId;
        if (normalizedEnchant != null && !GetCompatibleEnchantments(def).Any(e => e.Id == normalizedEnchant))
            return false;

        if (Map.CollectKey(defId, count)) return true;
        var item = CreateItem(defId, count);
        item.UpgradeLevel = level;
        if (CanChooseIdentification(def) && identified && def.Category is ItemCategories.Potion or ItemCategories.Scroll)
            Identify(item);
        else if (CanChooseIdentification(def))
            item.IsIdentified = identified;
        if (def.CanBeCursed)
        {
            item.BlessedType = blessedType;
            item.BlessedTypeKnown = item.IsIdentified;
        }
        item.EnchantmentId = normalizedEnchant;
        dropped = !Hero.Inventory.Add(item);
        if (dropped) Drop(item, Hero.Position);
        return true;
    }

    public bool SelectDeveloperMob(string id, string mobId)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.MobSpawner || !Database.Mobs.TryGet(mobId, out _)) return false;
        DeveloperMobId = mobId;
        return true;
    }

    public bool SelectDeveloperTerrain(string id, TerrainType tile)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.TerrainEditor || !Enum.IsDefined(tile)) return false;
        DeveloperTerrain = tile;
        DeveloperTrapId = null;
        return true;
    }

    /// <summary>选中开发者地形刷子要放置的 TrapDef 及显隐模式，并清除普通地形刷子选择。</summary>
    /// <param name="id">地块修改器实例编号。</param>
    /// <param name="trapId">陷阱定义 ID。</param>
    /// <param name="hidden">是否以隐藏状态放置（受限于陷阱本身的 CanBeHidden）。</param>
    /// <returns>校验通过并记录选择时返回 true。</returns>
    public bool SelectDeveloperTrap(string id, string trapId, bool hidden)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.TerrainEditor || !Database.Traps.TryGet(trapId, out var def))
            return false;
        DeveloperTrapId = trapId;
        DeveloperTrapHidden = hidden && def.CanBeHidden;
        DeveloperTerrain = null;
        return true;
    }

    /// <summary>在消耗实体编号前校验占位，复用正常楼层的生成与调度流程。</summary>
    /// <param name="id">怪物生成器实例编号。</param>
    /// <param name="cell">目标格，允许位于迷雾内。</param>
    /// <returns>怪物是否已加入当前层。</returns>
    public bool SpawnDeveloperMob(string id, GridPoint cell)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.MobSpawner || DeveloperMobId is not { } mobId
            || !Map.Contains(cell) || !Map.IsPassable(cell) || Map.BlockingActorAt(cell) != null
            || Map.ActorsAt(cell).Any(a => a is Character)) return false;
        SpawnMob(mobId, cell).RefreshVision();
        Hero.RefreshVision();
        return true;
    }

    /// <summary>保护外圈、楼梯及占位。楼梯笔刷迁移唯一出入口；陷阱笔刷写入 TrapInstance；其余写入经地图索引器同步设施和陷阱。</summary>
    /// <param name="id">地块修改器实例编号。</param>
    /// <param name="cell">目标格。</param>
    /// <returns>是否完成修改并更新场内视野。</returns>
    public bool PaintDeveloperTerrain(string id, GridPoint cell)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.TerrainEditor
            || cell.X <= 0 || cell.Y <= 0 || cell.X >= Map.Width - 1 || cell.Y >= Map.Height - 1
            || cell == Map.EntrancePos || cell == Map.ExitPos) return false;

        if (DeveloperTrapId is { } trapId && Database.Traps.TryGet(trapId, out var trapDef))
        {
            if (Map.BlockAt(cell) != null || Map.BlockingActorAt(cell) != null
                || Map.ActorsAt(cell).Any(a => a is Character) || Map.GroundItems.Any(i => i.Position == cell))
                return false;
            bool visible = !(DeveloperTrapHidden && trapDef.CanBeHidden);
            Map.PlaceTrap(cell, trapId, visible, active: trapDef.IsHazard);
            foreach (var mob in Mobs) mob.RefreshVision();
            Hero.RefreshVision();
            return true;
        }

        if (DeveloperTerrain is not { } tile) return false;

        bool stairs = tile is TerrainType.Entrance or TerrainType.Exit;
        if ((stairs || !tile.IsPassable()) && (Map.BlockingActorAt(cell) != null
            || Map.ActorsAt(cell).Any(a => a is Character) || Map.GroundItems.Any(i => i.Position == cell))) return false;
        if (stairs)
        {
            if (Map[cell] != TerrainType.Floor || Map.HasFacilityAt(cell)) return false;
            Map.PlaceStairs(tile == TerrainType.Entrance ? cell : Map.EntrancePos,
                tile == TerrainType.Exit ? cell : Map.ExitPos);
        }
        else Map[cell] = tile;

        foreach (var mob in Mobs) mob.RefreshVision();
        Hero.RefreshVision();
        return true;
    }
}
