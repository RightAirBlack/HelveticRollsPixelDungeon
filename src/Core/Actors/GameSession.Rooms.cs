using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.World;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Events;

namespace HelveticRolls.Core.Actors;

public sealed partial class GameSession
{
    public bool CanJump(GridPoint target) => Map.Contains(target) && Hero.Position.ChebyshevDistance(target) == 1
        && Map[target] == TerrainType.Chasm && !Hero.IsFlying && Map.Depth < Region.MaxDepth
        && !Map.IsExitLocked && !Hero.HasTag(DefTags.Rooted) && !Hero.HasTag(DefTags.Roots);

    /// <summary>钥匙随楼层保存。坑房只认门内位置，水晶门只接受确认后的指令。</summary>
    private bool Unlock(RoomLock gate)
    {
        if (!RequireHands()) return false;
        switch (gate.Kind)
        {
            case RoomLockKind.Iron when Map.IronKeys > 0: Map.IronKeys--; break;
            case RoomLockKind.Crystal when Map.CrystalKeys > 0: Map.CrystalKeys--; break;
            case RoomLockKind.Inside when gate.Interior.Contains(Hero.Position): break;
            default: return false;
        }
        Map.RoomLocks.Remove(gate);
        Map[gate.Door] = gate.Kind switch
        {
            RoomLockKind.Crystal => TerrainType.Floor,
            RoomLockKind.Iron => TerrainType.ClosedDoor,
            _ => TerrainType.OpenDoor
        };
        GameplayEvents.Publish(new LockOpenedEvent(gate.Door));
        return true;
    }

    /// <summary>最后一层浮空消失时立刻判定脚下地形，不再消耗一次移动。</summary>
    internal void LandHero() => LandActor(Hero);

    /// <summary>角色落到地面时判定深渊或脚下激活的危险陷阱。</summary>
    internal void LandActor(Character actor)
    {
        var p = actor.Position;
        if (actor == Hero && Map[p] == TerrainType.Chasm) Fall(p);
        else if (actor != Hero && Map[p] == TerrainType.Chasm && !actor.IsFlying) actor.Damage(actor.Hp, "chasm");
        else if (!actor.IsFlying && Map[p].IsTrap()) TriggerTrap(p, TrapTriggerKinds.Land, actor);
    }

    private bool Fall(GridPoint p) => Map.Depth < Region.MaxDepth && !Map.IsExitLocked
        && EnterFloor(Map.Depth + 1, true, falling: true, well: Map.Well?.Contains(p) == true);

    /// <summary>结算在换层事件之前，避免自动存档漏掉落地伤害。低生命时仍有直接摔死的风险。</summary>
    private void ApplyFallDamage()
    {
        int half = Math.Max(1, Hero.Hp / 2);
        int high = Math.Max(half, Hero.MaxHp / 4);
        int hit = (Random.NextInt(half, high + 1) + Random.NextInt(half, high + 1)) / 2;
        float bleeding = MathF.Round(Hero.MaxHp / (6f + 6f * Hero.Hp / Hero.MaxHp), MidpointRounding.AwayFromZero);
        Hero.Damage(hit, "fall");
        if (!Hero.IsAlive) return;
        Hero.ApplyBuff(BaseBuffIds.Cripple);
        Hero.ApplyBuff(BaseBuffIds.Bleeding, 0);
        if (Hero.Buffs.FirstOrDefault(b => b.Def.Id == BaseBuffIds.Bleeding) is {} buff)
            MissileBleeding.SetLevel(buff, bleeding);
    }
}
