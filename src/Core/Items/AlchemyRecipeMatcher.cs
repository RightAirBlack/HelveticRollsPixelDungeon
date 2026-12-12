using System.Text.Json;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Items;

/// <summary>
/// 炼金配方匹配与分解充能数值共享工具，供核心合成逻辑与 UI 预览复用。
/// </summary>
public static class AlchemyRecipeMatcher
{
    /// <summary>优先读取物品自定义炼金能量，再按类别和基础物品 ID 计算分解收益。</summary>
    /// <param name="def">待分解的物品定义。</param>
    /// <returns>每件物品提供的非负能量。</returns>
    public static int GetEnergyValue(ItemDef def)
    {
        ArgumentNullException.ThrowIfNull(def);
        if (def.IsDeveloper || def.Bag != null) return 0;
        if (def.Extra.TryGetValue(ItemValueKeys.AlchemyEnergy, out var raw)
            && raw.ValueKind == JsonValueKind.Number
            && raw.TryGetInt32(out int custom))
            return Math.Max(0, custom);

        if (def.Id == BaseItemIds.EnergyCrystal)
            return 6;

        return def.Category switch
        {
            ItemCategories.Potion => def.Subcategory switch
            {
                ItemCategories.Exotic => 10,
                ItemCategories.Brew or ItemCategories.Elixir => 8,
                _ => 6
            },
            ItemCategories.Scroll => def.Subcategory == ItemCategories.Exotic ? 10 : 6,
            ItemCategories.Stone or ItemCategories.Runestone => 3,
            ItemCategories.Spell => 4,
            ItemCategories.Bomb => 4,
            ItemCategories.MiscConsumable => def.Id switch
            {
                BaseItemIds.GrassSeed => 2,
                BaseItemIds.ArcaneResin => 2,
                BaseItemIds.LiquidMetal => 1,
                BaseItemIds.Stylus => 4,
                BaseItemIds.Torch => 2,
                _ => 0
            },
            _ => 0
        };
    }

    /// <summary>解析配方中的分类、标签或完整物品 ID，按原值匹配单件材料。</summary>
    /// <param name="requirement">配方中的材料要求。</param>
    /// <param name="item">候选材料的物品定义。</param>
    /// <returns>物品是否满足这项要求。</returns>
    public static bool MatchesIngredient(string requirement, ItemDef item)
    {
        if (item.IsDeveloper || item.Bag != null) return false;
        if (requirement.StartsWith(AlchemyIngredients.CategoryPrefix, StringComparison.Ordinal))
            return item.Category == requirement[AlchemyIngredients.CategoryPrefix.Length..];
        if (requirement.StartsWith(AlchemyIngredients.TagPrefix, StringComparison.Ordinal))
            return item.Tags.Contains(requirement[AlchemyIngredients.TagPrefix.Length..]);
        return item.Id == requirement;
    }

    /// <summary>每件材料只能占用一个配方位置。要求重叠时，尝试重新分配已匹配的材料。</summary>
    /// <param name="recipe">待检查的配方。</param>
    /// <param name="ingredients">投入的全部材料，每份对应一个位置。</param>
    /// <returns>是否存在覆盖全部要求的一对一匹配。</returns>
    public static bool Matches(AlchemyRecipeDef recipe, IReadOnlyList<ItemDef> ingredients)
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
                if (!MatchesIngredient(key, def)) continue;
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

    /// <summary>配方预览与图鉴共用过滤，防止外部配方泄漏开发者道具。</summary>
    /// <param name="database">当前数据包注册表。</param>
    /// <param name="recipe">待检查的配方。</param>
    /// <returns>产物和指定的材料均为常规物品时返回真。</returns>
    public static bool IsRegularRecipe(GameDatabase database, AlchemyRecipeDef recipe) =>
        !database.Items[recipe.OutputItemId].IsDeveloper
        && !recipe.Ingredients.Any(key => database.Items.TryGet(key, out var item) && item.IsDeveloper);

    public static IReadOnlyList<AlchemyRecipeDef> FindMatches(
        GameDatabase database,
        IReadOnlyList<ItemDef> ingredients)
    {
        if (ingredients.Count == 0) return [];
        return database.AlchemyRecipes
            .Where(r => Matches(r, ingredients) && IsRegularRecipe(database, r))
            .ToArray();
    }
}
