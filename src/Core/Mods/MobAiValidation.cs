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

        ValidateComponentMap(mob.Components, mob.Id, path);
        foreach (var (groupId, groupComponents) in mob.ComponentGroups)
            ValidateComponentMap(groupComponents, $"{mob.Id} group '{groupId}'", path);
    }

    private static void ValidateComponentMap(IReadOnlyDictionary<string, JsonElement> components, string ownerLabel, string path)
    {
        foreach (var (componentId, p) in components)
        {
            if (componentId is not (ComponentIds.AiSleeping or ComponentIds.AiWandering or ComponentIds.AiHunting
                or ComponentIds.AiPassive or ComponentIds.AiFleeing or ComponentIds.AiFleeLowHp
                or ComponentIds.GooPumpCharge or ComponentIds.WaterHeal)) continue;

            string source = $"{path} ({ownerLabel}, {componentId})";
            if (p.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Object))
                throw new InvalidDataException($"{source}: Expected a config object.");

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

            switch (componentId)
            {
                case ComponentIds.AiSleeping:
                    Number(BehaviorParameters.WakeCost, 0.001, double.MaxValue);
                    goto case ComponentIds.AiWandering;
                case ComponentIds.AiWandering:
                    Number(BehaviorParameters.DistanceFactor, 0, double.MaxValue);
                    break;
                case ComponentIds.AiHunting:
                    Integer(BehaviorParameters.AttackRange, 1);
                    break;
                case ComponentIds.AiFleeing:
                case ComponentIds.AiFleeLowHp:
                    Number(BehaviorParameters.FleeFraction);
                    Integer(BehaviorParameters.EscapeDistance, 1);
                    break;
                case ComponentIds.AiPassive:
                    if (Read(BehaviorParameters.WakeOnDamage, out var wake) && wake.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        throw new InvalidDataException($"{source}: Expected boolean {BehaviorParameters.WakeOnDamage}.");
                    break;
                case ComponentIds.WaterHeal:
                    Integer(BehaviorParameters.WaterHeal, 0);
                    Integer(BehaviorParameters.Amount, 0);
                    break;
                case ComponentIds.GooPumpCharge:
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
