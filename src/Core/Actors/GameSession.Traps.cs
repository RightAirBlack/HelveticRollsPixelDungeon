using HelveticRolls.Core.Common;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Actors;

public sealed partial class GameSession
{
    /// <summary>先撤销机关的危险标记，再结算效果。已失效的机关仅保留灰色地面图案。</summary>
    private void TriggerTrap(GridPoint pos)
    {
        GameplayEvents.Publish(new TrapTriggeredEvent(pos));
        var type = Map.TrapAt(pos);
        if (type is RoomTrap.Gateway or RoomTrap.Gripping)
        {
            // 重复写入可见地形会注销机关，传送门与捕兽夹首次触发后显形并保留功能。
            if (Map[pos] == TerrainType.TrapHidden) Map.RevealSecret(pos);
        }
        else Disarm(pos);
        var area = pos.Neighbors8().Prepend(pos).Where(q => Map.Contains(q) && Map.IsPassable(q)).ToArray();
        switch (type)
        {
            case RoomTrap.Gripping:
                if (Map.BlockingActorAt(pos) is Character gripped && !gripped.IsLevitating)
                {
                    int damage = 2 + Map.Depth / 2 - Combat.RollDefense(gripped) / 2;
                    if (damage > 0)
                    {
                        gripped.ApplyBuff(BaseBuffIds.Bleeding, 0);
                        MissileBleeding.SetLevel(gripped.Buffs.First(b => b.Def.Id == BaseBuffIds.Bleeding), damage);
                    }
                    gripped.ApplyBuff(BaseBuffIds.Cripple);
                }
                break;
            case RoomTrap.Teleport:
                TeleportArea(pos);
                break;
            case RoomTrap.Flock:
                SummonFlock(pos);
                break;
            case RoomTrap.Chilling:
            case RoomTrap.Burning:
            case RoomTrap.Shocking:
                string blob = type == RoomTrap.Chilling ? BaseBlobIds.Freezing :
                    type == RoomTrap.Burning ? BaseBlobIds.Fire : BaseBlobIds.Electricity;
                foreach (var q in area) SeedBlob(blob, q, type == RoomTrap.Burning ? 2 : 10);
                break;
            case RoomTrap.Toxic:
            case RoomTrap.Confusion:
                SeedBlob(type == RoomTrap.Toxic ? BaseBlobIds.ToxicGas : BaseBlobIds.ConfusionGas, pos, 300 + Map.Depth * 20);
                break;
            case RoomTrap.PoisonDart:
                FirePoisonDart(pos);
                break;
            case RoomTrap.Alarm:
                foreach (var enemy in Mobs.Where(m => m.Faction == Faction.Enemy)) enemy.Beckon(pos);
                PresentationEvents.Publish(new GameMessageEvent("prison.alarm"));
                break;
            case RoomTrap.Ooze:
                foreach (var q in area)
                    if (Map.BlockingActorAt(q) is Character victim) victim.ApplyBuff(BaseBuffIds.Ooze);
                break;
            case RoomTrap.Summoning:
                Random.Shuffle(area);
                int number = Random.Chance(0.5) ? 1 : Random.NextInt(2, 4);
                foreach (var q in area.Where(q => Map.BlockingActorAt(q) == null && !Map[q].IsTrap()).Take(number))
                {
                    var summon = SpawnMob(NextPatrolMob(), q);
                    summon.Beckon(pos);
                    summon.Postpone(1);
                    PresentationEvents.Publish(new SplashVisualEvent(q, "#54E4BD"));
                }
                break;
            case RoomTrap.Gateway:
                TeleportArea(pos, gateway: true);
                break;
            case RoomTrap.Geyser:
                Geyser(pos, area);
                break;
            case RoomTrap.Explosive:
                DetonateBomb(CreateItem(BaseItemIds.Bomb), pos);
                break;
            default:
                if (Map.BlockingActorAt(pos) is Character fallbackTarget)
                    fallbackTarget.Damage(Region.Extra[RegionKeys.TrapDamage].GetInt32(), AttackKinds.Trap);
                break;
        }
    }

    private RoomTrap? Disarm(GridPoint pos)
    {
        var trap = Map.TrapAt(pos);
        Map[pos] = TerrainType.Floor;
        Map.RoomTraps[pos] = trap ?? RoomTrap.WornDart;
        return trap;
    }

    /// <summary>排除触发范围，只落到本层普通投放区，避免穿锁、再触发或挤在同一格。</summary>
    private void TeleportArea(GridPoint center, bool gateway = false)
    {
        var cells = Map.ItemPlacementCandidates.Where(p => p.ChebyshevDistance(center) > 1 &&
            Map.IsPassable(p) && !Map.Sealed(p) && !Map[p].IsTrap() && !Map.HasFacilityAt(p)
            && Map.BlockingActorAt(p) == null && !Map.GroundItems.Any(i => i.Position == p)).ToList();
        Random.Shuffle(cells);
        if (gateway)
        {
            if (!Map.Gateways.TryGetValue(center, out var dest))
            {
                if (cells.Count == 0) return;
                Map.Gateways[center] = dest = cells[0];
            }
            cells = dest.Neighbors8().Prepend(dest).Where(p => Map.Contains(p) && Map.IsPassable(p)
                && !Map.Sealed(p) && !Map[p].IsTrap() && Map.BlockingActorAt(p) == null).ToList();
        }
        int next = 0;
        foreach (var pos in center.Neighbors8().Prepend(center))
        {
            if (next < cells.Count && Map.BlockingActorAt(pos) is Character actor)
            {
                ItemComponents.Relocate(actor, cells[next++]);
                if (actor is Mob { State: MobState.Hunting } mob) mob.LoseTarget();
            }
            if (next < cells.Count && Map.GroundItems.Any(i => i.Position == pos))
            {
                var itemDest = cells[next++];
                for (int idx = 0; idx < Map.GroundItems.Count; idx++)
                {
                    if (Map.GroundItems[idx].Position == pos)
                        Map.GroundItems[idx] = Map.GroundItems[idx] with { Position = itemDest };
                }
            }
        }
    }

    /// <summary>先推开外围角色，再冲走中心目标。保留门、设施与其他陷阱所在格。</summary>
    private void Geyser(GridPoint center, GridPoint[] area)
    {
        var directions = center.Neighbors8().ToList();
        Random.Shuffle(directions);
        foreach (var q in area.Reverse())
        {
            if (Map[q] is TerrainType.Floor or TerrainType.Grass && !Map.HasFacilityAt(q)) Map[q] = TerrainType.Water;
            if (Map.BlockingActorAt(q) is not Character victim) continue;
            if (victim.Buffs.FirstOrDefault(b => b.Def.Id == BaseBuffIds.Burning) is {} burn) victim.RemoveBuff(burn);
            if (victim.HasTag(DefTags.Fiery))
                victim.Damage(Random.NextInt(5 + Map.Depth, 11 + 2 * Map.Depth), AttackKinds.Trap);
            if (!victim.IsAlive) continue;
            var dir = (q == center ? directions[0] : q) - center;
            var dest = q;
            for (int i = 0; i < 2; i++)
            {
                var next = dest + dir;
                if (!Map.Contains(next) || !Map.IsPassable(next) || Map.BlockingActorAt(next) != null
                    || Map[next].IsTrap()) break;
                dest = next;
            }
            if (q != dest) ItemComponents.Relocate(victim, dest);
        }
        PresentationEvents.Publish(new SplashVisualEvent(center, "#70CBFF", 20));
    }

    /// <summary>优先命中踩中机关的角色，否则瞄准射程内直线无遮挡的最近存活目标。</summary>
    /// <param name="pos">机关所在坐标。</param>
    private void FirePoisonDart(GridPoint pos)
    {
        var target = Map.BlockingActorAt(pos) as Character;
        if (target is not { IsAlive: true })
        {
            target = Mobs.Cast<Character>().Append(Hero)
                .Where(c => c.IsAlive && c.Position.ChebyshevDistance(pos) <= 8
                    && new Ballistica(Map, pos, c.Position, BallisticaFlags.Projectile).CollisionPos == c.Position)
                .MinBy(c => c.Position.ChebyshevDistance(pos));
        }
        if (target == null) return;
        target.Damage(Random.NextInt(4, 9) - Combat.RollDefense(target), AttackKinds.Trap);
        target.ApplyBuff(BaseBuffIds.Poison, 8 + (int)MathF.Round(2f * Map.Depth / 3f, MidpointRounding.AwayFromZero));
    }

    /// <summary>魔法羊占住两步内的空地。相邻羊群机关先失效再排队，连锁只处理每格一次。</summary>
    private void SummonFlock(GridPoint start)
    {
        Queue<GridPoint> pending = new();
        pending.Enqueue(start);
        while (pending.TryDequeue(out var center))
        {
            bool Open(GridPoint p) => Map.Contains(p) && Map.IsPassable(p) && !Map.Sealed(p);
            var nearby = center.Neighbors8().Where(Open).ToArray();
            foreach (var p in nearby.Concat(nearby.SelectMany(n => n.Neighbors8())).Distinct())
            {
                if (!Open(p) || Map.BlockingActorAt(p) != null) continue;
                var sheep = SpawnMob(BaseActorIds.MagicSheep, p);
                sheep.GivesRewards = false;
                sheep.ApplyBuff(BaseBuffIds.Apparition);
                if (Map[p].IsTrap() && Map.TrapAt(p) == RoomTrap.Flock)
                {
                    Disarm(p);
                    pending.Enqueue(p);
                }
            }
        }
    }
}
