using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Mods;
using HelveticRolls.Core.Scripting;
using HelveticRolls.Core.World.Generation;

namespace HelveticRolls.Core.Save;

/// <summary>存档文件存取抽象，默认走物理文件系统，也可在单测中替换为内存存储。</summary>
public interface ISaveStorage
{
    bool Exists(string path);
    string ReadText(string path);
    void WriteText(string path, string content);
    void Delete(string path);
}

public sealed class PhysicalSaveStorage : ISaveStorage
{
    public bool Exists(string path) => File.Exists(path);
    public string ReadText(string path) => File.ReadAllText(path, Encoding.UTF8);

    public void WriteText(string path, string content)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        // 先写临时文件再替换，避免保存瞬间断电或强退把原存档写坏。
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, content, Encoding.UTF8);
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    public void Delete(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}

/// <summary>纯 C# 4 槽位 JSON 存档管理器，负责读写槽位、Mod 兼容性校验与 Permadeath 删档。</summary>
public sealed class SaveManager
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _savesDirectory;
    private readonly ISaveStorage _storage;

    public SaveManager(string savesDirectory, ISaveStorage? storage = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(savesDirectory);
        _savesDirectory = savesDirectory;
        _storage = storage ?? new PhysicalSaveStorage();
    }

    public string SlotPath(int slot)
    {
        if (slot < 1 || slot > SaveConstants.MaxSlots)
            throw new ArgumentOutOfRangeException(nameof(slot), $"存档槽位必须在 1~{SaveConstants.MaxSlots} 之间。");
        return Path.Combine(_savesDirectory, $"slot_{slot}.json");
    }

    /// <summary>枚举全部 4 个槽位摘要，损坏的 JSON 会标记 IsCorrupted 而不会抛出异常。</summary>
    public IReadOnlyList<SaveSlotInfo> ListSlots()
    {
        var list = new List<SaveSlotInfo>(SaveConstants.MaxSlots);
        for (int slot = 1; slot <= SaveConstants.MaxSlots; slot++)
        {
            string path = SlotPath(slot);
            if (!_storage.Exists(path))
            {
                list.Add(new SaveSlotInfo { Slot = slot, Exists = false });
                continue;
            }
            try
            {
                var data = JsonSerializer.Deserialize<SaveGameData>(_storage.ReadText(path), JsonOptions);
                if (data == null)
                {
                    list.Add(new SaveSlotInfo { Slot = slot, Exists = true, IsCorrupted = true, ErrorMessage = "存档内容为空。" });
                    continue;
                }
                var stats = data.Hero.BaseStats;
                bool legacyStats = data.MaxHp <= 0;
                list.Add(new SaveSlotInfo
                {
                    Slot = slot,
                    Exists = true,
                    SaveVersion = data.SaveVersion,
                    SavedAt = data.SavedAt,
                    HeroId = data.HeroId,
                    Level = data.Level,
                    Seed = data.Seed,
                    ArmorTier = data.SavedArmorTier ?? ArmorTierResolver.ResolveById(
                        data.Hero.Inventory.Items.FirstOrDefault(i => i.EquippedSlot == EquipmentSlot.Armor)?.DefinitionId),
                    Hp = legacyStats ? (int)stats.GetValueOrDefault("base:hp") : data.Hp,
                    MaxHp = legacyStats ? (int)stats.GetValueOrDefault("base:max_hp") : data.MaxHp,
                    Strength = legacyStats ? (int)stats.GetValueOrDefault("base:strength") : data.Strength,
                    Experience = legacyStats ? (int)stats.GetValueOrDefault("base:exp") : data.Experience,
                    ExperienceToNextLevel = data.ExperienceToNextLevel,
                    Depth = data.Depth,
                    RegionId = data.RegionId,
                    LoadedMods = [.. data.LoadedMods]
                });
            }
            catch (Exception ex)
            {
                list.Add(new SaveSlotInfo { Slot = slot, Exists = true, IsCorrupted = true, ErrorMessage = ex.Message });
            }
        }
        return list;
    }

    /// <summary>把当前会话写入指定槽位。已死亡（GameOver）的局直接触发 Permadeath 清除存档。</summary>
    public bool Save(int slot, GameSession session, IEnumerable<ModManifest>? loadedMods = null, DateTimeOffset? timestamp = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.State == SessionState.GameOver || !session.Hero.IsAlive)
        {
            Delete(slot);
            return false;
        }
        var data = session.ExportSaveData(slot, loadedMods, timestamp ?? DateTimeOffset.UtcNow);
        string json = JsonSerializer.Serialize(data, JsonOptions);
        _storage.WriteText(SlotPath(slot), json);
        return true;
    }

    public SaveLoadResult Load(int slot, LoadedGameData gameData, IBehaviorRegistry? behaviors = null,
        IEventBus? events = null, LevelGeneratorRegistry? generators = null, ScriptSandboxOptions? sandbox = null)
    {
        ArgumentNullException.ThrowIfNull(gameData);
        string path = SlotPath(slot);
        if (!_storage.Exists(path))
            return new(false, null, null, [], $"槽位 {slot} 没有存档。");

        SaveGameData? data;
        try
        {
            data = JsonSerializer.Deserialize<SaveGameData>(_storage.ReadText(path), JsonOptions);
        }
        catch (Exception ex)
        {
            return new(false, null, null, [], $"解析存档失败：{ex.Message}");
        }
        if (data == null)
            return new(false, null, null, [], "存档数据为空。");

        var warnings = CheckCompatibility(data, gameData.LoadedMods);
        try
        {
            var session = GameSession.Restore(data, gameData, behaviors, events, generators, sandbox);
            return new(true, session, data, [.. warnings]);
        }
        catch (Exception ex)
        {
            return new(false, null, data, [.. warnings], $"恢复游戏会话失败：{ex.Message}");
        }
    }

    public void Delete(int slot) => _storage.Delete(SlotPath(slot));

    /// <summary>绑定 Permadeath 监听：当玩家在本局阵亡时自动清除对应存档槽位。</summary>
    public void BindPermadeath(GameSession session, int slot)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (slot < 1 || slot > SaveConstants.MaxSlots)
            throw new ArgumentOutOfRangeException(nameof(slot));

        session.Events.Subscribe<GameStateChangedEvent>(e =>
        {
            if (string.Equals(e.CurrentState, nameof(SessionState.GameOver), StringComparison.Ordinal))
                Delete(slot);
        });
    }

    /// <summary>比对存档版本与 Mod 清单，生成结构化警告而不强行阻断加载。</summary>
    public static List<SaveWarning> CheckCompatibility(SaveGameData data, IReadOnlyList<ModManifest> currentMods)
    {
        var warnings = new List<SaveWarning>();
        if (data.SaveVersion != SaveConstants.CurrentSaveVersion)
        {
            warnings.Add(new SaveWarning("save_version_mismatch",
                $"存档版本为 v{data.SaveVersion}，当前游戏支持版本为 v{SaveConstants.CurrentSaveVersion}。"));
        }

        var currentMap = currentMods.ToDictionary(m => m.Id, m => m.Version, StringComparer.Ordinal);
        var savedIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var saved in data.LoadedMods)
        {
            savedIds.Add(saved.Id);
            if (!currentMap.TryGetValue(saved.Id, out string? actualVersion))
            {
                warnings.Add(new SaveWarning("mod_missing",
                    $"存档依赖的包/Mod \"{saved.Id}\"（v{saved.Version}）当前未加载，可能缺少部分内容。",
                    saved.Id, saved.Version, null));
            }
            else if (!string.Equals(saved.Version, actualVersion, StringComparison.Ordinal))
            {
                warnings.Add(new SaveWarning("mod_version_changed",
                    $"Mod \"{saved.Id}\" 版本已由 v{saved.Version} 变为 v{actualVersion}。",
                    saved.Id, saved.Version, actualVersion));
            }
        }

        foreach (var mod in currentMods)
        {
            if (!savedIds.Contains(mod.Id) && mod.Id != "base")
            {
                warnings.Add(new SaveWarning("mod_added",
                    $"当前新启用了存档时未包含的 Mod \"{mod.Id}\"（v{mod.Version}）。",
                    mod.Id, null, mod.Version));
            }
        }
        return warnings;
    }
}
