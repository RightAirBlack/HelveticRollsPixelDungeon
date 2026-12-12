using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

/// <summary>
/// 元胞自动机有机洞穴布局策略：
/// 生成自然岩壁与空旷洞室，仅保留最大四连通分量以绝对保证全图可达。
/// </summary>
public sealed class CavernLayoutStrategy : ILayoutStrategy
{
    public void GenerateLayout(LevelGenerationContext context)
    {
        var (map, random) = (context.Map, context.Random);
        int w = map.Width, h = map.Height;
        var grid = new bool[w, h];
        var next = new bool[w, h];

        for (int attempt = 0; attempt < 6; attempt++)
        {
            double fillChance = LevelFeatures.Integer(context.Region, RegionKeys.CavernOpenPercent, 54) / 100.0;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                grid[x, y] = x > 0 && x < w - 1 && y > 0 && y < h - 1 && random.Chance(fillChance);

            // 5 轮 4/5 规则平滑形成有机洞穴，外圈保持封闭岩壁
            for (int iter = 0; iter < 5; iter++)
            {
                for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int floors = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        if (grid[x + dx, y + dy]) floors++;
                    }
                    next[x, y] = grid[x, y] ? floors >= 4 : floors >= 5;
                }
                Array.Copy(next, grid, grid.Length);
            }

            var largest = ExtractLargestComponent(grid, w, h);
            int minArea = Math.Max(20, (w - 2) * (h - 2) / 4);
            if (largest.Count >= minArea || attempt == 5)
            {
                if (largest.Count < 8)
                {
                    // 兜底中央开辟一块基本空腔，避免极端小图无法放置出入口
                    for (int y = 2; y < h - 2; y++)
                    for (int x = 2; x < w - 2; x++)
                        map[new(x, y)] = TerrainType.Floor;
                }
                else
                {
                    foreach (var p in largest)
                        map[p] = TerrainType.Floor;
                }
                return;
            }
        }
    }

    private static List<GridPoint> ExtractLargestComponent(bool[,] grid, int w, int h)
    {
        var visited = new bool[w, h];
        List<GridPoint> best = [];
        var queue = new Queue<GridPoint>();

        for (int y = 1; y < h - 1; y++)
        for (int x = 1; x < w - 1; x++)
        {
            if (!grid[x, y] || visited[x, y]) continue;
            var component = new List<GridPoint>();
            visited[x, y] = true;
            queue.Enqueue(new(x, y));

            while (queue.TryDequeue(out var cur))
            {
                component.Add(cur);
                foreach (var n in cur.Neighbors4())
                {
                    if (n.X > 0 && n.X < w - 1 && n.Y > 0 && n.Y < h - 1
                        && grid[n.X, n.Y] && !visited[n.X, n.Y])
                    {
                        visited[n.X, n.Y] = true;
                        queue.Enqueue(n);
                    }
                }
            }

            if (component.Count > best.Count)
                best = component;
        }
        return best;
    }
}
