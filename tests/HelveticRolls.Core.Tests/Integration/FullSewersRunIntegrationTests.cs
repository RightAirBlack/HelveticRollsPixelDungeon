using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Save;

namespace HelveticRolls.Core.Tests.Integration;

public sealed class FullSewersRunIntegrationTests
{
    private sealed class MemorySaveStorage : ISaveStorage
    {
        private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
        public bool Exists(string path) => _files.ContainsKey(path);
        public string ReadText(string path) => _files[path];
        public void WriteText(string path, string content) => _files[path] = content;
        public void Delete(string path) => _files.Remove(path);
    }

    private static void AdvanceTo(GameSession session, GridPoint target)
    {
        for (int guard = 0; guard < 120 && session.Hero.Position != target && session.State == SessionState.Playing; guard++)
        {
            // 若附近 1 格挡着敌对怪物则先清理；否则继续自动寻路（遇敌中断后接着走即可）。
            var blocker = session.Mobs.FirstOrDefault(m => m.IsAlive && m.Position.ChebyshevDistance(session.Hero.Position) == 1);
            if (blocker != null)
            {
                session.Execute(new MeleeAttackCommand(blocker.Position));
                continue;
            }
            if (!session.Execute(new MoveToCommand(target)))
                session.Execute(new WaitCommand());
        }
        Assert.Equal(target, session.Hero.Position);
    }

    [Fact]
    public void FullSewersRun_BlankWarrior_SaveReload_DefeatGoo_And_Permadeath()
    {
        var data = DungeonScenario.Shipped();
        var storage = new MemorySaveStorage();
        var saves = new SaveManager("saves", storage);

        // 1. 验证白板战士（无天赋、无 Broken Seal）。
        var warriorDef = data.Database.Heroes["base:warrior"];
        Assert.DoesNotContain(warriorDef.StartingEquipment, id => id.Contains("seal", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(warriorDef.StartingInventory, id => id.Contains("seal", StringComparison.OrdinalIgnoreCase));

        using var initial = new GameSession(data, seed: 2026);
        saves.BindPermadeath(initial, 1);

        // 推进 1 -> 2 层，中途保存到槽位 1 并重建会话。
        AdvanceTo(initial, initial.Map.ExitPos);
        Assert.True(initial.Execute(new DescendCommand()));
        Assert.Equal(2, initial.Map.Depth);
        Assert.True(saves.Save(1, initial, data.LoadedMods));

        var reload = saves.Load(1, data);
        Assert.True(reload.Success, reload.ErrorMessage);
        using var run = reload.Session!;
        saves.BindPermadeath(run, 1);
        Assert.Equal(2, run.Map.Depth);

        // 继续推进 2 -> 3 -> 4 -> 5 层，验证每层均可稳定到达 Boss 层。
        run.Hero.Stats.SetBase("base:hp", 200);
        run.Hero.Stats.SetBase("base:max_hp", 200);
        while (run.Map.Depth < 5)
        {
            AdvanceTo(run, run.Map.ExitPos);
            Assert.True(run.Execute(new DescendCommand()));
        }
        Assert.Equal(5, run.Map.Depth);
        Assert.True(run.Map.IsExitLocked);

        // 在第 5 层找出 Goo Boss，靠近并强化测试火力击败 Goo 以验证正式胜利流程。
        var goo = Assert.Single(run.Mobs, m => m.Def.Id == "base:goo");
        run.Hero.Stats.SetBase("base:strength", 18);
        run.Hero.Stats.SetBase("base:attack_min", 25);
        run.Hero.Stats.SetBase("base:attack_max", 30);
        run.Hero.Stats.SetBase("base:hp", 200);
        run.Hero.Stats.SetBase("base:max_hp", 200);

        // 逐步走向 Goo 相邻格并近战击杀。
        for (int guard = 0; guard < 120 && goo.IsAlive && run.State == SessionState.Playing; guard++)
        {
            if (run.Hero.Position.ChebyshevDistance(goo.Position) == 1)
                run.Execute(new MeleeAttackCommand(goo.Position));
            else
            {
                var stepTarget = goo.Position.Neighbors8()
                    .Where(p => run.Map.Contains(p) && run.Map.IsPassable(p) && run.Map.BlockingActorAt(p) == null)
                    .OrderBy(p => p.EuclideanDistanceSquared(run.Hero.Position))
                    .FirstOrDefault();
                if (stepTarget != default) run.Execute(new MoveToCommand(stepTarget));
                else run.Execute(new WaitCommand());
            }
        }
        Assert.False(goo.IsAlive);
        Assert.True(run.Map.IsExitLocked);

        // 击败 Goo 后先拾取骷髅钥匙，解锁和下楼分别占用一次行动。
        var key = Assert.Single(run.Map.GroundItems, g => run.GroundItem(g.ItemInstanceId).Def.Id == BaseItemIds.SkeletonKey);
        AdvanceTo(run, key.Position);
        Assert.True(run.Execute(new PickUpCommand(key.ItemInstanceId)));
        AdvanceTo(run, run.Map.ExitPos);
        Assert.True(run.Execute(new DescendCommand()));
        Assert.False(run.Map.IsExitLocked);
        Assert.True(run.Execute(new DescendCommand()));
        Assert.Equal(SessionState.Playing, run.State);
        Assert.Equal(6, run.Map.Depth);

        // 2. 另起槽位 4 验证 Permadeath 死亡自动删档。
        using var doomed = DungeonScenario.Start(enemy: "marsupial_rat", spawn: new GridPoint(3, 4));
        saves.BindPermadeath(doomed, 4);
        Assert.True(saves.Save(4, doomed, data.LoadedMods));
        Assert.Single(saves.ListSlots(), s => s.Exists && s.Slot == 4);

        if (doomed.Hero.Inventory.Equipped(EquipmentSlot.Armor) is {} armor)
            doomed.Execute(new UnequipItemCommand(armor.Id));
        doomed.Hero.Stats.SetBase("base:hp", 1);
        for (int i = 0; i < 30 && doomed.State == SessionState.Playing; i++)
            doomed.Execute(new WaitCommand());

        Assert.Equal(SessionState.GameOver, doomed.State);
        Assert.DoesNotContain(saves.ListSlots(), s => s.Exists && s.Slot == 4);
    }
}
