using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.Rendering.Effects;

namespace HelveticRollsPixelDungeon.Audio;

/// <summary>
/// 音频管理器：维护 Music/Sfx 独立音频总线、双播放器 BGM 交叉淡入淡出与多曲轮播、
/// 基于 SoundDef 的动态 SFX 并发池（变体/随机音高/冷却/抢占），并响应核心层事件与脚本音频指令。
/// </summary>
public partial class AudioManager : Node
{
    private const string MasterBusName = "Master";
    private const string MusicBusName = "Music";
    private const string SfxBusName = "Sfx";
    private const int InitialSfxPoolSize = 12;
    private const int MaxSfxPoolSize = 24;
    private const float SilenceDb = -80f;

    private sealed class SfxSlot
    {
        public required AudioStreamPlayer Player { get; init; }
        public string? SoundId { get; set; }
        public int Priority { get; set; }
        public ulong StartedMs { get; set; }
    }

    private readonly Dictionary<string, AudioStream> _cache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ulong> _lastPlayedMs = new(StringComparer.Ordinal);
    private readonly List<SfxSlot> _sfxPool = [];
    private readonly List<IDisposable> _subscriptions = [];

    private AudioStreamPlayer _bgmPrimary = null!;
    private AudioStreamPlayer _bgmSecondary = null!;
    private AudioStreamPlayer _bgmActive = null!;
    private AudioStreamPlayer _bgmOutgoing = null!;

    private int _musicBusIndex = -1;
    private int _sfxBusIndex = -1;
    private bool _settingsBound;
    private GameSettings? _settings;
    private bool _musicMutedOrZero;

    // 基础 BGM（菜单/大区/Boss）与临时覆盖层分离，支持脚本切曲或静音后恢复。
    private string? _baseBgmId;
    private bool _overrideActive;
    private string? _overrideBgmId;
    private float _overrideVolumeScale = 1f;
    private bool? _overrideLoop;

    // 当前正在播放或待启动的 BGM 轨组状态。
    private string? _activeMusicId;
    private MusicDef? _activeMusicDef;
    private IReadOnlyList<string> _activeTracks = [];
    private int _activeTrackIndex = -1;
    private float _activeVolumeScale = 1f;
    private bool _activeLoop = true;
    private bool _bgmStartPending;

    // 双播放器交叉淡入淡出状态：增益在 [0, 1] 间线性插值，最终乘以 MusicDef.Volume * VolumeScale。
    private float _activeFadeGain = 1f;
    private float _activeFadeTarget = 1f;
    private float _activeFadeDuration;
    private float _outgoingFadeGain;
    private float _outgoingFadeDuration;
    private float _outgoingBaseGain = 0.55f;

    private GameSession? _boundSession;
    private float _turnFlightAudioDelay;
    private int _sessionGeneration;

    public static AudioManager Instance { get; private set; } = null!;

    public override void _Ready()
    {
        Instance = this;
        ProcessMode = ProcessModeEnum.Always;
        EnsureAudioBuses();

        _bgmPrimary = CreateBgmPlayer("BgmPrimary");
        _bgmSecondary = CreateBgmPlayer("BgmSecondary");
        _bgmActive = _bgmPrimary;
        _bgmOutgoing = _bgmSecondary;

        for (int i = 0; i < InitialSfxPoolSize; i++)
            _sfxPool.Add(CreateSfxSlot(i));
    }

    public override void _Process(double delta)
    {
        if (_musicMutedOrZero) return;
        float dt = (float)delta;
        if (dt <= 0f) return;

        if (_activeFadeGain != _activeFadeTarget)
        {
            if (_activeFadeDuration <= 0.001f)
                _activeFadeGain = _activeFadeTarget;
            else
                _activeFadeGain = Mathf.MoveToward(_activeFadeGain, _activeFadeTarget, dt / _activeFadeDuration);
            ApplyPlayerGain(_bgmActive, EffectiveActiveGain());
        }

        if (_outgoingFadeGain > 0f)
        {
            if (_outgoingFadeDuration <= 0.001f)
                _outgoingFadeGain = 0f;
            else
                _outgoingFadeGain = Mathf.MoveToward(_outgoingFadeGain, 0f, dt / _outgoingFadeDuration);

            if (_outgoingFadeGain <= 0.0001f)
                StopBgmPlayer(_bgmOutgoing);
            else
                ApplyPlayerGain(_bgmOutgoing, _outgoingBaseGain * _outgoingFadeGain);
        }
    }

    public override void _ExitTree()
    {
        if (_settings != null) _settings.Changed -= SyncVolumes;
        Instance = null!;
        UnbindSession();
    }

    /// <summary>数据包热重载后清空音频缓存并按最新定义刷新当前播放中的 BGM。</summary>
    internal void ReloadAudio()
    {
        _cache.Clear();
        _lastPlayedMs.Clear();
        string? targetId = _overrideActive ? _overrideBgmId : _baseBgmId;
        _activeMusicId = null;
        _activeMusicDef = null;
        _activeTracks = [];
        _activeTrackIndex = -1;

        if (targetId == null) return;
        if (_overrideActive)
            ApplyMusicTarget(targetId, _overrideVolumeScale, 0f, _overrideLoop, forceRestart: true);
        else
            ApplyMusicTarget(targetId, 1f, 0f, null, forceRestart: true);
    }

    /// <summary>菜单、存档与选角界面共享主题曲组，往返时不重头打断正在播放的曲目。</summary>
    public void PlayMenuMusic()
    {
        ClearOverrideState();
        _baseBgmId = BaseMusicIds.MenuTheme;
        ApplyMusicTarget(BaseMusicIds.MenuTheme, 1f, null, null, forceRestart: false);
    }

    /// <summary>临时覆盖当前背景音乐（通常由脚本或剧情触发），可通过 RestoreBaseMusic 恢复。</summary>
    public void PlayMusicOverride(string musicId, float volumeScale = 1f, float? fadeSec = null, bool? loopOverride = null)
    {
        _overrideActive = true;
        _overrideBgmId = musicId;
        _overrideVolumeScale = volumeScale;
        _overrideLoop = loopOverride;
        ApplyMusicTarget(musicId, volumeScale, fadeSec, loopOverride, forceRestart: false);
    }

    /// <summary>临时淡出停止当前背景音乐（进入覆盖静音状态）。</summary>
    public void StopMusicOverride(float? fadeSec = null)
    {
        _overrideActive = true;
        _overrideBgmId = null;
        _overrideVolumeScale = 1f;
        _overrideLoop = null;
        FadeOutActiveMusic(fadeSec ?? _activeMusicDef?.FadeDuration ?? 0.6f);
    }

    /// <summary>清除临时音乐覆盖，恢复菜单主题或当前楼层对应的背景音乐。</summary>
    public void RestoreBaseMusic(float? fadeSec = null)
    {
        if (!_overrideActive) return;
        ClearOverrideState();
        if (_baseBgmId is null)
        {
            FadeOutActiveMusic(fadeSec ?? 0.6f);
            return;
        }
        ApplyMusicTarget(_baseBgmId, 1f, fadeSec, null, forceRestart: false);
    }

    /// <summary>按 SoundDef ID 播放音效；省略 pitchScale 时自动使用定义中的随机音高区间。</summary>
    public void PlaySfx(string soundId, float volumeScale = 1f, float? pitchScale = null, float delaySec = 0f)
    {
        if (delaySec > 0.005f)
        {
            ScheduleSfx(soundId, delaySec, volumeScale, pitchScale, null);
            return;
        }
        PlaySfxImmediate(soundId, volumeScale, pitchScale);
    }

    /// <summary>按延迟时间播放音效（用于匹配弹道或投掷物飞行时间轴）。</summary>
    public void PlaySfxDelayed(string soundId, float delaySec, float pitchScale = 1f, float volumeScale = 1f) =>
        PlaySfx(soundId, volumeScale, pitchScale, delaySec);

    /// <summary>带地图位置门控的音效播放：仅在无绑定会话或目标位于英雄视野内时播放。</summary>
    public void PlaySfxAt(string soundId, GridPoint position, float volumeScale = 1f, float? pitchScale = null, float delaySec = 0f)
    {
        if (_boundSession != null && !_boundSession.Hero.FieldOfView.Contains(position)) return;
        if (delaySec > 0.005f)
        {
            ScheduleSfx(soundId, delaySec, volumeScale, pitchScale, position);
            return;
        }
        PlaySfxImmediate(soundId, volumeScale, pitchScale);
    }

    public void BindSession(GameSession session)
    {
        UnbindSession();
        if (AudioServer.GetDriverName() == "Dummy") return;
        _boundSession = session;
        _turnFlightAudioDelay = 0f;
        UpdateBgmForFloor(session.Map.Depth);

        _subscriptions.Add(session.GameplayEvents.Subscribe<TurnAdvancedEvent>(_ => _turnFlightAudioDelay = 0f, priority: EventPriority.Presentation));

        _subscriptions.Add(session.PresentationEvents.Subscribe<PlaySoundEvent>(e =>
        {
            if (e.Position is { } pos)
                PlaySfxAt(e.SoundId, pos, e.VolumeScale, e.PitchScale, e.DelaySec);
            else
                PlaySfx(e.SoundId, e.VolumeScale, e.PitchScale, e.DelaySec);
        }));
        _subscriptions.Add(session.PresentationEvents.Subscribe<PlayMusicEvent>(e =>
            PlayMusicOverride(e.MusicId, e.VolumeScale, e.FadeSec, e.Loop)));
        _subscriptions.Add(session.PresentationEvents.Subscribe<StopMusicEvent>(e =>
            StopMusicOverride(e.FadeSec)));
        _subscriptions.Add(session.PresentationEvents.Subscribe<RestoreMusicEvent>(e =>
            RestoreBaseMusic(e.FadeSec)));

        _subscriptions.Add(session.PresentationEvents.Subscribe<ProjectileFiredEvent>(e =>
        {
            float dist = (float)Math.Sqrt((double)e.From.EuclideanDistanceSquared(e.To)) * 16f;
            bool isMissile = e.Kind is ProjectileKinds.Throw or ProjectileKinds.ThrowReturn or ProjectileKinds.TrapDart;
            float delay = isMissile
                ? VanillaFxFactory.CalculateMissileDuration(dist, e.Visual?.SpeedScale ?? 1f)
                : Math.Clamp(dist / 260f, 0.10f, 0.28f);

            if (e.Kind == ProjectileKinds.TrapDart)
            {
                float totalDelay = _turnFlightAudioDelay + delay;
                if (totalDelay > _turnFlightAudioDelay)
                    _turnFlightAudioDelay = totalDelay;
                if (session.Hero.FieldOfView.Contains(e.From) || session.Hero.FieldOfView.Contains(e.To))
                    PlaySfxDelayed(BaseSoundIds.Hit, totalDelay, pitchScale: (float)GD.RandRange(0.8, 1.25));
                return;
            }

            if (delay > _turnFlightAudioDelay)
                _turnFlightAudioDelay = delay;

            if (e.Kind == ProjectileKinds.Throw)
                PlaySfx(BaseSoundIds.Miss, pitchScale: 1.25f);
            else if (e.Kind == ProjectileKinds.ThrowReturn)
            {
                if (session.Hero.FieldOfView.Contains(e.From) || session.Hero.FieldOfView.Contains(e.To))
                    PlaySfx(BaseSoundIds.Miss, pitchScale: 1.25f);
            }
            else if (e.Kind == ProjectileKinds.Gun)
                PlaySfx(BaseSoundIds.Blast);
            else
                PlaySfx(BaseSoundIds.Zap);
        }));

        _subscriptions.Add(session.GameplayEvents.Subscribe<CombatEvent>(e =>
        {
            float delay = string.Equals(e.AttackKind, "melee", StringComparison.OrdinalIgnoreCase)
                ? 0f
                : _turnFlightAudioDelay;

            if (!e.Hit)
            {
                PlaySfxDelayed(BaseSoundIds.Miss, delay);
                return;
            }
            if (e.AttackKind is "wand" or AttackKinds.Magic or "fire" or "frost" or AttackKinds.Lightning or "light")
            {
                PlaySfxDelayed(BaseSoundIds.HitMagic, delay);
                return;
            }
            if (e.SurpriseAttack && GameApp.Instance.Data.Database.Sounds.TryGet(BaseSoundIds.HitStrong, out _))
                PlaySfxDelayed(BaseSoundIds.HitStrong, delay);
            else
                PlaySfxDelayed(BaseSoundIds.Hit, delay);
        }, priority: EventPriority.Presentation));

        _subscriptions.Add(session.PresentationEvents.Subscribe<ItemVisualActionEvent>(e =>
        {
            if (!string.IsNullOrWhiteSpace(e.SoundId))
            {
                float delay = e.ActionKind == ItemActionKinds.Shatter ? _turnFlightAudioDelay : 0f;
                PlaySfxDelayed(e.SoundId, delay);
            }
        }));

        _subscriptions.Add(session.GameplayEvents.Subscribe<DoorOpenedEvent>(e =>
            PlaySfxAt(BaseSoundIds.DoorOpen, e.Position), priority: EventPriority.Presentation));

        _subscriptions.Add(session.GameplayEvents.Subscribe<MoveEvent>(e =>
        {
            if (e.EntityId != session.Hero.Id || e.StepTerrain is not { } terrain) return;
            if (terrain.IsWater())
            {
                PlaySfx(BaseSoundIds.Water);
                return;
            }
            string soundId = terrain switch
            {
                TerrainType.WoodenBridge or TerrainType.CellFloor => BaseSoundIds.Sturdy,
                TerrainType.HighGrass => BaseSoundIds.Trample,
                TerrainType.Grass => BaseSoundIds.Grass,
                _ => BaseSoundIds.Step
            };
            PlaySfx(soundId);
        }, priority: EventPriority.Presentation));

        _subscriptions.Add(session.GameplayEvents.Subscribe<SecretsRevealedEvent>(_ =>
            PlaySfxDelayed(BaseSoundIds.Secret, _turnFlightAudioDelay), priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<HeroFallingEvent>(_ => PlaySfx(BaseSoundIds.Falling), priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<CellBlockChangedEvent>(e =>
        {
            if (e.Open) PlaySfx(BaseSoundIds.DoorOpen);
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<LockOpenedEvent>(e =>
        {
            if (e.PlayUnlockSound) PlaySfx(BaseSoundIds.Unlock);
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<MimicRevealedEvent>(_ => PlaySfx(BaseSoundIds.Mimic), priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<TrapTriggeredEvent>(e =>
        {
            if (!session.Hero.FieldOfView.Contains(e.Position)) return;
            float triggerDelay = _turnFlightAudioDelay;
            PlaySfxDelayed(BaseSoundIds.Trap, triggerDelay);
            if (!session.Database.Traps.TryGet(e.TrapId, out var def)) return;
            if (def.SoundId is { } soundId)
            {
                float pitch = def.SoundPitch ?? (soundId == BaseSoundIds.Hit ? (float)GD.RandRange(0.8, 1.25) : 1f);
                PlaySfxDelayed(soundId, triggerDelay, pitchScale: pitch);
            }
            if (def.SecondarySoundId is { } secondarySoundId)
                PlaySfxDelayed(secondarySoundId, triggerDelay);
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(session.PresentationEvents.Subscribe<LightningArcsEvent>(_ =>
            PlaySfxDelayed(BaseSoundIds.Lightning, _turnFlightAudioDelay)));
        _subscriptions.Add(session.PresentationEvents.Subscribe<ExplosionVisualEvent>(_ => PlaySfxDelayed(BaseSoundIds.Blast, _turnFlightAudioDelay)));
        _subscriptions.Add(session.PresentationEvents.Subscribe<ChainsVisualEvent>(_ => PlaySfx(BaseSoundIds.Chains)));
        _subscriptions.Add(session.PresentationEvents.Subscribe<ConeVisualEvent>(e =>
        {
            string sfx = e.ConeKind switch
            {
                "fireblast" or "dragons_breath" => BaseSoundIds.Burning,
                "regrowth" => BaseSoundIds.Plant,
                "scan" => BaseSoundIds.Scan,
                "blunderbuss" => BaseSoundIds.Blast,
                _ => BaseSoundIds.Zap
            };
            PlaySfx(sfx);
        }));

        _subscriptions.Add(session.GameplayEvents.Subscribe<ItemPickedUpEvent>(e =>
        {
            if (e.DefId == BaseItemIds.Gold) PlaySfx(BaseSoundIds.Gold);
            else if (e.DefId == BaseItemIds.Dewdrop) PlaySfx(BaseSoundIds.Dewdrop);
            else PlaySfx(BaseSoundIds.Item);
        }, priority: EventPriority.Presentation));

        _subscriptions.Add(session.GameplayEvents.Subscribe<LevelUpEvent>(_ => PlaySfx(BaseSoundIds.Levelup), priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<FloorChangedEvent>(e =>
        {
            if (e.Descending && e.Depth == session.RunStats.DeepestFloor) PlaySfx(BaseSoundIds.Descend);
            ClearOverrideState();
            UpdateBgmForFloor(e.Depth);
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<BossChargeEvent>(_ => PlaySfx(BaseSoundIds.Chargeup), priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<GameStateChangedEvent>(e =>
        {
            if (e.CurrentState == nameof(SessionState.GameOver)) PlaySfx(BaseSoundIds.Death);
            else if (e.CurrentState == nameof(SessionState.Victory)) PlaySfx(BaseSoundIds.Badge);
        }, priority: EventPriority.Presentation));
    }

    public void UnbindSession()
    {
        _sessionGeneration++;
        ClearOverrideState();
        foreach (var slot in _sfxPool)
        {
            if (IsInstanceValid(slot.Player)) slot.Player.Stop();
            slot.SoundId = null;
        }
        foreach (var sub in _subscriptions) sub.Dispose();
        _subscriptions.Clear();
        _boundSession = null;
        _turnFlightAudioDelay = 0f;
    }

    private void EnsureAudioBuses()
    {
        _musicBusIndex = EnsureChildBus(MusicBusName);
        _sfxBusIndex = EnsureChildBus(SfxBusName);
    }

    private static int EnsureChildBus(string busName)
    {
        int idx = AudioServer.GetBusIndex(busName);
        if (idx == -1)
        {
            idx = AudioServer.BusCount;
            AudioServer.AddBus(idx);
            AudioServer.SetBusName(idx, busName);
        }
        AudioServer.SetBusSend(idx, MasterBusName);
        return idx;
    }

    private AudioStreamPlayer CreateBgmPlayer(string name)
    {
        var player = new AudioStreamPlayer
        {
            Name = name,
            Bus = MusicBusName,
            PlaybackType = AudioServer.PlaybackType.Stream,
            MaxPolyphony = 1,
            VolumeDb = SilenceDb
        };
        player.Finished += () => OnBgmTrackFinished(player);
        AddChild(player);
        return player;
    }

    private SfxSlot CreateSfxSlot(int index)
    {
        var player = new AudioStreamPlayer
        {
            Name = $"SfxPlayer_{index}",
            Bus = SfxBusName
        };
        AddChild(player);
        return new SfxSlot { Player = player };
    }

    /// <summary>首次请求音频时绑定设置，避免常驻 Autoload 节点早于启动场景初始化 GameApp。</summary>
    private void EnsureSettingsBound()
    {
        if (_settingsBound) return;
        _settingsBound = true;
        _settings = GameApp.Instance.Settings;
        _settings.Changed += SyncVolumes;
        SyncVolumes();
    }

    private void SyncVolumes()
    {
        if (_settings == null) return;
        float music = _settings.MusicMute ? 0f : Math.Clamp(_settings.MusicVolume / 10f, 0f, 1f);
        float sfx = _settings.SfxMute ? 0f : Math.Clamp(_settings.SfxVolume / 10f, 0f, 1f);
        _musicMutedOrZero = music <= 0.0001f;

        if (_musicBusIndex >= 0)
        {
            AudioServer.SetBusMute(_musicBusIndex, _musicMutedOrZero);
            AudioServer.SetBusVolumeDb(_musicBusIndex, _musicMutedOrZero ? SilenceDb : Mathf.LinearToDb(music));
        }
        if (_sfxBusIndex >= 0)
        {
            bool sfxMuted = sfx <= 0.0001f;
            AudioServer.SetBusMute(_sfxBusIndex, sfxMuted);
            AudioServer.SetBusVolumeDb(_sfxBusIndex, sfxMuted ? SilenceDb : Mathf.LinearToDb(sfx));
        }

        if (_musicMutedOrZero)
        {
            if (_bgmActive.Stream != null) _bgmActive.StreamPaused = true;
            if (_bgmOutgoing.Playing) StopBgmPlayer(_bgmOutgoing);
            _outgoingFadeGain = 0f;
            return;
        }

        if (_bgmActive.Stream != null)
        {
            _bgmActive.StreamPaused = false;
            ApplyPlayerGain(_bgmActive, EffectiveActiveGain());
            if (_bgmStartPending)
            {
                _bgmStartPending = false;
                _bgmActive.Play();
            }
        }
    }

    private void UpdateBgmForFloor(int depth)
    {
        if (_boundSession == null) return;
        string? bgm = _boundSession.Region.BgmId;
        if (depth == _boundSession.Region.BossDepth
            && _boundSession.Region.Extra.TryGetValue(RegionKeys.BossBgmId, out var bossBgm))
            bgm = bossBgm.GetString();
        _baseBgmId = bgm;
        if (!_overrideActive)
            ApplyMusicTarget(bgm, 1f, null, null, forceRestart: false);
    }

    private void ClearOverrideState()
    {
        _overrideActive = false;
        _overrideBgmId = null;
        _overrideVolumeScale = 1f;
        _overrideLoop = null;
    }

    private void ApplyMusicTarget(string? bgmId, float volumeScale, float? fadeSec, bool? loopOverride, bool forceRestart)
    {
        if (AudioServer.GetDriverName() == "Dummy") return;
        EnsureSettingsBound();

        if (string.IsNullOrWhiteSpace(bgmId))
        {
            FadeOutActiveMusic(fadeSec ?? 0.6f);
            return;
        }

        if (!GameApp.Instance.Data.Database.Music.TryGet(bgmId, out var def))
        {
            GD.PushWarning($"[Audio] Unknown music definition: {bgmId}");
            return;
        }

        var tracks = def.ResolveTracks();
        if (tracks.Count == 0)
        {
            GD.PushWarning($"[Audio] Music definition has no tracks: {bgmId}");
            return;
        }

        bool effectiveLoop = loopOverride ?? def.Loop;
        float clampedScale = Math.Clamp(volumeScale, 0.01f, 2f);
        float fade = Math.Clamp(fadeSec ?? def.FadeDuration, 0f, 10f);

        // 同曲且目标状态未变时不重启（菜单往返或切层留用同一大区轮播组）。
        if (!forceRestart
            && _activeMusicId == bgmId
            && (_bgmActive.Playing || _bgmStartPending))
        {
            _activeVolumeScale = clampedScale;
            _activeLoop = effectiveLoop;
            if (_activeTracks.Count == 1 && _bgmActive.Stream != null)
                SetStreamLoop(_bgmActive.Stream, effectiveLoop);
            _activeFadeTarget = 1f;
            _activeFadeDuration = fade;
            if (!_musicMutedOrZero && fade <= 0.001f)
            {
                _activeFadeGain = 1f;
                ApplyPlayerGain(_bgmActive, EffectiveActiveGain());
            }
            return;
        }

        int nextIndex = PickInitialTrackIndex(tracks, def.Shuffle);
        var stream = LoadAudio(tracks[nextIndex]);
        if (stream == null)
        {
            GD.PushWarning($"[Audio] Cannot load music track: {tracks[nextIndex]} ({bgmId})");
            return;
        }

        // 先把当前活跃轨切为淡出轨，再在新活跃轨上淡入。
        bool hasOutgoing = _bgmActive.Stream != null && (_bgmActive.Playing || _bgmActive.StreamPaused);
        if (hasOutgoing && !_musicMutedOrZero && fade > 0.001f)
        {
            StopBgmPlayer(_bgmOutgoing);
            (_bgmActive, _bgmOutgoing) = (_bgmOutgoing, _bgmActive);
            _outgoingBaseGain = EffectiveActiveGain();
            _outgoingFadeGain = 1f;
            _outgoingFadeDuration = fade;
        }
        else
        {
            StopBgmPlayer(_bgmActive);
            StopBgmPlayer(_bgmOutgoing);
            _outgoingFadeGain = 0f;
        }

        _activeMusicId = bgmId;
        _activeMusicDef = def;
        _activeTracks = tracks;
        _activeTrackIndex = nextIndex;
        _activeVolumeScale = clampedScale;
        _activeLoop = effectiveLoop;

        var instanceStream = CloneStreamWithLoop(stream, tracks.Count == 1 && effectiveLoop);
        _bgmActive.Stream = instanceStream;
        _bgmActive.StreamPaused = _musicMutedOrZero;
        _activeFadeTarget = 1f;
        _activeFadeDuration = fade;
        _activeFadeGain = !_musicMutedOrZero && fade > 0.001f ? 0f : 1f;
        ApplyPlayerGain(_bgmActive, EffectiveActiveGain());

        if (_musicMutedOrZero)
        {
            _bgmStartPending = true;
        }
        else
        {
            _bgmStartPending = false;
            _bgmActive.Play();
        }
    }

    private void FadeOutActiveMusic(float fadeSec)
    {
        float fade = Math.Clamp(fadeSec, 0f, 10f);
        if (_bgmActive.Stream != null && (_bgmActive.Playing || _bgmActive.StreamPaused)
            && !_musicMutedOrZero && fade > 0.001f)
        {
            StopBgmPlayer(_bgmOutgoing);
            (_bgmActive, _bgmOutgoing) = (_bgmOutgoing, _bgmActive);
            _outgoingBaseGain = EffectiveActiveGain();
            _outgoingFadeGain = 1f;
            _outgoingFadeDuration = fade;
        }
        else
        {
            StopBgmPlayer(_bgmActive);
            StopBgmPlayer(_bgmOutgoing);
            _outgoingFadeGain = 0f;
        }

        _activeMusicId = null;
        _activeMusicDef = null;
        _activeTracks = [];
        _activeTrackIndex = -1;
        _bgmStartPending = false;
    }

    private void OnBgmTrackFinished(AudioStreamPlayer player)
    {
        if (player != _bgmActive || _activeMusicDef == null || _activeTracks.Count <= 1) return;

        int nextIndex;
        if (_activeMusicDef.Shuffle)
        {
            // 多曲随机轮播尽量不连续重复同一首。
            nextIndex = (int)GD.RandRange(0, _activeTracks.Count - 1);
            if (_activeTracks.Count > 1 && nextIndex == _activeTrackIndex)
                nextIndex = (nextIndex + 1) % _activeTracks.Count;
        }
        else
        {
            nextIndex = _activeTrackIndex + 1;
            if (nextIndex >= _activeTracks.Count)
            {
                if (!_activeLoop)
                {
                    StopBgmPlayer(_bgmActive);
                    _activeMusicId = null;
                    _activeMusicDef = null;
                    _activeTracks = [];
                    _activeTrackIndex = -1;
                    return;
                }
                nextIndex = 0;
            }
        }

        var nextStream = LoadAudio(_activeTracks[nextIndex]);
        if (nextStream == null)
        {
            GD.PushWarning($"[Audio] Cannot load next music track: {_activeTracks[nextIndex]}");
            return;
        }

        _activeTrackIndex = nextIndex;
        _bgmActive.Stream = CloneStreamWithLoop(nextStream, loop: false);
        ApplyPlayerGain(_bgmActive, EffectiveActiveGain());
        if (!_musicMutedOrZero)
            _bgmActive.Play();
        else
            _bgmStartPending = true;
    }

    private void ScheduleSfx(string soundId, float delaySec, float volumeScale, float? pitchScale, GridPoint? position)
    {
        if (GetTree() == null)
        {
            if (position is { } p) PlaySfxAt(soundId, p, volumeScale, pitchScale);
            else PlaySfxImmediate(soundId, volumeScale, pitchScale);
            return;
        }

        // 场景或会话切换后，旧会话尚未触发的延迟音效必须作废。
        int generation = _sessionGeneration;
        var timer = GetTree().CreateTimer(Math.Clamp(delaySec, 0.01f, 2.0f), processAlways: false);
        timer.Timeout += () =>
        {
            if (!IsInstanceValid(this) || generation != _sessionGeneration) return;
            if (position is { } p && _boundSession != null && !_boundSession.Hero.FieldOfView.Contains(p)) return;
            PlaySfxImmediate(soundId, volumeScale, pitchScale);
        };
    }

    private void PlaySfxImmediate(string soundId, float volumeScale, float? pitchScale)
    {
        if (AudioServer.GetDriverName() == "Dummy" || string.IsNullOrWhiteSpace(soundId)) return;
        EnsureSettingsBound();
        if (_sfxBusIndex >= 0 && AudioServer.IsBusMute(_sfxBusIndex)) return;

        if (!GameApp.Instance.Data.Database.Sounds.TryGet(soundId, out var def))
        {
            GD.PushWarning($"[Audio] Unknown sound definition: {soundId}");
            return;
        }

        ulong nowMs = Time.GetTicksMsec();
        if (def.Cooldown > 0f && _lastPlayedMs.TryGetValue(soundId, out ulong lastMs))
        {
            if ((nowMs - lastMs) < (ulong)(def.Cooldown * 1000f)) return;
        }

        var clips = def.ResolveClips();
        if (clips.Count == 0) return;
        string clipPath = clips.Count == 1 ? clips[0] : clips[(int)GD.RandRange(0, clips.Count - 1)];
        var stream = LoadAudio(clipPath);
        if (stream == null)
        {
            GD.PushWarning($"[Audio] Cannot load sound clip: {clipPath} ({soundId})");
            return;
        }

        var slot = AcquireSfxSlot(soundId, def);
        float pitch = pitchScale ?? (Math.Abs(def.PitchMax - def.PitchMin) < 0.0001f
            ? def.PitchMin
            : (float)GD.RandRange(def.PitchMin, def.PitchMax));
        float gain = Math.Clamp(def.Volume * volumeScale, 0.0001f, 2.0f);

        slot.SoundId = soundId;
        slot.Priority = def.Priority;
        slot.StartedMs = nowMs;
        slot.Player.Stream = stream;
        slot.Player.PitchScale = Math.Clamp(pitch, 0.5f, 2.0f);
        slot.Player.VolumeDb = Mathf.LinearToDb(gain);
        slot.Player.Play();
        _lastPlayedMs[soundId] = nowMs;
    }

    private SfxSlot AcquireSfxSlot(string soundId, SoundDef def)
    {
        // 同 ID 并发达上限时，抢占同 ID 中最早触发的通道，避免高频音效把其他通道挤满。
        int sameCount = 0;
        SfxSlot? oldestSame = null;
        SfxSlot? freeSlot = null;

        foreach (var slot in _sfxPool)
        {
            if (!slot.Player.Playing)
            {
                freeSlot ??= slot;
                continue;
            }
            if (slot.SoundId == soundId)
            {
                sameCount++;
                if (oldestSame == null || slot.StartedMs < oldestSame.StartedMs)
                    oldestSame = slot;
            }
        }

        if (sameCount >= def.MaxInstances && oldestSame != null)
            return oldestSame;

        if (freeSlot != null)
            return freeSlot;

        if (_sfxPool.Count < MaxSfxPoolSize)
        {
            var created = CreateSfxSlot(_sfxPool.Count);
            _sfxPool.Add(created);
            return created;
        }

        // 满池时按“最低优先级优先、同优先级最早开始优先”抢占。
        SfxSlot victim = _sfxPool[0];
        for (int i = 1; i < _sfxPool.Count; i++)
        {
            var candidate = _sfxPool[i];
            if (candidate.Priority < victim.Priority
                || (candidate.Priority == victim.Priority && candidate.StartedMs < victim.StartedMs))
                victim = candidate;
        }
        return victim;
    }

    private float EffectiveActiveGain() =>
        (_activeMusicDef?.Volume ?? 0.55f) * _activeVolumeScale * _activeFadeGain;

    private static void ApplyPlayerGain(AudioStreamPlayer player, float linearGain) =>
        player.VolumeDb = linearGain <= 0.0001f ? SilenceDb : Mathf.LinearToDb(Math.Clamp(linearGain, 0.0001f, 2f));

    private static void StopBgmPlayer(AudioStreamPlayer player)
    {
        player.Stop();
        player.Stream = null;
        player.StreamPaused = false;
        player.VolumeDb = SilenceDb;
    }

    private static int PickInitialTrackIndex(IReadOnlyList<string> tracks, bool shuffle) =>
        tracks.Count > 1 && shuffle ? (int)GD.RandRange(0, tracks.Count - 1) : 0;

    private static AudioStream CloneStreamWithLoop(AudioStream source, bool loop)
    {
        var copy = source.Duplicate() as AudioStream ?? source;
        SetStreamLoop(copy, loop);
        return copy;
    }

    private static void SetStreamLoop(AudioStream stream, bool loop)
    {
        switch (stream)
        {
            case AudioStreamOggVorbis ogg:
                ogg.Loop = loop;
                break;
            case AudioStreamMP3 mp3:
                mp3.Loop = loop;
                break;
            case AudioStreamWav wav:
                wav.LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled;
                break;
        }
    }

    private AudioStream? LoadAudio(string resPath)
    {
        if (_cache.TryGetValue(resPath, out var cached)) return cached;
        AudioStream? loaded = null;
        if (resPath.StartsWith("user://", StringComparison.OrdinalIgnoreCase))
        {
            string resolved = GameApp.Instance.Files?.ResolvePhysicalPath(resPath)
                ?? ProjectSettings.GlobalizePath(resPath);
            if (File.Exists(resolved))
            {
                if (resolved.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
                    loaded = AudioStreamOggVorbis.LoadFromFile(resolved);
                else if (resolved.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                    loaded = AudioStreamMP3.LoadFromFile(resolved);
                else if (resolved.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                    loaded = AudioStreamWav.LoadFromFile(resolved);
            }
        }
        else if (ResourceLoader.Exists(resPath))
        {
            loaded = ResourceLoader.Load<AudioStream>(resPath);
        }

        if (loaded != null) _cache[resPath] = loaded;
        return loaded;
    }
}
