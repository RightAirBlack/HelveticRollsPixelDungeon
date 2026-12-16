using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.Audio;

/// <summary>
/// 音频管理器：订阅核心层事件播放对应原版音效（SFX）与大区背景音乐（BGM），
/// 与 GameSettings 同步音乐/音效独立音量与静音状态，并支持音高微调与弹道到达时间轴同步延迟。
/// </summary>
public partial class AudioManager : Node
{
    private readonly Dictionary<string, AudioStream> _cache = new(StringComparer.Ordinal);
    private readonly List<AudioStreamPlayer> _sfxPool = [];
    private AudioStreamPlayer _bgmPlayer = null!;
    private string? _currentBgmId;

    private bool _bgmStartPending;
    private GameSession? _boundSession;
    private readonly List<IDisposable> _subscriptions = [];

    public static AudioManager Instance { get; private set; } = null!;
    private GameSettings? _settings;
    private float _musicGain;
    private float _sfxVolume01;
    private float _turnFlightAudioDelay;
    private int _sessionGeneration;

    /// <summary>数据包替换后重新解析正在播放的 ID，防止同名曲目仍引用旧包。</summary>
    internal void ReloadMusic()
    {
        if (_currentBgmId is not { } id) return;
        _currentBgmId = null;
        foreach (var path in _cache.Keys.Where(path => path.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)).ToArray())
            _cache.Remove(path);
        PlayBgm(id, _musicGain);
    }

    public override void _Ready()
    {
        Instance = this;
        _bgmPlayer = new AudioStreamPlayer
        {
            Name = "BgmPlayer",
            PlaybackType = AudioServer.PlaybackType.Stream,
            MaxPolyphony = 1
        };
        AddChild(_bgmPlayer);

        for (int i = 0; i < 8; i++)
        {
            var sfx = new AudioStreamPlayer { Name = $"SfxPlayer_{i}" };
            AddChild(sfx);
            _sfxPool.Add(sfx);
        }
    }

    /// <summary>菜单、存档和选角共享一首主题曲，场景往返时保留播放位置。</summary>
    public void PlayMenuMusic() => PlayBgm(BaseVisualIds.MenuTheme, 0.5f);

    /// <summary>静音时暂停已有曲目，静音期间切换的曲目在恢复音量后才开始播放。</summary>
    private void SyncVolumes()
    {
        if (_settings == null) return;
        float music = _settings.MusicMute ? 0f : Math.Clamp(_settings.MusicVolume / 10f, 0f, 1f);
        _sfxVolume01 = _settings.SfxMute ? 0f : Math.Clamp(_settings.SfxVolume / 10f, 0f, 1f);
        foreach (var player in _sfxPool)
            player.VolumeDb = _sfxVolume01 > 0 ? Mathf.LinearToDb(_sfxVolume01) : -80f;

        _bgmPlayer.VolumeDb = music > 0 ? Mathf.LinearToDb(music * _musicGain) : -80f;
        _bgmPlayer.StreamPaused = music <= 0;
        // 仅新曲目允许启动一次，调整音量和解除静音只改变现有播放状态。
        if (music > 0 && _bgmStartPending)
        {
            _bgmStartPending = false;
            _bgmPlayer.Play();
        }
    }

    /// <summary>首次请求才连接设置，避免常驻节点提前触发启动场景负责的数据初始化。</summary>
    private void PlayBgm(string? bgmId, float gain = 0.55f)
    {
        if (AudioServer.GetDriverName() == "Dummy") return;
        if (_settings == null)
        {
            _settings = GameApp.Instance.Settings;
            _settings.Changed += SyncVolumes;
        }

        if (_currentBgmId != bgmId)
        {
            // 先终止旧曲的循环并解绑，再装载新曲，同曲跨场景不经过这里。
            _bgmPlayer.Stop();
            _bgmPlayer.Stream = null;
            _currentBgmId = null;
            _bgmStartPending = false;

            var stream = bgmId != null && GameApp.Instance.Data.Database.Music.TryGet(bgmId, out var track)
                ? LoadAudio(track.Path) : null;
            if (stream == null)
            {
                if (!string.IsNullOrWhiteSpace(bgmId))
                    GD.PushWarning($"[Audio] Cannot load music: {bgmId}");
                return;
            }

            if (stream is AudioStreamOggVorbis ogg) ogg.Loop = true;
            _bgmPlayer.Stream = stream;
            _currentBgmId = bgmId;
            _musicGain = gain;
            _bgmStartPending = true;
            SyncVolumes();
        }
        if (OS.IsDebugBuild())
            GD.Print($"[Audio] {bgmId} position={_bgmPlayer.GetPlaybackPosition():F2}s paused={_bgmPlayer.StreamPaused}");
    }

    public void PlaySfx(string soundId, float pitchScale = 1f)
    {
        if (_sfxVolume01 <= 0.001f || string.IsNullOrWhiteSpace(soundId)) return;
        var stream = LoadAudio($"res://assets/sounds/{soundId}.mp3");
        if (stream == null) return;
        var player = _sfxPool.FirstOrDefault(p => !p.Playing) ?? _sfxPool[0];
        player.Stream = stream;
        player.PitchScale = Math.Clamp(pitchScale, 0.5f, 2.0f);
        player.VolumeDb = Mathf.LinearToDb(_sfxVolume01);
        player.Play();
    }

    public void PlaySfxDelayed(string soundId, float delaySec, float pitchScale = 1f)
    {
        if (delaySec <= 0.005f || GetTree() == null)
        {
            PlaySfx(soundId, pitchScale);
            return;
        }

        // 场景切换后常驻播放器仍有效，旧会话的弹道音效必须失效。
        int generation = _sessionGeneration;
        var timer = GetTree().CreateTimer(Math.Clamp(delaySec, 0.01f, 0.45f), processAlways: false);
        timer.Timeout += () =>
        {
            if (IsInstanceValid(this) && generation == _sessionGeneration)
                PlaySfx(soundId, pitchScale);
        };
    }

    public void BindSession(GameSession session)
    {
        UnbindSession();
        if (AudioServer.GetDriverName() == "Dummy") return;
        _boundSession = session;
        _turnFlightAudioDelay = 0f;
        UpdateBgmForFloor(session.Map.Depth);

        _subscriptions.Add(session.Events.Subscribe<TurnAdvancedEvent>(_ => _turnFlightAudioDelay = 0f));

        _subscriptions.Add(session.Events.Subscribe<ProjectileFiredEvent>(e =>
        {
            float dist = (float)Math.Sqrt((double)e.From.EuclideanDistanceSquared(e.To)) * 16f;
            float delay = e.Kind is "throw" or "throw_return"
                ? Math.Clamp(dist / 240f, 0.10f, 0.34f)
                : Math.Clamp(dist / 260f, 0.10f, 0.28f);
            if (e.Kind != "throw_return" && delay > _turnFlightAudioDelay)
                _turnFlightAudioDelay = delay;

            if (e.Kind is "throw" or "throw_return")
                PlaySfx("miss", pitchScale: 1.25f);
            else if (e.Kind == "gun")
                PlaySfx("blast");
            else
                PlaySfx("zap");
        }));

        _subscriptions.Add(session.Events.Subscribe<CombatEvent>(e =>
        {
            float delay = string.Equals(e.AttackKind, "melee", StringComparison.OrdinalIgnoreCase)
                ? 0f
                : _turnFlightAudioDelay;

            if (!e.Hit)
            {
                PlaySfxDelayed("miss", delay);
                return;
            }
            if (e.AttackKind is "wand" or "magic" or "fire" or "frost" or "lightning" or "light")
            {
                PlaySfxDelayed("hit_magic", delay);
                return;
            }
            if (e.SurpriseAttack && LoadAudio("res://assets/sounds/hit_strong.mp3") != null)
                PlaySfxDelayed("hit_strong", delay);
            else
                PlaySfxDelayed("hit", delay);
        }));

        _subscriptions.Add(session.Events.Subscribe<ItemVisualActionEvent>(e =>
        {
            if (!string.IsNullOrWhiteSpace(e.SoundId))
            {
                float delay = e.ActionKind == ItemActionKinds.Shatter ? _turnFlightAudioDelay : 0f;
                PlaySfxDelayed(e.SoundId, delay);
            }
        }));

        _subscriptions.Add(session.Events.Subscribe<DoorOpenedEvent>(e =>
        {
            if (session.Hero.FieldOfView.Contains(e.Position)) PlaySfx("door_open");
        }));
        _subscriptions.Add(session.Events.Subscribe<EntityMovedEvent>(e =>
        {
            if (e.EntityId != session.Hero.Id || e.StepTerrain is not {} terrain) return;
            if (terrain.IsWater())
                PlaySfx("water", (float)GD.RandRange(0.8, 1.25));
            else
                PlaySfx(terrain switch
                {
                    TerrainType.WoodenBridge or TerrainType.CellFloor => "sturdy",
                    TerrainType.HighGrass => "trample",
                    TerrainType.Grass => "grass",
                    _ => "step"
                }, (float)GD.RandRange(0.96, 1.05));
        }));
        _subscriptions.Add(session.Events.Subscribe<SecretsRevealedEvent>(_ =>
            PlaySfxDelayed("secret", _turnFlightAudioDelay)));
        _subscriptions.Add(session.Events.Subscribe<HeroFallingEvent>(_ => PlaySfx("falling")));
        _subscriptions.Add(session.Events.Subscribe<CellBlockChangedEvent>(e =>
        {
            if (e.Open) PlaySfx("door_open");
        }));
        _subscriptions.Add(session.Events.Subscribe<LockOpenedEvent>(e =>
        {
            if (e.PlayUnlockSound) PlaySfx("unlock");
        }));
        _subscriptions.Add(session.Events.Subscribe<MimicRevealedEvent>(_ => PlaySfx("mimic")));
        _subscriptions.Add(session.Events.Subscribe<TrapTriggeredEvent>(e =>
        {
            if (!session.Hero.FieldOfView.Contains(e.Position)) return;
            PlaySfx("trap");
            switch (session.Map.TrapAt(e.Position))
            {
                case RoomTrap.Chilling: PlaySfx("shatter"); break;
                case RoomTrap.Shocking: PlaySfx("lightning"); break;
                case RoomTrap.Burning: PlaySfx("burning"); break;
                case RoomTrap.Toxic or RoomTrap.Confusion: PlaySfx("gas"); break;
                case RoomTrap.Geyser: PlaySfx("gas", 0.75f); break;
                case RoomTrap.Alarm: PlaySfx("alert"); break;
                case RoomTrap.Teleport or RoomTrap.Gateway: PlaySfx("teleport"); break;
                case RoomTrap.Flock: PlaySfx("puff"); PlaySfx("sheep"); break;
                case RoomTrap.PoisonDart or RoomTrap.WornDart or null: PlaySfx("hit", (float)GD.RandRange(0.8, 1.25)); break;
            }
        }));
        _subscriptions.Add(session.Events.Subscribe<LightningArcsEvent>(_ => PlaySfx("lightning")));
        _subscriptions.Add(session.Events.Subscribe<ExplosionVisualEvent>(_ => PlaySfxDelayed("blast", _turnFlightAudioDelay)));
        _subscriptions.Add(session.Events.Subscribe<ChainsVisualEvent>(_ => PlaySfx("chains")));
        _subscriptions.Add(session.Events.Subscribe<ConeVisualEvent>(e =>
        {
            string sfx = e.ConeKind switch
            {
                "fireblast" or "dragons_breath" => "burning",
                "regrowth" => "plant",
                "scan" => "scan",
                "blunderbuss" => "blast",
                _ => "zap"
            };
            PlaySfx(sfx);
        }));

        _subscriptions.Add(session.Events.Subscribe<ItemPickedUpEvent>(e =>
        {
            if (e.DefId == BaseItemIds.Gold) PlaySfx("gold");
            else if (e.DefId == BaseItemIds.Dewdrop) PlaySfx("dewdrop");
            else PlaySfx("item");
        }));

        _subscriptions.Add(session.Events.Subscribe<LevelUpEvent>(_ => PlaySfx("levelup")));
        _subscriptions.Add(session.Events.Subscribe<FloorChangedEvent>(e =>
        {
            if (e.Descending && e.Depth == session.RunStats.DeepestFloor) PlaySfx("descend");
            UpdateBgmForFloor(e.Depth);
        }));
        _subscriptions.Add(session.Events.Subscribe<BossChargeEvent>(_ => PlaySfx("chargeup")));
        _subscriptions.Add(session.Events.Subscribe<GameStateChangedEvent>(e =>
        {
            if (e.CurrentState == nameof(SessionState.GameOver)) PlaySfx("death");
            else if (e.CurrentState == nameof(SessionState.Victory)) PlaySfx("badge");
        }));
    }

    public void UnbindSession()
    {
        _sessionGeneration++;
        foreach (var player in _sfxPool)
            if (IsInstanceValid(player)) player.Stop();
        foreach (var sub in _subscriptions) sub.Dispose();
        _subscriptions.Clear();
        _boundSession = null;
        _turnFlightAudioDelay = 0f;
    }

    public override void _ExitTree()
    {
        if (_settings != null) _settings.Changed -= SyncVolumes;
        Instance = null!;
        UnbindSession();
    }

    private void UpdateBgmForFloor(int depth)
    {
        if (_boundSession == null) return;
        string? bgm = _boundSession.Region.BgmId;
        if (depth == _boundSession.Region.BossDepth
            && _boundSession.Region.Extra.TryGetValue(RegionKeys.BossBgmId, out var bossBgm))
            bgm = bossBgm.GetString();
        PlayBgm(bgm);
    }

    private AudioStream? LoadAudio(string resPath)
    {
        if (_cache.TryGetValue(resPath, out var cached)) return cached;
        AudioStream? loaded;
        if (resPath.StartsWith("user://", StringComparison.OrdinalIgnoreCase))
        {
            string resolved = GameApp.Instance.Files?.ResolvePhysicalPath(resPath)
                ?? ProjectSettings.GlobalizePath(resPath);
            loaded = File.Exists(resolved) ? AudioStreamOggVorbis.LoadFromFile(resolved) : null;
        }
        else
            loaded = ResourceLoader.Exists(resPath) ? ResourceLoader.Load<AudioStream>(resPath) : null;
        if (loaded != null) _cache[resPath] = loaded;
        return loaded;
    }
}
