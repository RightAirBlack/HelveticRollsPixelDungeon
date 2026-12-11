namespace HelveticRolls.Core.Scripting;

// 快照只含值和定义标识；跨越边界时复制为 JS 原生对象，不包装 CLR 实例。
public sealed record HeroSnapshotDto(int Id, string DefId, int X, int Y, int Hp, int MaxHp, int Level, int Depth, double Hunger);
public sealed record ActorSnapshotDto(int Id, string DefId, bool IsHero, int X, int Y, int Hp, int MaxHp, bool IsAlive);
public sealed record TileSnapshotDto(int X, int Y, string Terrain, bool Walkable, bool Transparent, bool InFov, bool Explored);
public sealed record FacilitySnapshotDto(int Id, string DefId, int X, int Y, string State, bool BlocksMovement, bool BlocksVision);

public abstract class InterceptDto
{
    public bool Cancelled { get; set; }
}
public sealed class DamageInterceptDto(int attackerId, int targetId, int damage, string damageType) : InterceptDto
{
    public int AttackerId { get; } = attackerId;
    public int TargetId { get; } = targetId;
    public int Damage { get; set; } = damage;
    public string DamageType { get; } = damageType;
}
public sealed class TurnInterceptDto(int actorId) : InterceptDto
{
    public int ActorId { get; } = actorId;
}
public sealed class ItemUseInterceptDto(int actorId, string itemId, int? targetMobId) : InterceptDto
{
    public int ActorId { get; } = actorId;
    public string ItemId { get; } = itemId;
    public int? TargetMobId { get; } = targetMobId;
}
