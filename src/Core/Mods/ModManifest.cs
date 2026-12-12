using System.Collections.Immutable;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Localization;

namespace HelveticRolls.Core.Mods;

public sealed record ModManifest
{
    public required string Id { get; init; }
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string Author { get; init; } = "";
    public string Description { get; init; } = "";
    public int LoadOrder { get; init; }
    public ImmutableList<string> Dependencies { get; init; } = [];
    public ImmutableList<string> Scripts { get; init; } = [];
    public bool Enabled { get; init; } = true;
}

public sealed record ModScriptFile(string ModId, string Path, string? Source, string? Error = null);

public sealed record LoadedGameData(GameDatabase Database, ImmutableList<ModManifest> LoadedMods,
    JsonLocalizationService Localization, IDefRegistry<RichTextStyleDef> Styles, RichTextFormatter RichText)
{
    public IDefRegistry<RichTextEmojiDef> Emojis { get; init; } = new DefRegistry<RichTextEmojiDef>([]);
    public ImmutableList<ModScriptFile> ScriptFiles { get; init; } = [];
}
