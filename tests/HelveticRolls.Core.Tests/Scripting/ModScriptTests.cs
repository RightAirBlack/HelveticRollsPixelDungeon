using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Scripting;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Tests.Scripting;

public class ModScriptTests
{
    [Fact]
    public void ItemBuffAndFacilityBindingsUseJsonParametersAndStableIds()
    {
        var test = new ScriptScenario("""
            mod.registerItemBehavior('tonic', {
                canUse(c) { return game.getActor(c.actorId).isHero && c.itemId === 'base:ration'; },
                use(c) {
                    game.heal(c.actorId, c.params.heal);
                    game.applyBuff(c.actorId, 'a:aura', c.params.duration);
                }
            });
            mod.registerBuffBehavior('aura', {
                apply(c) { game.log('apply:' + c.remaining); },
                onTerrain(c) { game.log('terrain:' + c.terrain); },
                tick(c) { game.heal(c.ownerId, c.params.hp); },
                remove(c) { game.log('remove'); }
            });
            mod.registerFacilityBehavior('altar', { onInteract(c) {
                const h = game.getHero(), f = game.getFacilityAt(c.x, c.y);
                const nearest = game.findNearestFacility(h.x, h.y, 'altar');
                if (nearest.id !== c.facilityId || f.id !== c.facilityId || !Object.isFrozen(f)) throw Error('ID');
                if (!game.getTile(c.x,c.y).explored || f.defId !== 'a:altar') throw Error('tile');
                game.logKey('a.greeting', {name:c.params.name});
                game.giveItem(h.id, 'base:throwing_stone', c.params.count);
            } });
            """);
        test.Files["mods/a/items/r.json"] = """
            {"id":"base:ration","merge_mode":"patch","behaviors":[{"behavior_id":"tonic","params":{"heal":2,"duration":2}}]}
            """;
        test.Files["mods/a/buffs/a.json"] = """
            {"id":"a:aura","behaviors":[{"behavior_id":"aura","params":{"hp":1}}]}
            """;
        test.Files["mods/a/facilities/a.json"] = """
            {"id":"a:altar","is_interactable":true,"tags":["altar"],"behaviors":[{"behavior_id":"altar","params":{"name":"altar","count":3}}]}
            """;
        test.Files["mods/a/i18n/en_US.json"] = """{"a.greeting":"hello {name}"}""";
        using var game = test.Start();
        game.Hero.Stats.SetBase("base:hp", 10);
        Assert.True(game.Execute(new UseItemCommand(game.Item("ration").Id)));
        Assert.Equal(13, game.Hero.Hp);
        Assert.Contains("apply:2", test.Messages);
        Assert.Contains(test.Messages, m => m.StartsWith("terrain:"));
        var pos = game.Hero.Position;
        Assert.True(game.Map.AddFacility(new("altar", game.Database.Facilities["a:altar"], pos)));
        Assert.True(game.Execute(new InteractCommand(pos)));
        Assert.Contains("hello altar", test.Messages);
        Assert.Contains("remove", test.Messages);
        Assert.Equal(14, game.Hero.Hp);
        Assert.Equal(6, game.Hero.Inventory.Items.Where(i => i.Definition.Id == "base:throwing_stone").Sum(i => i.Quantity));
    }

    [Fact]
    public void SpawnedMobRunsTurnHitDamagedAndDeathThroughCombat()
    {
        var test = new ScriptScenario("""
            mod.onEvent('GameMessageEvent', e => {
                if (e.messageKey !== 'spawn') return;
                const h = game.getHero();
                const id = game.spawnMob('base:marsupial_rat', h.x+1, h.y);
                if (!id || game.getActor(id).isHero || game.spawnMob('base:marsupial_rat',h.x,h.y) !== null) throw Error('spawn');
            });
            mod.registerMobBehavior('rat', {
                takeTurn(c) { game.log(c.params.tag); return false; },
                onHit(c) { if (game.getActor(c.targetId).isHero) game.log('hit'); },
                onDamaged(c) { if (game.getActor(c.attackerId).isHero) game.log('hurt'); },
                onDeath(c) { game.log('death'); }
            });
            """);
        test.Files["mods/a/mobs/m.json"] = """
            {"id":"base:marsupial_rat","merge_mode":"patch","behaviors":[
              {"behavior_id":"rat","params":{"tag":"acting"}},{"behavior_id":"ai_sleeping","trigger":"turn"},{"behavior_id":"ai_wandering","trigger":"turn"},{"behavior_id":"ai_hunting","trigger":"turn"}]}
            """;
        using var game = test.Start();
        var pos = game.Hero.Position + new GridPoint(1, 0);
        game.Map[pos] = TerrainType.Floor;
        Assert.Empty(game.Events.Publish(new GameMessageEvent("spawn")));
        var rat = Assert.Single(game.Mobs);
        rat.Stats.SetBase("base:max_hp", 100);
        rat.Stats.SetBase("base:hp", 100);
        game.Hero.Stats.SetBase("base:evasion", 0);
        Assert.True(game.Execute(new MeleeAttackCommand(pos)));
        Assert.Contains("hurt", test.Messages);
        Assert.Contains("acting", test.Messages);
        Assert.Contains("hit", test.Messages);
        rat.Stats.SetBase("base:evasion", 0);
        rat.Stats.SetBase("base:hp", 1);
        Assert.True(game.Execute(new MeleeAttackCommand(pos)));
        Assert.Contains("death", test.Messages);
        Assert.Empty(game.Mobs);
    }

    [Fact]
    public void DamageHooksComposeAndCancellationSkipsLaterModsAndHpEvents()
    {
        var test = new ScriptScenario("""
            mod.onBeforeDamage(c => { if(c.damageType === 'immune') c.cancelled=true; else c.damage /= 2; });
            mod.onEvent('HealthChangedEvent', e => {
                if (!Object.isFrozen(e) || e.actorId !== game.getHero().id) throw Error('snapshot');
                game.log(e.cause + ':' + e.delta);
            });
            mod.onEvent('GameMessageEvent', e => {
                if (e.messageKey === 'hit' || e.messageKey === 'immune')
                    game.dealDamage(game.getHero().id, 8, 0, e.messageKey);
            });
            """);
        test.Files["mods/b/mod.json"] = """{"id":"b","dependencies":["a"],"load_order":-1}""";
        test.Files["mods/b/scripts/b.js"] = """
            mod.onBeforeDamage(c => { game.log('second:' + c.damage); c.damage += 1; });
            """;
        using var game = test.Start();
        int hp = game.Hero.Hp;
        Assert.Empty(game.Events.Publish(new GameMessageEvent("hit")));
        Assert.Equal(hp - 5, game.Hero.Hp);
        Assert.Contains("second:4", test.Messages);
        Assert.Contains("hit:-5", test.Messages);
        test.Messages.Clear();
        Assert.Empty(game.Events.Publish(new GameMessageEvent("immune")));
        Assert.Equal(hp - 5, game.Hero.Hp);
        Assert.Equal(["immune"], test.Messages);
    }

    [Fact]
    public void CancelledTurnSpendsTimeAndCancelledItemPreservesInventory()
    {
        var test = new ScriptScenario("""
            let first = true;
            mod.onBeforeTurn(c => { if (first && c.actorId === game.getHero().id) { first=false; c.cancelled=true; } });
            mod.onBeforeItemUse(c => {
                if (c.itemId === 'base:ration' && c.targetMobId === null) { game.log('blocked'); c.cancelled=true; }
            });
            """);
        using var game = test.Start();
        string id = game.Item("ration").Id;
        Assert.True(game.Execute(new UseItemCommand(id)));
        Assert.Equal(1, game.Actions);
        Assert.DoesNotContain("blocked", test.Messages);
        Assert.False(game.Execute(new UseItemCommand(id)));
        Assert.Equal(1, game.Actions);
        Assert.Contains("blocked", test.Messages);
        Assert.NotNull(game.Hero.Inventory.Find(id));
    }

    [Fact]
    public void ManifestOrderEngineIsolationAndLastRegistrationWins()
    {
        var test = new ScriptScenario("""
            globalThis.onlyA=42;
            Object.prototype.onlyA=true;
            mod.registerItemBehavior('restore_hunger',{use(){game.log('A');}});
            """);
        test.Files["mods/a/mod.json"] = """{"id":"a","scripts":["scripts/main.js","first.js"]}""";
        test.Files["mods/a/first.js"] = "game.log('A:' + onlyA);";
        test.Files["mods/a/scripts/ignored.js"] = "throw Error('undeclared');";
        test.Files["mods/b/mod.json"] = """{"id":"b","dependencies":["a"],"load_order":-100}""";
        test.Files["mods/b/scripts/z.js"] = """
            if(typeof onlyA !== 'undefined' || ({}).onlyA !== undefined) throw Error('leak');
            mod.registerItemBehavior('restore_hunger',{use(){game.log('B:' + order);}});
            """;
        test.Files["mods/b/scripts/a.js"] = "const order = 'first';";
        test.Files["mods/b/scripts/sub/ignored.js"] = "throw Error('nested');";
        using var game = test.Start();
        Assert.True(game.Execute(new UseItemCommand(game.Item("ration").Id)));
        Assert.Contains("A:42", test.Messages);
        Assert.Contains("B:first", test.Messages);
        Assert.DoesNotContain("A", test.Messages);
        Assert.Empty(((ModScriptHost)game.ScriptHooks).Diagnostics);
    }

    [Fact]
    public void CombatUsesRewrittenDamageOnceAndThrowCanBeCancelledBeforeSplittingStack()
    {
        var test = new ScriptScenario("""
            mod.onBeforeDamage(c => { if (c.damageType === 'melee') c.damage *= 2; });
            mod.onBeforeTurn(c => { if (!game.getActor(c.actorId).isHero) c.cancelled = true; });
            mod.onBeforeItemUse(c => { if (game.getActor(c.targetMobId).defId === 'base:marsupial_rat') c.cancelled = true; });
            mod.onEvent('CombatEvent', e => game.log('melee:' + e.damage));
            mod.onEvent('GameMessageEvent', e => {
                if (e.messageKey === 'spawn') {
                    const h = game.getHero();
                    game.spawnMob('base:marsupial_rat',h.x+1,h.y);
                }
            });
            """);
        using var game = test.Start();
        var pos = game.Hero.Position + new GridPoint(1, 0);
        game.Map[pos] = TerrainType.Floor;
        Assert.Empty(game.Events.Publish(new GameMessageEvent("spawn")));
        var rat = Assert.Single(game.Mobs);
        rat.Stats.SetBase("base:max_hp", 100);
        rat.Stats.SetBase("base:hp", 100);
        rat.Stats.SetBase("base:defense_min", 0);
        rat.Stats.SetBase("base:defense_max", 0);
        game.Hero.Stats.SetBase("base:attack_min", 2);
        game.Hero.Stats.SetBase("base:attack_max", 2);
        var weapon = game.Item("worn_shortsword");
        game.Hero.Stats.SetBase("base:strength", weapon.Definition.StrengthRequirement);
        var stone = game.Item("throwing_stone");
        int count = stone.Quantity;
        Assert.False(game.Execute(new ThrowItemCommand(stone.Id, pos)));
        Assert.Equal(count, stone.Quantity);
        Assert.Empty(game.Map.GroundItems);
        Assert.True(game.Execute(new MeleeAttackCommand(pos)));
        int dealt = 100 - rat.Hp;
        Assert.Contains("melee:" + dealt, test.Messages);
        Assert.Equal(0, dealt % 2);
        Assert.InRange(dealt, 2 * (2 + (int)weapon.Definition.BaseValues["attack_min"]),
            2 * (2 + (int)weapon.Definition.BaseValues["attack_max"]));
        Assert.Equal(game.Hero.MaxHp, game.Hero.Hp);
    }

    [Fact]
    public void SharedNativeRegistryKeepsScriptOverridesAndEventsSessionLocal()
    {
        var test = new ScriptScenario("""
            let calls = 0;
            mod.registerItemBehavior('restore_hunger', {use(){game.log('own:' + ++calls);}});
            mod.onEvent('FloorChangedEvent', e => game.log('floor:' + e.depth));
            """);
        var data = test.Load();
        var native = BehaviorRegistry.CreateDefault();
        using var first = new GameSession(data, 1, behaviors: native, events: test.Events);
        var messages = new List<string>();
        var secondBus = new EventBus();
        secondBus.Subscribe<GameMessageEvent>(e => messages.Add(e.MessageKey));
        using var second = new GameSession(data, 2, behaviors: native, events: secondBus);
        Assert.True(first.Execute(new UseItemCommand(first.Item("ration").Id)));
        Assert.True(second.Execute(new UseItemCommand(second.Item("ration").Id)));
        Assert.Equal(["floor:1", "own:1"], test.Messages);
        Assert.Equal(test.Messages, messages);
        first.Dispose();
        test.Events.Publish(new FloorChangedEvent(8));
        Assert.DoesNotContain("floor:8", test.Messages);
    }

    [Fact]
    public void ActorIdsCannotMutateDeadOrOffFloorEntitiesAndSurviveReturning()
    {
        var test = new ScriptScenario("""
            let id, heroId;
            mod.onEvent('GameMessageEvent', e => {
                const h = game.getHero();
                if (e.messageKey === 'create') {
                    heroId = h.id;
                    id = game.spawnMob('base:marsupial_rat',h.x+1,h.y);
                    if (!id) throw Error('spawn');
                }
                if (e.messageKey === 'absent' && (h.id !== heroId || game.getActor(id) !== null ||
                    game.heal(id,1) || game.dealDamage(id,1,0,'test'))) throw Error('stale');
                if (e.messageKey === 'back') {
                    if (game.getActor(id).id !== id) throw Error('changed id');
                    game.dealDamage(id, 10000, heroId, 'test');
                }
            });
            """);
        using var game = test.Start();
        game.Map[game.Hero.Position + new GridPoint(1, 0)] = TerrainType.Floor;
        Assert.Empty(game.Events.Publish(new GameMessageEvent("create")));
        Assert.Single(game.Mobs);
        Assert.True(game.Map.TryMoveActor(game.Hero, game.Map.ExitPos));
        Assert.True(game.Execute(new DescendCommand()));
        Assert.Empty(game.Events.Publish(new GameMessageEvent("absent")));
        Assert.True(game.Execute(new AscendCommand()));
        Assert.Empty(game.Events.Publish(new GameMessageEvent("back")));
        Assert.Empty(game.Mobs);
        Assert.Empty(game.Events.Publish(new GameMessageEvent("absent")));
    }
}
