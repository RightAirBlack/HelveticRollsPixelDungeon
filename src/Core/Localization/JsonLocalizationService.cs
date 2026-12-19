using System.Collections;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HelveticRolls.Core.Localization;

public interface ILocalizationService
{
    string CurrentLocale { get; }
    event Action<string>? LanguageChanged;
    void SetLocale(string locale);
    string T(string key, object? arguments = null);
}

public sealed class JsonLocalizationService(string initialLocale = "zh_CN") : ILocalizationService
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };
    private static readonly Regex Placeholder = new(@"\{([\w]+)\}", RegexOptions.CultureInvariant);
    private static readonly IReadOnlyDictionary<string, string> EmptyEntries =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal));
    private readonly Dictionary<string, Dictionary<string, string>> _locales = new(StringComparer.Ordinal);
    public string CurrentLocale { get; private set; } = initialLocale;
    public event Action<string>? LanguageChanged;

    public static Dictionary<string, string> Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var obj in EnumerateObjects(json))
            FlattenObject(obj, entries);
        return entries;
    }

    public void MergeJson(string locale, string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);
        ArgumentNullException.ThrowIfNull(json);
        foreach (var obj in EnumerateObjects(json))
            Merge(locale, obj);
    }

    public IReadOnlyDictionary<string, string> GetEntries(string locale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);
        return _locales.TryGetValue(locale, out var entries) ? entries.AsReadOnly() : EmptyEntries;
    }

    internal void Merge(string locale, JsonObject translations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);
        ArgumentNullException.ThrowIfNull(translations);
        if (!_locales.TryGetValue(locale, out var entries))
            _locales.Add(locale, entries = new(StringComparer.Ordinal));
        FlattenObject(translations, entries);
    }

    private static IEnumerable<JsonObject> EnumerateObjects(string json)
    {
        var node = JsonNode.Parse(json, documentOptions: DocumentOptions)
            ?? throw new JsonException("The translation JSON root is null.");
        if (node is JsonObject obj)
        {
            yield return obj;
            yield break;
        }
        if (node is JsonArray array)
        {
            foreach (var item in array)
                yield return item as JsonObject ?? throw new JsonException("Translation array entries must be objects.");
            yield break;
        }
        throw new JsonException("Expected a translation JSON object or an array of objects.");
    }

    private static void FlattenObject(JsonObject root, Dictionary<string, string> target)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        FlattenNode("", root, target, seen);
    }

    private static void FlattenNode(string prefix, JsonObject node, Dictionary<string, string> target, HashSet<string> seen)
    {
        foreach (var (part, child) in node)
        {
            ValidateKeyPart(part, prefix);
            string key = prefix.Length == 0 ? part : $"{prefix}.{part}";
            if (child is JsonObject nested)
            {
                FlattenNode(key, nested, target, seen);
            }
            else if (child is JsonValue leaf && leaf.TryGetValue<string>(out var value))
            {
                // Detect equivalent flat and nested keys (e.g. "a.b" and "a": {"b"}) within one object.
                if (!seen.Add(key))
                    throw new JsonException($"Duplicate translation key '{key}' within the same object.");
                target[key] = value;
            }
            else
            {
                throw new JsonException($"Translation '{key}' must be a string or nested object.");
            }
        }
    }

    private static void ValidateKeyPart(string part, string prefix)
    {
        if (string.IsNullOrEmpty(part))
            throw new JsonException(prefix.Length == 0
                ? "Invalid translation key ''."
                : $"Invalid translation key segment '' under '{prefix}'.");

        int start = 0;
        while (true)
        {
            int dot = part.IndexOf('.', start);
            ReadOnlySpan<char> segment = dot < 0 ? part.AsSpan(start) : part.AsSpan(start, dot - start);
            if (segment.IsEmpty || segment.IsWhiteSpace() || char.IsWhiteSpace(segment[0]) || char.IsWhiteSpace(segment[^1]))
            {
                throw new JsonException(prefix.Length == 0
                    ? $"Invalid translation key '{part}'."
                    : $"Invalid translation key segment '{part}' under '{prefix}'.");
            }
            if (dot < 0) break;
            start = dot + 1;
        }
    }

    public void SetLocale(string locale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);
        if (CurrentLocale == locale) return;
        CurrentLocale = locale;
        LanguageChanged?.Invoke(locale);
    }

    public string T(string key, object? arguments = null)
    {
        // 逐键回退：当前语言缺少某条翻译时回退到简体中文，两者均缺失则原样返回键。
        if (!(_locales.TryGetValue(CurrentLocale, out var current) && current.TryGetValue(key, out var text))
            && !(_locales.TryGetValue("zh_CN", out var fallback) && fallback.TryGetValue(key, out text)))
            return key;
        if (arguments is null) return text;

        return Placeholder.Replace(text, match =>
        {
            string name = match.Groups[1].Value;
            object? value;
            if (arguments is IDictionary dictionary)
            {
                if (!dictionary.Contains(name)) return match.Value;
                value = dictionary[name];
            }
            else
            {
                var property = arguments.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (property?.GetMethod is null || property.GetIndexParameters().Length != 0) return match.Value;
                value = property.GetValue(arguments);
            }
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        });
    }
}
