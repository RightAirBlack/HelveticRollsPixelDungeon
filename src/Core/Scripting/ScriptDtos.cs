namespace HelveticRolls.Core.Scripting;

// 快照只含值和定义标识；跨越边界时复制为 JS 原生对象，不包装 CLR 实例。
public sealed record HeroSnapshotDto(int Id, string DefId, int X, int Y, int Hp, int MaxHp, int Level, int Depth, double Hunger);
public sealed record ActorSnapshotDto(int Id, string DefId, bool IsHero, int X, int Y, int Hp, int MaxHp, bool IsAlive);
public sealed record TileSnapshotDto(int X, int Y, string Terrain, bool Walkable, bool Transparent, bool InFov, bool Explored);
public sealed record FacilitySnapshotDto(int Id, string DefId, int X, int Y, string State, bool BlocksMovement, bool BlocksVision);
