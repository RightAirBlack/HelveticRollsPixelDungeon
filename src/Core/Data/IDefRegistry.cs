using System.Diagnostics.CodeAnalysis;

namespace HelveticRolls.Core.Data;

/// <summary>提供数据包合并后的只读快照，按定义 ID 的序数顺序枚举。</summary>
/// <typeparam name="T">此注册表收录的定义类型。</typeparam>
public interface IDefRegistry<T> : IReadOnlyCollection<T> where T : Def
{
    T this[string id] { get; }
    bool TryGet(string id, [NotNullWhen(true)] out T? def);
    IEnumerable<T> WithTag(string tag);

    /// <summary>查询最后一次替换或修补该定义的数据包。</summary>
    /// <param name="id">已注册的定义 ID。</param>
    /// <returns>最后写入该定义的数据包 ID。</returns>
    string SourceModId(string id);
}

internal sealed class DefRegistry<T> : IDefRegistry<T> where T : Def
{
    private readonly SortedDictionary<string, (T Def, string Source)> _entries = new(StringComparer.Ordinal);

    public DefRegistry(IEnumerable<(T Def, string Source)> entries)
    {
        foreach (var entry in entries)
            _entries.Add(entry.Def.Id, entry);
    }

    public int Count => _entries.Count;
    public T this[string id] => _entries[id].Def;
    public string SourceModId(string id) => _entries[id].Source;

    public bool TryGet(string id, [NotNullWhen(true)] out T? def)
    {
        if (string.IsNullOrEmpty(id))
        {
            def = null;
            return false;
        }

        bool found = _entries.TryGetValue(id, out var entry);
        def = entry.Def;
        return found;
    }

    public IEnumerable<T> WithTag(string tag) => this.Where(entry => entry.Tags.Contains(tag));
    public IEnumerator<T> GetEnumerator() => _entries.Values.Select(entry => entry.Def).GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
