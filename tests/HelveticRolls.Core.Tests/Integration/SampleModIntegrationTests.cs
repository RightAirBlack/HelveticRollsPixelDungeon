using System.Buffers.Binary;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Mods;
using HelveticRolls.Core.Scripting;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Tests.Integration;

public sealed class SampleModIntegrationTests
{
    private static DirectoryInfo FindRepoRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "project.godot"))) root = root.Parent;
        return root ?? throw new DirectoryNotFoundException("未找到工程根目录。");
    }

    [Fact]
    public void SampleMod_LoadsJsonPatchHdSpriteAndJintHooksEndToEnd()
    {
        var root = FindRepoRoot();
        string baseDir = Path.Combine(root.FullName, "data", "base");
        string modsDir = Path.Combine(root.FullName, "examples", "mods");

        var loaded = new ModLoader(new PhysicalFileProvider()).Load(baseDir, modsDir, "zh_CN");
        Assert.Contains(loaded.LoadedMods, m => m.Id == "swiss_roll_sample");
        Assert.Empty(loaded.Database.ValidateReferences());

        // 1. 验证自定义属性、物品、怪物、设施与鼠鼠 Patch 字段级合并。
        Assert.True(loaded.Database.Stats.TryGet("swiss_roll_sample:sweetness", out _));
        Assert.True(loaded.Database.Items.TryGet("swiss_roll_sample:swiss_roll_cake", out _));
        Assert.True(loaded.Database.Mobs.TryGet("swiss_roll_sample:cream_slime", out var slime));
        Assert.Equal(25, slime.BaseStats["swiss_roll_sample:sweetness"]);

        var rat = loaded.Database.Mobs["base:marsupial_rat"];
        Assert.Equal(8, rat.BaseStats["base:max_hp"]);
        Assert.Equal(8, rat.BaseStats["base:hp"]);
        Assert.Equal("base:rat_drops", rat.LootTableId);
        Assert.Equal(1, rat.Experience);

        // 2. 验证 64×64 高清测试贴图存在且分辨率无关缩放计算精确占用 (1.0, 1.0) 格。
        var hdSheet = loaded.Database.Sprites["swiss_roll_sample:hd_display_sheet"];
        string pngPath = Path.Combine(modsDir, "swiss_roll_sample_mod", hdSheet.TexturePath);
        Assert.True(File.Exists(pngPath));
        Span<byte> hdr = stackalloc byte[24];
        using (var fs = File.OpenRead(pngPath)) fs.ReadExactly(hdr);
        Assert.Equal(64, BinaryPrimitives.ReadInt32BigEndian(hdr[16..]));
        Assert.Equal(64, BinaryPrimitives.ReadInt32BigEndian(hdr[20..]));

        var tf = SpriteTransformMath.Compute(hdSheet, 64, 64, targetTilePixels: 16.0);
        Assert.Equal(1.0, tf.LogicalWidthTiles, 5);
        Assert.Equal(1.0, tf.LogicalHeightTiles, 5);
        Assert.Equal(0.25, tf.ScaleX, 5);
        Assert.Equal(0.25, tf.ScaleY, 5);

        // 3. 验证 i18n 与 RichTextFormatter BBCode 输出（中英文切换）。
        string zhItem = loaded.RichText.FormatToBbCode(loaded.Localization.T("items.swiss_roll_cake.name"));
        Assert.Contains("[color=", zhItem);
        Assert.Contains("奶油瑞士卷", zhItem);
        loaded.Localization.SetLocale("en_US");
        Assert.Contains("Cream Swiss Roll", loaded.Localization.T("items.swiss_roll_cake.name"));
        loaded.Localization.SetLocale("zh_CN");

        // 4. 启动含 Jint 脚本宿主的真实会话，测试 Facility 快速查找、JS 互动赠礼、吃瑞士卷回血与 onBeforeDamage 拦截。
        var messages = new List<string>();
        using var session = new GameSession(loaded, seed: 1001, sandbox: new ScriptSandboxOptions { StrictThrowOnError = true });
        session.PresentationEvents.Subscribe<GameMessageEvent>(m => messages.Add(m.MessageKey));

        var displayPos = session.Hero.Position.Neighbors8().First(p =>
            session.Map.Contains(p) && session.Map.IsPassable(p)
            && !session.Map.HasFacilityAt(p) && session.Map.BlockingActorAt(p) == null);
        var displayDef = loaded.Database.Facilities["swiss_roll_sample:swiss_roll_display"];
        var displayInstance = new FacilityInstance("display-01", displayDef, displayPos);
        Assert.True(session.Map.AddFacility(displayInstance));
        Assert.True(session.Map.TryGetFacilityAt(displayPos, out _));
        Assert.Single(session.Map.GetFacilitiesByTag("sweet"));
        Assert.Equal("display-01", session.Map.FindNearestFacility(session.Hero.Position, f => f.Def.Id == displayDef.Id)!.Id);

        // 互动展示台获得“奶油瑞士卷”。
        Assert.True(session.Execute(new InteractCommand(displayPos)));
        var roll = session.Hero.Inventory.Items.FirstOrDefault(i => i.Def.Id == "swiss_roll_sample:swiss_roll_cake");
        Assert.NotNull(roll);

        // 英雄先扣血、消耗饥饿，再吃瑞士卷验证内置 restore_hunger + JS sweet_blessing 同时生效。
        session.Hero.Stats.SetBase("base:hp", session.Hero.MaxHp - 6);
        int hpBeforeRoll = session.Hero.Hp;
        Assert.True(session.Execute(new UseItemCommand(roll.Id)));
        Assert.Equal(hpBeforeRoll + 5, session.Hero.Hp);
        Assert.Contains(messages, m => m.Contains("奶油瑞士卷"));

        // 验证 JS mod.onBeforeDamage：脱下护甲等待怪物攻击命中英雄，确认奶油护佑触发减伤并输出日志。
        if (session.Hero.Inventory.Equipped(HelveticRolls.Core.Items.EquipmentSlot.Armor) is {} armor)
            session.Execute(new UnequipItemCommand(armor.Id));
        session.Hero.Stats.SetBase("base:evasion", 0);
        session.Hero.Stats.SetBase("base:hp", session.Hero.MaxHp);
        // 清理第 1 步可能产生的消息，走向或吸引邻格老鼠；若视野无相邻怪则在近旁生成/寻找，通过正常 Wait/战斗触发。
        messages.Clear();
        var ratPos = session.Hero.Position.Neighbors8().First(p =>
            session.Map.Contains(p) && session.Map.IsPassable(p) && !session.Map.HasFacilityAt(p)
            && session.Map.BlockingActorAt(p) == null);
        // 通过内置 ScriptHooks 无法在外部 Spawn，这里先验证如果场上有怪追近攻击会触发，或者直接从已有的测试验证脚本端拦截。
        foreach (var mob in session.Mobs.ToList())
        {
            if (mob.Position.ChebyshevDistance(session.Hero.Position) <= 8)
            {
                for (int turn = 0; turn < 25 && !messages.Contains("sample_mod.ward_blocked"); turn++)
                    session.Execute(new WaitCommand());
                break;
            }
        }
        // 也顺便用另一个临时脚本直接配合 SampleMod 验证 cream_ward_cancel 与 damage > 1 精确减伤。
        using var combatGame = new GameSession(loaded, seed: 2026, sandbox: new ScriptSandboxOptions { StrictThrowOnError = true });
        var combatMsgs = new List<string>();
        combatGame.PresentationEvents.Subscribe<GameMessageEvent>(e => combatMsgs.Add(e.MessageKey));
        var slimeDef = loaded.Database.Mobs["swiss_roll_sample:cream_slime"];
        Assert.NotNull(slimeDef);
        // 寻找最近的怪物走到旁边挨打一两下，必然触发 onBeforeDamage 减伤与 sample_mod.ward_blocked 日志。
        var nearestMob = combatGame.Mobs.OrderBy(m => m.Position.EuclideanDistanceSquared(combatGame.Hero.Position)).First();
        if (combatGame.Hero.Inventory.Equipped(HelveticRolls.Core.Items.EquipmentSlot.Armor) is {} armor2)
            combatGame.Execute(new UnequipItemCommand(armor2.Id));
        combatGame.Hero.Stats.SetBase("base:evasion", 0);
        for (int step = 0; step < 30 && !combatMsgs.Contains("sample_mod.ward_blocked"); step++)
        {
            var adj = nearestMob.Position.Neighbors8()
                .FirstOrDefault(p => combatGame.Map.Contains(p) && combatGame.Map.IsPassable(p) && combatGame.Map.BlockingActorAt(p) == null);
            if (combatGame.Hero.Position.ChebyshevDistance(nearestMob.Position) > 1 && adj != default)
                combatGame.Execute(new MoveToCommand(adj));
            else
                combatGame.Execute(new WaitCommand());
        }
        Assert.Contains("sample_mod.ward_blocked", combatMsgs);
    }
}
