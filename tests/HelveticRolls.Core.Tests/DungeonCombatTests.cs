using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Tests;

public class DungeonCombatTests
{
    [Fact]
    public void DoorAmbushBypassesZeroAccuracyOnceThenAccuracyAndEvasionDecide()
    {
        var game = DungeonScenario.Start("marsupial_rat", layout: m => m[new(3, 4)] = TerrainType.OpenDoor);
        var rat = Assert.Single(game.Mobs);
        rat.Stats.SetBase("base:hp", 60);
        rat.Stats.SetBase("base:max_hp", 60);
        game.Hero.Stats.SetBase("base:accuracy", 0);
        List<CombatEvent> blows = [];
        game.Events.Subscribe<CombatEvent>(e => { if (e.AttackerId == game.Hero.Id) blows.Add(e); });
        rat.Beckon(game.Hero.Position);
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(TerrainType.OpenDoor, game.Map[rat.Position]);
        Assert.True(game.Execute(new MoveCommand(rat.Position - game.Hero.Position)));
        Assert.True(blows[^1].SurpriseAttack);
        Assert.True(blows[^1].Hit);
        Assert.True(game.Execute(new MeleeAttackCommand(rat.Position)));
        Assert.False(blows[^1].Hit);
        game.Hero.Stats.SetBase("base:accuracy", 1);
        rat.Stats.SetBase("base:evasion", 0);
        Assert.True(game.Execute(new MeleeAttackCommand(rat.Position)));
        Assert.True(blows[^1].Hit);
        Assert.False(blows[^1].SurpriseAttack);
    }

    [Fact]
    public void TargetedScrollUpgradesBothDamageAndAbsorptionAndPotionAddsPermanentStrength()
    {
        var game = DungeonScenario.Start("marsupial_rat", new(3, 4),
            ["scroll_upgrade", "scroll_upgrade", "potion_strength", "hand_axe"], patch: files =>
        {
            files["mods/test/items/sword.json"] = """
                {"id":"base:worn_shortsword","merge_mode":"patch","strength_requirement":10,
                 "base_values":{"attack_min":3,"attack_max":3}}
                """;
            files["mods/test/items/armor.json"] = """
                {"id":"base:cloth_armor","merge_mode":"patch","base_values":{"defense_min":1,"defense_max":1}}
                """;
        });
        var hero = game.Hero;
        var rat = Assert.Single(game.Mobs);
        foreach (var actor in new Character[] { hero, rat })
        {
            actor.Stats.SetBase("base:max_hp", 100);
            actor.Stats.SetBase("base:hp", 100);
            actor.Stats.SetBase("base:evasion", 0);
            actor.Stats.SetBase("base:defense_max", 0);
            actor.Stats.SetBase("base:attack_min", 5);
            actor.Stats.SetBase("base:attack_max", 5);
        }
        var scroll = game.Item("scroll_upgrade");
        List<CombatEvent> events = [];
        game.Events.Subscribe<CombatEvent>(events.Add);
        Assert.False(game.Execute(new UseItemOnCommand(scroll.Id, "missing")));
        Assert.Equal(0, game.Actions);
        Assert.True(game.Execute(new MeleeAttackCommand(rat.Position)));
        Assert.Equal(new[] { 8, 4 }, events.Select(e => e.Damage));
        Assert.True(game.Execute(new UseItemOnCommand(scroll.Id, game.Item("worn_shortsword").Id)));
        Assert.True(game.Execute(new UseItemOnCommand(scroll.Id, game.Item("cloth_armor").Id)));
        events.Clear();
        Assert.True(game.Execute(new MeleeAttackCommand(rat.Position)));
        Assert.Equal(new[] { 9, 3 }, events.Select(e => e.Damage));
        Assert.True(game.Execute(new UseItemCommand(game.Item("potion_strength").Id)));
        Assert.True(game.Execute(new EquipItemCommand(game.Item("hand_axe").Id)));
        double start = game.Scheduler.Time;
        Assert.True(game.Execute(new MeleeAttackCommand(rat.Position)));
        Assert.Equal(1.25, game.Scheduler.Time - start);
        Assert.True(game.Execute(new UnequipItemCommand(game.Item("hand_axe").Id)));
        Assert.Equal(11, hero.Stats.GetBase("base:strength"));
    }

    [Fact]
    public void ProjectileHitsFirstCreatureAndSplitConservesHealthAndStopsAtAWall()
    {
        var game = DungeonScenario.Start("swarm_of_flies", layout: m => m[new(2, 2)] = TerrainType.Wall,
            patch: files => files["mods/test/mobs/swarm.json"] = """
                {"id":"base:swarm_of_flies","merge_mode":"patch","behaviors":[
                  {"behavior_id":"split_on_hit","trigger":"damaged","params":{"min_hp":4,"chance":1}},
                  {"behavior_id":"ai_sleeping","trigger":"turn"},{"behavior_id":"ai_wandering","trigger":"turn"},{"behavior_id":"ai_hunting","trigger":"turn"}]}
                """);
        var swarm = Assert.Single(game.Mobs);
        int before = swarm.Hp;
        List<CombatEvent> hits = [];
        game.Events.Subscribe<CombatEvent>(hits.Add);
        var stone = game.Item("throwing_stone");
        var first = swarm.Position;
        Assert.True(game.Execute(new ThrowItemCommand(stone.Id, new(9, 4))));
        Assert.Equal(first, Assert.Single(game.Map.GroundItems).Position);
        Assert.Equal(2, game.Mobs.Count);
        Assert.Equal(before - hits.Single(e => e.AttackKind == "throw").Damage, game.Mobs.Sum(m => m.Hp));
        Assert.True(game.Execute(new ThrowItemCommand(stone.Id, new(2, 1))));
        Assert.Contains(game.Map.GroundItems, i => i.Position == new Common.GridPoint(2, 3));
        Assert.Equal(1, stone.Quantity);
    }

    [Fact]
    public void BleedingDecaysAndHealingAndInvisibilityExpire()
    {
        var game = DungeonScenario.Start(inventory: ["potion_invisibility", "potion_healing"]);
        var hero = game.Hero;
        hero.ApplyBuff("base:bleeding");
        foreach (int hp in new[] { 21, 19, 18 })
        {
            Assert.True(game.Execute(new WaitCommand()));
            Assert.Equal(hp, hero.Hp);
        }
        Assert.DoesNotContain(hero.Buffs, b => b.Def.Id == "base:bleeding");
        Assert.True(game.Execute(new UseItemCommand(game.Item("potion_healing").Id)));
        Assert.Equal(hero.MaxHp, hero.Hp);
        Assert.True(game.Execute(new UseItemCommand(game.Item("potion_invisibility").Id)));
        Assert.Contains(hero.Buffs, b => b.Def.Id == "base:invisibility");
        for (int i = 0; i < 7; i++) Assert.True(game.Execute(new WaitCommand()));
        Assert.DoesNotContain(hero.Buffs, b => b.Def.Id == "base:invisibility");
    }

    [Fact]
    public void DoorClosesAutomaticallyWhenActorStepsOutOfDoorCell()
    {
        var doorPos = new Common.GridPoint(3, 4);
        var game = DungeonScenario.Start(layout: m => m[doorPos] = TerrainType.ClosedDoor);

        // 对照原版 Char.move + Door.enter：1 步直接踏入门格并同时开门，绝不在门外卡一回合；离开后自动关门。
        Assert.True(game.Execute(new MoveCommand(new(1, 0))));
        Assert.Equal(doorPos, game.Hero.Position);
        Assert.Equal(TerrainType.OpenDoor, game.Map[doorPos]);

        Assert.True(game.Execute(new MoveCommand(new(1, 0))));
        Assert.Equal(new Common.GridPoint(4, 4), game.Hero.Position);
        Assert.Equal(TerrainType.ClosedDoor, game.Map[doorPos]);
    }

    [Fact]
    public void UnseenAndThrownAttacksTriggerSurpriseWithGuaranteedHit()
    {
        // 用一格高草隔在 (3, 4) 阻挡视线但不阻挡投掷物，验证高草隐蔽远程伏击 + 贴身失效 + 隐身伏击。
        var game = DungeonScenario.Start("marsupial_rat", spawn: new(5, 4),
            inventory: ["throwing_stone", "potion_invisibility"],
            layout: m => m[new(3, 4)] = TerrainType.HighGrass);
        var rat = Assert.Single(game.Mobs);
        rat.Stats.SetBase("base:hp", 50);
        rat.Stats.SetBase("base:max_hp", 50);
        rat.Stats.SetBase("base:evasion", 999);
        game.Hero.Stats.SetBase("base:accuracy", 1);

        List<CombatEvent> blows = [];
        game.Events.Subscribe<CombatEvent>(e => { if (e.AttackerId == game.Hero.Id) blows.Add(e); });

        // 英雄隔着高草向未看到自己的老鼠投掷飞石 -> SeesHero 为 false，必中且触发伏击！
        Assert.True(game.Execute(new ThrowItemCommand(game.Item("throwing_stone").Id, rat.Position)));
        Assert.True(blows[^1].Hit);
        Assert.True(blows[^1].SurpriseAttack);
        Assert.Equal("throw", blows[^1].AttackKind);

        // 老鼠惊醒后走近并与英雄面对面接触（SeesHero == true），普通近战受超高闪避影响必定 Miss；
        // 随后喝下隐身药水再度攻击，必中且重新触发伏击。
        while (game.Hero.Position.ChebyshevDistance(rat.Position) > 1)
            Assert.True(game.Execute(new MoveCommand(new(
                Math.Sign(rat.Position.X - game.Hero.Position.X),
                Math.Sign(rat.Position.Y - game.Hero.Position.Y)))));
        Assert.True(game.Execute(new MeleeAttackCommand(rat.Position)));
        Assert.False(blows[^1].Hit);
        Assert.False(blows[^1].SurpriseAttack);

        Assert.True(game.Execute(new UseItemCommand(game.Item("potion_invisibility").Id)));
        Assert.True(game.Execute(new MeleeAttackCommand(rat.Position)));
        Assert.True(blows[^1].Hit);
        Assert.True(blows[^1].SurpriseAttack);
    }

    [Fact]
    public void SurpriseAttackRaisesMinimumDamageWhenWeaponHasSurpriseMinRatio()
    {
        var game = DungeonScenario.Start("marsupial_rat", spawn: new(3, 4), patch: files =>
        {
            files["mods/test/items/dagger.json"] = """
                {
                  "id": "base:worn_shortsword",
                  "merge_mode": "patch",
                  "base_values": { "attack_min": 1, "attack_max": 20, "surprise_min_ratio": 0.6 }
                }
                """;
        });
        var rat = Assert.Single(game.Mobs);
        rat.Stats.SetBase("base:hp", 200);
        rat.Stats.SetBase("base:max_hp", 200);
        rat.Stats.SetBase("base:defense_min", 0);
        rat.Stats.SetBase("base:defense_max", 0);
        game.Hero.Stats.SetBase("base:attack_min", 0);
        game.Hero.Stats.SetBase("base:attack_max", 0);
        game.Hero.Stats.SetBase("base:strength", 10);

        List<CombatEvent> blows = [];
        game.Events.Subscribe<CombatEvent>(e => { if (e.AttackerId == game.Hero.Id) blows.Add(e); });

        // 怪物初始处于 Sleeping 且未观察到英雄，一击必触发伏击并使下限抬升至 1 + Round(19 * 0.6) = 12。
        Assert.True(game.Execute(new MeleeAttackCommand(rat.Position)));
        Assert.True(blows[^1].SurpriseAttack);
        Assert.InRange(blows[^1].Damage, 12, 20);
    }
}
