using System.Collections.Immutable;
using System.Text.Json;
using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Journal;
using HelveticRolls.Core.Localization;
using HelveticRolls.Core.Mods;
using HelveticRolls.Core.Rankings;
using HelveticRolls.Core.Save;
using HelveticRolls.Core.Scripting;
using HelveticRollsPixelDungeon.UI;

namespace HelveticRollsPixelDungeon.Bootstrap;

/// <summary>
/// 表现层主装配服务容器：统一初始化 ModLoader、数据库、本地化、富文本格式化器、
/// Jint 脚本宿主（由纯 C# 核心层托管，绝不把 Godot.Node 传给 Jint）、存档管理器与贴图缓存。
/// </summary>
public sealed class GameApp : IDisposable
{
    private static GameApp? _instance;
    public static GameApp Instance => _instance ??= new GameApp();

    public GodotDataFileProvider Files { get; private set; } = null!;
    public LoadedGameData Data { get; private set; } = null!;
    public ModTextureLoader Textures { get; } = new();
    internal Rendering.MobSpriteRenderer MobSprites { get; }
    public SaveManager Saves { get; private set; } = null!;
    public JournalManager Journal { get; private set; } = null!;
    public RankingsManager Rankings { get; private set; } = null!;
    public RankingRecord? LastSubmittedRanking { get; private set; }
    public GameSettings Settings { get; }
    public IReadOnlyList<DataDiagnostic> Diagnostics { get; private set; } = [];
    public string CurrentLocale { get; private set; } = "zh_CN";
    public string AppVersion => Data.Database.Changelogs.OrderByDescending(c => c.Order).FirstOrDefault()?.Version ?? "v0.1.0";

    public GameSession? CurrentSession { get; private set; }
    public int CurrentSlot { get; private set; }
    public int PendingNewGameSlot { get; set; } = 1;
    public ImmutableList<SaveWarning> PendingLoadWarnings { get; private set; } = [];

    private GameApp()
    {
        MobSprites = new(Textures);
        Settings = GameSettings.Load();
        Settings.ApplyDisplaySettings();
        ReloadAllData(Settings.Locale);
    }

    private static string ModSettingsPath => ProjectSettings.GlobalizePath("user://mod-settings.json");
    private List<ModPreference> _preferences = [];
    public string? ModLoadError { get; private set; }

    public List<ModManifest> DiscoverMods(Action<string> report) =>
        new ModLoader(Files).Discover(Files.GlobalizedModsPath, _preferences, report);

    /// <summary>先构建完整快照，再原子替换配置。加载或写入失败时保留当前数据。</summary>
    /// <param name="mods">管理页中按优先级排列的模组。</param>
    public void ApplyMods(IEnumerable<ModManifest> mods)
    {
        var preferences = mods.Select(m => new ModPreference(m.Id, m.Enabled)).ToList();
        var next = new ModLoader(Files).Load(Files.BaseDataVirtualPath, Files.GlobalizedModsPath,
            CurrentLocale, preferences, report: ReportManifestError);
        var diagnostics = next.Database.ValidateReferences();
        string path = ModSettingsPath;
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(preferences));
        File.Move(path + ".tmp", path, true);
        _preferences = preferences;
        ModLoadError = null;
        InstallData(next, diagnostics);
    }

    private static void ReportManifestError(string message) => GD.PushWarning($"[Mods] {message}");

    private void InstallData(LoadedGameData data, IReadOnlyList<DataDiagnostic> diagnostics)
    {
        MobSprites.Clear();
        Textures.ClearCache();
        UI.RichTextSpriteResolver.ClearCache();
        bool reloading = Data != null;
        Data = data;
        if (reloading) Audio.AudioManager.Instance?.ReloadAudio();
        Diagnostics = diagnostics;
        foreach (var diag in Diagnostics)
            GD.PushWarning($"[DataDiagnostic] {diag.Code} {diag.Category}:{diag.EntityId}.{diag.Field} -> {diag.TargetId}");
    }

    /// <summary>外部包加载失败时仅启动基础包，保留原配置供玩家在管理页修复。</summary>
    /// <param name="locale">加载的语言。</param>
    public void ReloadAllData(string locale)
    {
        CurrentLocale = locale;
        Files = new GodotDataFileProvider();
        var loader = new ModLoader(Files);
        ModLoadError = null;
        _preferences = [];
        try
        {
            if (File.Exists(ModSettingsPath))
            {
                var saved = JsonSerializer.Deserialize<List<ModPreference>>(File.ReadAllText(ModSettingsPath));
                if (saved == null || saved.Any(p => string.IsNullOrWhiteSpace(p?.Id)) ||
                    saved.DistinctBy(p => p.Id).Count() != saved.Count)
                    throw new InvalidDataException("Invalid mod settings.");
                _preferences = saved;
            }
            var data = loader.Load(Files.BaseDataVirtualPath, Files.GlobalizedModsPath, locale,
                _preferences, report: ReportManifestError);
            InstallData(data, data.Database.ValidateReferences());
        }
        catch (Exception ex)
        {
            ModLoadError = ex.Message;
            GD.PushWarning($"[Mods] Loading base package only: {ex.Message}");
            var data = loader.Load(Files.BaseDataVirtualPath, Files.GlobalizedModsPath, locale, baseOnly: true);
            InstallData(data, data.Database.ValidateReferences());
        }

        string savesDir = ProjectSettings.GlobalizePath("user://saves");
        Directory.CreateDirectory(savesDir);
        Saves = new SaveManager(savesDir);
        Journal = new JournalManager(savesDir);
        try
        {
            Journal.Load();
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Journal] Failed to load journal progress, resetting: {ex.Message}");
            Journal.Reset();
        }

        Rankings = new RankingsManager(savesDir);
        try
        {
            Rankings.Load();
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Rankings] Failed to load rankings data, resetting: {ex.Message}");
            Rankings.Reset();
        }
    }

    public void SetLocale(string locale)
    {
        CurrentLocale = locale;
        Data.Localization.SetLocale(locale);
        if (!string.Equals(Settings.Locale, locale, StringComparison.Ordinal))
        {
            Settings.Locale = locale;
            Settings.ApplyAndNotify();
        }
    }

    public string Text(string key, IReadOnlyDictionary<string, object?>? args = null) =>
        Data.Localization.T(key, args);

    public string BbCode(string key, IReadOnlyDictionary<string, object?>? args = null) =>
        Data.RichText.FormatToBbCode(Text(key, args));

    /// <summary>参数替换先于标签解析，外部路径、名称和消息需逐字显示并保留原有反斜杠。</summary>
    internal static string EscapeRichTextLiteral(string value) =>
        value.Replace("[", @"\[").Replace("]", @"\]").Replace("$", @"\$");

    public RichTextDocument ParseRichText(string source, object? args = null) =>
        Data.RichText.Parse(source, Data.Localization, args);

    /// <summary>在指定槽位开启一局新游戏并绑定 Permadeath 与自动换层存档。</summary>
    public GameSession StartNewGame(int slot, long? seed = null, string heroId = BaseActorIds.Warrior, string regionId = BaseRegionIds.Sewers, bool isDeveloperMode = false)
    {
        DisposeCurrentSession();
        long actualSeed = seed ?? DungeonSeed.RandomSeed();
        var session = new GameSession(Data, actualSeed, heroId, regionId,
            gameplayEvents: new GameplayEventBus(ex => GD.PushError($"[GameplayEventBus] Listener error: {ex}")),
            presentationEvents: new PresentationEventBus(ex => GD.PushError($"[PresentationEventBus] Listener error: {ex}")),
            isDeveloperMode: isDeveloperMode,
            sandbox: new ScriptSandboxOptions { StrictThrowOnError = false });
        AttachSessionLifecycle(session, slot, []);
        Saves.Save(slot, session, Data.LoadedMods);
        return session;
    }

    /// <summary>从指定槽位读取存档并恢复游戏会话。</summary>
    public SaveLoadResult LoadFromSlot(int slot)
    {
        var result = Saves.Load(slot, Data,
            gameplayEvents: new GameplayEventBus(ex => GD.PushError($"[GameplayEventBus] Listener error: {ex}")),
            presentationEvents: new PresentationEventBus(ex => GD.PushError($"[PresentationEventBus] Listener error: {ex}")),
            sandbox: new ScriptSandboxOptions { StrictThrowOnError = false });
        if (!result.Success || result.Session == null) return result;

        DisposeCurrentSession();
        AttachSessionLifecycle(result.Session, slot, result.Warnings);
        return result;
    }

    public bool SaveCurrentSlot()
    {
        if (CurrentSession == null || CurrentSlot is < 1 or > SaveConstants.MaxSlots) return false;
        if (CurrentSession.HasPendingWorldTurns) CurrentSession.CompletePendingWorldTurns();
        return Saves.Save(CurrentSlot, CurrentSession, Data.LoadedMods);
    }

    public void DisposeCurrentSession()
    {
        if (CurrentSession != null)
        {
            SaveJournalSafe();
            CurrentSession.Dispose();
            CurrentSession = null;
        }
        CurrentSlot = 0;
        PendingLoadWarnings = [];
    }

    public void SaveJournalSafe()
    {
        try
        {
            Journal.EvaluateBadges(Data.Database);
            Journal.Save();
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Journal] Failed to save journal progress: {ex.Message}");
        }
    }

    public void Dispose()
    {
        MobSprites.Clear();
        DisposeCurrentSession();
    }

    private void AttachSessionLifecycle(GameSession session, int slot, ImmutableList<SaveWarning> warnings)
    {
        CurrentSession = session;
        CurrentSlot = slot;
        PendingLoadWarnings = warnings;
        LastSubmittedRanking = null;
        bool rankingSubmitted = false;
        Saves.BindPermadeath(session, slot);

        RecordSessionSnapshotToJournal(session);

        session.GameplayEvents.Subscribe<ItemPickedUpEvent>(e =>
        {
            if (Data.Database.Items.TryGet(e.DefId, out var def)
                && !ItemDisplayHelper.IsHidden(def, def.Identified || session.IdentificationState.IsTypeIdentified(e.DefId)))
            {
                Journal.RecordItemSeen(e.DefId);
                SaveJournalSafe();
            }
        }, priority: EventPriority.Monitor);
        session.GameplayEvents.Subscribe<ItemIdentifiedEvent>(e =>
        {
            Journal.RecordItemSeen(e.DefId);
            SaveJournalSafe();
        }, priority: EventPriority.Monitor);
        session.GameplayEvents.Subscribe<ItemUsedEvent>(e =>
        {
            Journal.RecordItemUsed(e.DefId);
            SaveJournalSafe();
        }, priority: EventPriority.Monitor);
        session.GameplayEvents.Subscribe<EnchantmentTriggeredEvent>(e =>
        {
            Journal.RecordEnchantmentSeen(e.EnchantmentId);
            SaveJournalSafe();
        }, priority: EventPriority.Monitor);
        session.GameplayEvents.Subscribe<MobKilledEvent>(e =>
        {
            Journal.RecordMobKilled(e.MobDefId);
            SaveJournalSafe();
        }, priority: EventPriority.Monitor);
        session.GameplayEvents.Subscribe<AlchemyCraftedEvent>(e =>
        {
            Journal.RecordAlchemyCrafted(e.OutputCount);
            if (Data.Database.Items.TryGet(e.OutputItemId, out var def)
                && !ItemDisplayHelper.IsHidden(def, def.Identified || session.IdentificationState.IsTypeIdentified(e.OutputItemId)))
                Journal.RecordItemSeen(e.OutputItemId);
            SaveJournalSafe();
        }, priority: EventPriority.Monitor);
        session.GameplayEvents.Subscribe<FloorChangedEvent>(e =>
        {
            Journal.RecordDepthReached(e.Depth);
            SaveJournalSafe();
            if (session.State == SessionState.Playing && session.Hero.IsAlive)
                Saves.Save(slot, session, Data.LoadedMods);
        }, priority: EventPriority.Monitor);
        session.GameplayEvents.Subscribe<GameStateChangedEvent>(e =>
        {
            if (string.Equals(e.CurrentState, nameof(SessionState.Victory), StringComparison.Ordinal))
                Journal.RecordVictory();
            SaveJournalSafe();

            if (!rankingSubmitted &&
                (string.Equals(e.CurrentState, nameof(SessionState.Victory), StringComparison.Ordinal) ||
                 string.Equals(e.CurrentState, nameof(SessionState.GameOver), StringComparison.Ordinal)))
            {
                rankingSubmitted = true;
                try
                {
                    LastSubmittedRanking = Rankings.Submit(session, AppVersion, Journal.Progress.UnlockedBadges);
                }
                catch (Exception ex)
                {
                    GD.PushWarning($"[Rankings] Failed to submit run record: {ex.Message}");
                }
            }
        }, priority: EventPriority.Monitor);
    }

    private void RecordSessionSnapshotToJournal(GameSession session)
    {
        Journal.RecordDepthReached(session.Map.Depth);
        foreach (var item in session.Hero.Inventory.Items)
        {
            if (item.Def.IsDeveloper) continue;
            if (item.IsIdentified)
                Journal.RecordItemSeen(item.Def.Id);
            if (item.IsIdentified && !string.IsNullOrEmpty(item.EnchantmentId))
                Journal.RecordEnchantmentSeen(item.EnchantmentId);
        }
        foreach (var mob in session.Mobs)
            Journal.RecordMobSeen(mob.Def.Id);
        SaveJournalSafe();
    }
}
