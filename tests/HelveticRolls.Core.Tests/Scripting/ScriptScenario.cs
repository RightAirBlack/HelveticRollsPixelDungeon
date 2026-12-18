using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Mods;
using HelveticRolls.Core.Scripting;

namespace HelveticRolls.Core.Tests.Scripting;

internal sealed class ScriptScenario
{
    internal Dictionary<string, string> Files { get; } = Directory.GetFiles(DungeonScenario.Pack, "*.json", SearchOption.AllDirectories)
        .ToDictionary(p => "base/" + Path.GetRelativePath(DungeonScenario.Pack, p).Replace('\\', '/'), File.ReadAllText);
    internal List<string> Messages { get; } = [];
    internal GameplayEventBus GameplayEvents { get; } = new();
    internal PresentationEventBus PresentationEvents { get; } = new();
    internal ScriptScenario(string script)
    {
        Files["mods/a/mod.json"] = """{"id":"a"}""";
        Files["mods/a/scripts/main.js"] = script;
        Files["mods/a/regions/arena.json"] = """
            {"id":"base:sewers","merge_mode":"patch","extra":{"mob_counts":[0,0,0,0,0],"item_counts":[0,0,0,0,0]}}
            """;
        PresentationEvents.Subscribe<GameMessageEvent>(e => Messages.Add(e.MessageKey));
    }

    internal LoadedGameData Load() => new ModLoader(new InMemoryFileProvider(Files)).Load("base", "mods");
    internal GameSession Start(ScriptSandboxOptions? options = null) =>
        new(Load(), 42, gameplayEvents: GameplayEvents, presentationEvents: PresentationEvents,
            sandbox: options ?? new() { StrictThrowOnError = true });
}
