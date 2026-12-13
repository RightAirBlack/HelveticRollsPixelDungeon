using System.Text.Json;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Mods;

internal static class MobAiValidation
{
    /// <summary>合并继承和补丁后校验内置回合行为，脚本自定义行为保留自己的参数契约。</summary>
    /// <param name="mob">已解析的怪物定义。</param>
    /// <param name="path">用于定位配置错误的来源文件。</param>
    internal static void Validate(MobDef mob, string path)
    {
        string[] states = [MobAiTypes.Sleeping, MobAiTypes.Wandering, MobAiTypes.Hunting, MobAiTypes.Fleeing, MobAiTypes.Passive];
        if (mob.AiType != null && !states.Contains(mob.AiType, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException($"{path} ({mob.Id}): Invalid ai_type '{mob.AiType}'.");

        foreach (var binding in mob.Behaviors)
        {
            if (binding.BehaviorId is not (BehaviorIds.AiSleeping or BehaviorIds.AiWandering or BehaviorIds.AiHunting
                or BehaviorIds.AiPassive or BehaviorIds.AiFleeing or BehaviorIds.AiFleeLowHp
                or BehaviorIds.GooPumpCharge or BehaviorIds.WaterHeal)) continue;

            string source = $"{path} ({mob.Id}, {binding.BehaviorId})";
            if (binding.Trigger is not (null or BehaviorTriggers.Turn))
                throw new InvalidDataException($"{source}: Expected trigger '{BehaviorTriggers.Turn}'.");
            var p = binding.Params.GetValueOrDefault();
            if (p.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Object))
                throw new InvalidDataException($"{source}: Expected a params object.");

            bool Read(string key, out JsonElement value)
            {
                value = default;
                return p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out value);
            }

            int Integer(string key, int min, int max = int.MaxValue, bool required = false)
            {
                if (!Read(key, out var value) && !required) return min;
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int n) || n < min || n > max)
                    throw new InvalidDataException($"{source}: Expected integer {key} in [{min}, {max}].");
                return n;
            }

            void Number(string key, double min = 0, double max = 1)
            {
                if (!Read(key, out var value)) return;
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double n) || !double.IsFinite(n) || n < min || n > max)
                    throw new InvalidDataException($"{source}: Expected number {key} in [{min}, {max}].");
            }

            switch (binding.BehaviorId)
            {
                case BehaviorIds.AiSleeping:
                    Number(BehaviorParameters.WakeCost, 0.001, double.MaxValue);
                    goto case BehaviorIds.AiWandering;
                case BehaviorIds.AiWandering:
                    Number(BehaviorParameters.DistanceFactor, 0, double.MaxValue);
                    break;
                case BehaviorIds.AiHunting:
                    Integer(BehaviorParameters.AttackRange, 1);
                    break;
                case BehaviorIds.AiFleeing:
                case BehaviorIds.AiFleeLowHp:
                    Number(BehaviorParameters.FleeFraction);
                    Integer(BehaviorParameters.EscapeDistance, 1);
                    break;
                case BehaviorIds.AiPassive:
                    if (Read(BehaviorParameters.WakeOnDamage, out var wake) && wake.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        throw new InvalidDataException($"{source}: Expected boolean {BehaviorParameters.WakeOnDamage}.");
                    break;
                case BehaviorIds.WaterHeal:
                    Integer(BehaviorParameters.WaterHeal, 0);
                    Integer(BehaviorParameters.Amount, 0);
                    break;
                case BehaviorIds.GooPumpCharge:
                    int radius = Integer(BehaviorParameters.Radius, 1, required: true);
                    Integer(BehaviorParameters.StartRange, 1, radius);
                    Integer(BehaviorParameters.ChargeTurns, 1, required: true);
                    Integer(BehaviorParameters.Cooldown, 0);
                    int min = Integer(BehaviorParameters.Min, 0, int.MaxValue - 1, required: true);
                    Integer(BehaviorParameters.Max, min, int.MaxValue - 1, required: true);
                    Number(BehaviorParameters.Chance);
                    Number(BehaviorParameters.LowHpFraction);
                    Number(BehaviorParameters.LowHpChance);
                    break;
            }
        }
    }
}
