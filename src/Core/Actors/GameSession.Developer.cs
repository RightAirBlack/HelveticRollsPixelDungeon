using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Actors;

public enum DeveloperTool { Invincibility, Stats, Cell, Depth, ItemSpawner, MobSpawner, TerrainEditor }

public sealed record DeveloperStats(int Hp, int MaxHp, int Strength, int Level, int Experience, int Gold, double Hunger, int AlchemyEnergy = 0);

public sealed partial class GameSession
{
    private static readonly Dictionary<string, DeveloperTool> DeveloperTools = new(StringComparer.Ordinal)
    {
        [BaseItemIds.DevInvincibility] = DeveloperTool.Invincibility,
        [BaseItemIds.DevStats] = DeveloperTool.Stats,
        [BaseItemIds.DevCell] = DeveloperTool.Cell,
        [BaseItemIds.DevDepth] = DeveloperTool.Depth,
        [BaseItemIds.DevItemSpawner] = DeveloperTool.ItemSpawner,
        [BaseItemIds.DevMobSpawner] = DeveloperTool.MobSpawner,
        [BaseItemIds.DevTerrainEditor] = DeveloperTool.TerrainEditor,
    };

    /// <summary>新局和读档共用发放清单。固定编号不消耗普通物品序列，也不依赖工具的注册顺序。</summary>
    private void GrantDeveloperTools()
    {
        ItemInstance Tool(string id) => new($"developer/{id}", Database.Items[id]);
        var owner = Tool(BaseItemIds.DeveloperBag);
        Hero.Inventory.AttachDeveloperBag(owner.Bag ?? throw new InvalidDataException("Missing developer bag rules."));
        foreach (string id in DeveloperTools.Keys)
        {
            var tool = Tool(id);
            if (!tool.Def.IsDeveloper || tool.Def.Category != ItemCategories.DeveloperTool || tool.Def.Stackable
                || !tool.Def.CanQuickSlot || !Hero.Inventory.Add(tool))
                throw new InvalidDataException($"Invalid developer tool: {id}.");
        }
    }

    /// <summary>每次提交都重新核对局模式、输入时机和持有关系，避免过期弹窗或普通道具越权。</summary>
    /// <param name="id">快捷栏或背包中的实例编号。</param>
    /// <returns>可执行的工具类型，校验失败时为空。</returns>
    public DeveloperTool? ResolveDeveloperTool(string id)
    {
        if (!IsDeveloperMode || State != SessionState.Playing || Scheduler.WaitingActor != Hero || !Hero.IsAlive)
            return null;
        var item = Hero.Inventory.Find(id);
        return item != null && item.Def.IsDeveloper && Hero.Inventory.DeveloperBag?.Items.Contains(item) == true
            && DeveloperTools.TryGetValue(item.Def.Id, out var kind) ? kind : null;
    }

    public bool ToggleInvincibility(string id)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Invincibility) return false;
        IsInvincible = !IsInvincible;
        PresentationEvents.Publish(new GameMessageEvent(IsInvincible ? "dev.enabled" : "dev.disabled"));
        return true;
    }

    public DeveloperStats ReadDeveloperStats() => new(Hero.Hp, Hero.MaxHp,
        (int)Hero.Stats.GetBase(BaseStatIds.Strength), Hero.Level, Hero.Experience,
        Hero.Inventory.Items.Where(IsGold).Sum(i => i.Quantity), Hero.Stats.GetBase(BaseStatIds.Hunger),
        Hero.AlchemyEnergy);

    private static bool IsGold(ItemInstance item) => item.Def.Category == ItemCategories.Gold
        || item.Def.Id.EndsWith(DefIdPatterns.GoldSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>只调整持有量，保留累计拾取统计。需要新建堆叠却没有空间时整批编辑均不生效。</summary>
    /// <param name="value">目标金币数量。</param>
    /// <returns>是否成功调整。</returns>
    private bool SetGold(int value)
    {
        var inventory = Hero.Inventory;
        var stacks = inventory.Items.Where(IsGold).ToArray();
        int difference = value - stacks.Sum(i => i.Quantity);
        if (difference > 0)
        {
            if (stacks.Length == 0)
            {
                var def = Database.Items[BaseItemIds.Gold];
                if (def.IsDeveloper || !def.Stackable || inventory.FreeSlotsFor(def) == 0) return false;
                return inventory.Add(CreateItem(def.Id, difference));
            }
            stacks[0].Quantity += difference;
            return true;
        }
        if (difference == 0) return true;
        foreach (var stack in stacks)
        {
            int take = Math.Min(stack.Quantity, -difference);
            difference += take;
            if (take == stack.Quantity) inventory.Remove(stack);
            else stack.Quantity -= take;
            if (difference == 0) break;
        }
        return true;
    }

    /// <summary>按新等级限制经验，不结算升级奖励。力量写入基础值，饥饿仍走正常阶段切换。</summary>
    /// <param name="id">属性调整器实例编号。</param>
    /// <param name="value">面板一次提交的全部数值。</param>
    /// <returns>校验与金币调整成功后才写入属性。</returns>
    public bool EditDeveloperStats(string id, DeveloperStats value)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Stats || !double.IsFinite(value.Hunger)
            || !SetGold(Math.Clamp(value.Gold, 0, 9999999))) return false;
        var stats = Hero.Stats;
        stats.SetBase(BaseStatIds.MaxHp, Math.Clamp(value.MaxHp, 1, 99999));
        stats.SetBase(BaseStatIds.Hp, Math.Clamp(value.Hp, 1, Hero.MaxHp));
        stats.SetBase(BaseStatIds.Strength, Math.Clamp(value.Strength, 0, 999));
        stats.SetBase(BaseStatIds.Level, Math.Clamp(value.Level, 1, 999));
        stats.SetBase(BaseStatIds.Exp, Math.Clamp(value.Experience, 0, Math.Max(0, Hero.ExperienceToNextLevel - 1)));
        Hero.ChangeHunger(value.Hunger - stats.GetBase(BaseStatIds.Hunger));
        Hero.AlchemyEnergy = Math.Clamp(value.AlchemyEnergy, 0, 99999);
        return true;
    }

    /// <summary>直接更新占位与视野，不触发移动、陷阱、拾取或时间推进。</summary>
    /// <param name="id">本层传送器实例编号。</param>
    /// <param name="cell">可位于迷雾中的目标格。</param>
    /// <returns>是否成功落位。</returns>
    public bool TeleportDeveloper(string id, GridPoint cell)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Cell || !Map.TryRelocateDeveloper(Hero, cell)) return false;
        _heroJustMoved = false;
        Hero.RefreshWading();
        Hero.RefreshVision();
        return true;
    }

    public IEnumerable<int> DeveloperDepths => Database.Regions
        .SelectMany(r => Enumerable.Range(r.MinDepth, r.MaxDepth - r.MinDepth + 1)).Distinct().Order();

    public IReadOnlyList<RegionDef> DeveloperRegions =>
        Database.Regions.OrderBy(r => r.MinDepth).ToArray();

    public double DeveloperMaxHunger => Hero.Stats.GetFinal(BaseStatIds.MaxHunger);

    /// <summary>揭开当前楼层的全部战争迷雾。</summary>
    /// <param name="id">工具实例编号。</param>
    /// <returns>校验通过并完成揭图时返回真。</returns>
    public bool RevealDeveloperMap(string id)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Stats) return false;
        Array.Fill(Map.Explored, true);
        Hero.RefreshVision();
        return true;
    }

    /// <summary>鉴定英雄背包及已穿戴装备中的全部非开发者物品与祝福状态。</summary>
    /// <param name="id">工具实例编号。</param>
    /// <returns>本次新鉴定的物品数量，校验失败返回 -1。</returns>
    public int IdentifyAllDeveloperItems(string id)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Stats) return -1;
        int count = 0;
        var allItems = Hero.Inventory.Items.Concat(Hero.Inventory.AllEquipped.Values).Distinct();
        foreach (var item in allItems)
        {
            if (item.Def.IsDeveloper) continue;
            bool changed = !item.IsIdentified || (item.Def.CanBeCursed && !item.BlessedTypeKnown);
            if (!changed) continue;
            Identify(item);
            if (item.Def.CanBeCursed) item.BlessedTypeKnown = true;
            count++;
        }
        return count;
    }

    /// <summary>清除当前楼层所有怪物并从调度器与地图移除。</summary>
    /// <param name="id">工具实例编号。</param>
    /// <returns>被清除的怪物数量，校验失败返回 -1。</returns>
    public int ClearDeveloperMobs(string id)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Stats) return -1;
        int count = 0;
        foreach (var mob in _floor.Mobs.ToArray())
        {
            Scheduler.Remove(mob);
            Map.RemoveActor(mob);
            _floor.Mobs.Remove(mob);
            count++;
        }
        Hero.RefreshVision();
        return count;
    }

    /// <summary>为英雄背包及已穿戴装备中有充能上限的非开发者物品补满充能。</summary>
    /// <param name="id">工具实例编号。</param>
    /// <returns>本次恢复充能的物品数量，校验失败返回 -1。</returns>
    public int RechargeAllDeveloperItems(string id)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Stats) return -1;
        int count = 0;
        var allItems = Hero.Inventory.Items.Concat(Hero.Inventory.AllEquipped.Values).Distinct();
        foreach (var item in allItems)
        {
            if (item.Def.IsDeveloper || item.MaxCharges <= 0) continue;
            if (item.Charges >= item.MaxCharges)
            {
                if (item.PartialCharge > 0) item.PartialCharge = 0;
                continue;
            }
            item.Charges = item.MaxCharges;
            item.PartialCharge = 0;
            count++;
        }
        return count;
    }

    /// <summary>补足当前等级所需经验使英雄升一级并触发常规升级结算。</summary>
    /// <param name="id">工具实例编号。</param>
    /// <returns>校验通过并完成升级时返回真。</returns>
    public bool LevelUpDeveloperHero(string id)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Stats) return false;
        int need = Math.Max(1, Hero.ExperienceToNextLevel - Hero.Experience);
        Hero.GainExperience(need);
        return true;
    }

    /// <summary>移除英雄身上全部负面状态效果。</summary>
    /// <param name="id">工具实例编号。</param>
    /// <returns>被移除的负面状态数量，校验失败返回 -1。</returns>
    public int ClearNegativeDeveloperBuffs(string id)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Stats) return -1;
        int count = 0;
        foreach (var buff in Hero.Buffs.Where(b => b.Def.IsNegative).ToArray())
        {
            Hero.RemoveBuff(buff);
            count++;
        }
        return count;
    }

    /// <summary>显露当前楼层所有的隐藏门与隐藏陷阱。</summary>
    /// <param name="id">工具实例编号。</param>
    /// <returns>本次显露的隐藏格数量，校验失败返回 -1。</returns>
    public int RevealDeveloperSecrets(string id)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Stats) return -1;
        int count = 0;
        for (int y = 0; y < Map.Height; y++)
        {
            for (int x = 0; x < Map.Width; x++)
            {
                var p = new GridPoint(x, y);
                if (Map[p] == TerrainType.SecretDoor)
                {
                    Map[p] = TerrainType.ClosedDoor;
                    count++;
                }
                else if (Map[p] == TerrainType.TrapHidden)
                {
                    Map[p] = TerrainType.TrapVisible;
                    count++;
                }
            }
        }
        Hero.RefreshVision();
        return count;
    }

    /// <summary>解锁当前楼层被锁定的出口楼梯。</summary>
    /// <param name="id">工具实例编号。</param>
    /// <returns>原本处于锁定状态且成功解锁时返回真。</returns>
    public bool UnlockDeveloperExit(string id)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Stats || !Map.IsExitLocked) return false;
        Map.IsExitLocked = false;
        Hero.RefreshVision();
        return true;
    }

    /// <summary>沿用当前种子重新生成并进入本层，清空旧层怪物、地面物品与迷雾。</summary>
    /// <param name="id">工具实例编号。</param>
    /// <returns>重新生成并落位成功时返回真。</returns>
    public bool ResetDeveloperFloor(string id)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Stats) return false;
        int depth = Map.Depth;
        var region = Region;
        var oldFloor = _floor;
        _floors.Remove(depth);
        if (!EnterFloor(depth, descending: true, region))
        {
            _floors[depth] = oldFloor;
            return false;
        }
        foreach (var gi in oldFloor.Map.GroundItems)
            _ground.Remove(gi.ItemInstanceId);
        _heroJustMoved = false;
        return true;
    }

    /// <summary>为英雄施加指定状态效果（留空或 0 使用默认时长，负值表示永久）。</summary>
    /// <param name="id">工具实例编号。</param>
    /// <param name="buffId">状态定义 ID。</param>
    /// <param name="duration">持续回合数。</param>
    /// <returns>校验通过并成功挂载时返回真。</returns>
    public bool ApplyDeveloperBuff(string id, string buffId, int? duration)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Stats || !Database.Buffs.TryGet(buffId, out _))
            return false;
        int? resolved = duration switch
        {
            null or 0 => null,
            < 0 => -1,
            _ => duration
        };
        Hero.ApplyBuff(buffId, resolved);
        return true;
    }

    /// <summary>从英雄身上移除指定实例 ID 的状态效果。</summary>
    /// <param name="id">工具实例编号。</param>
    /// <param name="buffInstanceId">Buff 实例编号。</param>
    /// <returns>找到并移除时返回真。</returns>
    public bool RemoveDeveloperBuff(string id, string buffInstanceId)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Stats) return false;
        var buff = Hero.Buffs.FirstOrDefault(b => b.Id == buffInstanceId);
        if (buff == null) return false;
        Hero.RemoveBuff(buff);
        return true;
    }

    /// <summary>只生成选中的注册楼层，跳过区域间的空缺；再次访问优先使用冻结的楼层快照。</summary>
    /// <param name="id">跳转器实例编号。</param>
    /// <param name="depth">绝对层数。</param>
    /// <returns>目标有效且有可用落点时返回真。</returns>
    public bool JumpDeveloper(string id, int depth)
    {
        if (ResolveDeveloperTool(id) != DeveloperTool.Depth || depth == Map.Depth) return false;
        var region = Database.Regions.FirstOrDefault(r => depth >= r.MinDepth && depth <= r.MaxDepth);
        if (region == null || !EnterFloor(depth, descending: true, region)) return false;
        _heroJustMoved = false;
        return true;
    }
}
