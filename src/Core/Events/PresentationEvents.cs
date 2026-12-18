using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Events;

/// <summary>展示层按本地化键或已格式化文本追加日志消息。</summary>
public sealed record GameMessageEvent(string MessageKey) : IPresentationEvent;

/// <summary>打开炼金锅弹窗的 UI 信号。</summary>
public sealed record AlchemyPotOpenedEvent(GridPoint Position, int HeroEnergy) : IPresentationEvent;

public sealed record ProjectileFiredEvent(
    string SourceId,
    string ItemDefId,
    GridPoint From,
    GridPoint To,
    string Kind,
    ProjectileVisualDef? Visual = null) : IPresentationEvent;

public sealed record ItemVisualActionEvent(string ActorId, string ItemDefId, string ActionKind, GridPoint Position, string? SoundId = null) : IPresentationEvent;

public sealed record BeamVisualEvent(string SourceId, GridPoint From, GridPoint To, string BeamKind, string? ColorHex = null) : IPresentationEvent;

public sealed record LightningArcsEvent(string SourceId, IReadOnlyList<(GridPoint From, GridPoint To)> Arcs) : IPresentationEvent;

public sealed record ConeVisualEvent(string SourceId, GridPoint Origin, GridPoint Target, IReadOnlyList<GridPoint> Cells, string ConeKind) : IPresentationEvent;

public sealed record ExplosionVisualEvent(GridPoint Center, int Radius, string Kind) : IPresentationEvent;

public sealed record ChainsVisualEvent(string SourceId, GridPoint From, GridPoint To, bool PullTarget) : IPresentationEvent;

public sealed record SplashVisualEvent(GridPoint Center, string ColorHex, int Count = 8) : IPresentationEvent;

public sealed record ScreenFlashEvent(string ColorHex, float Duration = 0.25f) : IPresentationEvent;

public sealed record SpellSpriteEvent(string ActorId, string IconKey) : IPresentationEvent;

public sealed record FlareVisualEvent(GridPoint Center, int Rays, float Radius, float Duration, string ColorHex) : IPresentationEvent;

/// <summary>纯数据音效触发事件；传入 Position 时由表现层按英雄视野过滤是否播放。</summary>
public sealed record PlaySoundEvent(string SoundId, float VolumeScale = 1f, float? PitchScale = null,
    float DelaySec = 0f, GridPoint? Position = null) : IPresentationEvent;

/// <summary>纯数据背景音乐临时覆盖事件（常用于脚本剧情/Boss 切曲）。</summary>
public sealed record PlayMusicEvent(string MusicId, float VolumeScale = 1f, float? FadeSec = null,
    bool? Loop = null) : IPresentationEvent;

/// <summary>纯数据停止当前背景音乐事件（进入静音覆盖态）。</summary>
public sealed record StopMusicEvent(float? FadeSec = null) : IPresentationEvent;

/// <summary>纯数据恢复当前菜单或楼层基础背景音乐事件。</summary>
public sealed record RestoreMusicEvent(float? FadeSec = null) : IPresentationEvent;
