using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Save;

namespace HelveticRolls.Core.Items;

public sealed class RunIdentificationState
{
    private readonly Dictionary<string, string> _appearances = [];
    private readonly HashSet<string> _known = [];
    private readonly Dictionary<string, string> _variants = [];

    /// <summary>使用独立随机序列无放回分配外观。合剂和秘卷沿用普通款的抽签结果，不占用额外位置。</summary>
    /// <param name="database">本局的数据定义和物品图集。</param>
    /// <param name="seed">地牢种子，不推进关卡生成的随机序列。</param>
    public RunIdentificationState(GameDatabase database, long seed)
    {
        var random = new SeededRandom(unchecked(seed + 1));
        database.Sprites.TryGet(BaseVisualIds.ItemsSheet, out var sheet);
        foreach (string category in new[] { ItemCategories.Scroll, ItemCategories.Potion, ItemCategories.Ring })
        {
            var keys = sheet?.AppearancePools.GetValueOrDefault(category)?.ToArray() ?? [];
            random.Shuffle(keys);
            int index = 0;
            foreach (var item in database.Items.Where(i => !i.IsDeveloper && i.Category == category)
                         .OrderByDescending(i => i.Id.StartsWith(DataCategories.BasePrefix, StringComparison.Ordinal))
                         .ThenBy(i => i.Id, StringComparer.Ordinal))
            {
                if (item.IdentificationBaseId is { } regular)
                    _variants.Add(item.Id, regular);
                else if (item.Identified || item.Identifiable == false)
                    _known.Add(item.Id);
                else if (index < keys.Length)
                    _appearances.Add(item.Id, keys[index++]);
                else
                    _appearances.Add(item.Id, item.IconKey ?? item.Id);
            }
        }
    }

    public string? GetAppearanceKey(string itemDefId)
    {
        if (!_variants.TryGetValue(itemDefId, out var regular))
            return _appearances.GetValueOrDefault(itemDefId);
        return _appearances.TryGetValue(regular, out var key) ? key + SpriteKeys.ExoticAppearanceSuffix : null;
    }

    /// <summary>药水与卷轴鉴定后仅揭示效果，戒指沿用原有的鉴定后图标。</summary>
    /// <param name="def">物品定义。</param>
    /// <param name="identified">有实例时使用其实例鉴定状态，否则查询本局认知。</param>
    /// <returns>当局的物品底图帧名。</returns>
    public string? ResolveIconKey(ItemDef def, bool? identified = null) =>
        def.Category == ItemCategories.Ring && (identified ?? IsTypeIdentified(def.Id))
            ? def.IconKey : GetAppearanceKey(def.Id) ?? def.IconKey;

    public bool IsTypeIdentified(string itemDefId) => _known.Contains(_variants.GetValueOrDefault(itemDefId, itemDefId));

    public bool IdentifyType(string itemDefId)
    {
        string id = _variants.GetValueOrDefault(itemDefId, itemDefId);
        return _appearances.ContainsKey(id) && _known.Add(id);
    }

    public SavedIdentificationState ExportSnapshot() => new(new(_appearances), new(_known));
    public void RestoreSnapshot(SavedIdentificationState snapshot)
    {
        _appearances.Clear();
        foreach (var (id, key) in snapshot.Appearances) _appearances[id] = key;
        _known.Clear();
        _known.UnionWith(snapshot.IdentifiedTypes);
    }
}
