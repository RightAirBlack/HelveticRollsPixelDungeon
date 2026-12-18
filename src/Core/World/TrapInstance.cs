using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.World;

/// <summary>楼层格上的运行时陷阱实例，记录定义 ID、显隐、激活状态及传送门目标。</summary>
public sealed class TrapInstance
{
    public GridPoint Position { get; }
    public string TrapId { get; }
    public bool IsVisible { get; internal set; }
    public bool IsActive { get; internal set; }
    public GridPoint? GatewayTarget { get; internal set; }

    public TrapInstance(GridPoint position, string trapId, bool isVisible, bool isActive = true, GridPoint? gatewayTarget = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trapId);
        Position = position;
        TrapId = trapId;
        IsVisible = isVisible;
        IsActive = isActive;
        GatewayTarget = gatewayTarget;
    }
}
