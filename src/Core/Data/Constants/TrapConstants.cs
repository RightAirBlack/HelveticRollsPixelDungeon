namespace HelveticRolls.Core.Data;

/// <summary>陷阱内置结算行为标识常量。</summary>
public static class TrapBehaviors
{
    public const string Dart = "dart";
    public const string Gripping = "gripping";
    public const string BlobArea = "blob_area";
    public const string BlobCenter = "blob_center";
    public const string Alarm = "alarm";
    public const string Ooze = "ooze";
    public const string Summoning = "summoning";
    public const string Flock = "flock";
    public const string Teleport = "teleport";
    public const string Gateway = "gateway";
    public const string Geyser = "geyser";
    public const string Explosive = "explosive";
    public const string Vent = "vent";
    public const string Script = "script";

    public static bool IsValid(string? behavior) => behavior is
        Dart or Gripping or BlobArea or BlobCenter or Alarm or Ooze or Summoning
        or Flock or Teleport or Gateway or Geyser or Explosive or Vent or Script;
}

/// <summary>陷阱触发方式常量。</summary>
public static class TrapTriggerKinds
{
    public const string Step = "step";
    public const string Land = "land";
    public const string Throw = "throw";
    public const string Blast = "blast";
    public const string Script = "script";
    public const string ProjectileSourceId = "trap";
}

/// <summary>陷阱参数 JSON 对象键名常量。</summary>
public static class TrapParamKeys
{
    public const string MinDamage = "min_damage";
    public const string MaxDamage = "max_damage";
    public const string Range = "range";
    public const string BuffId = "buff_id";
    public const string BlobId = "blob_id";
    public const string BlobAmount = "blob_amount";
    public const string BlobPerDepth = "blob_per_depth";
    public const string ProjectileSprite = "projectile_sprite";
    public const string ProjectileAngularSpeed = "projectile_angular_speed";
    public const string ProjectileSpeedScale = "projectile_speed_scale";
    public const string ProjectileAngleOffset = "projectile_angle_offset";
    public const string ProjectileFlipLeft = "projectile_flip_left";
}
