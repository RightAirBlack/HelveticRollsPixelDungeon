using System.Text.Json;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Localization;
using HelveticRolls.Core.Mods;
using HelveticRolls.Core.Save;
using HelveticRolls.Core.Scripting;
using HelveticRolls.Core.Intrinsics;
using HelveticRolls.Core.Stats;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Generation;

namespace HelveticRolls.Core.Actors;

public sealed partial class GameSession
{
    /// <summary>导出当前整局游戏状态快照，用于 JSON 持久化存储。</summary>
    public SaveGameData ExportSaveData(int? slot = null, IEnumerable<ModManifest>? loadedMods = null,
        DateTimeOffset? timestamp = null)
    {
        var savedHero = new SavedHero
        {
            ActorId = Hero.Id,
            Position = Hero.Position,
            Time = Hero.Time,
            TickRemainder = Hero.TickRemainder,
            JustMoved = _heroJustMoved,
            BaseStats = new Dictionary<string, double>(Hero.Stats.ExportBaseValues(), StringComparer.Ordinal),
            Modifiers = [.. Hero.Stats.ExportModifiers().Select(m => new SavedStatModifier(m.SourceId, m.StatId, m.Operation, m.Value, m.Priority))],
            IntrinsicBaseOverrides = new Dictionary<string, IntrinsicValue>(Hero.Intrinsics.ExportBaseOverrides(), StringComparer.Ordinal),
            Buffs = [.. Hero.Buffs.Select(b => new SavedBuff(b.Def.Id, b.Remaining, b.Age, MissileBleeding.GetLevel(b), b.Time,
                b.Components?.ActiveGroups.ToList() ?? [],
                b.Components?.Blackboard.ExportSnapshot() ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal)))],
            ActiveGroups = [.. Hero.Components.ActiveGroups],
            Properties = Hero.Components.Blackboard.ExportSnapshot(),
            Inventory = new SavedInventory(
                Hero.Inventory.Backpack.Capacity, SaveContents(Hero.Inventory.Backpack),
                [.. Hero.Inventory.QuickSlots], [.. Hero.Inventory.QuickSlotPlaceholders])
        };

        var floors = _floors.OrderBy(kv => kv.Key).Select(kv => ExportFloor(kv.Key, kv.Value)).ToList();

        return new SaveGameData
        {
            IsDeveloperMode = IsDeveloperMode,
            IsInvincible = IsInvincible,
            DeveloperMobId = DeveloperMobId,
            DeveloperTerrain = DeveloperTerrain,
            DeveloperTrapId = DeveloperTrapId,
            DeveloperTrapHidden = DeveloperTrapHidden,
            SaveVersion = SaveConstants.CurrentSaveVersion,
            SavedAt = timestamp ?? DateTimeOffset.UtcNow,
            HeroId = Hero.Def.Id,
            Level = Hero.Level,
            ArmorTier = Hero.ArmorTier,
            Hp = Hero.Hp,
            MaxHp = Hero.MaxHp,
            Strength = (int)Hero.Stats.GetFinal(BaseStatIds.Strength),
            Experience = Hero.Experience,
            ExperienceToNextLevel = Hero.ExperienceToNextLevel,
            Depth = Map.Depth,
            RegionId = Region.Id,
            LoadedMods = loadedMods is null ? [] : [.. loadedMods.Select(m => new SavedModRef(m.Id, m.Version))],
            AlchemyEnergy = Hero.AlchemyEnergy,
            IdentificationState = IdentificationState.ExportSnapshot(),
            RunStats = new SavedRunStatistics(
                RunStats.DeepestFloor,
                RunStats.EnemiesSlain,
                RunStats.BossesSlain,
                RunStats.GoldCollected,
                RunStats.FoodEaten,
                RunStats.ItemsCrafted,
                RunStats.DeathCauseId,
                RunStats.DeathCauseKind),
            Seed = _seed,
            RandomState = Random is SeededRandom sr ? sr.State : _seed,
            Serial = _serial,
            Actions = Actions,
            SchedulerTime = Scheduler.Time,
            SessionState = State,
            SaveSlot = slot,
            Hero = savedHero,
            Floors = floors
        };
    }

    /// <summary>每层仅写直接成员；装备槽随实例保存，不再额外序列化跨袋查询视图。</summary>
    /// <param name="bag">当前要保存的容器。</param>
    /// <returns>保留格位顺序的物品快照。</returns>
    private List<SavedItem> SaveContents(Bag bag) =>
        [.. bag.Items.Select(i => SaveItem(i, Hero.Inventory.EquippedSlotOf(i)))];

    private SavedItem SaveItem(ItemInstance item, EquipmentSlot? slot = null) =>
        new(item.Id, item.Def.Id, item.Quantity, item.UpgradeLevel, item.IsIdentified, slot,
            item.BlessedType, item.BlessedTypeKnown, item.EnchantmentId, item.Charges, item.MaxCharges,
            item.PartialCharge, item.Durability, item.MaxDurability, item.Aspects.ToDictionary(p => p.Key.ToString(), p => p.Value),
            item.Augment, item.FuseRemaining, item.Bag is { } bag ? new SavedBag(bag.Rules, SaveContents(bag)) : null,
            item.Components.ActiveGroups.ToList(), item.Components.Blackboard.ExportSnapshot());

    /// <summary>绕过自动归类和堆叠，按原顺序挂接容器和装备；快捷栏在整棵树恢复后绑定。</summary>
    /// <param name="inventory">英雄背包。地面容器没有英雄归属，不恢复装备或快捷栏。</param>
    /// <param name="destination">本层所属容器。</param>
    /// <param name="items">本层直接成员。</param>
    private void RestoreContents(Inventory? inventory, Bag destination, List<SavedItem> items)
    {
        foreach (var saved in items)
        {
            if (Database.Items[saved.DefId].IsDeveloper) continue;
            var item = RestoreItem(saved);
            if (inventory == null) destination.Insert(item);
            else inventory.RestoreItem(destination, item, saved.EquippedSlot);
            if (saved.Bag != null)
                RestoreContents(inventory, item.Bag!, saved.Bag.Items);
        }
    }

    /// <summary>箱内和怪物携带的袋子与地面袋子一样恢复全部子项，不绑定英雄装备槽。</summary>
    private ItemInstance RestoreLooseItem(SavedItem saved)
    {
        var item = RestoreItem(saved);
        if (saved.Bag != null) RestoreContents(null, item.Bag!, saved.Bag.Items);
        return item;
    }

    private ItemInstance RestoreItem(SavedItem saved)
    {
        var item = new ItemInstance(saved.Id, Database.Items[saved.DefId], saved.Quantity)
        {
            UpgradeLevel = saved.UpgradeLevel, IsIdentified = saved.IsIdentified, Identification = IdentificationState
        };
        if (saved.Bag != null)
        {
            if (item.Bag == null) throw new InvalidDataException($"Missing bag definition for {saved.DefId}.");
            item.Bag = new Bag(saved.Bag.Rules, item);
        }
        item.BlessedType = saved.BlessedType;
        item.BlessedTypeKnown = saved.BlessedTypeKnown;
        item.EnchantmentId = saved.EnchantmentId;
        item.Charges = saved.Charges;
        item.MaxCharges = saved.MaxCharges;
        item.PartialCharge = saved.PartialCharge;
        item.Durability = saved.Durability;
        item.MaxDurability = saved.MaxDurability;
        item.Augment = saved.Augment;
        item.FuseRemaining = saved.FuseRemaining;
        item.Aspects.Clear();
        foreach (var (key, value) in saved.Aspects) item.Aspects[AspectExtensions.Parse(key)] = value;
        item.BindSession(this);
        item.Components.RestoreState(saved.ActiveGroups, saved.Properties);
        return item;
    }

    private SavedFloor ExportFloor(int depth, Floor floor)
    {
        var map = floor.Map;
        char[] mask = new char[map.Explored.Length];
        for (int i = 0; i < mask.Length; i++) mask[i] = map.Explored[i] ? '1' : '0';

        // 按稳定坐标顺序导出每层不可移动设施，包含其底层地面地形与运行时 CustomState。
        var facilities = new List<SavedFacility>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var pos = new GridPoint(x, y);
                if (map.TryGetFacilityAt(pos, out var f))
                {
                    var custom = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                    foreach (var (k, v) in f.CustomState)
                        custom[k] = JsonSerializer.SerializeToElement(v);
                    facilities.Add(new SavedFacility
                    {
                        Id = f.Id,
                        DefId = f.Def.Id,
                        Position = f.Position,
                        GroundTerrain = map.GroundAt(pos),
                        State = f.State,
                        ActiveGroups = [.. f.Components.ActiveGroups],
                        Properties = f.Components.Blackboard.ExportSnapshot(),
                        Contents = f.Contents?.Select(i => SaveItem(i)).ToList(),
                        MimicId = f.MimicId,
                        CustomState = custom
                    });
                }
            }

        var groundItems = new List<SavedGroundItem>(map.GroundItems.Count);
        foreach (var gi in map.GroundItems)
        {
            var item = _ground[gi.ItemInstanceId];
            groundItems.Add(new SavedGroundItem(
                gi.ItemInstanceId,
                gi.Position,
                SaveItem(item)));
        }

        var mobs = floor.Mobs.Select(m => new SavedMob
        {
            Id = m.Id,
            DefId = m.Def.Id,
            Position = m.Position,
            Time = m.Time,
            TickRemainder = m.TickRemainder,
            AttachedMissiles = [.. m.AttachedMissiles.Select(i => SaveItem(i))],
            CarriedLoot = m.CarriedLoot?.Select(i => SaveItem(i)).ToList(),
            State = m.State,
            CurrentTargetId = m.CurrentTarget?.Id,
            RecentlyAttackedById = m.RecentlyAttackedBy?.Id,
            Alerted = m.Alerted,
            LastKnownTarget = m.LastKnownTarget,
            WanderTarget = m.WanderTarget,
            SeesHero = m.SeesHero,
            DoorAmbush = m.DoorAmbush,
            GivesRewards = m.GivesRewards,
            ChargeRemaining = m.ChargeRemaining,
            ChargeCooldown = m.ChargeCooldown,
            ChainUsed = m.ChainUsed,
            SummonerId = m.SummonerId,
            SummonAt = m.SummonAt,
            SummonDelay = m.SummonDelay,
            HasSummoned = m.HasSummoned,
            ActionCost = m.ActionCost,
            BaseStats = new Dictionary<string, double>(m.Stats.ExportBaseValues(), StringComparer.Ordinal),
            Modifiers = [.. m.Stats.ExportModifiers().Select(mod => new SavedStatModifier(mod.SourceId, mod.StatId, mod.Operation, mod.Value, mod.Priority))],
            IntrinsicBaseOverrides = new Dictionary<string, IntrinsicValue>(m.Intrinsics.ExportBaseOverrides(), StringComparer.Ordinal),
            Buffs = [.. m.Buffs.Select(b => new SavedBuff(b.Def.Id, b.Remaining, b.Age, MissileBleeding.GetLevel(b), b.Time,
                b.Components?.ActiveGroups.ToList() ?? [],
                b.Components?.Blackboard.ExportSnapshot() ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal)))],
            ActiveGroups = [.. m.Components.ActiveGroups],
            Properties = m.Components.Blackboard.ExportSnapshot()
        }).ToList();

        // 仅保存无设施叠加的裸地面地形；含设施的格已在 Facilities 中精确记录 GroundTerrain。
        var rawTerrain = new List<TerrainType>(map.Width * map.Height);
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                rawTerrain.Add(map.SavedGroundAt(new GridPoint(x, y)));

        var blobs = new List<SavedBlob>();
        foreach (var (blobTypeId, blob) in floor.Blobs)
        {
            if (blob.Volume <= 0 || blob.Cur == null) continue;
            var cells = new List<SavedBlobCell>();
            for (int c = 0; c < blob.Cur.Length; c++)
            {
                if (blob.Cur[c] > 0)
                    cells.Add(new SavedBlobCell(c, blob.Cur[c]));
            }
            if (cells.Count > 0)
                blobs.Add(new SavedBlob(blobTypeId, cells));
        }

        return new SavedFloor
        {
            Depth = depth,
            Width = map.Width,
            Height = map.Height,
            RegionId = map.RegionId,
            Seed = map.Seed,
            PausedAt = floor.PausedAt,
            EntrancePos = map.EntrancePos,
            ExitPos = map.ExitPos,
            IsExitLocked = map.IsExitLocked,
            Terrain = rawTerrain,
            ExploredMask = new string(mask),
            Rooms = [.. map.Rooms],
            MonsterSpawnCandidates = [.. map.MonsterSpawnCandidates],
            ItemPlacementCandidates = [.. map.ItemPlacementCandidates],
            HasRoomSchedule = map.HasRoomSchedule,
            Feeling = map.Feeling,
            Well = map.Well, FallTarget = map.FallTarget,
            Traps = [.. map.AllTraps.Select(t => new SavedTrap(t.Position, t.TrapId, t.IsVisible, t.IsActive, t.GatewayTarget))],
            GoldenKeys = map.GoldenKeys, SkeletonKeys = map.SkeletonKeys,
            IronKeys = map.IronKeys, CrystalKeys = map.CrystalKeys,
            RoomLocks = [.. map.RoomLocks],
            CellBlocks = [.. map.CellBlocks],
            BridgedPits = [.. map.BridgedPits],
            PatrolSites = [.. map.PatrolSites],
            SpawnRotation = [.. map.SpawnRotation],
            MobLimit = map.MobLimit,
            PatrolTime = map.PatrolTime,
            Facilities = facilities,
            GroundItems = groundItems,
            PendingBoomerangs = [.. floor.PendingBoomerangs.Select(b => new SavedBoomerang(SaveItem(b.Item), b.From, b.TurnsLeft, b.ReturnPos))],
            Mobs = mobs,
            Blobs = blobs
        };
    }

    /// <summary>从 JSON 存档快照无损恢复完整会话（含多楼层、RNG、日程时间、物品、设施与脚本宿主）。</summary>
    public static GameSession Restore(SaveGameData save, LoadedGameData data,
        IGameplayEventBus? gameplayEvents = null, IPresentationEventBus? presentationEvents = null,
        LevelGeneratorRegistry? generators = null, ScriptSandboxOptions? sandbox = null, IComponentRegistry? components = null)
    {
        ArgumentNullException.ThrowIfNull(save);
        ArgumentNullException.ThrowIfNull(data);
        var host = data.ScriptFiles.Count == 0 ? null : new ModScriptHost(data, sandbox);
        return Restore(save, data.Database, data.Localization, gameplayEvents, presentationEvents, generators, host, components);
    }

    public static GameSession Restore(SaveGameData save, GameDatabase database, ILocalizationService localization,
        IGameplayEventBus? gameplayEvents = null,
        IPresentationEventBus? presentationEvents = null, LevelGeneratorRegistry? generators = null,
        ModScriptHost? scriptHost = null, IComponentRegistry? components = null)
    {
        ArgumentNullException.ThrowIfNull(save);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(localization);

        if (save.SaveVersion != SaveConstants.CurrentSaveVersion)
            throw new InvalidDataException($"Unsupported save version: {save.SaveVersion}.");
        if (save.Hero.Inventory.QuickSlots.Length != Inventory.QuickSlotCount ||
            save.Hero.Inventory.QuickSlotPlaceholders.Length != Inventory.QuickSlotCount)
            throw new InvalidDataException("Invalid quick slot count.");

        var session = new GameSession(true, database, localization, save.Seed, save.RegionId,
            gameplayEvents, presentationEvents, generators, scriptHost, save.IsDeveloperMode, components)
        {
            IsInvincible = save.IsDeveloperMode && save.IsInvincible,
            // 工具实例按固定编号重新发放，单独恢复仍在注册表中的选择。
            DeveloperMobId = save.IsDeveloperMode && save.DeveloperMobId is { } id && database.Mobs.TryGet(id, out _) ? id : null,
            DeveloperTerrain = save.IsDeveloperMode && save.DeveloperTerrain is { } tile && Enum.IsDefined(tile) ? tile : null,
            DeveloperTrapId = save.IsDeveloperMode && save.DeveloperTrapId is { } trapId && database.Traps.TryGet(trapId, out _) ? trapId : null,
            DeveloperTrapHidden = save.IsDeveloperMode && save.DeveloperTrapHidden
        };
        try
        {
            session.ScriptHost?.Attach(session);

            if (session.Random is SeededRandom sr) sr.RestoreState(save.RandomState);
            session._serial = save.Serial;
            session.Actions = save.Actions;
            session.State = save.SessionState;
            session.Scheduler.RestoreTime(save.SchedulerTime);

            // 1. 构建英雄与快照属性/背包/Buff（不自动触发开局赠送装备与 Buff Apply 副作用）。
            var heroDef = database.Heroes[save.HeroId];
            var hero = new Hero(session, heroDef, restoreMode: true)
            {
                Time = save.Hero.Time,
                TickRemainder = save.Hero.TickRemainder
            };
            hero.AlchemyEnergy = save.AlchemyEnergy;
            session.IdentificationState.RestoreSnapshot(save.IdentificationState);
            var stats = save.RunStats;
            session.RunStats.DeepestFloor = stats.DeepestFloor;
            session.RunStats.EnemiesSlain = stats.EnemiesSlain;
            session.RunStats.BossesSlain = stats.BossesSlain;
            session.RunStats.GoldCollected = stats.GoldCollected;
            session.RunStats.FoodEaten = stats.FoodEaten;
            session.RunStats.ItemsCrafted = stats.ItemsCrafted;
            session.RunStats.DeathCauseId = stats.DeathCauseId;
            session.RunStats.DeathCauseKind = stats.DeathCauseKind;
            session._heroJustMoved = save.Hero.JustMoved;
            hero.Components.RestoreState(save.Hero.ActiveGroups, save.Hero.Properties, hero.Id);
            RestoreStatsAndBuffs(hero, save.Hero.BaseStats, save.Hero.Modifiers, save.Hero.Buffs, database);
            RestoreIntrinsicOverrides(hero, save.Hero.IntrinsicBaseOverrides, database);

            if (save.Hero.Inventory.Capacity <= 0)
                throw new InvalidDataException("Invalid backpack capacity.");
            hero.Inventory.RestoreBackpack(save.Hero.Inventory.Capacity);
            session.RestoreContents(hero.Inventory, hero.Inventory.Backpack, save.Hero.Inventory.Items);
            // 需在组件组、Buff 和装备全部还原后再确定性重算内在能力。
            hero.RebuildDerivedIntrinsics();
            session.Hero = hero;
            if (session.IsDeveloperMode) session.GrantDeveloperTools();
            for (int i = 0; i < save.Hero.Inventory.QuickSlots.Length; i++)
            {
                var placeholder = save.Hero.Inventory.QuickSlotPlaceholders[i];
                hero.Inventory.RestoreQuickSlot(i, save.Hero.Inventory.QuickSlots[i],
                    placeholder != null && database.Items.TryGet(placeholder, out var def) && !def.IsDeveloper && def.CanQuickSlot ? placeholder : null);
            }
            hero.MarkDeadForRestore();

            // 2. 逐层恢复地图、设施、地面物品与怪物。
            foreach (var sf in save.Floors)
            {
                var map = new LevelMap(sf.Width, sf.Height, sf.RegionId, sf.Depth, sf.Seed, database.Facilities)
                    { Feeling = sf.Feeling };
                bool[] explored = new bool[sf.Width * sf.Height];
                for (int i = 0; i < explored.Length && i < sf.ExploredMask.Length; i++)
                    explored[i] = sf.ExploredMask[i] == '1';
                map.RestoreTerrainAndExplored(sf.Terrain, explored, sf.EntrancePos, sf.ExitPos, sf.IsExitLocked);
                map.Rooms.AddRange(sf.Rooms);
                map.HasRoomSchedule = sf.HasRoomSchedule;
                map.Well = sf.Well;
                map.FallTarget = sf.FallTarget;
                foreach (var trap in sf.Traps)
                {
                    if (!database.Traps.TryGet(trap.TrapId, out _))
                        throw new InvalidDataException($"Unknown trap def in save: {trap.TrapId}.");
                    map.RestoreTrap(new TrapInstance(trap.Position, trap.TrapId, trap.IsVisible, trap.IsActive, trap.GatewayTarget));
                }
                map.GoldenKeys = sf.GoldenKeys;
                map.SkeletonKeys = sf.SkeletonKeys;
                map.IronKeys = sf.IronKeys;
                map.CrystalKeys = sf.CrystalKeys;
                map.RoomLocks.AddRange(sf.RoomLocks);
                map.CellBlocks.AddRange(sf.CellBlocks);
                map.BridgedPits.UnionWith(sf.BridgedPits);
                map.PatrolSites.AddRange(sf.PatrolSites);
                map.SpawnRotation.AddRange(sf.SpawnRotation);
                map.MobLimit = sf.MobLimit;
                map.PatrolTime = sf.PatrolTime;
                map.MonsterSpawnCandidates.AddRange(sf.MonsterSpawnCandidates);
                map.ItemPlacementCandidates.AddRange(sf.ItemPlacementCandidates);

                foreach (var fac in sf.Facilities)
                {
                    if (!database.Facilities.TryGet(fac.DefId, out var facDef))
                        throw new InvalidDataException($"Unknown facility def in save: {fac.DefId}.");
                    var instance = new FacilityInstance(fac.Id, facDef, fac.Position, fac.State, session)
                    {
                        Contents = fac.Contents?.Select(session.RestoreLooseItem).ToList(),
                        MimicId = fac.MimicId
                    };
                    instance.Components.RestoreState(fac.ActiveGroups, fac.Properties, instance.Id);
                    foreach (var (k, v) in fac.CustomState)
                        instance.CustomState[k] = ConvertJsonElement(v);
                    map.RestoreFacility(instance, fac.GroundTerrain);
                }

                foreach (var gi in sf.GroundItems)
                {
                    if (database.Items[gi.Item.DefId].IsDeveloper) continue;
                    var item = session.RestoreLooseItem(gi.Item);
                    session._ground[gi.ItemInstanceId] = item;
                    map.GroundItems.Add(new GroundItem(gi.ItemInstanceId, gi.Position));
                }

                var floor = new Floor(map) { PausedAt = sf.PausedAt };
                foreach (var b in sf.PendingBoomerangs.Where(b => !database.Items[b.Item.DefId].IsDeveloper))
                    floor.PendingBoomerangs.Add(new PendingBoomerang(session.RestoreItem(b.Item), b.From, b.ReturnPos, b.TurnsLeft));
                foreach (var sm in sf.Mobs)
                {
                    var mob = new Mob(session, database.Mobs[sm.DefId], sm.Id, restoreMode: true)
                    {
                        Time = sm.Time,
                        TickRemainder = sm.TickRemainder,
                        State = sm.State,
                        LastKnownTarget = sm.LastKnownTarget,
                        WanderTarget = sm.WanderTarget,
                        Alerted = sm.Alerted,
                        SeesHero = sm.SeesHero,
                        DoorAmbush = sm.DoorAmbush,
                        GivesRewards = sm.GivesRewards,
                        ChargeRemaining = sm.ChargeRemaining,
                        ChargeCooldown = sm.ChargeCooldown,
                        ChainUsed = sm.ChainUsed,
                        SummonerId = sm.SummonerId,
                        SummonAt = sm.SummonAt,
                        SummonDelay = sm.SummonDelay,
                        HasSummoned = sm.HasSummoned,
                        ActionCost = sm.ActionCost
                    };
                    mob.Components.RestoreState(sm.ActiveGroups, sm.Properties, mob.Id);
                    RestoreStatsAndBuffs(mob, sm.BaseStats, sm.Modifiers, sm.Buffs, database);
                    RestoreIntrinsicOverrides(mob, sm.IntrinsicBaseOverrides, database);
                    mob.RebuildDerivedIntrinsics();
                    mob.MarkDeadForRestore();
                    if (!map.TryPlaceActor(mob, sm.Position))
                        throw new InvalidOperationException($"Could not restore mob {sm.Id} at {sm.Position}.");
                    mob.AttachedMissiles.AddRange(sm.AttachedMissiles.Where(i => !database.Items[i.DefId].IsDeveloper)
                        .Select(i => session.RestoreItem(i)));
                    mob.CarriedLoot = sm.CarriedLoot?.Select(session.RestoreLooseItem).ToList();
                    floor.Mobs.Add(mob);
                }
                // 先放置整层角色再按实例 ID 还原仇恨，目标可能排在追击者之后。
                var actors = floor.Mobs.Cast<Character>().Append(hero).ToDictionary(c => c.Id);
                foreach (var sm in sf.Mobs)
                {
                    var mob = (Mob)actors[sm.Id];
                    if (sm.CurrentTargetId is { } targetId) mob.CurrentTarget = actors.GetValueOrDefault(targetId);
                    if (sm.RecentlyAttackedById is { } attackerId) mob.RecentlyAttackedBy = actors.GetValueOrDefault(attackerId);
                }
                foreach (var sb in sf.Blobs)
                {
                    if (sb.Cells.Count == 0) continue;
                    var blob = new Blob($"blob:{sf.Depth}:{sb.BlobTypeId}:{session.NextSerial()}", sb.BlobTypeId, session);
                    foreach (var cell in sb.Cells)
                        blob.Seed(map, cell.Cell, cell.Volume);
                    floor.Blobs[sb.BlobTypeId] = blob;
                }
                session._floors.Add(sf.Depth, floor);
                if (map.AllTraps.Any(t => t.TrapId == BaseTrapIds.Vent) && !floor.Blobs.ContainsKey(BaseBlobIds.ToxicGas))
                    floor.Blobs[BaseBlobIds.ToxicGas] = new Blob($"vent:{sf.Depth}", BaseBlobIds.ToxicGas, session) { Level = map };
            }

            if (!session._floors.TryGetValue(save.Depth, out var currentFloor))
                throw new InvalidDataException($"Missing floor data for current depth {save.Depth}.");

            session._floor = currentFloor;
            if (!session.Map.TryPlaceActor(hero, save.Hero.Position)
                && !(session.IsDeveloperMode && session.Map.TryRelocateDeveloper(hero, save.Hero.Position)))
                throw new InvalidOperationException($"Could not restore hero at {save.Hero.Position}.");

            // 3. 重新挂载当前层所有演员进调度器；若尚处于游玩状态，重算当前视野并推进至玩家待输入状态。
            session.Scheduler.Add(hero);
            foreach (var mob in currentFloor.Mobs)
                session.Scheduler.Add(mob);
            foreach (var blob in currentFloor.Blobs.Values)
            {
                blob.Time = session.Scheduler.Time;
                session.Scheduler.Add(blob);
            }

            hero.RefreshVision();
            if (save.SessionState == SessionState.Playing && hero.IsAlive)
                session.Scheduler.StepUntilPlayerTurn();
            else
                session.Scheduler.EndGame();

            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private static void RestoreIntrinsicOverrides(Character target, IReadOnlyDictionary<string, IntrinsicValue> overrides, GameDatabase database)
    {
        foreach (var (id, val) in overrides)
        {
            if (database.Intrinsics.TryGet(id, out _))
                target.Intrinsics.SetBaseOverride(id, val);
        }
    }

    private static void RestoreStatsAndBuffs(Character target, IReadOnlyDictionary<string, double> baseStats,
        IReadOnlyList<SavedStatModifier> modifiers, IReadOnlyList<SavedBuff> buffs, GameDatabase database)
    {
        foreach (var (statId, val) in baseStats)
            target.Stats.SetBase(statId, val);
        foreach (var mod in modifiers)
            target.Stats.AddModifier(new StatModifier(mod.SourceId, mod.StatId, mod.Operation, mod.Value, mod.Priority));
        foreach (var buff in buffs)
        {
            target.RestoreBuff(database.Buffs[buff.DefId], buff.Remaining, buff.Age);
            var restored = target.Buffs.Last();
            restored.Time = buff.Time;
            restored.Components?.RestoreState(buff.ActiveGroups, buff.Properties, target.Id);
            if (buff.BleedLevel is {} level) MissileBleeding.SetLevel(restored, level);
        }
    }

    private static object? ConvertJsonElement(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number => el.TryGetInt64(out long l) ? l : el.GetDouble(),
        JsonValueKind.String => el.GetString(),
        _ => el.Clone()
    };
}
