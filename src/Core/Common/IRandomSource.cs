namespace HelveticRolls.Core.Common;

/// <summary>生成、战斗与 Mod 掉落表共用的随机接口。整数和浮点数均采用左闭右开区间。</summary>
public interface IRandomSource
{
    int NextInt(int maxExclusive);
    int NextInt(int minInclusive, int maxExclusive);
    float NextFloat();
    bool Chance(double probability);
    T PickWeighted<T>(IReadOnlyList<(T Value, int Weight)> entries);
    void Shuffle<T>(IList<T> items);
}
