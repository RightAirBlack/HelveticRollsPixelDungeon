using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Tests;

public class AStarPathfinderTests
{
    private static LevelMap Map(params string[] rows)
    {
        var map = new LevelMap(rows[0].Length, rows.Length, "test", 1, 0);
        foreach (var p in new GridRect(0, 0, map.Width, map.Height).Points())
            map[p] = rows[p.Y][p.X] switch
            {
                '#' => TerrainType.Wall, '+' => TerrainType.ClosedDoor, '!' => TerrainType.TrapVisible,
                '?' => TerrainType.TrapHidden, _ => TerrainType.Floor
            };
        return map;
    }

    [Fact]
    public void MatchesOriginalSpdUniformBfsAndAllowsDiagonalCornerCutting()
    {
        // 原版 SPD PathFinder 允许 (0,0) -> (1,1) 斜向穿过 (0,1)/(1,0) 墙角，且等权 8 向 BFS 下斜穿绕柱步数为 4。
        var corner = Map(".#", "#.");
        Assert.Equal([new GridPoint(1, 1)], AStarPathfinder.FindPath(corner, new(0, 0), new(1, 1)));

        var pillar = Map(".#.", ".#.", "...");
        GridPoint start = new(0, 0), goal = new(2, 0);
        var route = AStarPathfinder.FindPath(pillar, start, goal);
        Assert.Equal(4, route.Count);
        Assert.Equal(goal, route[^1]);

        pillar[new(1, 2)] = TerrainType.Wall;
        Assert.Empty(AStarPathfinder.FindPath(pillar, start, goal));

        // 步数相同时遵循原版正交优先于斜向的回溯顺序
        var open = Map("...", "...", "...");
        var straightFirst = AStarPathfinder.FindPath(open, new(0, 0), new(2, 2));
        Assert.Equal(2, straightFirst.Count);
        Assert.Equal(new GridPoint(2, 2), straightFirst[^1]);
    }

    [Fact]
    public void UniformCostTakesDoorShortcutAndHonorsDoorAndStepOptions()
    {
        var map = Map(".......##", ".#####.##", ".+++++...");
        GridPoint start = new(0, 2), goal = new(8, 2);

        var direct = AStarPathfinder.FindPath(map, start, goal);
        Assert.Equal(8, direct.Count);
        Assert.Equal(5, direct.Count(p => map[p].IsDoor()));

        var detour = AStarPathfinder.FindPath(map, start, goal, new(AllowClosedDoors: false));
        Assert.Equal(9, detour.Count);
        Assert.DoesNotContain(detour, p => map[p].IsDoor());

        Assert.Empty(AStarPathfinder.FindPath(map, start, goal, new(MaxSteps: 7)));
    }

    [Fact]
    public void KnownTrapAvoidanceUsesRevealedTerrainAndUpdatesTrapIndex()
    {
        var map = Map(".?.");
        GridPoint start = new(0, 0), trap = new(1, 0), goal = new(2, 0);
        Assert.Equal(trap, Assert.Single(map.Traps));
        Assert.Equal(2, AStarPathfinder.FindPath(map, start, goal, new(AvoidKnownTraps: true)).Count);
        map[trap] = TerrainType.TrapVisible;
        Assert.Empty(AStarPathfinder.FindPath(map, start, goal, new(AvoidKnownTraps: true)));
        Assert.Equal(2, AStarPathfinder.FindPath(map, start, goal).Count);
        map[trap] = TerrainType.Floor;
        Assert.Empty(map.Traps);
    }

    [Fact]
    public void OccupancyIsAtomicAcrossMapsAndPathsCanOptOutOfAvoidance()
    {
        var map = Map(".....", ".....", ".....");
        var other = Map("..");
        var a = new Occupant("a");
        var b = new Occupant("b");
        var effect = new Occupant("effect", false);
        GridPoint start = new(0, 1), occupied = new(2, 1), goal = new(4, 1);
        Assert.True(map.TryPlaceActor(a, start));
        Assert.True(map.TryPlaceActor(b, occupied));
        Assert.True(map.TryPlaceActor(effect, occupied));
        Assert.False(map.TryMoveActor(a, occupied));
        Assert.Same(a, map.BlockingActorAt(start));
        Assert.Equal(2, map.ActorsAt(occupied).Count);
        Assert.False(other.TryPlaceActor(a, new(0, 0)));
        var detour = AStarPathfinder.FindPath(map, start, goal);
        Assert.NotEmpty(detour);
        Assert.DoesNotContain(occupied, detour);
        Assert.Contains(occupied, AStarPathfinder.FindPath(map, start, goal, new(AvoidActors: false)));
        Assert.True(map.RemoveActor(b));
        Assert.True(map.TryMoveActor(a, occupied));
        Assert.Null(map.BlockingActorAt(start));
        Assert.Same(a, map.BlockingActorAt(occupied));
        Assert.Equal(occupied, a.Position);
        Assert.True(other.TryPlaceActor(b, new(0, 0)));
    }

    [Fact]
    public void DiagonalMoveAndMeleeCutAcrossAdjacentCornerWalls()
    {
        // Hero 默认在 (2, 4)，到 (3, 3) 的斜向移动不被 (2, 3) 与 (3, 4) 的墙挡住
        var game = DungeonScenario.Start(layout: map =>
        {
            map[new(2, 3)] = TerrainType.Wall;
            map[new(3, 4)] = TerrainType.Wall;
            map[new(3, 3)] = TerrainType.Floor;
        });
        Assert.Equal(new GridPoint(2, 4), game.Hero.Position);
        Assert.True(game.Execute(new MoveCommand(new(1, -1))));
        Assert.Equal(new GridPoint(3, 3), game.Hero.Position);

        // 斜向隔角近战也能正常命中
        var combatGame = DungeonScenario.Start(enemy: "marsupial_rat", spawn: new(3, 3), layout: map =>
        {
            map[new(2, 3)] = TerrainType.Wall;
            map[new(3, 4)] = TerrainType.Wall;
            map[new(3, 3)] = TerrainType.Floor;
        });
        var rat = Assert.Single(combatGame.Mobs);
        Assert.True(combatGame.Execute(new MeleeAttackCommand(rat.Position)));
    }

    [Fact]
    public void FindPathToAdjacentStopsNextToBlockingTargetAndAvoidsOtherActors()
    {
        var map = Map(".....", ".....", ".....");
        var hero = new Occupant("hero");
        var blocker = new Occupant("blocker");
        var target = new Occupant("target");
        GridPoint start = new(0, 1), blockerPos = new(2, 1), targetPos = new(4, 1);

        Assert.True(map.TryPlaceActor(hero, start));
        Assert.True(map.TryPlaceActor(blocker, blockerPos));
        Assert.True(map.TryPlaceActor(target, targetPos));

        // 目标本身占格阻挡，直接 FindPath 会失败，但 FindPathToAdjacent 能绕过阻挡怪走到目标相邻格
        Assert.Empty(AStarPathfinder.FindPath(map, start, targetPos, new(AvoidActors: true)));
        var route = AStarPathfinder.FindPathToAdjacent(map, start, targetPos, new(AvoidActors: true));
        Assert.NotEmpty(route);
        Assert.DoesNotContain(blockerPos, route);
        Assert.DoesNotContain(targetPos, route);
        Assert.Equal(1, route[^1].ChebyshevDistance(targetPos));
    }

    private sealed class Occupant(string id, bool blocks = true) : Actor(id, blocksMovement: blocks)
    {
        public override ActorActResult Act(TurnContext context) => throw new NotSupportedException();
    }
}
