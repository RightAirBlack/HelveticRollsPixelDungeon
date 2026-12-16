using System.Text.Json;

namespace HelveticRolls.Core.Scripting;

/// <summary>房间画笔的局部快照。脚本不持有地图引用，种子限定为 JS 可精确表示的整数。</summary>
internal sealed record RoomPaintDto(string Id, string RegionId, int Depth, int Width, int Height,
    bool HasEntrance, int Seed, string Feeling, JsonElement? Params);
