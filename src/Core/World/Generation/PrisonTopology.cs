using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

/// <summary>环廊内外各设一排共墙牢房，中央横廊穿过带对称柱阵的大厅。</summary>
internal sealed class PrisonTopology : IRegionalTopology
{
    public void Build(RegionalFloor floor)
    {
        var map = floor.Map;
        var rng = floor.Random;
        int w = map.Width, h = map.Height;
        int lane = Math.Clamp(floor.Options.CorridorWidth ?? rng.NextInt(2, 4), 2, 3);
        int top = floor.Scheduled ? floor.North : 7, bottom = h - (floor.Scheduled ? floor.South : 7) - lane;
        int middle = (top + bottom + lane) / 2;
        foreach (int x in new[] { 2, w - 2 - lane })
            floor.Fill(new(x, top, lane, bottom + lane - top));
        floor.Fill(new(2, middle - 1, w - 4, lane));
        int target = Math.Clamp(floor.Options.RoomCount ?? 32, 20, 48);
        int cellWidth = Math.Clamp(4 * (w - 10) / target - 1, 3, 5);
        foreach (int y in new[] { top, bottom })
        {
            floor.Fill(new(2, y, w - 4, lane));
            foreach (int sign in new[] { -1, 1 })
            {
                if (floor.Scheduled && (y == top) == (sign < 0)) continue;
                int height = floor.Scheduled ? 3 : rng.NextInt(3, 6);
                int wall = sign < 0 ? y - 1 : y + lane;
                int row = sign < 0 ? wall - height : wall + 1;
                for (int x = 3 + lane; x + cellWidth <= w - 3 - lane; x += cellWidth + 1)
                {
                    GridRect cell = new(x, row, cellWidth, height);
                    floor.Fill(cell);
                    floor.AddRoom(cell, RoomRole.Cell, new(x + cellWidth / 2, wall));
                }
            }
        }

        int count = Math.Clamp(floor.Options.HallCount ?? rng.NextInt(1, 4), 1, 3);
        int span = (w - 10) / count;
        for (int i = 0; i < count; i++)
        {
            int width = rng.NextInt(10, Math.Min(16, span - 2) + 1);
            int height = rng.NextInt(10, 15);
            GridRect hall = new(5 + i * span + (span - width) / 2, middle - height / 2, width, height);
            floor.Fill(hall);
            floor.AddRoom(hall, RoomRole.Hall);
            foreach (int dx in new[] { 2, width - 3 })
            foreach (int dy in new[] { 2, height - 3 })
                map[new(hall.X + dx, hall.Y + dy)] = TerrainType.Statue;
        }
    }
}
