using System.Text.Json;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Items;

/// <summary>
/// 炼金配方匹配与分解充能数值共享工具，供核心合成逻辑与 UI 预览复用。
/// </summary>
public static class AlchemyRecipeMatcher
{
    public static int GetEnergyValue(ItemDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Extra.TryGetValue("alchemy_energy", out var raw)
            && raw.ValueKind == JsonValueKind.Number
            && raw.TryGetInt32(out int custom))
            return Math.Max(0, custom);

        if (definition.Id == "base:energy_crystal")
            return 6;

        return definition.Category switch
        {
            "potion" => definition.Subcategory switch
            {
                "exotic" => 10,
                "brew" or "elixir" => 8,
                _ => 6
            },
            "scroll" => definition.Subcategory == "exotic" ? 10 : 6,
            "stone" or "runestone" => 3,
            "spell" => 4,
            "bomb" => 4,
            "misc_consumable" => definition.Id switch
            {
                "base:grass_seed" => 2,
                "base:arcane_resin" => 2,
                "base:liquid_metal" => 1,
                "base:stylus" => 4,
                "base:torch" => 2,
                _ => 0
            },
            _ => 0
        };
    }

    public static bool Matches(AlchemyRecipeDefinition recipe, IReadOnlyList<ItemDefinition> ingredients)
    {
        if (recipe.Ingredients.Count != ingredients.Count || ingredients.Count == 0)
            return false;

        int[] matches = Enumerable.Repeat(-1, ingredients.Count).ToArray();
        bool Match(int requirement, bool[] visited)
        {
            var key = recipe.Ingredients[requirement];
            for (int i = 0; i < ingredients.Count; i++)
            {
                var def = ingredients[i];
                if (visited[i]) continue;
                bool compatible = key.StartsWith("category:", StringComparison.Ordinal)
                    ? def.Category == key[9..]
                    : key.StartsWith("tag:", StringComparison.Ordinal)
                        ? def.Tags.Contains(key[4..])
                        : key == def.Id;
                if (!compatible) continue;
                visited[i] = true;
                if (matches[i] >= 0 && !Match(matches[i], visited)) continue;
                matches[i] = requirement;
                return true;
            }
            return false;
        }

        for (int i = 0; i < ingredients.Count; i++)
            if (!Match(i, new bool[ingredients.Count])) return false;

        return true;
    }

    public static IReadOnlyList<AlchemyRecipeDefinition> FindMatches(
        GameDatabase database,
        IReadOnlyList<ItemDefinition> ingredients)
    {
        if (ingredients.Count == 0) return [];
        return database.AlchemyRecipes
            .Where(r => Matches(r, ingredients))
            .ToArray();
    }
}
