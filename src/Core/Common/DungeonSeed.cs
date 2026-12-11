using System.Text;

namespace HelveticRolls.Core.Common;

/// <summary>
/// 严格移植原版 DungeonSeed：
/// 9 位大写 A-Z 编码（XXX-XXX-XXX），总空间 26^9；随机生成时剔除元音 A/E/I/O/U 以避免拼出英文单词。
/// </summary>
public static class DungeonSeed
{
    public const long TotalSeeds = 5_429_503_678_976L; // 26^9

    public static long RandomSeed()
    {
        while (true)
        {
            long seed = Random.Shared.NextInt64(TotalSeeds);
            string code = ConvertToCode(seed);
            if (!code.Contains('A') && !code.Contains('E') && !code.Contains('I')
                && !code.Contains('O') && !code.Contains('U'))
            {
                return seed;
            }
        }
    }

    public static string ConvertToCode(long seed)
    {
        if (seed < 0 || seed >= TotalSeeds)
            throw new ArgumentOutOfRangeException(nameof(seed), "Seeds must be within the range [0, TotalSeeds).");

        Span<char> chars = stackalloc char[11];
        long remaining = seed;
        for (int i = 10; i >= 0; i--)
        {
            if (i == 3 || i == 7)
            {
                chars[i] = '-';
                continue;
            }
            chars[i] = (char)('A' + (int)(remaining % 26));
            remaining /= 26;
        }
        return new string(chars);
    }

    /// <summary>
    /// 对历史存档中可能大于等于 TotalSeeds 的原始 long 种子做安全模映射后格式化为 XXX-XXX-XXX。
    /// </summary>
    public static string FormatAnySeed(long seed)
    {
        long normalized = unchecked((long)((ulong)seed % (ulong)TotalSeeds));
        return ConvertToCode(normalized);
    }

    public static long ConvertFromCode(string code)
    {
        if (!TryConvertFromCode(code, out long result))
            throw new ArgumentException("Seed codes must be 9 A-Z characters.", nameof(code));
        return result;
    }

    public static bool TryConvertFromCode(string? code, out long seed)
    {
        seed = -1;
        if (string.IsNullOrEmpty(code))
            return false;

        string normalized = code;
        if (normalized.Length == 11 && normalized[3] == '-' && normalized[7] == '-')
            normalized = normalized.ToUpperInvariant();

        var sb = new StringBuilder(9);
        foreach (char ch in normalized)
        {
            if (ch == '-' || char.IsWhiteSpace(ch))
                continue;
            sb.Append(ch);
        }

        if (sb.Length != 9)
            return false;

        long result = 0;
        for (int i = 0; i < 9; i++)
        {
            char c = sb[i];
            if (c < 'A' || c > 'Z')
                return false;
            result = result * 26 + (c - 'A');
        }

        seed = result;
        return true;
    }

    public static long ConvertFromText(string? inputText)
    {
        if (string.IsNullOrEmpty(inputText))
            return -1;

        if (TryConvertFromCode(inputText, out long codeSeed))
            return codeSeed;

        string compact = string.Concat(inputText.Where(c => !char.IsWhiteSpace(c)));
        if (long.TryParse(compact, out long numericSeed))
        {
            long mod = numericSeed % TotalSeeds;
            return mod < 0 ? mod + TotalSeeds : mod;
        }

        long total = 0;
        foreach (char c in inputText)
            total = unchecked(31L * total + c);

        if (total < 0)
            total = unchecked(total + long.MaxValue);
        return Math.Abs(total) % TotalSeeds;
    }

    public static string FormatText(string? inputText)
    {
        if (string.IsNullOrEmpty(inputText))
            return "";
        return TryConvertFromCode(inputText, out long seed) ? ConvertToCode(seed) : inputText;
    }
}
