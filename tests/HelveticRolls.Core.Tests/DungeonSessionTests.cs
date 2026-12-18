using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Tests;

public class DungeonSessionTests
{
    [Fact]
    public void WaterWashesOozeBeforeTheNextTick()
    {
        var game = DungeonScenario.Start(layout: map => map[new(3, 4)] = TerrainType.Water);
        var hero = game.Hero;
        hero.ApplyBuff("base:ooze");
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(hero.MaxHp - 1, hero.Hp);
        Assert.True(game.Execute(new MoveCommand(new(1, 0))));
        Assert.Equal(hero.MaxHp - 1, hero.Hp);
        Assert.DoesNotContain(hero.Buffs, b => b.Def.Id == "base:ooze");
        hero.ApplyBuff("base:ooze");
        Assert.DoesNotContain(hero.Buffs, b => b.Def.Id == "base:ooze");
    }

    [Fact]
    public void HungerCrossesBothThresholdsBlocksRegenerationAndEatingClearsStarvation()
    {
        var game = DungeonScenario.Start();
        var hero = game.Hero;
        var messages = new List<string>();
        game.PresentationEvents.Subscribe<GameMessageEvent>(e => messages.Add(e.MessageKey));
        for (int i = 0; i < 332; i++) Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(hero.MaxHp - 4, hero.Hp);
        Assert.Equal(HungerStage.Starving, hero.HungerStage);
        Assert.True(game.Execute(new UseItemCommand(game.Item("ration").Id)));
        Assert.Equal(HungerStage.Satiated, hero.HungerStage);
        Assert.Equal(219, hero.Stats.GetBase("base:hunger"));
        Assert.DoesNotContain(hero.Buffs, b => b.Def.Id == "base:starving");
        Assert.Equal(new[] { "hunger.hungry", "hunger.starving", "hunger.satiated" }, messages);
        for (int i = 0; i < 12; i++) Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(hero.MaxHp - 3, hero.Hp);
    }

    [Fact]
    public void StarvationDeathEndsSchedulerAndRejectsFurtherCommands()
    {
        var game = DungeonScenario.Start();
        game.Hero.Stats.SetBase("base:hunger", 0);
        game.Hero.Stats.SetBase("base:hp", 1);
        for (int i = 0; i < 3; i++) Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(SessionState.GameOver, game.State);
        Assert.False(game.Hero.IsAlive);
        Assert.False(game.Execute(new WaitCommand()));
    }

    [Fact]
    public void RoundTripKeepsExplorationTerrainAndExactDroppedInstance()
    {
        var game = DungeonScenario.Start(layout: m => m[new(3, 4)] = TerrainType.ClosedDoor);
        var first = game.Map;
        Assert.True(game.Execute(new MoveCommand(new(1, 0))));
        Assert.Equal(new Common.GridPoint(3, 4), game.Hero.Position);
        Assert.Equal(TerrainType.OpenDoor, first[new(3, 4)]);
        Assert.True(game.Execute(new MoveToCommand(first.ExitPos)));
        Assert.Equal(TerrainType.ClosedDoor, first[new(3, 4)]);
        var ration = game.Item("ration");
        Assert.True(game.Execute(new DropItemCommand(ration.Id)));
        Assert.Null(game.Hero.Inventory.QuickSlots[1]);
        var explored = first.Explored.ToArray();
        Assert.True(game.Execute(new DescendCommand()));
        Assert.Equal(2, game.Map.Depth);
        Assert.Empty(game.Map.GroundItems);
        Assert.True(game.Execute(new AscendCommand()));
        Assert.Same(first, game.Map);
        Assert.Equal(explored, first.Explored);
        Assert.Equal(first.ExitPos, game.Hero.Position);
        Assert.Same(ration, game.GroundItem(Assert.Single(first.GroundItems).ItemInstanceId));
        Assert.True(game.Execute(new PickUpCommand(ration.Id)));
        Assert.Same(ration, game.Item("ration"));
        Assert.Empty(first.GroundItems);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GooWarnsForTwoTurnsHealsInWaterCanBeDodgedAndUnlocksPrison(bool pillar)
    {
        var game = DungeonScenario.Start(boss: true, layout: map =>
        {
            map[new(4, 4)] = TerrainType.Water;
            if (pillar) map[new(3, 3)] = TerrainType.Statue;
        });
        var hero = game.Hero;
        var goo = Assert.Single(game.Mobs);
        var charges = new List<BossChargeEvent>();
        var combat = new List<CombatEvent>();
        var clears = new List<RegionClearedEvent>();
        var healing = new List<HealthChangedEvent>();
        var levels = new List<LevelUpEvent>();
        game.GameplayEvents.Subscribe<BossChargeEvent>(charges.Add);
        game.GameplayEvents.Subscribe<CombatEvent>(combat.Add);
        game.GameplayEvents.Subscribe<RegionClearedEvent>(clears.Add);
        game.GameplayEvents.Subscribe<HealthChangedEvent>(healing.Add);
        game.GameplayEvents.Subscribe<LevelUpEvent>(levels.Add);
        // 模拟已探索完前四层的战士；第五层保留正式 Goo 行为、掉落和战斗公式。
        hero.Stats.SetBase(BaseStatIds.MaxHp, 200);
        hero.Stats.SetBase(BaseStatIds.Hp, 200);
        hero.Stats.SetBase("base:attack_min", 9);
        hero.Stats.SetBase("base:attack_max", 12);
        Assert.True(game.Map.IsExitLocked);
        // 近身后等待首次蓄力。两种路线都先退到两格，再分别利用柱角和距离脱离。
        Assert.True(game.Execute(new MoveCommand(new(1, 0))));
        goo.Stats.SetBase(BaseStatIds.Hp, goo.MaxHp - 2);
        Assert.True(game.Execute(new ThrowItemCommand(game.Item("throwing_stone").Id, goo.Position)));
        for (int i = 0; i < 40 && charges.Count == 0; i++)
            Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(2, Assert.Single(charges).Turns);
        Assert.Contains(healing, e => e.ActorId == goo.Id && e.Delta == 1 && e.Cause == "water_heal");
        Assert.True(game.Execute(new MoveCommand(new(-1, 0))));
        Assert.DoesNotContain(combat, e => e.AttackKind == "pumped_up");
        Assert.True(game.Execute(new MoveCommand(pillar ? new(0, -1) : new(-1, 0))));
        Assert.False(Assert.Single(combat, e => e.AttackKind == "pumped_up").Hit);
        if (pillar)
        {
            Assert.Equal(2, hero.Position.ChebyshevDistance(charges[0].Center));
            Assert.True(game.Execute(new MoveCommand(new(0, 1))));
        }
        for (int i = 0; i < 60 && goo.IsAlive && hero.IsAlive; i++)
        {
            if (!game.Execute(new MeleeAttackCommand(goo.Position)))
                Assert.True(game.Execute(new WaitCommand()), $"会话 {game.State}，英雄 {hero.Position}，Goo {goo.Position}");
        }
        Assert.False(goo.IsAlive);
        Assert.True(hero.IsAlive);
        Assert.Equal(5, Assert.Single(clears).Depth);
        Assert.NotEmpty(levels);
        Assert.Contains(game.Map.GroundItems, g => game.GroundItem(g.ItemInstanceId).Def.Category is "potion" or "scroll");
        Assert.True(game.Map.IsExitLocked);
        Assert.Equal(SessionState.Playing, game.State);
        var key = Assert.Single(game.Map.GroundItems, g => game.GroundItem(g.ItemInstanceId).Def.Id == BaseItemIds.SkeletonKey);
        Assert.True(game.Execute(new MoveToCommand(key.Position)));
        Assert.True(game.Execute(new PickUpCommand(key.ItemInstanceId)));
        if (hero.Position != game.Map.ExitPos) Assert.True(game.Execute(new MoveToCommand(game.Map.ExitPos)));
        Assert.True(game.Execute(new DescendCommand()));
        Assert.False(game.Map.IsExitLocked);
        Assert.True(game.Execute(new DescendCommand()));
        Assert.Equal(SessionState.Playing, game.State);
        Assert.Equal(6, game.Map.Depth);
    }

    [Fact]
    public void BuffIsScheduledAsActorAndBlobDiffusesAcrossPassableCells()
    {
        var game = DungeonScenario.Start();
        var hero = game.Hero;
        Assert.True(Actor.HeroPriority > Actor.BlobPriority);
        Assert.True(Actor.BlobPriority > Actor.MobPriority);
        Assert.True(Actor.MobPriority > Actor.BuffPriority);

        var naturalBuff = Assert.Single(hero.Buffs);
        Assert.IsAssignableFrom<Actor>(naturalBuff);
        Assert.True(game.Scheduler.Contains(naturalBuff));

        var blobPos = new Common.GridPoint(4, 4);
        var blob = game.SeedBlob("toxic_gas", blobPos, 20);
        Assert.IsAssignableFrom<Actor>(blob);
        Assert.True(game.Scheduler.Contains(blob));
        Assert.Equal(20, blob.VolumeAt(blobPos));

        Assert.True(game.Execute(new WaitCommand()));
        Assert.True(blob.VolumeAt(new(5, 4)) > 0);
        Assert.True(blob.VolumeAt(new(3, 4)) > 0);
    }

    [Fact]
    public void GroundItemOnDoorPreventsAutoClosingWhenHeroLeaves()
    {
        var doorPos = new Common.GridPoint(3, 4);
        var game = DungeonScenario.Start(inventory: ["ration"], layout: m => m[doorPos] = TerrainType.ClosedDoor);
        Assert.True(game.Execute(new MoveCommand(new(1, 0))));
        Assert.Equal(doorPos, game.Hero.Position);
        Assert.True(game.Execute(new DropItemCommand(game.Item("ration").Id)));
        Assert.True(game.Execute(new MoveCommand(new(1, 0))));
        Assert.Equal(TerrainType.OpenDoor, game.Map[doorPos]);
    }
}
