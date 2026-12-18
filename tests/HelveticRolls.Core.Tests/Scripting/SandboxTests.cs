using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Scripting;

namespace HelveticRolls.Core.Tests.Scripting;

public class SandboxTests
{
    [Theory]
    [InlineData("while (true) {}", "StatementsCountOverflowException")]
    [InlineData("function f(n){ return n+f(n+1); } f(0);", "RecursionDepthOverflowException")]
    [InlineData("void System.IO;", "JavaScriptException")]
    [InlineData("importNamespace('System');", "JavaScriptException")]
    public void FaultyCallbackIsDiagnosedAndOtherHandlersAndTurnsContinue(string body, string error)
    {
        var test = new ScriptScenario("mod.events.onBefore('base:turn', () => {" + body + "});");
        test.Files["mods/a/scripts/next.js"] = "mod.events.onBefore('base:turn', () => game.log('next'));";
        using var game = test.Start(new() { MaxStatements = 1000 });
        Assert.True(game.Execute(new WaitCommand()));
        var diagnostic = Assert.Single(((ModScriptHost)game.ScriptHost!).Diagnostics);
        Assert.Equal(("a", "scripts/main.js", "base:turn", error),
            (diagnostic.ModId, diagnostic.ScriptPath, diagnostic.Operation, diagnostic.ExceptionType));
        Assert.Contains("next", test.Messages);
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(2, game.Actions);
    }

    [Fact]
    public void InfiniteScriptTimesOutAndNextFileCanRegister()
    {
        var test = new ScriptScenario("while (true) {}");
        test.Files["mods/a/scripts/z.js"] = "mod.events.onBefore('base:turn', () => game.log('alive'));";
        using var game = test.Start(new() { MaxStatements = int.MaxValue, TimeoutInterval = TimeSpan.FromMilliseconds(100) });
        Assert.Equal("TimeoutException", Assert.Single(((ModScriptHost)game.ScriptHost!).Diagnostics).ExceptionType);
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Contains("alive", test.Messages);
    }

    [Fact]
    public void AllocationBudgetInterruptsCallback()
    {
        var test = new ScriptScenario("mod.events.onBefore('base:turn', () => { const a=[]; while(true) a.push(new Array(128).fill(1)); });");
        using var game = test.Start(new() { MemoryLimitBytes = 1_048_576 });
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal("MemoryLimitExceededException", Assert.Single(((ModScriptHost)game.ScriptHost!).Diagnostics).ExceptionType);
    }

    [Fact]
    public void FailedHookCannotCommitChangesAndStrictModePropagates()
    {
        var test = new ScriptScenario("""
            mod.events.onBefore('base:damage', c => { c.damage=0; throw Error('fault'); });
            mod.events.onBefore('base:turn', c => game.dealDamage(c.actorId, 2, 0, 'fault-test'));
            """);
        using var game = test.Start(new());
        int hp = game.Hero.Hp;
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal(hp - 2, game.Hero.Hp);
        Assert.Contains(((ModScriptHost)game.ScriptHost!).Diagnostics, d => d.Message.Contains("fault"));
        using var strict = new ScriptScenario("mod.events.onBefore('base:turn', () => {throw Error('strict');});").Start();
        Assert.Contains("strict", Assert.Throws<Jint.Runtime.JavaScriptException>(() => strict.Execute(new WaitCommand())).Message);
    }

    [Theory]
    [InlineData("../outside.js")]
    [InlineData("scripts/../../outside.js")]
    [InlineData("scripts\\..\\outside.js")]
    [InlineData("/outside.js")]
    [InlineData("C:/outside.js")]
    [InlineData("missing.js")]
    public void UnsafeOrMissingDeclaredPathIsReportedAndSkipped(string path)
    {
        var test = new ScriptScenario("game.log('ok');");
        test.Files["mods/a/mod.json"] = System.Text.Json.JsonSerializer.Serialize(new { id = "a", scripts = new[] { path, "scripts/main.js" } });
        test.Files["mods/outside.js"] = "game.log('outside');";
        using var game = test.Start(new());
        Assert.Contains("ok", test.Messages);
        Assert.DoesNotContain("outside", test.Messages);
        Assert.Equal("load", Assert.Single(((ModScriptHost)game.ScriptHost!).Diagnostics).Operation);
    }

    [Fact]
    public void QueriesExposeFrozenSnapshotsAndRejectInvalidTargets()
    {
        var test = new ScriptScenario("""
            mod.events.onBefore('base:turn', () => {
                const h = game.getHero(), a = game.getActor(h.id), t = game.getTile(h.x,h.y);
                if (![h,a,t,mod,game].every(Object.isFrozen)) throw Error('mutable');
                if (h.GetType || a.Session || typeof importNamespace !== 'undefined') throw Error('interop');
                if (!a.isAlive || a.id !== h.id || t.x !== h.x || !t.inFov) throw Error('snapshot');
                if (game.getActor(0) !== null || game.getTile(-1,0) !== null ||
                    game.dealDamage(h.id, 1, -1, 'bad') || game.heal(-1,1) ||
                    game.giveItem(h.id,'missing',1) || game.applyBuff(h.id,'missing',1)) throw Error('guard');
                game.log('rng:' + game.randomInt(-1000,1000));
            });
            """);
        using (var first = test.Start()) Assert.True(first.Execute(new WaitCommand()));
        using (var second = test.Start()) Assert.True(second.Execute(new WaitCommand()));
        var rng = test.Messages.Where(m => m.StartsWith("rng:")).ToArray();
        Assert.Equal(2, rng.Length);
        Assert.Equal(rng[0], rng[1]);
        Assert.Empty(test.PresentationEvents.Publish(new GameMessageEvent("after-dispose")));
    }

    [Fact]
    public void CoreAssemblyHasNoGodotReference()
    {
        Assert.DoesNotContain(typeof(GameSession).Assembly.GetReferencedAssemblies(),
            reference => reference.Name!.Contains("Godot", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LoadFailurePreservesEarlierRegistrationsAndUnavailableItems()
    {
        var test = new ScriptScenario("mod.events.onBefore('base:turn', () => game.log('earlier'));");
        test.Files["mods/a/scripts/z.js"] = """
            mod.events.onBefore('base:turn', () => game.log('partial'));
            mod.registerComponent('a:missing', {use(){game.log('partial');}});
            throw Error('file failed');
            """;
        test.Files["mods/a/items/r.json"] = """
            {"id":"base:ration","merge_mode":"patch","components":{"base:restore_hunger":null,"a:missing":{}}}
            """;
        using var game = test.Start(new());
        Assert.False(game.Execute(new UseItemCommand(game.Item("ration").Id)));
        Assert.NotNull(game.Item("ration"));
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Contains("earlier", test.Messages);
        Assert.DoesNotContain("partial", test.Messages);
        Assert.Equal("scripts/z.js", Assert.Single(((ModScriptHost)game.ScriptHost!).Diagnostics).ScriptPath);
    }

    [Fact]
    public void SmallConfiguredBudgetAlsoIsolatesBootstrapFailure()
    {
        using var game = new ScriptScenario("game.log('load');").Start(new() { MaxStatements = 1 });
        Assert.True(game.Execute(new WaitCommand()));
        Assert.Equal("init", Assert.Single(((ModScriptHost)game.ScriptHost!).Diagnostics).Operation);
    }
}
