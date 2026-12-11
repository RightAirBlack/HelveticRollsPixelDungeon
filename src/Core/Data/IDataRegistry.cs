using System.Diagnostics.CodeAnalysis;

namespace HelveticRolls.Core.Data;

public interface IDataRegistry<T> : IReadOnlyCollection<T> where T : Definition
{
    T this[string id] { get; }
    bool TryGet(string id, [NotNullWhen(true)] out T? definition);
    IEnumerable<T> WithTag(string tag);
    string SourceModId(string id);
}

// 合并完才建立快照；定义及其子集合不可变，遍历顺序与机器的区域设置无关。
internal sealed class DataRegistry<T> : IDataRegistry<T> where T : Definition
{
    private readonly SortedDictionary<string, (T Definition, string Source)> _entries = new(StringComparer.Ordinal);

    public DataRegistry(IEnumerable<(T Definition, string Source)> entries)
    {
        foreach (var entry in entries)
            _entries.Add(entry.Definition.Id, entry);
    }

    public int Count => _entries.Count;
    public T this[string id] => _entries[id].Definition;
    public string SourceModId(string id) => _entries[id].Source;

    public bool TryGet(string id, [NotNullWhen(true)] out T? definition)
    {
        bool found = _entries.TryGetValue(id, out var entry);
        definition = entry.Definition;
        return found;
    }

    public IEnumerable<T> WithTag(string tag) => this.Where(entry => entry.Tags.Contains(tag));
    public IEnumerator<T> GetEnumerator() => _entries.Values.Select(entry => entry.Definition).GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
