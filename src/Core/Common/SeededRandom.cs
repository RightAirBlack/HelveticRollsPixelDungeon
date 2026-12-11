namespace HelveticRolls.Core.Common;

/// <summary>固定使用 SplitMix64。新游戏传入种子，读档传入 State 即可从下一抽继续。</summary>
public sealed class SeededRandom(long state) : IRandomSource
{
    // 唯一的状态也是 JSON 构造参数。修改常数、取位方式或状态推进次数都会改变回放。
    public long State { get; private set; } = state;

    /// <summary>从存档恢复内部随机数状态，保证读档后抽样序列无缝延续。</summary>
    internal void RestoreState(long state) => State = state;

    private ulong NextUInt64()
    {
        unchecked
        {
            ulong bits = (ulong)State + 0x9E3779B97F4A7C15UL;
            State = (long)bits;
            bits = (bits ^ (bits >> 30)) * 0xBF58476D1CE4E5B9UL;
            bits = (bits ^ (bits >> 27)) * 0x94D049BB133111EBUL;
            return bits ^ (bits >> 31);
        }
    }

    private ulong NextBelow(ulong bound)
    {
        // 丢弃 2^64 除以 bound 的余数个样本，使每个余数出现的次数完全相同。
        ulong threshold = unchecked(0UL - bound) % bound;
        ulong bits;
        do { bits = NextUInt64(); } while (bits < threshold);
        return bits % bound;
    }

    public int NextInt(int maxExclusive) => NextInt(0, maxExclusive);

    public int NextInt(int minInclusive, int maxExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxExclusive, minInclusive);
        ulong width = (ulong)((long)maxExclusive - minInclusive);
        return (int)(minInclusive + (long)NextBelow(width));
    }

    // float 有 24 位有效数字，取高 24 位可保证结果严格小于 1。
    public float NextFloat() => (NextUInt64() >> 40) * (1f / (1 << 24));

    public bool Chance(double probability)
    {
        if (!(probability >= 0 && probability <= 1))
            throw new ArgumentOutOfRangeException(nameof(probability));
        if (probability == 0 || probability == 1) return probability == 1;
        return (NextUInt64() >> 11) * (1.0 / (1UL << 53)) < probability;
    }

    public T PickWeighted<T>(IReadOnlyList<(T Value, int Weight)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ulong total = 0;
        foreach (var entry in entries)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(entry.Weight);
            total += (uint)entry.Weight;
        }
        if (total == 0) throw new ArgumentException("At least one weight must be positive.", nameof(entries));

        // 各项占据首尾相接的半开区间；权重为零的项不占任何位置。
        ulong ticket = NextBelow(total);
        foreach (var entry in entries)
        {
            if (ticket < (uint)entry.Weight) return entry.Value;
            ticket -= (uint)entry.Weight;
        }
        throw new InvalidOperationException("Weights changed during sampling.");
    }

    public void Shuffle<T>(IList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        // Fisher–Yates：每次从尚未固定的前缀中等概率抽一个元素放到末尾。
        for (int i = items.Count - 1; i > 0; i--)
        {
            int index = NextInt(i + 1);
            (items[i], items[index]) = (items[index], items[i]);
        }
    }
}
