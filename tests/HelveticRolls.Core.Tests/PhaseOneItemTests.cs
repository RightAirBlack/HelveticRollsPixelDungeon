using System.Text.Json.Nodes;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Journal;
using HelveticRolls.Core.Save;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Tests;

public sealed class PhaseOneItemTests
{
    private static void Defs(Dictionary<string, string> files)
    {
        files["mods/test/items/gear.json"] = """
            [
             {"id":"base:gun",
              "description":{"category":"gun","equip_slot":"SecondaryWeapon","tier":2},
              "components":{
                "base:item_stats":{"aspects":{"boss_minion":3,"Sugar":1},"extra":{"base_cap":2,"load_delay":2}},
                "base:steel_handgun_reload":{"trigger":"on_reload"}
              }},
             {"id":"base:wand",
              "description":{"category":"wand","base_charges":2},
              "components":{
                "base:item_stats":{"extra":{"recharge_turns":4}},
                "base:zap_damage":{"trigger":"zap","amount":5}
              }},
             {"id":"base:ring",
              "description":{"category":"ring","equip_slot":"Ring"},
              "components":{"base:item_stats":{"stat_bonuses":{"base:strength":2}}}},
             {"id":"base:horn",
              "description":{"category":"artifact","equip_slot":"Artifact","base_charges":2},
              "components":{"base:horn_eat":{"trigger":"activate","amount":20}}},
             {"id":"base:cloak",
              "description":{"category":"artifact","equip_slot":"Artifact","base_charges":1},
              "components":{"base:cloak_stealth":{"trigger":"activate"}}},
             {"id":"base:torch",
              "description":{"category":"tool","stackable":true},
              "components":{"base:light_torch":{"trigger":"use"}}},
             {"id":"base:waterskin",
              "description":{"category":"tool"},
              "components":{"base:drink_waterskin":{"trigger":"use"}}},
             {"id":"base:cleanse",
              "description":{"category":"scroll"},
              "components":{"base:scroll_remove_curse":{"trigger":"use"}}},
             {"id":"base:ink",
              "description":{"category":"stone"},
              "components":{"base:stylus":{"trigger":"use"}}},
             {"id":"base:stone",
              "description":{"category":"stone"},
              "components":{"base:stone_enchantment":{"trigger":"use"}}},
             {"id":"base:acid",
              "description":{"category":"potion","stackable":true},
              "components":{"base:zap_damage":{"trigger":"shatter","amount":4}}}
            ]
            """;
        files["mods/test/buffs/b.json"] = """
            [{"id":"base:mind_vision","description":{"default_duration":10}},
             {"id":"base:light","description":{"default_duration":100}},
             {"id":"base:blindness","description":{"default_duration":8}},
             {"id":"base:chilled","description":{"default_duration":10}}]
            """;
        files["mods/test/enchantments/e.json"] = """
            [{"id":"base:chilling","description":{"kind":"weapon_enchant","proc_chance":1},"components":{"base:chilling":{}}},
             {"id":"base:sacrificial","description":{"kind":"weapon_curse","is_curse":true,"proc_chance":1},"components":{"base:sacrificial":{}}},
             {"id":"base:camouflage","description":{"kind":"armor_glyph","proc_chance":1},"components":{"base:camouflage":{}}},
             {"id":"base:metabolism","description":{"kind":"armor_curse","is_curse":true,"proc_chance":1},"components":{"base:metabolism":{}}}]
            """;
        files["mods/test/alchemy_recipes/r.json"] = """
            {"id":"base:recipe","output_item_id":"base:potion_healing","output_count":2,"energy_cost":3,
             "ingredients":["category:food","base:ration","tag:ingredient"]}
            """;
        files["mods/test/items/tag.json"] = """{"id":"base:pasty","merge_mode":"patch","tags":["ingredient"]}""";
        files["mods/test/guidebook/g.json"] = """{"id":"base:guide","section":"items","title_key":"guide.title"}""";
        files["mods/test/changelogs/v.json"] = """{"id":"base:v2","version":"2","entries":[{"title_key":"new"}]}""";
        files["mods/test/badges/b.json"] = """
            [{"id":"base:discover","condition_type":"item_seen","condition_target":"base:wand"},
             {"id":"base:slay","condition_type":"mob_killed","condition_target":"base:rat","condition_count":2}]
            """;
    }

    private static GameSession Start(params string[] inventory) => DungeonScenario.Start(inventory: inventory, patch: Defs);

    private static GameSession Restore(GameSession game, Func<SavedItem, SavedItem>? change = null, int energy = 0)
    {
        var data = game.ExportSaveData();
        data = data with { AlchemyEnergy = energy, Hero = data.Hero with
            { Inventory = data.Hero.Inventory with { Items = data.Hero.Inventory.Items.Select(i => change?.Invoke(i) ?? i).ToList() } } };
        return GameSession.Restore(data, game.Database, game.Localization);
    }

    [Theory]
    [InlineData("horn","cloak","ring")]
    [InlineData("ring","ring","horn")]
    public void SixSlotsSwitchAndFillMisc(string first, string second, string third)
    {
        using var game = Start(first, second, third, "gun");
        var inv = game.Hero.Inventory;
        foreach (var item in inv.Items.Where(i => inv.EquippedSlotOf(i) == null))
            Assert.True(game.Execute(new EquipItemCommand(item.Id)));
        Assert.Equal(6, inv.AllEquipped.Count);
        Assert.Equal("base:" + second, inv.Equipped(EquipmentSlot.Misc)!.Def.Id);
        Assert.True(game.Execute(new SwitchWeaponCommand()));
        Assert.Same(game.Item("gun"), inv.Equipped(EquipmentSlot.Weapon));
        Assert.False(game.Execute(new EquipItemToSlotCommand(game.Item("gun").Id, EquipmentSlot.Armor)));
        Assert.True(game.Execute(new EquipItemToSlotCommand(game.Item("gun").Id, EquipmentSlot.SecondaryWeapon)));
        Assert.Null(inv.Equipped(EquipmentSlot.Weapon));
        Assert.True(game.Execute(new SwitchWeaponCommand()));
    }

    [Fact]
    public void CurseLocksEveryRemovalPathUntilCleansed()
    {
        using var initial = Start("cleanse", "gun", "dagger");
        using var game = Restore(initial, i => i.DefId == "base:worn_shortsword"
            ? i with { BlessedType = BlessedType.Cursed, EnchantmentId = "base:sacrificial" } : i);
        var sword = game.Item("worn_shortsword");
        Assert.False(game.Execute(new DropItemCommand(sword.Id)));
        Assert.False(game.Execute(new UnequipItemCommand(sword.Id)));
        Assert.False(game.Execute(new ThrowItemCommand(sword.Id, new(3, 4))));
        Assert.False(game.Execute(new EquipItemCommand(game.Item("dagger").Id)));
        Assert.False(game.Execute(new SwitchWeaponCommand()));
        Assert.True(game.Execute(new UseItemOnCommand(game.Item("cleanse").Id, sword.Id)));
        Assert.False(sword.IsCursed);
        Assert.True(sword.BlessedTypeKnown);
        Assert.Null(sword.EnchantmentId);
        Assert.True(game.Execute(new UnequipItemCommand(sword.Id)));
    }

    [Fact]
    public void RingBonusesRefreshOnUpgradeAndDetachExactly()
    {
        using var game = Start("ring", "scroll_upgrade");
        var ring = game.Item("ring");
        double strength = game.Hero.Stats.GetFinal("base:strength");
        Assert.True(game.Execute(new EquipItemCommand(ring.Id)));
        Assert.Equal(strength + 2, game.Hero.Stats.GetFinal("base:strength"));
        Assert.True(game.Execute(new UseItemOnCommand(game.Item("scroll_upgrade").Id, ring.Id)));
        Assert.Equal(strength + 4, game.Hero.Stats.GetFinal("base:strength"));
        Assert.True(game.Execute(new UnequipItemCommand(ring.Id)));
        Assert.Equal(strength, game.Hero.Stats.GetFinal("base:strength"));
    }

    [Theory]
    [InlineData(BlessedType.Normal, 100)]
    [InlineData(BlessedType.Blessed, 140)]
    [InlineData(BlessedType.Divine, 200)]
    [InlineData(BlessedType.Cursed, 80)]
    public void TorchDurationAndCursedBlindnessFollowSeed(BlessedType blessing, int duration)
    {
        using var initial = Start("torch");
        using var baseline = Restore(initial, i => i.DefId == "base:torch" ? i with { BlessedType = blessing } : i);
        foreach (bool roll in new[] { true, false })
        {
            long seed = Enumerable.Range(0, 100).First(n => new SeededRandom(n).Chance(.2) == roll);
            using var game = GameSession.Restore(baseline.ExportSaveData() with { RandomState = seed }, initial.Database, initial.Localization);
            Assert.True(game.Execute(new UseItemCommand(game.Item("torch").Id)));
            Assert.DoesNotContain(game.Hero.Inventory.Items, i => i.Def.Id == "base:torch");
            if (blessing == BlessedType.Cursed && roll)
            {
                Assert.Contains(game.Hero.Buffs, b => b.Def.Id == "base:blindness");
                Assert.DoesNotContain(game.Hero.Buffs, b => b.Def.Id == "base:light");
                Assert.DoesNotContain(new GridPoint(5, 4), game.Hero.FieldOfView);
            }
            else
            {
                var light = game.Hero.Buffs.Single(b => b.Def.Id == "base:light");
                Assert.Equal(duration, light.Remaining + light.Age);
                Assert.Equal(roll && blessing is BlessedType.Divine or BlessedType.Blessed,
                    game.Hero.Buffs.Any(b => b.Def.Id == "base:mind_vision"));
            }
        }
    }

    [Fact]
    public void AspectNamesAndIdentificationAreStableAcrossSessions()
    {
        using var game = Start("gun", "potion_strength", "potion_strength");
        Assert.Equal(26, Enum.GetValues<Aspect>().Length);
        Assert.Equal(99, Aspect.Sugar.Priority());
        Assert.Equal(3, game.Item("gun").Aspects[Aspect.BossMinion]);
        Assert.Equal(Aspect.BossMinion, AspectExtensions.Parse("BossMinion"));
        Assert.Equal(Aspect.Unknown, AspectExtensions.Parse("99"));
        var other = new RunIdentificationState(game.Database, 42);
        var potion = game.Item("potion_strength");
        Assert.False(potion.IsIdentified);
        Assert.Equal(other.GetAppearanceKey(potion.Def.Id), potion.AppearanceKey);
        List<ItemIdentifiedEvent> events = [];
        game.GameplayEvents.Subscribe<ItemIdentifiedEvent>(events.Add);
        Assert.True(game.Execute(new UseItemCommand(potion.Id)));
        Assert.True(potion.IsIdentified);
        Assert.Equal(other.GetAppearanceKey(potion.Def.Id), potion.AppearanceKey);
        Assert.True(game.Execute(new UseItemCommand(potion.Id)));
        Assert.Single(events);
        Assert.False(other.IsTypeIdentified(potion.Def.Id));
        other.RestoreSnapshot(game.IdentificationState.ExportSnapshot());
        Assert.True(other.IsTypeIdentified(potion.Def.Id));
    }

    [Fact]
    public void DewHealsOnPickupAndStoresExcessThenDrinksOnlyMissingHp()
    {
        using var game = Start("waterskin", "dewdrop", "dewdrop", "dewdrop", "dewdrop");
        var skin = game.Item("waterskin");
        Assert.Equal((0, 20), (skin.Charges, skin.MaxCharges));
        Assert.True(game.Execute(new DropItemCommand(game.Item("dewdrop").Id)));
        game.Hero.Stats.SetBase("base:hp", game.Hero.MaxHp - 2);
        Assert.True(game.Execute(new PickUpCommand()));
        Assert.Equal(game.Hero.MaxHp, game.Hero.Hp);
        Assert.Equal(3, skin.Charges);
        Assert.False(game.Execute(new UseItemCommand(skin.Id)));
        game.Hero.Stats.SetBase("base:hp", game.Hero.MaxHp - 3);
        Assert.True(game.Execute(new UseItemCommand(skin.Id)));
        Assert.Same(skin, game.Item("waterskin"));
        Assert.Equal(1, skin.Charges);
        Assert.Equal(game.Hero.MaxHp, game.Hero.Hp);
    }

    [Fact]
    public void GunStopsOnFirstMobAndReloadSpendsTimeAndHunger()
    {
        using var game = DungeonScenario.Start("marsupial_rat", new(3, 4), ["gun"], patch: Defs);
        var gun = game.Item("gun");
        List<ProjectileFiredEvent> shots = [];
        List<CombatEvent> hits = [];
        game.PresentationEvents.Subscribe<ProjectileFiredEvent>(shots.Add);
        game.GameplayEvents.Subscribe<CombatEvent>(hits.Add);
        var target = new GridPoint(8, 4);
        Assert.False(game.Execute(new ShootGunCommand(gun.Id, target)));
        Assert.True(game.Execute(new EquipItemCommand(gun.Id)));
        Assert.False(game.Execute(new ShootGunCommand(gun.Id, game.Hero.Position)));
        Assert.True(game.Execute(new ShootGunCommand(gun.Id, target)));
        Assert.Equal(new GridPoint(3, 4), shots[0].To);
        Assert.Contains(hits, e => e.AttackKind == "gun" && e.Hit);
        Assert.True(game.Execute(new ShootGunCommand(gun.Id, target)));
        Assert.Equal(0, gun.Charges);
        Assert.False(game.Execute(new ShootGunCommand(gun.Id, target)));
        double hunger = game.Hero.Stats.GetBase("base:hunger"), time = game.Hero.Time;
        Assert.True(game.Execute(new ReloadGunCommand(gun.Id)));
        Assert.Equal(time + 2, game.Hero.Time);
        Assert.Equal(hunger - 12, game.Hero.Stats.GetBase("base:hunger"));
        Assert.Equal(gun.MaxCharges, gun.Charges);
        Assert.False(game.Execute(new ReloadGunCommand(gun.Id)));
        Assert.Contains(game.Hero.Buffs, b => b.Def.Id == "base:mind_vision");
    }

    [Fact]
    public void WandAndEquippedArtifactSpendAndRecoverCharges()
    {
        using var game = Start("wand", "cloak");
        var wand = game.Item("wand");
        var cloak = game.Item("cloak");
        Assert.True(game.Execute(new ZapWandCommand(wand.Id, new(7, 4))));
        Assert.Equal((1, .25), (wand.Charges, wand.PartialCharge));
        Assert.False(game.Execute(new ActivateArtifactCommand(cloak.Id)));
        Assert.True(game.Execute(new EquipItemCommand(cloak.Id)));
        Assert.True(game.Execute(new ActivateArtifactCommand(cloak.Id)));
        Assert.Contains(game.Hero.Buffs, b => b.Def.Id == "base:invisibility");
        Assert.False(game.Execute(new ActivateArtifactCommand(cloak.Id)));
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal((2, 0d), (wand.Charges, wand.PartialCharge));
    }

    [Theory]
    [InlineData("chilling","camouflage")]
    [InlineData("sacrificial","metabolism")]
    public void MeleeProcsBothGearKinds(string weapon, string armor)
    {
        using var initial = DungeonScenario.Start("marsupial_rat", new(3, 4), [], patch: Defs);
        using var game = Restore(initial, i => i.DefId switch
        {
            "base:worn_shortsword" => i with { EnchantmentId = "base:" + weapon },
            "base:cloth_armor" => i with { EnchantmentId = "base:" + armor },
            _ => i
        });
        game.Hero.Stats.SetBase("base:evasion", 0);
        var mob = Assert.Single(game.Mobs);
        mob.Stats.SetBase("base:max_hp", 100);
        mob.Stats.SetBase("base:hp", 100);
        mob.Stats.SetBase("base:attack_min", 5);
        mob.Stats.SetBase("base:attack_max", 5);
        List<EnchantmentTriggeredEvent> events = [];
        game.GameplayEvents.Subscribe<EnchantmentTriggeredEvent>(events.Add);
        Assert.True(game.Execute(new MeleeAttackCommand(mob.Position)));
        for (int i = 0; i < 3 && !events.Any(e => e.EnchantmentId == "base:" + armor); i++)
            game.Execute(new WaitCommand());
        Assert.Contains(events, e => e.EnchantmentId == "base:" + weapon);
        Assert.Contains(events, e => e.EnchantmentId == "base:" + armor);
        Assert.True(weapon == "chilling" ? mob.Buffs.Any(b => b.Def.Id == "base:chilled")
            : game.Hero.Buffs.Any(b => b.Def.Id == "base:bleeding"));
    }

    [Fact]
    public void StonesChooseCompatibleNonCurseAndShatterHitsMob()
    {
        using var game = DungeonScenario.Start("marsupial_rat", new(5, 4), ["stone","ink","acid"], patch: Defs);
        var sword = game.Item("worn_shortsword");
        var armor = game.Item("cloth_armor");
        Assert.False(game.Execute(new UseItemOnCommand(game.Item("ink").Id, sword.Id)));
        Assert.True(game.Execute(new UseItemOnCommand(game.Item("ink").Id, armor.Id)));
        Assert.True(game.Execute(new UseItemOnCommand(game.Item("stone").Id, sword.Id)));
        var enchant = game.Database.Enchantments[sword.EnchantmentId!];
        var glyph = game.Database.Enchantments[armor.EnchantmentId!];
        Assert.Equal(("weapon_enchant", false), (enchant.Kind, enchant.IsCurse));
        Assert.Equal(("armor_glyph", false), (glyph.Kind, glyph.IsCurse));
        var mob = Assert.Single(game.Mobs);
        mob.Stats.SetBase("base:hp", 1);
        List<MobKilledEvent> deaths = [];
        game.GameplayEvents.Subscribe<MobKilledEvent>(deaths.Add);
        Assert.True(game.Execute(new ThrowItemCommand(game.Item("acid").Id, mob.Position)));
        Assert.Single(deaths);
        Assert.True(game.IdentificationState.IsTypeIdentified("base:acid"));
        Assert.DoesNotContain(game.Map.GroundItems, g => game.GroundItem(g.ItemInstanceId).Def.Id == "base:acid");
    }

    [Fact]
    public void CraftMatchesOverlappingRequirementsBeforeSpendingAnything()
    {
        using var initial = Start("ration", "ration", "pasty");
        using var game = Restore(initial, energy: 3);
        var ration = game.Item("ration");
        var pasty = game.Item("pasty");
        List<AlchemyCraftedEvent> crafted = [];
        game.GameplayEvents.Subscribe<AlchemyCraftedEvent>(crafted.Add);
        var pot = new FacilityDef { Id = "test:pot", Tags = ["alchemy"], Description = new FacilityDescription { IsInteractable = true } };
        Assert.True(game.Map.AddFacility(new FacilityInstance("pot", pot, new(3, 4))));
        List<AlchemyPotOpenedEvent> opened = [];
        game.PresentationEvents.Subscribe<AlchemyPotOpenedEvent>(opened.Add);
        Assert.True(game.Execute(new InteractCommand(new(3, 4))));
        Assert.Equal(3, Assert.Single(opened).HeroEnergy);
        Assert.False(game.Execute(new CraftAlchemyCommand("base:recipe", [ration.Id, pasty.Id, pasty.Id])));
        Assert.False(game.Execute(new CraftAlchemyCommand("base:recipe", [ration.Id, pasty.Id, "missing"])));
        Assert.False(initial.Execute(new CraftAlchemyCommand("base:recipe", [ration.Id, pasty.Id, ration.Id])));
        Assert.Equal((3, 2, 1), (game.Hero.AlchemyEnergy, ration.Quantity, pasty.Quantity));
        Assert.True(game.Execute(new CraftAlchemyCommand("base:recipe", [pasty.Id, ration.Id, ration.Id])));
        Assert.Equal(0, game.Hero.AlchemyEnergy);
        Assert.Null(game.Hero.Inventory.Find(ration.Id));
        Assert.Null(game.Hero.Inventory.Find(pasty.Id));
        Assert.Equal(2, game.Item("potion_healing").Quantity);
        Assert.Equal(new("base:recipe", "base:potion_healing", 2, 0), Assert.Single(crafted));
    }

    [Fact]
    public void JournalAndDataRegistriesTrackDiscoverySeparatelyFromUsesAndKills()
    {
        using var game = Start("wand");
        Assert.Empty(game.Database.ValidateReferences());
        Assert.Equal("guide.title", game.Database.GuideEntries["base:guide"].TitleKey);
        Assert.Equal("new", Assert.Single(game.Database.Changelogs["base:v2"].Entries).TitleKey);
        var storage = new MemoryStorage();
        var journal = new JournalManager("saves", storage);
        journal.RecordItemSeen("base:wand");
        journal.RecordMobSeen("base:rat");
        Assert.Equal("base:discover", Assert.Single(journal.EvaluateBadges(game.Database)));
        Assert.Equal(0, journal.Progress.SeenItems["base:wand"]);
        journal.RecordItemUsed("base:wand", 2);
        journal.RecordMobKilled("base:rat");
        journal.RecordMobKilled("base:rat");
        journal.RecordMobSeen("base:rat");
        journal.RecordEnchantmentSeen("base:chilling");
        journal.RecordAlchemyCrafted(2);
        journal.RecordDepthReached(4);
        journal.RecordDepthReached(2);
        journal.RecordVictory();
        journal.Progress.ReadGuideEntries.Add("base:guide");
        Assert.Contains("base:slay", journal.EvaluateBadges(game.Database));
        journal.Save();
        Assert.Contains("max_depth_reached", storage.ReadText(Path.Combine("saves", "journal.json")));
        var restored = new JournalManager("saves", storage);
        var progress = restored.Load();
        Assert.Equal((2, 2, 2, 4, 1), (progress.SeenItems["base:wand"], progress.KilledMobs["base:rat"],
            progress.TotalCraftCount, progress.MaxDepthReached, progress.Victories));
        Assert.Contains("base:guide", progress.ReadGuideEntries);
        Assert.Contains("base:chilling", progress.SeenEnchantments);
        Assert.Empty(restored.EvaluateBadges(game.Database));
        restored.Reset();
        Assert.Empty(journal.Load().UnlockedBadges);
    }

    [Fact]
    public void SaveRestoresAllSixSlotsGroundItemsAndUnknownAppearances()
    {
        using var initial = Start("gun", "horn", "cloak", "ring", "wand", "acid");
        foreach (var item in initial.Hero.Inventory.Items.Where(i => i.Def.EquipSlot != null && initial.Hero.Inventory.EquippedSlotOf(i) == null))
            Assert.True(initial.Execute(new EquipItemCommand(item.Id)));
        using var game = Restore(initial, i => i.DefId == "base:gun" ? i with
        {
            BlessedType = BlessedType.Divine, BlessedTypeKnown = true, EnchantmentId = "base:chilling",
            UpgradeLevel = 3, Charges = 1, MaxCharges = 5, Durability = 8, MaxDurability = 10, Aspects = new() { ["Icy"] = 5, ["Sugar"] = 12 }
        } : i, energy: 7);
        var wand = game.Item("wand");
        Assert.True(game.Execute(new ZapWandCommand(wand.Id, new(6, 4))));
        Assert.True(game.Execute(new DropItemCommand(wand.Id)));
        var store = new MemoryStorage();
        var manager = new SaveManager("saves", store);
        Assert.True(manager.Save(1, game));
        var pack = DungeonScenario.Shipped() with { Database = game.Database };
        var result = manager.Load(1, pack);
        Assert.True(result.Success, result.ErrorMessage);
        using var restored = result.Session!;
        Assert.Equal(SaveConstants.CurrentSaveVersion, result.Data!.SaveVersion);
        Assert.Equal(7, restored.Hero.AlchemyEnergy);
        Assert.Equal(game.Hero.Inventory.AllEquipped.OrderBy(p => p.Key).Select(p => (p.Key, p.Value.Id)),
            restored.Hero.Inventory.AllEquipped.OrderBy(p => p.Key).Select(p => (p.Key, p.Value.Id)));
        Assert.Equal(6, restored.Hero.Inventory.AllEquipped.Count);
        var gun = restored.Item("gun");
        Assert.Equal((BlessedType.Divine, true, "base:chilling", 3, 1, 5, 8, 10),
            (gun.BlessedType, gun.BlessedTypeKnown, gun.EnchantmentId, gun.UpgradeLevel, gun.Charges, gun.MaxCharges, gun.Durability, gun.MaxDurability));
        Assert.Equal(12, gun.Aspects[Aspect.Sugar]);
        Assert.False(gun.Aspects.ContainsKey(Aspect.BossMinion));
        var ground = restored.GroundItem(wand.Id);
        Assert.Equal((wand.Charges, wand.MaxCharges, wand.PartialCharge), (ground.Charges, ground.MaxCharges, ground.PartialCharge));
        Assert.True(restored.Item("ring").IsIdentified);
        Assert.False(restored.Item("acid").IsIdentified);
        Assert.Equal(game.Item("acid").AppearanceKey, restored.Item("acid").AppearanceKey);

        var json = JsonNode.Parse(store.ReadText(manager.SlotPath(1)))!.AsObject();
        json["save_version"] = 3;
        store.WriteText(manager.SlotPath(1), json.ToJsonString());
        var legacy = manager.Load(1, pack);
        Assert.False(legacy.Success);
        Assert.Null(legacy.Session);
    }

    [Fact]
    public void NearGunHitUsesIncreasedAccuracyAndProcsTheFiredWeapon()
    {
        using var initial = DungeonScenario.Start("marsupial_rat", new(3, 4), ["gun"], patch: files =>
        {
            Defs(files);
            files["mods/test/mobs/rat.json"] = """
                {"id":"base:marsupial_rat","merge_mode":"replace",
                 "description":{"ai_type":"Passive"},
                 "components":{"base:stats":{"base":{"base:hp":50,"base:max_hp":50,"base:evasion":12}}}}
                """;
        });
        Assert.True(initial.Execute(new EquipItemCommand(initial.Item("gun").Id)));
        using var armed = Restore(initial, i => i.DefId == "base:gun" ? i with { EnchantmentId = "base:chilling" } : i);
        // Pick an accuracy roll that only the adjacent shot can pass.
        long seed = Enumerable.Range(0, 1000).First(n => !new SeededRandom(n).Chance(.5) && new SeededRandom(n).Chance(21d / 33));
        var save = armed.ExportSaveData() with { RandomState = seed };
        foreach (int distance in new[] { 1, 3 })
        {
            using var game = GameSession.Restore(save, initial.Database, initial.Localization);
            var mob = Assert.Single(game.Mobs);
            var position = game.Hero.Position + new GridPoint(distance, 0);
            Assert.True(game.Map.TryMoveActor(mob, position));
            List<CombatEvent> attacks = [];
            game.GameplayEvents.Subscribe<CombatEvent>(attacks.Add);
            Assert.True(game.Execute(new ShootGunCommand(game.Item("gun").Id, position)));
            var shot = Assert.Single(attacks, e => e.AttackKind == "gun");
            Assert.False(shot.SurpriseAttack);
            Assert.Equal(distance == 1, shot.Hit);
            Assert.Equal(distance == 1, mob.Buffs.Any(b => b.Def.Id == "base:chilled"));
        }
    }

    [Fact]
    public void FullPackCraftDropsEachNonStackableOutputAtHero()
    {
        using var game = DungeonScenario.Start(inventory: Enumerable.Repeat("dagger", 17).Concat(["ration","ration"]).ToArray(),
            patch: files =>
            {
                Defs(files);
                files["mods/test/alchemy_recipes/spare.json"] = """
                    {"id":"base:spare","output_item_id":"base:wand","output_count":2,"ingredients":["base:ration"]}
                    """;
            });
        Assert.Equal(game.Hero.Inventory.Capacity, game.Hero.Inventory.Items.Count);
        Assert.True(game.Execute(new CraftAlchemyCommand("base:spare", [game.Item("ration").Id])));
        Assert.Equal(1, game.Item("ration").Quantity);
        Assert.Equal(2, game.Map.GroundItems.Count);
        Assert.All(game.Map.GroundItems, drop =>
        {
            Assert.Equal(game.Hero.Position, drop.Position);
            Assert.Equal("base:wand", game.GroundItem(drop.ItemInstanceId).Def.Id);
        });
    }

    [Fact]
    public void BlessingPreventsStackMergeAndIdentificationReachesOtherInstances()
    {
        using var original = Start("ring", "ring", "torch", "torch");
        var snapshot = original.ExportSaveData();
        var torches = snapshot.Hero.Inventory.Items.Single(i => i.DefId == "base:torch");
        snapshot.Hero.Inventory.Items.Remove(torches);
        snapshot.Hero.Inventory.Items.Add(torches with { Quantity = 1 });
        snapshot.Hero.Inventory.Items.Add(torches with { Id = "blessed", Quantity = 1, BlessedType = BlessedType.Blessed });
        using var game = GameSession.Restore(snapshot, original.Database, original.Localization);
        Assert.True(game.Execute(new DropItemCommand("blessed")));
        Assert.True(game.Execute(new PickUpCommand("blessed")));
        Assert.Equal(2, game.Hero.Inventory.Items.Count(i => i.Def.Id == "base:torch"));
        var rings = game.Hero.Inventory.Items.Where(i => i.Def.Id == "base:ring").ToArray();
        Assert.All(rings, ring => Assert.False(ring.IsIdentified));
        Assert.True(game.Execute(new EquipItemCommand(rings[0].Id)));
        Assert.All(rings, ring => Assert.True(ring.IsIdentified));
    }

    [Fact]
    public void MissingExplicitReferencesAreDiagnosedWhileTagsAndCategoriesRemainSelectors()
    {
        using var game = DungeonScenario.Start(patch: files =>
        {
            files["mods/test/alchemy_recipes/missing.json"] = """
                {"id":"test:recipe","output_item_id":"test:missing","ingredients":["test:absent","category:ore","tag:rare"]}
                """;
            files["mods/test/items/missing.json"] = """{"id":"test:sword","default_enchantment_id":"test:missing"}""";
        });
        var errors = game.Database.ValidateReferences();
        Assert.Equal(3, errors.Count);
        Assert.Contains(errors, e => e.Field == "ingredients[0]" && e.TargetId == "test:absent");
        Assert.Contains(errors, e => e.Field == "output_item_id" && e.TargetCategory == "items");
        Assert.Contains(errors, e => e.Field == "default_enchantment_id" && e.TargetCategory == "enchantments");
    }

    [Fact]
    public void ParalyticGasPotionAppliesParalysisAndShufflesIntoTwelveAppearances()
    {
        var shipped = DungeonScenario.Shipped();
        Assert.True(shipped.Database.Items.TryGet("base:potion_paralytic_gas", out var def));
        Assert.True(shipped.Database.Buffs.TryGet("base:paralysis", out _));
        var state = new RunIdentificationState(shipped.Database, 2026);
        var potionKeys = shipped.Database.Items.Where(i => i.Category == "potion" && i.Subcategory == "potion" && i.Identifiable == true)
            .Select(i => state.GetAppearanceKey(i.Id))
            .ToArray();
        Assert.Equal(12, potionKeys.Length);
        Assert.Equal(12, potionKeys.Distinct().Count());
        Assert.NotNull(state.GetAppearanceKey(def.Id));

        using var game = DungeonScenario.Start("marsupial_rat", new(5, 4), ["potion_paralytic_gas"]);
        var mob = Assert.Single(game.Mobs);
        var potion = game.Hero.Inventory.Items.Single(i => i.Def.Id == "base:potion_paralytic_gas");
        Assert.True(game.Execute(new ThrowItemCommand(potion.Id, mob.Position)));
        Assert.Contains(mob.Buffs, b => b.Def.Id == "base:paralysis");
    }

    [Fact]
    public void EnergizeCommandAndSharedMatcherConvertConsumablesToAlchemyEnergy()
    {
        using var game = DungeonScenario.Start(inventory: ["potion_healing", "scroll_upgrade", "dagger"]);
        var potion = game.Hero.Inventory.Items.Single(i => i.Def.Id == "base:potion_healing");
        var dagger = game.Hero.Inventory.Items.Single(i => i.Def.Id == "base:dagger");
        Assert.True(game.Execute(new EquipItemCommand(dagger.Id)));

        List<ItemEnergizedEvent> events = [];
        game.GameplayEvents.Subscribe<ItemEnergizedEvent>(events.Add);

        Assert.False(game.Execute(new EnergizeItemCommand(dagger.Id)));
        Assert.Equal(0, game.Hero.AlchemyEnergy);

        Assert.True(game.Execute(new EnergizeItemCommand(potion.Id)));
        Assert.Equal(6, game.Hero.AlchemyEnergy);
        var ev = Assert.Single(events);
        Assert.Equal(("base:potion_healing", 6, 6), (ev.ItemDefId, ev.EnergyGained, ev.TotalEnergy));

        var matches = AlchemyRecipeMatcher.FindMatches(game.Database, [potion.Def]);
        Assert.Contains(matches, r => r.OutputItemId == "base:potion_shielding");
    }

    [Fact]
    public void SewersSpawnGuaranteedAlchemyPotBetweenDepthTwoAndFour()
    {
        var shipped = DungeonScenario.Shipped();
        using var game = new GameSession(shipped, seed: 123456);
        int potFloors = 0;
        for (int depth = 1; depth <= 4; depth++)
        {
            if (depth > 1)
            {
                Assert.True(game.Map.TryMoveActor(game.Hero, game.Map.ExitPos));
                Assert.True(game.Execute(new DescendCommand()));
            }
            var pots = game.Map.GetFacilitiesByDef("base:alchemy_pot");
            if (pots.Count > 0)
            {
                potFloors++;
                var pot = Assert.Single(pots);
                Assert.Contains(pot.Position.Neighbors4(), n => game.Map.IsPassable(n));
            }
        }
        Assert.Equal(1, potFloors);
    }

    private sealed class MemoryStorage : ISaveStorage
    {
        private readonly Dictionary<string, string> _files = [];
        public bool Exists(string path) => _files.ContainsKey(path);
        public string ReadText(string path) => _files[path];
        public void WriteText(string path, string content) => _files[path] = content;
        public void Delete(string path) => _files.Remove(path);
    }
}
