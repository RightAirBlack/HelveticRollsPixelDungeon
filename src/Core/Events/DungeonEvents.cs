using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.Events;

public sealed record CombatEvent(string AttackerId, string TargetId, bool Hit, bool SurpriseAttack,
    int Damage, string MessageKey, string AttackKind) : IGameEvent;
public sealed record BuffChangedEvent(string ActorId, string BuffId, bool Applied) : IGameEvent;
public sealed record HealthChangedEvent(string ActorId, int Delta, string Cause) : IGameEvent;
public sealed record LevelUpEvent(string HeroId, int Level) : IGameEvent;
public sealed record ItemDroppedEvent(string InstanceId, string DefId, GridPoint Position) : IGameEvent;
public sealed record BossChargeEvent(string MobId, GridPoint Center, int Radius, int Turns, string MessageKey) : IGameEvent;
public sealed record RegionClearedEvent(string RegionId, int Depth) : IGameEvent;
public sealed record LockOpenedEvent(GridPoint Position, bool IsChest = false, bool PlayUnlockSound = true) : IGameEvent;
public sealed record MimicRevealedEvent(GridPoint Position) : IGameEvent;
public sealed record TrapTriggeredEvent(GridPoint Position) : IGameEvent;
public sealed record DoorOpenedEvent(GridPoint Position) : IGameEvent;
public sealed record CellBlockChangedEvent(GridPoint Position, bool Open) : IGameEvent;
public sealed record HeroFallingEvent : IGameEvent;
public sealed record FloorChangedEvent(int Depth, bool Descending = false, bool FirstVisit = false) : IGameEvent;

public sealed record ItemIdentifiedEvent(string InstanceId, string DefId) : IGameEvent;
public sealed record ItemPickedUpEvent(string InstanceId, string DefId) : IGameEvent;
public sealed record ItemUsedEvent(string InstanceId, string DefId) : IGameEvent;
public sealed record EnchantmentTriggeredEvent(string AttackerId, string TargetId, string EnchantmentId, string Kind) : IGameEvent;
public sealed record AlchemyPotOpenedEvent(GridPoint Position, int HeroEnergy) : IGameEvent;
public sealed record AlchemyCraftedEvent(string RecipeId, string OutputItemId, int OutputCount, int RemainingEnergy) : IGameEvent;
public sealed record ItemEnergizedEvent(string ItemDefId, int EnergyGained, int TotalEnergy) : IGameEvent;
public sealed record ProjectileFiredEvent(string SourceId, string ItemDefId, GridPoint From, GridPoint To, string Kind) : IGameEvent;
public sealed record MobKilledEvent(string MobDefId, GridPoint Position) : IGameEvent;

// 阶段 5：纯数据视觉/音效领域事件（零 Godot 依赖），供渲染层与音频层还原原版打击与演出细节。
public sealed record ItemVisualActionEvent(string ActorId, string ItemDefId, string ActionKind, GridPoint Position, string? SoundId = null) : IGameEvent;
public sealed record BeamVisualEvent(string SourceId, GridPoint From, GridPoint To, string BeamKind, string? ColorHex = null) : IGameEvent;
public sealed record LightningArcsEvent(string SourceId, IReadOnlyList<(GridPoint From, GridPoint To)> Arcs) : IGameEvent;
public sealed record ConeVisualEvent(string SourceId, GridPoint Origin, GridPoint Target, IReadOnlyList<GridPoint> Cells, string ConeKind) : IGameEvent;
public sealed record ExplosionVisualEvent(GridPoint Center, int Radius, string Kind) : IGameEvent;
public sealed record ChainsVisualEvent(string SourceId, GridPoint From, GridPoint To, bool PullTarget) : IGameEvent;
public sealed record SplashVisualEvent(GridPoint Center, string ColorHex, int Count = 8) : IGameEvent;
public sealed record ScreenFlashEvent(string ColorHex, float Duration = 0.25f) : IGameEvent;
public sealed record SpellSpriteEvent(string ActorId, string IconKey) : IGameEvent;
public sealed record FlareVisualEvent(GridPoint Center, int Rays, float Radius, float Duration, string ColorHex) : IGameEvent;

/// <summary>纯数据音效触发事件；传入 Position 时由表现层按英雄视野过滤是否播放。</summary>
public sealed record PlaySoundEvent(string SoundId, float VolumeScale = 1f, float? PitchScale = null,
    float DelaySec = 0f, GridPoint? Position = null) : IGameEvent;

/// <summary>纯数据背景音乐临时覆盖事件（常用于脚本剧情/Boss 切曲）。</summary>
public sealed record PlayMusicEvent(string MusicId, float VolumeScale = 1f, float? FadeSec = null,
    bool? Loop = null) : IGameEvent;

/// <summary>纯数据停止当前背景音乐事件（进入静音覆盖态）。</summary>
public sealed record StopMusicEvent(float? FadeSec = null) : IGameEvent;

/// <summary>纯数据恢复当前菜单或楼层基础背景音乐事件。</summary>
public sealed record RestoreMusicEvent(float? FadeSec = null) : IGameEvent;
