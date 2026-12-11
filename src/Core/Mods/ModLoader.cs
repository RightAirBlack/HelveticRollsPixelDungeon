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

    public LoadedGameData Load(string baseDirectory, string modsDirectory, string locale = "zh_CN")
    {
        var packages = LoadOrder(baseDirectory, modsDirectory);
        var database = new GameDatabase(
            Registry<StatDefinition>("stats", packages), Registry<RegionDefinition>("regions", packages),
            Registry<HeroDefinition>("heroes", packages), Registry<MobDefinition>("mobs", packages),
            Registry<ItemDefinition>("items", packages), Registry<BuffDefinition>("buffs", packages),
            Registry<LootTableDefinition>("loot_tables", packages), Registry<SpriteSheetDefinition>("sprites", packages))
        {
            Enchantments = Registry<EnchantmentDefinition>("enchantments", packages),
            AlchemyRecipes = Registry<AlchemyRecipeDefinition>("alchemy_recipes", packages),
            GuideEntries = Registry<GuideEntryDefinition>("guidebook", packages),
            Badges = Registry<BadgeDefinition>("badges", packages),
            Changelogs = Registry<ChangelogVersionDefinition>("changelogs", packages),
            Facilities = Registry<FacilityDefinition>("facilities", packages)
        };
        var styles = Registry<RichTextStyle>("richtext", packages);
        var localization = new JsonLocalizationService(locale);
        foreach (var package in packages)
            foreach (string path in JsonFiles(package, "i18n"))
                ReadObjects(path, obj => localization.Merge(Path.GetFileNameWithoutExtension(path), obj));

        return new(database, packages.Select(p => p.Manifest).ToImmutableList(), localization, styles, new(styles))
        {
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
                CheckPhysicalPath(package.Directory, "scripts");
                string dir = root + "scripts";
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
                return [new(id, "scripts", null, ex.Message)];
            }
        }
        return paths.Select(relative =>
        {
            try
            {
                string path = relative?.Replace('\\', '/') ?? "";
                if (!path.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || path.Contains(':') ||
                    path.Split('/').Any(s => s is "" or "." or ".." || s.EndsWith(' ') || s.EndsWith('.')))
                    throw new InvalidDataException("需要 Mod 目录内的相对 .js 路径。");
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
                throw new InvalidDataException("脚本路径不可经过符号链接或目录联接。");
        }
    }

    private List<Package> LoadOrder(string baseDirectory, string modsDirectory)
    {
        var root = ReadPackage(baseDirectory, "manifest.json");
        if (root.Manifest.Id != "base" || root.Manifest.Dependencies.Count != 0)
            throw new InvalidDataException("基础包的 id 必须为 base，且必须能独立加载。");
        Dictionary<string, Package> enabled = new(StringComparer.Ordinal) { ["base"] = root };
        foreach (string directory in files.Directories(modsDirectory).Order(StringComparer.Ordinal))
        {
            if (!files.FileExists(Join(directory, "mod.json"))) continue;
            var package = ReadPackage(directory, "mod.json");
            if (!package.Manifest.Enabled) continue;
            if (!enabled.TryAdd(package.Manifest.Id, package))
                throw new InvalidDataException($"重复的 Mod ID {package.Manifest.Id}：{directory}");
        }

        foreach (var package in enabled.Values)
            foreach (var dependency in package.Manifest.Dependencies)
                if (dependency is null || !enabled.ContainsKey(dependency))
                    throw new InvalidDataException($"Mod {package.Manifest.Id} 缺少已启用的依赖 {dependency}。");

        // 基础包固定为第一项。每次只在所有依赖都已完成的候选中按 load_order、id 取第一项；
        // 不能把整个结果按这两项再排序，否则会把低 load_order 的子包移到依赖之前。
        List<Package> ordered = [root];
        HashSet<string> done = new(StringComparer.Ordinal) { "base" };
        var pending = enabled.Values.Where(p => p != root).OrderBy(p => p.Manifest.LoadOrder)
            .ThenBy(p => p.Manifest.Id, StringComparer.Ordinal).ToList();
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
                throw new InvalidDataException($"Mod 循环依赖：{string.Join(" -> ", cycle)}");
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
        if (!files.FileExists(path)) throw new InvalidDataException($"缺少清单 {path}");
        var manifest = Decode<ModManifest>(ReadNode(path), path);
        if (string.IsNullOrWhiteSpace(manifest.Id) || manifest.Dependencies is null || manifest.Scripts is null)
            throw new InvalidDataException($"{path}：需要有效的 id 和 dependencies。");
        return new(manifest, directory);
    }

    private IDataRegistry<T> Registry<T>(string category, List<Package> packages) where T : Definition
    {
        Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
        foreach (var package in packages)
        {
            foreach (string path in JsonFiles(package, category))
                ReadObjects(path, obj =>
                {
                    string id = obj["id"]?.GetValue<string>() ?? throw new JsonException("缺少 id。");
                    if (category == "richtext")
                    {
                        if (!RichTextFormatter.IsTagName(id)) throw new JsonException($"无效的语义标签 {id}。");
                    }
                    else
                    {
                        var parts = id.Split(':');
                        if (parts.Length != 2 || parts.Any(string.IsNullOrWhiteSpace) || id.Any(char.IsWhiteSpace))
                            throw new JsonException($"实体 ID {id} 需要使用完整的 命名空间:本地名。");
                    }

                    string mode = obj["merge_mode"]?.GetValue<string>() ?? "replace";
                    obj.Remove("merge_mode");
                    if (mode == "patch" && entries.TryGetValue(id, out var prior))
                        obj = Patch(prior.Json, obj);
                    else if (mode != "patch" && mode != "replace")
                        throw new JsonException($"无效的 merge_mode {mode}。");
                    entries[id] = new(obj, package.Manifest.Id, path);
                });
        }

        return new DataRegistry<T>(entries.Select(pair =>
        {
            var entry = pair.Value;
            var definition = Decode<T>(entry.Json, $"{entry.Path} ({pair.Key})");
            if (definition is SpriteSheetDefinition sprite)
            {
                try { SpriteTransformMath.Validate(sprite); }
                catch (ArgumentException ex) { throw new InvalidDataException($"{entry.Path} ({pair.Key})：{ex.Message}", ex); }
            }
            if (definition is StatDefinition stat)
            {
                double min = stat.MinValue ?? double.NegativeInfinity;
                double max = stat.MaxValue ?? double.PositiveInfinity;
                if (min > max || (stat.IsInteger && Math.Ceiling(min) > Math.Floor(max)))
                    throw new InvalidDataException($"{entry.Path} ({pair.Key})：属性范围没有可用值。");
            }
            return (definition, entry.Source);
        }));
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
                ?? throw new JsonException("JSON 根节点为空。");
        }
        catch (JsonException ex) { throw new InvalidDataException($"{path}：{ex.Message}", ex); }
    }

    private void ReadObjects(string path, Action<JsonObject> read)
    {
        var node = ReadNode(path);
        try
        {
            if (node is JsonArray array)
            {
                foreach (var item in array) read(item as JsonObject ?? throw new JsonException("数组项必须是对象。"));
            }
            else read(node as JsonObject ?? throw new JsonException("需要对象或对象数组。"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            throw new InvalidDataException($"{path}：{ex.Message}", ex);
        }
    }

    private static T Decode<T>(JsonNode node, string path)
    {
        try { return node.Deserialize<T>(DefinitionJson.Options) ?? throw new JsonException("定义为空。"); }
        catch (JsonException ex) { throw new InvalidDataException($"{path}：{ex.Message}", ex); }
    }
}
