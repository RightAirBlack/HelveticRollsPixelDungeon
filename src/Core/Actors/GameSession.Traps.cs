using System.Text.Json;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Scripting;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Actors;

public sealed partial class GameSession
{
    private const int MaxTrapChainDepth = 32;
    private readonly HashSet<GridPoint> _triggeringTraps = [];
    private int _trapChainDepth;

    /// <summary>判定玩家点击或步入目标格时是否需要弹出踩陷阱二次确认。</summary>
    /// <param name="target">目标地图坐标。</param>
    /// <returns>未浮空且目标格为已显形并激活的危险陷阱时返回 true。</returns>
    public bool NeedsTrapStepConfirmation(GridPoint target) =>
        Map.Contains(target) && !Hero.IsLevitating
        && Map.TrapAt(target) is { IsActive: true, IsVisible: true } trap
        && Database.Traps.TryGet(trap.TrapId, out var def) && def.IsHazard
        && Map.IsPassable(target) && Map.BlockingActorAt(target) == null;

    /// <summary>按 TrapDef 数据驱动规则触发指定坐标的陷阱：发布事件、处理显隐/失效、执行 JS 钩子与内置行为。</summary>
    /// <param name="pos">陷阱所在坐标。</param>
    /// <param name="triggerKind">触发方式标识（踩踏、落地、投掷、爆炸等）。</param>
    /// <param name="triggerActor">可选的直接触发角色。</param>
    private void TriggerTrap(GridPoint pos, string triggerKind = TrapTriggerKinds.Step, Character? triggerActor = null)
    {
        if (!Map.Contains(pos) || _trapChainDepth >= MaxTrapChainDepth) return;
        if (Map.TrapAt(pos) is not { IsActive: true } trap) return;
        if (!Database.Traps.TryGet(trap.TrapId, out var def) || !def.IsHazard) return;
        if (!_triggeringTraps.Add(pos)) return;

        _trapChainDepth++;
        try
        {
            if (def.DisarmedByActivation)
            {
                Map.DisarmTrap(pos);
            }
            else if (!trap.IsVisible && Map[pos] == TerrainType.TrapHidden)
            {
                Map.RevealSecret(pos);
            }

            GameplayEvents.Publish(new TrapTriggeredEvent(pos, trap.TrapId));

            if (def.ScriptId != null)
            {
                int? actorId = triggerActor != null ? ScriptEntities.ActorId(triggerActor.Id) : null;
                ScriptHost?.TriggerTrapScript(def, new TrapTriggerDto(
                    trap.TrapId, pos.X, pos.Y, Map.Depth, triggerKind, actorId, trap.IsVisible, def.Params));
            }

            var area = pos.Neighbors8().Prepend(pos).Where(q => Map.Contains(q) && Map.IsPassable(q)).ToArray();
            switch (def.Behavior)
            {
                case TrapBehaviors.Dart:
                    FireDartTrap(pos, def);
                    break;
                case TrapBehaviors.Gripping:
                    if (Map.BlockingActorAt(pos) is Character gripped && !gripped.IsLevitating)
                    {
                        int damage = 2 + Map.Depth / 2 - Combat.RollDefense(gripped) / 2;
                        if (damage > 0)
                        {
                            gripped.ApplyBuff(BaseBuffIds.Bleeding, 0);
                            MissileBleeding.SetLevel(gripped.Buffs.First(b => b.Def.Id == BaseBuffIds.Bleeding), damage);
                        }
                        gripped.ApplyBuff(BaseBuffIds.Cripple);
                        if (def.VisualColor != null)
                            PresentationEvents.Publish(new SplashVisualEvent(pos, def.VisualColor, 8));
                    }
                    break;
                case TrapBehaviors.BlobArea:
                    ExecuteBlobAreaTrap(pos, area, def);
                    break;
                case TrapBehaviors.BlobCenter:
                {
                    string blobId = GetStringParam(def, TrapParamKeys.BlobId, BaseBlobIds.ToxicGas);
                    int baseAmount = GetIntParam(def, TrapParamKeys.BlobAmount, 300);
                    int perDepth = GetIntParam(def, TrapParamKeys.BlobPerDepth, 20);
                    SeedBlob(blobId, pos, baseAmount + Map.Depth * perDepth);
                    if (def.VisualColor != null)
                        PresentationEvents.Publish(new SplashVisualEvent(pos, def.VisualColor, 10));
                    break;
                }
                case TrapBehaviors.Alarm:
                    foreach (var enemy in Mobs.Where(m => m.Faction == Faction.Enemy)) enemy.Beckon(pos);
                    PresentationEvents.Publish(new FlareVisualEvent(pos, 6, 32f, 0.45f, def.VisualColor ?? "#FF4444"));
                    PresentationEvents.Publish(new GameMessageEvent("traps.alarm.triggered"));
                    break;
                case TrapBehaviors.Ooze:
                    foreach (var q in area)
                        if (Map.BlockingActorAt(q) is Character victim) victim.ApplyBuff(BaseBuffIds.Ooze);
                    if (def.VisualColor != null)
                        PresentationEvents.Publish(new SplashVisualEvent(pos, def.VisualColor, 10));
                    break;
                case TrapBehaviors.Summoning:
                    Random.Shuffle(area);
                    int number = Random.Chance(0.5) ? 1 : Random.NextInt(2, 4);
                    foreach (var q in area.Where(q => Map.BlockingActorAt(q) == null && !Map[q].IsTrap()).Take(number))
                    {
                        var summon = SpawnMob(NextPatrolMob(), q);
                        summon.Beckon(pos);
                        summon.Postpone(1);
                        PresentationEvents.Publish(new SplashVisualEvent(q, def.VisualColor ?? "#54E4BD"));
                    }
                    break;
                case TrapBehaviors.Flock:
                    SummonFlock(pos, def.VisualColor ?? "#F4F6FA");
                    break;
                case TrapBehaviors.Teleport:
                    TeleportArea(pos, trap, gateway: false, def.VisualColor);
                    break;
                case TrapBehaviors.Gateway:
                    TeleportArea(pos, trap, gateway: true, def.VisualColor);
                    break;
                case TrapBehaviors.Geyser:
                    Geyser(pos, area, def.VisualColor ?? "#70CBFF");
                    break;
                case TrapBehaviors.Explosive:
                    DetonateBomb(CreateItem(BaseItemIds.Bomb), pos);
                    break;
                case TrapBehaviors.Script:
                    break;
            }
        }
        finally
        {
            _trapChainDepth--;
            _triggeringTraps.Remove(pos);
        }
    }

    /// <summary>执行区域播种型陷阱（寒霜、烈焰、电击），并补充对应视觉粒子或电弧效果。</summary>
    private void ExecuteBlobAreaTrap(GridPoint pos, GridPoint[] area, TrapDef def)
    {
        string blobId = GetStringParam(def, TrapParamKeys.BlobId, BaseBlobIds.Fire);
        int amount = GetIntParam(def, TrapParamKeys.BlobAmount, blobId == BaseBlobIds.Fire ? 2 : 10);
        foreach (var q in area) SeedBlob(blobId, q, amount);

        if (blobId == BaseBlobIds.Electricity)
        {
            var arcs = new List<(GridPoint From, GridPoint To)>();
            foreach (var q in area)
            {
                if (q != pos && (Map.BlockingActorAt(q) != null || Random.Chance(0.45)))
                    arcs.Add((pos, q));
            }
            if (arcs.Count == 0 && area.Length > 1)
                arcs.Add((pos, area.First(q => q != pos)));
            if (arcs.Count > 0)
                PresentationEvents.Publish(new LightningArcsEvent(TrapTriggerKinds.ProjectileSourceId, arcs));
        }
        else if (def.VisualColor != null)
        {
            PresentationEvents.Publish(new SplashVisualEvent(pos, def.VisualColor, 10));
        }
    }

    /// <summary>优先命中踩中或位于机关格的角色，否则按欧氏距离搜寻射程内直线无遮挡的最近存活生物并射出飞镖。</summary>
    private void FireDartTrap(GridPoint pos, TrapDef def)
    {
        var target = Map.BlockingActorAt(pos) as Character;
        if (target is not { IsAlive: true })
        {
            double baseRange = Math.Max(GetIntParam(def, TrapParamKeys.Range, 6), Hero.HeroVisionRadius()) + 0.5;
            double maxRangeSq = baseRange * baseRange;
            double bestDistSq = double.MaxValue;
            Character? best = null;
            foreach (var candidate in Mobs.Cast<Character>().Append(Hero))
            {
                if (!candidate.IsAlive) continue;
                double distSq = (double)pos.EuclideanDistanceSquared(candidate.Position);
                if (candidate.HasTag(DefTags.Invisible)) distSq = Math.Max(distSq, maxRangeSq);
                if (distSq > maxRangeSq) continue;
                if (new Ballistica(Map, pos, candidate.Position, BallisticaFlags.Projectile).CollisionPos != candidate.Position)
                    continue;
                if (distSq < bestDistSq || (Math.Abs(distSq - bestDistSq) < 1e-6 && best == Hero && candidate != Hero))
                {
                    best = candidate;
                    bestDistSq = distSq;
                }
            }
            target = best;
        }
        if (target == null) return;

        string spriteKey = GetStringParam(def, TrapParamKeys.ProjectileSprite, SpriteKeys.Dart);
        if (pos != target.Position)
        {
            PresentationEvents.Publish(new ProjectileFiredEvent(
                TrapTriggerKinds.ProjectileSourceId, spriteKey, pos, target.Position, ProjectileKinds.TrapDart, ResolveDartVisual(def)));
        }
        else
        {
            PresentationEvents.Publish(new PlaySoundEvent(
                BaseSoundIds.Hit,
                PitchScale: 0.8f + Random.NextFloat() * 0.45f,
                Position: target.Position));
        }

        int minDamage = GetIntParam(def, TrapParamKeys.MinDamage, 4);
        int maxDamage = Math.Max(minDamage, GetIntParam(def, TrapParamKeys.MaxDamage, 8));
        int damage = Math.Max(0, Random.NextInt(minDamage, maxDamage + 1) - Combat.RollDefense(target));
        target.Damage(damage, AttackKinds.Trap);

        if (target.IsAlive && GetOptionalStringParam(def, TrapParamKeys.BuffId) is { } buffId
            && Database.Buffs.TryGet(buffId, out _))
        {
            int duration = 8 + (int)MathF.Round(2f * Map.Depth / 3f, MidpointRounding.AwayFromZero);
            target.ApplyBuff(buffId, duration);
        }
    }

    /// <summary>排除触发范围，只落到本层普通投放区，避免穿锁、再触发或挤在同一格。</summary>
    private void TeleportArea(GridPoint center, TrapInstance trap, bool gateway, string? colorHex)
    {
        var cells = Map.ItemPlacementCandidates.Where(p => p.ChebyshevDistance(center) > 1 &&
            Map.IsPassable(p) && !Map.Sealed(p) && !Map[p].IsTrap() && !Map.HasFacilityAt(p)
            && Map.BlockingActorAt(p) == null && !Map.GroundItems.Any(i => i.Position == p)).ToList();
        Random.Shuffle(cells);
        if (gateway)
        {
            if (trap.GatewayTarget is not { } dest)
            {
                if (cells.Count == 0) return;
                trap.GatewayTarget = dest = cells[0];
            }
            cells = dest.Neighbors8().Prepend(dest).Where(p => Map.Contains(p) && Map.IsPassable(p)
                && !Map.Sealed(p) && !Map[p].IsTrap() && Map.BlockingActorAt(p) == null).ToList();
        }

        string fxColor = colorHex ?? "#A46EFF";
        bool anyMoved = false;
        int next = 0;
        foreach (var pos in center.Neighbors8().Prepend(center))
        {
            if (next < cells.Count && Map.BlockingActorAt(pos) is Character actor)
            {
                var dest = cells[next++];
                ItemComponents.Relocate(actor, dest);
                if (actor is Mob { State: MobState.Hunting } mob) mob.LoseTarget();
                PresentationEvents.Publish(new SplashVisualEvent(dest, fxColor, 8));
                anyMoved = true;
            }
            if (next < cells.Count && Map.GroundItems.Any(i => i.Position == pos))
            {
                var itemDest = cells[next++];
                for (int idx = 0; idx < Map.GroundItems.Count; idx++)
                {
                    if (Map.GroundItems[idx].Position == pos)
                        Map.GroundItems[idx] = Map.GroundItems[idx] with { Position = itemDest };
                }
                PresentationEvents.Publish(new SplashVisualEvent(itemDest, fxColor, 6));
                anyMoved = true;
            }
        }
        if (anyMoved) PresentationEvents.Publish(new SplashVisualEvent(center, fxColor, 8));
    }

    /// <summary>先推开外围角色，再冲走中心目标。保留门、设施与其他陷阱所在格。</summary>
    private void Geyser(GridPoint center, GridPoint[] area, string colorHex)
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
        PresentationEvents.Publish(new SplashVisualEvent(center, colorHex, 20));
    }

    /// <summary>魔法羊占住两步内的空地。相邻羊群机关先失效再排队，连锁只处理每格一次。</summary>
    private void SummonFlock(GridPoint start, string colorHex)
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
                PresentationEvents.Publish(new SplashVisualEvent(p, colorHex, 5));
                if (Map.TrapAt(p) is { IsActive: true, TrapId: BaseTrapIds.Flock })
                {
                    Map.DisarmTrap(p);
                    pending.Enqueue(p);
                }
            }
        }
    }

    /// <summary>从陷阱参数构建飞镖飞行视觉配置，默认不旋转、2.0x 速度（480 px/s）且头部朝右上。</summary>
    private static ProjectileVisualDef ResolveDartVisual(TrapDef def) => new()
    {
        AngularSpeed = GetFloatParam(def, TrapParamKeys.ProjectileAngularSpeed, 0f),
        SpeedScale = GetFloatParam(def, TrapParamKeys.ProjectileSpeedScale, 2f),
        SpriteAngleOffset = GetFloatParam(def, TrapParamKeys.ProjectileAngleOffset, 45f),
        FlipLeft = GetBoolParam(def, TrapParamKeys.ProjectileFlipLeft, true)
    };

    private static int GetIntParam(TrapDef def, string key, int fallback) =>
        def.Params is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(key, out var val)
        && val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out int num) ? num : fallback;

    private static float GetFloatParam(TrapDef def, string key, float fallback) =>
        def.Params is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(key, out var val)
        && val.ValueKind == JsonValueKind.Number && val.TryGetSingle(out float num) ? num : fallback;

    private static bool GetBoolParam(TrapDef def, string key, bool fallback) =>
        def.Params is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(key, out var val)
        && val.ValueKind is JsonValueKind.True or JsonValueKind.False ? val.GetBoolean() : fallback;

    private static string GetStringParam(TrapDef def, string key, string fallback) =>
        GetOptionalStringParam(def, key) ?? fallback;

    private static string? GetOptionalStringParam(TrapDef def, string key) =>
        def.Params is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(key, out var val)
        && val.ValueKind == JsonValueKind.String ? val.GetString() : null;
}
