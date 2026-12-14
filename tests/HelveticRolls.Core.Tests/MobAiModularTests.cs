using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Tests;

public class MobAiModularTests
{
    [Fact]
    public void PassiveModulePreventsAggroEvenWhenAdjacent()
    {
        var game = DungeonScenario.Start("marsupial_rat", spawn: new(3, 4), patch: files =>
            files["mods/test/mobs/passive_rat.json"] = """
                {
                  "id": "base:marsupial_rat",
                  "merge_mode": "patch",
                  "ai_type": "Passive",
                  "behaviors": [
                    { "behavior_id": "ai_passive", "trigger": "turn", "params": {} },
                    { "behavior_id": "ai_hunting", "trigger": "turn", "params": {} }
                  ]
                }
                """);

        var rat = Assert.Single(game.Mobs);
        int hpBefore = game.Hero.Hp;
        for (int i = 0; i < 4; i++)
            Assert.True(game.Execute(new WaitCommand()));

        Assert.Equal(MobState.Passive, rat.State);
        Assert.Equal(new GridPoint(3, 4), rat.Position);
        Assert.Equal(hpBefore, game.Hero.Hp);
    }

    [Fact]
    public void ModularStatesTransitionThroughSleepHuntFleeCorneredAndWander()
    {
        var game = DungeonScenario.Start("marsupial_rat", spawn: new(9, 4),
            inventory: ["potion_invisibility"],
            layout: map => map[new(8, 4)] = TerrainType.ClosedDoor,
            patch: files =>
            files["mods/test/mobs/modular_rat.json"] = """
                {
                  "id": "base:marsupial_rat",
                  "merge_mode": "patch",
                  "ai_type": "Sleeping",
                  "base_stats": { "base:max_hp": 20, "base:hp": 20, "base:attack_min": 1, "base:attack_max": 1 },
                  "behaviors": [
                    { "behavior_id": "ai_sleeping", "trigger": "turn", "params": { "distance_factor": 0 } },
                    { "behavior_id": "ai_flee_low_hp", "trigger": "turn", "params": { "flee_fraction": 0.5, "escape_distance": 1 } },
                    { "behavior_id": "ai_hunting", "trigger": "turn", "params": {} },
                    { "behavior_id": "ai_wandering", "trigger": "turn", "params": {} }
                  ]
                }
                """);

        var rat = Assert.Single(game.Mobs);
        // 初始门外视野受阻 -> 保持 Sleeping 不动
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(MobState.Sleeping, rat.State);
        Assert.Equal(new GridPoint(9, 4), rat.Position);

        // 开门唤醒占用一次行动，下一回合才开始移动。
        game.Map[new(8, 4)] = TerrainType.OpenDoor;
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(MobState.Hunting, rat.State);
        Assert.Equal(new GridPoint(9, 4), rat.Position);
        Assert.True(game.Execute(new WaitCommand()));
        Assert.True(rat.Position.X < 9);

        // 压低血量到 50% 以下且后方留有空位 -> 进入 Fleeing 并后退拉开距离
        long prevDist = rat.Position.ChebyshevDistance(game.Hero.Position);
        rat.Stats.SetBase("base:hp", 8);
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(MobState.Fleeing, rat.State);
        Assert.True(rat.Position.ChebyshevDistance(game.Hero.Position) > prevDist);

        // 隐身失去视野 -> 从 Fleeing 恢复 Wandering
        Assert.True(game.Execute(new UseItemCommand(game.Item("potion_invisibility").Id)));
        Assert.Equal(MobState.Wandering, rat.State);
    }

    [Fact]
    public void CorneredFleeingMobTurnsToFightPerNowhereToRun()
    {
        // 只留 (2,4) 英雄与 (1,4) 死角通道给怪物；英雄待在 (2,4) 把鼠彻底堵死在 (1,4)
        var game = DungeonScenario.Start("marsupial_rat", spawn: new(1, 4), layout: map =>
        {
            for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                map[new(x, y)] = TerrainType.Wall;
            map[new(1, 4)] = TerrainType.Floor;
            map[new(2, 4)] = TerrainType.Floor;
            map[new(2, 5)] = TerrainType.Exit;
        }, patch: files =>
            files["mods/test/mobs/corner_rat.json"] = """
                {
                  "id": "base:marsupial_rat",
                  "merge_mode": "patch",
                  "ai_type": "Hunting",
                  "base_stats": { "base:max_hp": 20, "base:hp": 5, "base:accuracy": 999, "base:attack_min": 2, "base:attack_max": 2 },
                  "behaviors": [
                    { "behavior_id": "ai_flee_low_hp", "trigger": "turn", "params": { "flee_fraction": 0.5 } },
                    { "behavior_id": "ai_hunting", "trigger": "turn", "params": {} }
                  ]
                }
                """);

        var rat = Assert.Single(game.Mobs);
        var hits = new List<CombatEvent>();
        game.Events.Subscribe<CombatEvent>(e => { if (e.AttackerId == rat.Id) hits.Add(e); });

        Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(MobState.Hunting, rat.State);
        Assert.NotEmpty(hits);
    }

    [Fact]
    public void BossModulesHealChargeAndDropExitKeyWhenAssembledViaJson()
    {
        var game = DungeonScenario.Start(boss: true, layout: map => map[new(4, 4)] = TerrainType.Water);
        var goo = Assert.Single(game.Mobs);
        var cleared = new List<RegionClearedEvent>();
        game.Events.Subscribe<RegionClearedEvent>(cleared.Add);

        goo.Stats.SetBase("base:hp", goo.MaxHp - 2);
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(goo.MaxHp - 1, goo.Hp);

        Assert.True(game.Map.IsExitLocked);
        Assert.True(game.Execute(new MoveCommand(new(1, 0))));
        game.Hero.Stats.SetBase("base:accuracy", 999);
        game.Hero.Stats.SetBase("base:attack_min", 999);
        game.Hero.Stats.SetBase("base:attack_max", 999);
        Assert.True(game.Execute(new MeleeAttackCommand(goo.Position)));
        Assert.False(goo.IsAlive);
        Assert.True(game.Map.IsExitLocked);
        Assert.Contains(game.Map.GroundItems, g => g.Position == goo.Position &&
            game.GroundItem(g.ItemInstanceId).Def.Id == BaseItemIds.SkeletonKey);
        Assert.Single(cleared);
    }
}
