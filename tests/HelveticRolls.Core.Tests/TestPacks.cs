using HelveticRolls.Core.Data;
using HelveticRolls.Core.Mods;

namespace HelveticRolls.Core.Tests;

internal static class TestPacks
{
    public static LoadedGameData Load(params (string Path, string Json)[] files)
    {
        var entries = new Dictionary<string, string> { ["base/manifest.json"] = """{"id":"base"}""" };
        foreach (var (path, json) in files) entries[path] = json;
        return new ModLoader(new InMemoryFileProvider(entries)).Load("base", "mods");
    }
}
