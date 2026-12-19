using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Intrinsics;
using HelveticRolls.Core.Localization;
using HelveticRolls.Core.Stats;
using HelveticRolls.Core.World.Generation;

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
            Registry<LootTableDef>(DataCategories.LootTables, packages),
            Registry(DataCategories.Sprites, packages, BuiltInSprites.Sheets))
        {
            SwingComponents = Registry<SwingComponentDef>(DataCategories.SwingComponents, packages),
            SpriteEffects = Registry<SpriteEffectDef>(DataCategories.SpriteEffects, packages),
            EnchantmentEffects = Registry<SpriteEffectDef>(DataCategories.EnchantmentEffects, packages),
            Music = Registry<MusicDef>(DataCategories.Music, packages),
            Sounds = Registry<SoundDef>(DataCategories.Sounds, packages),
            UiIcons = Registry<UiIconDef>(DataCategories.UiIcons, packages),
            Enchantments = Registry<EnchantmentDef>(DataCategories.Enchantments, packages),
            AlchemyRecipes = Registry<AlchemyRecipeDef>(DataCategories.AlchemyRecipes, packages),
            GuideEntries = Registry<GuideEntryDef>(DataCategories.Guidebook, packages),
            Badges = Registry<BadgeDef>(DataCategories.Badges, packages),
            Changelogs = Registry<ChangelogVersionDef>(DataCategories.Changelogs, packages),
            Rooms = Registry<RoomDef>(DataCategories.Rooms, packages),
            Facilities = Registry<FacilityDef>(DataCategories.Facilities, packages),
            Traps = Registry<TrapDef>(DataCategories.Traps, packages),
            Intrinsics = Registry<IntrinsicDef>(DataCategories.Intrinsics, packages)
        };
        foreach (var room in database.Rooms) RoomPattern.ValidateStatic(room, database);
        foreach (var region in database.Regions)
        {
            if (region.Generation?.RoomSchedule is not {} schedule) continue;
            if (new[] { schedule.WellChance, schedule.SecondRoomChance, schedule.FissureRoomChance, schedule.ChestChance }
                .Any(p => !(p >= 0 && p <= 1)))
                throw new InvalidDataException($"{region.Id}: Room probabilities must be between zero and one.");
        }
        // 先合并全部数据包，再解析组件，允许物品和附魔引用其他包提供的摆动。
        foreach (var effect in database.SpriteEffects.Concat(database.EnchantmentEffects))
        {
            bool hasSwing = false;
            foreach (var id in effect.Components)
            {
                if (SpriteEffectIds.IsBuiltInComponent(id)) continue;
                if (!database.SwingComponents.TryGet(id, out _))
                    throw new InvalidDataException($"{effect.Id}: Unknown sprite effect component '{id}'.");
                if (hasSwing)
                    throw new InvalidDataException($"{effect.Id}: Only one swing component is allowed per list.");
                hasSwing = true;
            }
        }
        var (styles, colors, emojis) = LoadRichTextRegistries(packages);
        var localization = new JsonLocalizationService(locale);
        foreach (var package in packages)
            foreach (string path in JsonFiles(package, DataCategories.I18n))
                ReadObjects(path, obj => localization.Merge(Path.GetFileNameWithoutExtension(path), obj));

        return new(database, packages.Select(p => p.Manifest).ToImmutableList(), localization, styles,
            new(styles, emojis, colors))
        {
            Colors = colors,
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
    /// <param name="builtIns">编译期定义，仅在 Mod 继承或打补丁时展开为 JSON。</param>
    /// <returns>记录每个定义最后写入来源的只读注册表。</returns>
    private IDefRegistry<T> Registry<T>(string category, List<Package> packages,
        IReadOnlyDictionary<string, T>? builtIns = null) where T : Def
    {
        Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
        void ImportParent(string id)
        {
            if (!entries.ContainsKey(id) && builtIns != null && builtIns.TryGetValue(id, out var def)
                && def is SpriteSheetDef sheet)
                entries[id] = new(ExpandSheet(sheet), DataCategories.BaseNamespace, sheet.TexturePath);
        }
        foreach (var package in packages)
        {
            foreach (string path in JsonFiles(package, category))
                ReadObjects(path, obj =>
                {
                    string id = obj["id"]?.GetValue<string>() ?? throw new JsonException("Missing id.");
                    if (!IsNamespacedId(id))
                        throw new JsonException($"Entity ID {id} must use namespace:local_name format.");

                    MergeEntry(entries, id, obj, package.Manifest.Id, path, ImportParent);
                });
        }

        var templates = ResolveInheritance(entries);
        var decoded = entries.Where(pair => !templates.Contains(pair.Key)).Select(pair =>
        {
            var entry = pair.Value;
            if (category == DataCategories.Sprites)
                NormalizeGridFrames(entry, pair.Key);
            if (typeof(EntityDef).IsAssignableFrom(typeof(T)))
                NormalizeEntitySections(entry, pair.Key);
            var def = Decode<T>(entry.Json, $"{entry.Path} ({pair.Key})");
            if (def is MobDef mob) MobAiValidation.Validate(mob, entry.Path);
            if (def is RoomDef room) room.Validate();
            if (def is TrapDef trap) trap.Validate();
            // 投影只检查相邻列，转角须小于 45°。相位导数必须始终为正，避免中途反转。
            if (def is SwingComponentDef swing && (SpriteEffectIds.IsBuiltInComponent(swing.Id) ||
                !float.IsFinite(swing.Period) || swing.Period < 0.1f ||
                !float.IsFinite(swing.AngleDegrees) || swing.AngleDegrees is <= 0f or >= 45f ||
                !float.IsFinite(swing.PhaseWarp) || Math.Abs(swing.PhaseWarp) >= 0.5f))
                throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected a non-reserved swing ID, period >= 0.1, angle_degrees in (0,45), phase_warp in (-0.5,0.5).");
            if (def is SpriteEffectDef effect && effect.Components == null)
                throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected a list of registered sprite effect components.");
            if (def is MusicDef music)
            {
                var tracks = music.ResolveTracks();
                if (tracks.Count == 0 || tracks.Any(p => !IsValidAudioPath(p)))
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected non-empty res:// or user://mods/ audio tracks (.ogg, .mp3, .wav).");
                if (!float.IsFinite(music.Volume) || music.Volume <= 0f || music.Volume > 2f)
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected music volume in (0, 2].");
                if (!float.IsFinite(music.FadeDuration) || music.FadeDuration < 0f || music.FadeDuration > 10f)
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected music fade_duration in [0, 10].");
            }
            if (def is SoundDef sound)
            {
                var clips = sound.ResolveClips();
                if (clips.Count == 0 || clips.Any(p => !IsValidAudioPath(p)))
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected non-empty res:// or user://mods/ audio clips (.ogg, .mp3, .wav).");
                if (!float.IsFinite(sound.Volume) || sound.Volume <= 0f || sound.Volume > 2f)
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected sound volume in (0, 2].");
                if (!float.IsFinite(sound.PitchMin) || !float.IsFinite(sound.PitchMax)
                    || sound.PitchMin < 0.5f || sound.PitchMax > 2f || sound.PitchMin > sound.PitchMax)
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected 0.5 <= pitch_min <= pitch_max <= 2.0.");
                if (!float.IsFinite(sound.Cooldown) || sound.Cooldown < 0f || sound.Cooldown > 10f)
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected sound cooldown in [0, 10].");
                if (sound.MaxInstances is < 1 or > 16)
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected sound max_instances in [1, 16].");
            }
            if (def is UiIconDef icon)
            {
                if (icon.Id.StartsWith(DataCategories.BasePrefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Built-in UI icon namespace is reserved.");
                if (string.IsNullOrWhiteSpace(icon.TexturePath))
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): UI icon requires a texture_path.");
                if (icon.Region is not (null or [>= 0, >= 0, > 0, > 0]))
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected region [x, y, width, height].");
            }
            if (def is BuffDef { Halo: {} halo } && (halo.Radius <= 0 || !float.IsFinite(halo.Radius)
                || halo.Brightness is < 0 or > 1 || !RichTextFormatter.IsColor(halo.Color)))
                throw new InvalidDataException($"{entry.Path} ({pair.Key}): Invalid halo radius, brightness or color.");
            if (def is SpriteSheetDef sprite)
            {
                if (sprite.Regions == null)
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected a regions object.");
                if (sprite.BlobParticles == null)
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected a blob_particles object.");
                foreach (var (key, style) in sprite.BlobParticles)
                    if (!IsNamespacedId(key) || style == null || style.Frame != null && !sprite.HasFrame(style.Frame)
                        || style.Interval <= 0 || !float.IsFinite(style.Interval) || style.MinLife <= 0
                        || style.MaxLife < style.MinLife || !float.IsFinite(style.MaxLife)
                        || style.MinSpin > style.MaxSpin || !float.IsFinite(style.MaxSpin - style.MinSpin)
                        || string.IsNullOrEmpty(style.Color) || !RichTextFormatter.IsColor(style.Color))
                        throw new InvalidDataException($"{entry.Path} ({pair.Key}): Invalid blob particle style '{key}'.");
                foreach (var (key, rect) in sprite.Regions)
                    if (!IsNamespacedId(key) || sprite.Frames.ContainsKey(key) || rect is not [>= 0, >= 0, > 0, > 0])
                        throw new InvalidDataException($"{entry.Path} ({pair.Key}): Expected a unique namespaced region '{key}' with [x, y, width, height].");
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
            if (def is IntrinsicDef intrinsic)
            {
                if (intrinsic.DefaultValue.Kind != intrinsic.ValueType)
                    throw new InvalidDataException($"{entry.Path} ({pair.Key}): Intrinsic default_value kind {intrinsic.DefaultValue.Kind} does not match value_type {intrinsic.ValueType}.");
                if (intrinsic.ValueType == IntrinsicValueType.Int)
                {
                    int min = intrinsic.MinValue ?? int.MinValue;
                    int max = intrinsic.MaxValue ?? int.MaxValue;
                    if (min > max || intrinsic.DefaultValue.IntValue < min || intrinsic.DefaultValue.IntValue > max)
                        throw new InvalidDataException($"{entry.Path} ({pair.Key}): Intrinsic integer range or default_value is invalid.");
                }
                else if (intrinsic.ValueType == IntrinsicValueType.Enum)
                {
                    if (intrinsic.AllowedValues.Count == 0 || string.IsNullOrWhiteSpace(intrinsic.DefaultValue.EnumValue)
                        || !intrinsic.AllowedValues.Contains(intrinsic.DefaultValue.EnumValue, StringComparer.Ordinal))
                        throw new InvalidDataException($"{entry.Path} ({pair.Key}): Intrinsic enum requires non-empty allowed_values containing default_value.");
                }
            }
            return (def, entry.Source);
        });
        return new DefRegistry<T>(builtIns == null ? decoded : decoded.Concat(builtIns
            .Where(pair => !entries.ContainsKey(pair.Key))
            .Select(pair => (pair.Value, DataCategories.BaseNamespace))));
    }

    private static void MergeEntry(Dictionary<string, Entry> entries, string id, JsonObject obj, string source,
        string path, Action<string>? importParent = null)
    {
        string mode = obj["merge_mode"]?.GetValue<string>() ?? "replace";
        obj.Remove("merge_mode");
        if (mode == "patch") importParent?.Invoke(id);
        if (importParent != null && obj["copy_from"] is JsonValue parent && parent.TryGetValue<string>(out var parentId))
            importParent(parentId);
        if (mode == "patch" && entries.TryGetValue(id, out var prior))
            obj = Patch(prior.Json, obj);
        else if (mode != "patch" && mode != "replace")
            throw new JsonException($"Invalid merge_mode: {mode}.");
        entries[id] = new(obj, source, path);
    }

    /// <summary>统一读取各数据包 richtext/*.json，按 kind 分离为样式、命名颜色与表情三张独立注册表。</summary>
    /// <param name="packages">已排序的数据包列表。</param>
    /// <returns>互不重名冲突的三张富文本定义注册表。</returns>
    private (IDefRegistry<RichTextStyleDef> Styles, IDefRegistry<RichTextColorDef> Colors, IDefRegistry<RichTextEmojiDef> Emojis)
        LoadRichTextRegistries(List<Package> packages)
    {
        Dictionary<string, Entry> styleEntries = new(StringComparer.Ordinal);
        Dictionary<string, Entry> colorEntries = new(StringComparer.Ordinal);
        Dictionary<string, Entry> emojiEntries = new(StringComparer.Ordinal);

        foreach (var package in packages)
        {
            foreach (string path in JsonFiles(package, DataCategories.RichText))
                ReadObjects(path, obj =>
                {
                    string id = obj["id"]?.GetValue<string>() ?? throw new JsonException("Missing id.");
                    if (!RichTextFormatter.IsTagName(id))
                        throw new JsonException($"Invalid semantic tag: {id}.");

                    string kind = RichTextConstants.KindStyle;
                    if (obj.Remove(RichTextConstants.KindField, out var kindNode) && kindNode is not null)
                    {
                        if (kindNode is not JsonValue kindVal || !kindVal.TryGetValue<string>(out var parsedKind))
                            throw new JsonException($"Expected a string for {RichTextConstants.KindField}.");
                        kind = parsedKind;
                    }

                    Dictionary<string, Entry> target = kind switch
                    {
                        RichTextConstants.KindStyle => styleEntries,
                        RichTextConstants.KindColor => colorEntries,
                        RichTextConstants.KindEmoji => emojiEntries,
                        _ => throw new JsonException($"Unknown richtext kind '{kind}' for '{id}'.")
                    };
                    if (kind == RichTextConstants.KindStyle && RichTextFormatter.IsReservedTag(id))
                        throw new JsonException($"Reserved richtext tag cannot be defined as a style: {id}.");

                    MergeEntry(target, id, obj, package.Manifest.Id, path);
                });
        }

        var colors = BuildRegistry<RichTextColorDef>(colorEntries, (def, entry, id) =>
        {
            if (!RichTextFormatter.IsColor(def.Color))
                throw new InvalidDataException($"{entry.Path} ({id}): Expected a #RGB, #RRGGBB, or #RRGGBBAA color.");
        });

        var styles = BuildRegistry<RichTextStyleDef>(styleEntries, (def, entry, id) =>
        {
            if (def.Color is not null && !RichTextFormatter.IsColor(def.Color) && !colors.TryGet(def.Color, out _))
                throw new InvalidDataException($"{entry.Path} ({id}): Expected a hex color or registered color name.");
            if (def.Size is not null && !RichTextSizeSpec.TryParse(def.Size, out _))
                throw new InvalidDataException($"{entry.Path} ({id}): Invalid style font size '{def.Size}'.");
        });

        var emojis = BuildRegistry<RichTextEmojiDef>(emojiEntries, (def, entry, id) =>
        {
            if (string.IsNullOrWhiteSpace(def.Text) && string.IsNullOrWhiteSpace(def.Sprite))
                throw new InvalidDataException($"{entry.Path} ({id}): Emoji requires text or a sprite.");
            if (def.Scale is float scale && (scale <= 0 || !float.IsFinite(scale)))
                throw new InvalidDataException($"{entry.Path} ({id}): Emoji scale must be positive and finite.");
        });

        return (styles, colors, emojis);

        static DefRegistry<T> BuildRegistry<T>(Dictionary<string, Entry> entries, Action<T, Entry, string> validate)
            where T : Def
        {
            var templates = ResolveInheritance(entries);
            var decoded = entries.Where(pair => !templates.Contains(pair.Key)).Select(pair =>
            {
                var def = Decode<T>(pair.Value.Json, $"{pair.Value.Path} ({pair.Key})");
                validate(def, pair.Value, pair.Key);
                return (def, pair.Value.Source);
            });
            return new DefRegistry<T>(decoded);
        }
    }

    /// <summary>在继承与补丁全部展开后剥离五段式实体的 null 移除标记，并校验组件 ID 格式。</summary>
    /// <param name="entry">待解码的实体记录。</param>
    /// <param name="id">实体 ID，用于定位错误。</param>
    private static void NormalizeEntitySections(Entry entry, string id)
    {
        if (entry.Json.TryGetPropertyValue("components", out var compsNode) && compsNode is not null)
        {
            if (compsNode is not JsonObject compsObj)
                throw new InvalidDataException($"{entry.Path} ({id}): Expected a components object.");
            PruneNullsAndValidateComponentKeys(compsObj, $"{entry.Path} ({id}).components", stripNulls: true);
        }

        if (entry.Json.TryGetPropertyValue("component_groups", out var groupsNode) && groupsNode is not null)
        {
            if (groupsNode is not JsonObject groupsObj)
                throw new InvalidDataException($"{entry.Path} ({id}): Expected a component_groups object.");
            foreach (var groupKey in groupsObj.Select(kv => kv.Key).ToArray())
            {
                var groupVal = groupsObj[groupKey];
                if (groupVal is null)
                {
                    groupsObj.Remove(groupKey);
                    continue;
                }
                if (groupVal is not JsonObject groupObj)
                    throw new InvalidDataException($"{entry.Path} ({id}): Expected component_groups.{groupKey} to be an object.");
                PruneNullsAndValidateComponentKeys(groupObj, $"{entry.Path} ({id}).component_groups.{groupKey}", stripNulls: false);
            }
        }

        if (entry.Json.TryGetPropertyValue("events", out var eventsNode) && eventsNode is not null)
        {
            if (eventsNode is not JsonObject eventsObj)
                throw new InvalidDataException($"{entry.Path} ({id}): Expected an events object.");
            foreach (var evtKey in eventsObj.Select(kv => kv.Key).ToArray())
            {
                if (eventsObj[evtKey] is null)
                    eventsObj.Remove(evtKey);
            }
        }

        static void PruneNullsAndValidateComponentKeys(JsonObject obj, string context, bool stripNulls)
        {
            foreach (var key in obj.Select(kv => kv.Key).ToArray())
            {
                if (obj[key] is null && stripNulls)
                {
                    obj.Remove(key);
                    continue;
                }
                if (!IsNamespacedId(key))
                    throw new InvalidDataException($"{context}: Component ID '{key}' must use namespace:local_name format.");
            }
        }
    }

    /// <summary>还原内置图集的二维坐标，使继承后改列数与纯 JSON 图集遵循同一规则。</summary>
    /// <param name="sheet">被补丁或继承引用的内置图集。</param>
    /// <returns>独立的可合并定义，不修改内置缓存。</returns>
    private static JsonObject ExpandSheet(SpriteSheetDef sheet)
    {
        var json = JsonSerializer.SerializeToNode(sheet, DefJson.Options)!.AsObject();
        int columns = sheet.FrameColumns!.Value;
        var frames = new JsonObject();
        foreach (var (name, index) in sheet.Frames)
            frames[name] = new JsonArray(index % columns, index / columns);
        json["frames"] = frames;
        return json;
    }

    private static bool IsNamespacedId(string id) =>
        id.Split(':') is [{ Length: > 0 }, { Length: > 0 }] && !id.Any(char.IsWhiteSpace);

    private static bool IsValidAudioPath(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && !path.Contains("..", StringComparison.Ordinal)
        && (path.StartsWith("res://", StringComparison.Ordinal) || path.StartsWith("user://mods/", StringComparison.Ordinal))
        && (path.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase));

    /// <summary>补丁和继承全部展开后再按最终列数转换坐标，避免父图集的索引影响子图集。</summary>
    /// <param name="entry">待解码的图集记录。</param>
    /// <param name="id">图集 ID，用于定位错误。</param>
    private static void NormalizeGridFrames(Entry entry, string id)
    {
        if (!entry.Json.ContainsKey("frames") && !entry.Json.ContainsKey("frame_columns")) return;
        if (entry.Json["frame_columns"] is not JsonValue value || !value.TryGetValue<int>(out int columns) || columns <= 0)
            throw new InvalidDataException($"{entry.Path} ({id}): Expected a positive frame_columns value.");
        if (!entry.Json.ContainsKey("frames")) return;
        if (entry.Json["frames"] is not JsonObject frames)
            throw new InvalidDataException($"{entry.Path} ({id}): Expected a frames object.");

        var indices = new JsonObject();
        foreach (var (key, node) in frames)
        {
            if (!IsNamespacedId(key))
                throw new InvalidDataException($"{entry.Path} ({id}): Frame '{key}' must use namespace:local_name format.");
            if (node is not JsonArray { Count: 2 } pair
                || pair[0] is not JsonValue col || !col.TryGetValue<int>(out int x) || x < 0 || x >= columns
                || pair[1] is not JsonValue row || !row.TryGetValue<int>(out int y) || y < 0
                || (long)y * columns + x > int.MaxValue)
                throw new InvalidDataException($"{entry.Path} ({id}): Invalid frame '{key}', expected [x, y] with 0 <= x < {columns} and y >= 0.");
            indices[key] = y * columns + x;
        }
        entry.Json["frames"] = indices;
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
