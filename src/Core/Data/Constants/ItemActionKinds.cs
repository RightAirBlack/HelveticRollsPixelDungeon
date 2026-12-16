namespace HelveticRolls.Core.Data;

/// <summary>物品交互动作类型常量，供视觉事件、动画分发与音效过滤共用。</summary>
public static class ItemActionKinds
{
    public const string Operate = SpriteKeys.Operate;
    public const string Read = SpriteKeys.Read;
    public const string Zap = SpriteKeys.Zap;
    public const string Eat = "eat";
    public const string Drink = "drink";
    public const string Identify = "identify";
    public const string Shatter = "shatter";
}
