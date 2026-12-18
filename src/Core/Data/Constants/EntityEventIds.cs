namespace HelveticRolls.Core.Data;

/// <summary>实体五段式 JSON 中 events 块常用的标准状态机事件标识。</summary>
public static class EntityEventIds
{
    public const string OnSpawn = "base:on_spawn";
    public const string WakeUp = "base:wake_up";
    public const string Open = "base:open";
    public const string Close = "base:close";
    public const string Lock = "base:lock";
    public const string Trample = "base:trample";
    public const string Enrage = "base:enrage";
}
