using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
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
    private GameSession? _boundSession;
    private readonly List<IDisposable> _subscriptions = [];

    private float _musicVolume01 = 0.8f;
    private float _sfxVolume01 = 0.8f;
    private bool _musicMuted;
    private bool _sfxMuted;
    private float _turnFlightAudioDelay;

    public bool IsMuted => _musicMuted && _sfxMuted;

    public override void _Ready()
    {
        _bgmPlayer = new AudioStreamPlayer { Name = "BgmPlayer" };
        AddChild(_bgmPlayer);
        _bgmPlayer.Finished += () =>
        {
            if (!_musicMuted && _musicVolume01 > 0.001f && _bgmPlayer.Stream != null)
                _bgmPlayer.Play();
        };

        for (int i = 0; i < 8; i++)
        {
            var sfx = new AudioStreamPlayer { Name = $"SfxPlayer_{i}" };
            AddChild(sfx);
            _sfxPool.Add(sfx);
        }

        ApplySettings(GameApp.Instance.Settings);
        GameApp.Instance.Settings.Changed += OnSettingsChanged;
    }

    private void OnSettingsChanged() => ApplySettings(GameApp.Instance.Settings);

    public void ApplySettings(GameSettings settings)
    {
        SetMusicVolume(settings.MusicVolume / 10f);
        SetSfxVolume(settings.SfxVolume / 10f);
        SetMusicMuted(settings.MusicMute);
        SetSfxMuted(settings.SfxMute);
    }

    public void SetMusicVolume(float linear01)
    {
        _musicVolume01 = Math.Clamp(linear01, 0f, 1f);
        SyncVolumes();
    }

    public void SetSfxVolume(float linear01)
    {
        _sfxVolume01 = Math.Clamp(linear01, 0f, 1f);
        SyncVolumes();
    }

    public void SetMusicMuted(bool muted)
    {
        _musicMuted = muted;
        SyncVolumes();
        if (!_musicMuted && _musicVolume01 > 0.001f && _bgmPlayer.Stream != null && !_bgmPlayer.Playing)
            _bgmPlayer.Play();
    }

    public void SetSfxMuted(bool muted)
    {
        _sfxMuted = muted;
        SyncVolumes();
    }

    public void SetMuted(bool muted)
    {
        _musicMuted = muted;
        _sfxMuted = muted;
        SyncVolumes();
    }

    private void SyncVolumes()
    {
        if (IsInstanceValid(_bgmPlayer))
        {
            float bgmDb = _musicMuted || _musicVolume01 <= 0.001f
                ? -80f
                : Mathf.LinearToDb(_musicVolume01 * 0.55f);
            _bgmPlayer.VolumeDb = bgmDb;
            _bgmPlayer.StreamPaused = _musicMuted || _musicVolume01 <= 0.001f;
        }

        float sfxDb = _sfxMuted || _sfxVolume01 <= 0.001f
            ? -80f
            : Mathf.LinearToDb(_sfxVolume01);
        foreach (var p in _sfxPool)
        {
            if (IsInstanceValid(p))
                p.VolumeDb = sfxDb;
        }
    }

    public void PlayBgm(string? bgmId)
    {
        if (string.IsNullOrWhiteSpace(bgmId) || bgmId == _currentBgmId) return;
        _currentBgmId = bgmId;
        var stream = LoadAudio($"res://assets/music/{bgmId}.ogg");
        if (stream == null) return;
        _bgmPlayer.Stream = stream;
        SyncVolumes();
        if (!_musicMuted && _musicVolume01 > 0.001f)
            _bgmPlayer.Play();
    }

    public void PlaySfx(string soundId, float pitchScale = 1f)
    {
        if (_sfxMuted || _sfxVolume01 <= 0.001f || string.IsNullOrWhiteSpace(soundId)) return;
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

        var timer = GetTree().CreateTimer(Math.Clamp(delaySec, 0.01f, 0.45f));
        timer.Timeout += () =>
        {
            if (IsInstanceValid(this))
                PlaySfx(soundId, pitchScale);
        };
    }

    public void BindSession(GameSession session)
    {
        UnbindSession();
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
                float delay = e.ActionKind == "shatter" ? _turnFlightAudioDelay : 0f;
                PlaySfxDelayed(e.SoundId, delay);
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

        _subscriptions.Add(session.Events.Subscribe<BuffChangedEvent>(e =>
        {
            if (e.ActorId != session.Hero.Id || !e.Applied) return;
            if (session.Database.Buffs.TryGet(e.BuffId, out var def) && def.IsNegative)
                PlaySfx("debuff");
        }));

        _subscriptions.Add(session.Events.Subscribe<LevelUpEvent>(_ => PlaySfx("levelup")));
        _subscriptions.Add(session.Events.Subscribe<FloorChangedEvent>(e =>
        {
            PlaySfx("descend");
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
        foreach (var sub in _subscriptions) sub.Dispose();
        _subscriptions.Clear();
        _boundSession = null;
        _turnFlightAudioDelay = 0f;
    }

    public override void _ExitTree()
    {
        GameApp.Instance.Settings.Changed -= OnSettingsChanged;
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
        if (!ResourceLoader.Exists(resPath)) return null;
        var loaded = ResourceLoader.Load<AudioStream>(resPath);
        if (loaded != null) _cache[resPath] = loaded;
        return loaded;
    }
}
