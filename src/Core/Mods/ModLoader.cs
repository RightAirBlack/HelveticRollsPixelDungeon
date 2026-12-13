using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Localization;
using HelveticRolls.Core.Stats;

namespace HelveticRolls.Core.Mods;

public sealed class ModLoader(IDataFileProvider files)
{
    private sealed record Package(ModManifest Manifest, string Directory);
    private sealed record Entry(JsonObject Json, string Source, string Path);
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true
    };

    /// <summary>按依赖顺序合并基础包和启用的模组，并收集本地化文本与脚本文件。</summary>
    /// <param name="baseDirectory">基础数据包的根目录。</param>
    /// <param name="modsDirectory">包含各个模组子目录的目录。</param>
    /// <param name="locale">本地化服务的初始语言。</param>
    /// <param name="preferences">按优先级排列的玩家配置，空引用沿用清单顺序。</param>
    /// <param name="baseOnly">故障恢复时跳过外部目录。</param>
    /// <param name="report">提供回调时跳过损坏的清单并报告原因。</param>
    /// <returns>本次加载的数据快照与模组信息。</returns>
    public LoadedGameData Load(string baseDirectory, string modsDirectory, string locale = "zh_CN",
        IReadOnlyList<ModPreference>? preferences = null, bool baseOnly = false, Action<string>? report = null)
    {
        var packages = LoadOrder(baseDirectory, baseOnly ? [] : Scan(modsDirectory, preferences, report));
        var database = new GameDatabase(
            Registry<StatDef>(DataCategories.Stats, packages), Registry<RegionDef>(DataCategories.Regions, packages),
            Registry<HeroDef>(DataCategories.Heroes, packages), Registry<MobDef>(DataCategories.Mobs, packages),
            Registry<ItemDef>(DataCategories.Items, packages), Registry<BuffDef>(DataCategories.Buffs, packages),
            Registry<LootTableDef>(DataCategories.LootTables, packages), Registry<SpriteSheetDef>(DataCategories.Sprites, packages))
        {
            Enchantments = Registry<EnchantmentDef>(DataCategories.Enchantments, packages),
            AlchemyRecipes = Registry<AlchemyRecipeDef>(DataCategories.AlchemyRecipes, packages),
            GuideEntries = Registry<GuideEntryDef>(DataCategories.Guidebook, packages),
            Badges = Registry<BadgeDef>(DataCategories.Badges, packages),
            Changelogs = Registry<ChangelogVersionDef>(DataCategories.Changelogs, packages),
            Facilities = Registry<FacilityDef>(DataCategories.Facilities, packages)
        };
        var styles = Registry<RichTextStyleDef>(DataCategories.RichText, packages);
        var emojis = Registry<RichTextEmojiDef>(DataCategories.Emojis, packages);
        var localization = new JsonLocalizationService(locale);
        foreach (var package in packages)
            foreach (string path in JsonFiles(package, DataCategories.I18n))
                ReadObjects(path, obj => localization.Merge(Path.GetFileNameWithoutExtension(path), obj));

        return new(database, packages.Select(p => p.Manifest).ToImmutableList(), localization, styles, new(styles, emojis))
        {
            Emojis = emojis,
            ScriptFiles = packages.SelectMany(ReadScripts).ToImmutableList()
        };
    }

    private IEnumerable<ModScriptFile> ReadScripts(Package package)
    {
        string root = package.Directory.Replace('\\', '/').TrimEnd('/') + "/";
        string id = package.Manifest.Id;
        IEnumerable<string> paths = package.Manifest.Scripts;
        if (package.Manifest.Scripts.Count == 0)
        {
            try
            {
                CheckPhysicalPath(package.Directory, DataCategories.Scripts);
                string dir = root + DataCategories.Scripts;
                // 物理目录只枚举一层，避免递归进入链接；虚拟提供器的 Files 默认递归。
                var entries = files is PhysicalFileProvider
                    ? (Directory.Exists(dir) ? Directory.EnumerateFiles(dir) : []) : files.Files(dir);
                paths = entries.Select(p => p.Replace('\\', '/'))
                    .Where(p => p.StartsWith(dir + "/", StringComparison.Ordinal) &&
                        !p[(dir.Length + 1)..].Contains('/') && p.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
                    .Select(p => p[root.Length..]).Order(StringComparer.Ordinal).ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return [new(id, DataCategories.Scripts, null, ex.Message)];
            }
        }
        return paths.Select(relative =>
        {
            try
            {
                string path = relative?.Replace('\\', '/') ?? "";
                if (!path.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || path.Contains(':') ||
                    path.Split('/').Any(s => s is "" or "." or ".." || s.EndsWith(' ') || s.EndsWith('.')))
                    throw new InvalidDataException("Expected a relative .js path within the mod directory.");
                CheckPhysicalPath(package.Directory, path);
                return new ModScriptFile(id, path, files.ReadText(root + path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                or InvalidDataException or KeyNotFoundException)
            {
                return new ModScriptFile(id, relative ?? "", null, ex.Message);
            }
        });
    }

    private void CheckPhysicalPath(string directory, string relative)
    {
        if (files is not PhysicalFileProvider) return;
        string path = directory;
        foreach (var part in relative.Split('/').Prepend(""))
        {
            path = Path.Combine(path, part);
            if ((Directory.Exists(path) || File.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Script paths must not traverse symbolic links or junctions.");
        }
    }

    /// <summary>只读取清单，保留停用项，并允许管理页在个别清单损坏时继续工作。</summary>
    /// <param name="directory">外部模组根目录。</param>
    /// <param name="preferences">玩家保存的顺序及开关。</param>
    /// <param name="report">接收无法读取的清单信息。</param>
    /// <returns>按玩家优先级排列的模组。</returns>
    public List<ModManifest> Discover(string directory, IReadOnlyList<ModPreference> preferences, Action<string> report) =>
        Scan(directory, preferences, report).Select(p => p.Manifest).ToList();

    /// <summary>已保存的包排在新增包之前。正常加载严格检查清单，管理页可收集错误继续扫描。</summary>
    /// <param name="directory">外部模组根目录。</param>
    /// <param name="preferences">玩家配置。</param>
    /// <param name="report">可选的清单错误接收器。</param>
    /// <returns>包括停用项的包列表。</returns>
    private List<Package> Scan(string directory, IReadOnlyList<ModPreference>? preferences, Action<string>? report)
    {
        var ranks = (preferences ?? []).Select((p, i) => (p.Id, p.Enabled, Rank: i)).ToDictionary(p => p.Id);
        List<Package> result = [];
        foreach (string path in files.Directories(directory).Order(StringComparer.Ordinal))
        {
            if (!files.FileExists(Join(path, "mod.json"))) continue;
            try
            {
                var package = ReadPackage(path, "mod.json");
                var manifest = package.Manifest;
                if (ranks.TryGetValue(manifest.Id, out var pref))
                    package = package with { Manifest = manifest with { Enabled = pref.Enabled } };
                result.Add(package);
            }
            catch (Exception ex) when (report != null && ex is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
            {
                report($"{path}: {ex.Message}");
            }
        }
        return result.OrderBy(p => ranks.TryGetValue(p.Manifest.Id, out var pref) ? pref.Rank : int.MaxValue)
            .ThenBy(p => p.Manifest.LoadOrder).ThenBy(p => p.Manifest.Id, StringComparer.Ordinal).ToList();
    }

    private List<Package> LoadOrder(string baseDirectory, List<Package> candidates)
    {
        var root = ReadPackage(baseDirectory, "manifest.json");
        if (root.Manifest.Id != DataCategories.BaseNamespace || root.Manifest.Dependencies.Count != 0)
            throw new InvalidDataException("The base package must have ID base and load independently.");
        Dictionary<string, Package> enabled = new(StringComparer.Ordinal) { [DataCategories.BaseNamespace] = root };
        foreach (var package in candidates)
        {
            if (!package.Manifest.Enabled) continue;
            if (!enabled.TryAdd(package.Manifest.Id, package))
                throw new InvalidDataException($"Duplicate mod ID {package.Manifest.Id}: {package.Directory}");
        }

        foreach (var package in enabled.Values)
            foreach (var dependency in package.Manifest.Dependencies)
                if (dependency is null || !enabled.ContainsKey(dependency))
                    throw new InvalidDataException($"Mod {package.Manifest.Id} requires enabled dependency {dependency}.");

        // 每轮只取优先级最高且依赖已就绪的包。
        List<Package> ordered = [root];
        HashSet<string> done = new(StringComparer.Ordinal) { DataCategories.BaseNamespace };
        var pending = candidates.Where(p => p.Manifest.Enabled).ToList();
        while (pending.Count > 0)
        {
            int index = pending.FindIndex(p => p.Manifest.Dependencies.All(done.Contains));
            if (index == -1)
            {
                // 每个剩余节点都依赖至少一个剩余节点。沿未满足的边走到首次重复，可报告真实闭环。
                var id = pending[0].Manifest.Id;
                List<string> chain = [];
                HashSet<string> visited = new(StringComparer.Ordinal);
                while (visited.Add(id))
                {
                    chain.Add(id);
                    id = enabled[id].Manifest.Dependencies.First(d => !done.Contains(d));
                }
                var cycle = chain.Skip(chain.IndexOf(id)).Append(id);
                throw new InvalidDataException($"Circular mod dependency: {string.Join(" -> ", cycle)}");
            }
            var next = pending[index];
            pending.RemoveAt(index);
            ordered.Add(next);
            done.Add(next.Manifest.Id);
        }
        return ordered;
    }

    private Package ReadPackage(string directory, string filename)
    {
        string path = Join(directory, filename);
        if (!files.FileExists(path)) throw new InvalidDataException($"Missing manifest: {path}");
        var manifest = Decode<ModManifest>(ReadNode(path), path);
        if (string.IsNullOrWhiteSpace(manifest.Id) || manifest.Dependencies is null || manifest.Scripts is null)
            throw new InvalidDataException($"{path}: Expected a valid id and dependencies.");
        return new(manifest, directory);
    }

    /// <summary>按加载顺序替换或修补同 ID 的 JSON 记录，再解码并校验最终定义。</summary>
    /// <typeparam name="T">当前目录中的定义类型。</typeparam>
    /// <param name="category">数据包内的定义目录名。</param>
    /// <param name="packages">已按依赖和优先级排序的数据包。</param>
    /// <returns>记录每个定义最后写入来源的只读注册表。</returns>
    private IDefRegistry<T> Registry<T>(string category, List<Package> packages) where T : Def
    {
        Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
        foreach (var package in packages)
        {
            foreach (string path in JsonFiles(package, category))
                ReadObjects(path, obj =>
                {
                    string id = obj["id"]?.GetValue<string>() ?? throw new JsonException("Missing id.");
                    if (category is DataCategories.RichText or DataCategories.Emojis)
                    {
                        if (!RichTextFormatter.IsTagName(id)) throw new JsonException($"Invalid semantic tag: {id}.");
                    }
                    else
                    {
                        var parts = id.Split(':');
                        if (parts.Length != 2 || parts.Any(string.IsNullOrWhiteSpace) || id.Any(char.IsWhiteSpace))
                            throw new JsonException($"Entity ID {id} must use namespace:local_name format.");
                    }

                    string mode = obj["merge_mode"]?.GetValue<string>() ?? "replace";
                    obj.Remove("merge_mode");
                    if (mode == "patch" && entries.TryGetValue(id, out var prior))
                        obj = Patch(prior.Json, obj);
                    else if (mode != "patch" && mode != "replace")
                        throw new JsonException($"Invalid merge_mode: {mode}.");
                    entries[id] = new(obj, package.Manifest.Id, path);
                });
        }

        var templates = ResolveInheritance(entries);
        return new DefRegistry<T>(entries.Where(pair => !templates.Contains(pair.Key)).Select(pair =>
        {
            var entry = pair.Value;
            var def = Decode<T>(entry.Json, $"{entry.Path} ({pair.Key})");
            if (def is RichTextStyleDef { Color: { } color } && !RichTextFormatter.IsColor(color))
                throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected a #RRGGBB color.");
            if (def is RichTextEmojiDef emoji)
            {
                if (string.IsNullOrWhiteSpace(emoji.Text) && string.IsNullOrWhiteSpace(emoji.Sprite))
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Emoji requires text or a sprite.");
                if (emoji.Scale is float scale && (scale <= 0 || !float.IsFinite(scale)))
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Emoji scale must be positive and finite.");
            }
            if (def is SpriteSheetDef sprite)
            {
                try { SpriteTransformMath.Validate(sprite); }
                catch (ArgumentException ex) { throw new InvalidDataException($"{entry.Path} ({pair.Key}): {ex.Message}", ex); }
            }
            if (def is StatDef stat)
            {
                double min = stat.MinValue ?? double.NegativeInfinity;
                double max = stat.MaxValue ?? double.PositiveInfinity;
                if (min > max || (stat.IsInteger && Math.Ceiling(min) > Math.Floor(max)))
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): The stat range contains no valid values.");
            }
            return (def, entry.Source);
        }));
    }

    /// <summary>同类定义完成同 ID 合并后，沿父链自底向上展开。模板标记只作用于声明它的记录。</summary>
    /// <param name="entries">当前注册表的最终原始记录，就地替换为展开后的独立副本。</param>
    /// <returns>仅供继承、不参与注册的模板 ID。</returns>
    private static HashSet<string> ResolveInheritance(Dictionary<string, Entry> entries)
    {
        HashSet<string> templates = new(StringComparer.Ordinal);
        Dictionary<string, string> parents = new(StringComparer.Ordinal);
        foreach (var (id, entry) in entries)
        {
            if (entry.Json.Remove("abstract", out var marker))
            {
                if (marker is not JsonValue value || !value.TryGetValue<bool>(out var isTemplate))
                    throw new InvalidDataException($"{entry.Path} ({id}): Expected a boolean for abstract.");
                if (isTemplate) templates.Add(id);
            }
            if (!entry.Json.Remove("copy_from", out var node) || node == null) continue;
            if (node is not JsonValue parent || !parent.TryGetValue<string>(out var parentId)
                || string.IsNullOrWhiteSpace(parentId) || !entries.ContainsKey(parentId))
                throw new InvalidDataException($"{entry.Path} ({id}): Invalid or missing copy_from parent '{node}'.");
            parents.Add(id, parentId);
        }

        // 移除已展开的边，保证共享父项只解析一次，长继承链也不占用调用栈。
        foreach (var start in parents.Keys.ToArray())
        {
            if (!parents.ContainsKey(start)) continue;
            List<string> chain = [];
            HashSet<string> visited = new(StringComparer.Ordinal);
            var current = start;
            while (parents.TryGetValue(current, out var next))
            {
                if (!visited.Add(current))
                    throw new InvalidDataException($"{entries[current].Path}: Circular copy_from: {string.Join(" -> ", chain.Append(current))}.");
                chain.Add(current);
                current = next;
            }
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                var id = chain[i];
                var entry = entries[id];
                var inherited = entries[current].Json.DeepClone().AsObject();
                entries[id] = entry with { Json = Patch(inherited, entry.Json) };
                parents.Remove(id);
                current = id;
            }
        }
        return templates;
    }

    private static JsonObject Patch(JsonObject target, JsonObject patch)
    {
        // 只访问补丁提及的字段；对象对对象递归合并。数组、标量、显式 null 和类型变化均整体覆盖。
        // target 是本次加载私有的中间节点；复制补丁值以避免 JsonNode 同时归属两个父节点。
        foreach (var (key, value) in patch)
        {
            if (value is JsonObject next && target[key] is JsonObject existing) Patch(existing, next);
            else target[key] = value?.DeepClone();
        }
        return target;
    }

    private static string Join(string directory, string name) => directory.EndsWith('/') || directory.EndsWith('\\')
        ? directory + name : directory + "/" + name;

    private IEnumerable<string> JsonFiles(Package package, string category) =>
        files.Files(Join(package.Directory, category)).Where(p => p.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Replace('\\', '/'), StringComparer.Ordinal);

    private JsonNode ReadNode(string path)
    {
        try
        {
            return JsonNode.Parse(files.ReadText(path), documentOptions: DocumentOptions)
                ?? throw new JsonException("The JSON root is null.");
        }
        catch (JsonException ex) { throw new InvalidDataException($"{path}: {ex.Message}", ex); }
    }

    private void ReadObjects(string path, Action<JsonObject> read)
    {
        var node = ReadNode(path);
        try
        {
            if (node is JsonArray array)
            {
                foreach (var item in array) read(item as JsonObject ?? throw new JsonException("Array entries must be objects."));
            }
            else read(node as JsonObject ?? throw new JsonException("Expected an object or an array of objects."));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            throw new InvalidDataException($"{path}: {ex.Message}", ex);
        }
    }

    private static T Decode<T>(JsonNode node, string path)
    {
        try { return node.Deserialize<T>(DefJson.Options) ?? throw new JsonException("The definition is null."); }
        catch (JsonException ex) { throw new InvalidDataException($"{path}: {ex.Message}", ex); }
    }
}
