using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Rankings;
using HelveticRolls.Core.Save;

namespace HelveticRolls.Core.Tests;

public sealed class RankingsTests
{
    private sealed class MemorySaveStorage : ISaveStorage
    {
        private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
        public bool Exists(string path) => _files.ContainsKey(path);
        public string ReadText(string path) => _files[path];
        public void WriteText(string path, string content) => _files[path] = content;
        public void Delete(string path) => _files.Remove(path);
    }

    [Fact]
    public void TracksDeathCauseAndPersistsRankingsOnGameOver()
    {
        using var game = DungeonScenario.Start(enemy: "marsupial_rat", spawn: new(3, 4), inventory: ["ration"]);

        Assert.True(game.Execute(new UseItemCommand(game.Item("ration").Id)));
        Assert.Equal(1, game.RunStats.FoodEaten);

        // 压低英雄血量与防御，通过正常等待回合被白化鼠/老鼠击杀，从而记录真实 mob 死因。
        game.Hero.Stats.SetBase("base:defense_min", 0);
        game.Hero.Stats.SetBase("base:defense_max", 0);
        game.Hero.Stats.SetBase("base:evasion", 0);
        game.Hero.Stats.SetBase("base:hp", 1);
        for (int i = 0; i < 12 && game.State == SessionState.Playing; i++)
            game.Execute(new WaitCommand());

        Assert.Equal(SessionState.GameOver, game.State);
        Assert.Equal("mob", game.RunStats.DeathCauseKind);
        Assert.Equal("base:marsupial_rat", game.RunStats.DeathCauseId);

        var storage = new MemorySaveStorage();
        var mgr = new RankingsManager("mem://saves", storage);
        var submitted = mgr.Submit(game, "v0.2.0", ["base:first_blood"]);

        Assert.False(submitted.Win);
        Assert.Equal("mob", submitted.CauseKind);
        Assert.Equal("base:marsupial_rat", submitted.CauseId);
        Assert.Equal(1, submitted.Depth);
        Assert.Equal(1, submitted.FoodEaten);
        Assert.Equal(1, mgr.Data.TotalNumber);
        Assert.Equal(0, mgr.Data.WonNumber);
        Assert.Equal(0, mgr.Data.LastRecordIndex);
        Assert.Contains("base:first_blood", submitted.RunBadges);
        Assert.Matches("^[A-Z]{3}-[A-Z]{3}-[A-Z]{3}$", submitted.SeedCode);

        var reloaded = new RankingsManager("mem://saves", storage);
        reloaded.Load();
        Assert.Single(reloaded.Data.Records);
        Assert.Equal(submitted.Score, reloaded.Data.Records[0].Score);
        Assert.Equal(submitted.GameId, reloaded.Data.Records[0].GameId);
    }

    [Fact]
    public void KeepsLatestLowScoreRunInEleventhSlotAndRestoresRunStatsFromSave()
    {
        var storage = new MemorySaveStorage();
        var mgr = new RankingsManager("mem://saves", storage);

        for (int i = 0; i < RankingsManager.TableSize; i++)
        {
            using var highGame = DungeonScenario.Start(inventory: ["ration"]);
            highGame.Hero.Stats.SetBase("base:level", 10 + i);
            mgr.Submit(highGame, "v0.2.0");
        }

        using var lowGame = DungeonScenario.Start();
        var lowRecord = mgr.Submit(lowGame, "v0.2.0");

        Assert.Equal(RankingsManager.TableSize, mgr.Data.Records.Count);
        Assert.Equal(RankingsManager.TableSize - 1, mgr.Data.LastRecordIndex);
        Assert.Equal(lowRecord.GameId, mgr.Data.Records[^1].GameId);
        Assert.Equal(12, mgr.Data.TotalNumber);

        using var saveGame = DungeonScenario.Start(inventory: ["ration"]);
        Assert.True(saveGame.Execute(new MoveToCommand(saveGame.Map.ExitPos)));
        Assert.True(saveGame.Execute(new DescendCommand()));
        saveGame.RunStats.GoldCollected = 240;
        saveGame.RunStats.EnemiesSlain = 7;
        saveGame.RunStats.BossesSlain = 1;
        saveGame.RunStats.ItemsCrafted = 3;

        var saved = saveGame.ExportSaveData();
        using var restored = GameSession.Restore(saved, saveGame.Database, saveGame.Localization);
        Assert.Equal(2, restored.RunStats.DeepestFloor);
        Assert.Equal(240, restored.RunStats.GoldCollected);
        Assert.Equal(7, restored.RunStats.EnemiesSlain);
        Assert.Equal(1, restored.RunStats.BossesSlain);
        Assert.Equal(3, restored.RunStats.ItemsCrafted);
    }

    [Fact]
    public void CapturesIdentificationStateAndCarriedTrinketInQuickSlotSnapshots()
    {
        using var game = DungeonScenario.Start(inventory: ["eye_of_newt", "scroll_lullaby", "torch"]);
        var scroll = game.Item("scroll_lullaby");
        Assert.False(scroll.IsIdentified);
        Assert.True(game.Hero.Inventory.Bind(0, scroll.Id));
        Assert.True(game.Hero.Inventory.Bind(1, game.Item("torch").Id));

        var storage = new MemorySaveStorage();
        var mgr = new RankingsManager("mem://saves", storage);
        var record = mgr.Submit(game, "v0.2.0");

        // 饰品默认放在快捷栏展示位最前方，且快捷栏中保留卷轴的真实鉴定状态
        Assert.Equal(3, record.QuickSlotItems.Count);
        Assert.Equal("base:eye_of_newt", record.QuickSlotItems[0].DefinitionId);
        var snapScroll = Assert.Single(record.QuickSlotItems, s => s.DefinitionId == "base:scroll_lullaby");
        Assert.False(snapScroll.IsIdentified);
        Assert.False(snapScroll.BlessedTypeKnown);

        var reloaded = new RankingsManager("mem://saves", storage);
        reloaded.Load();
        var reloadedScroll = Assert.Single(reloaded.Data.Records[0].QuickSlotItems, s => s.DefinitionId == "base:scroll_lullaby");
        Assert.False(reloadedScroll.IsIdentified);
        Assert.False(reloadedScroll.BlessedTypeKnown);
    }
}
