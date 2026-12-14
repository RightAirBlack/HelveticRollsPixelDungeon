using System.Collections.Immutable;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Localization;

namespace HelveticRolls.Core.Mods;

/// <summary>数组位置表示玩家设置的优先级，未配置的包使用清单默认值。</summary>
public sealed record ModPreference(string Id, bool Enabled);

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
    public IDefRegistry<RichTextColorDef> Colors { get; init; } = new DefRegistry<RichTextColorDef>([]);
    public IDefRegistry<RichTextEmojiDef> Emojis { get; init; } = new DefRegistry<RichTextEmojiDef>([]);
    public ImmutableList<ModScriptFile> ScriptFiles { get; init; } = [];
}
