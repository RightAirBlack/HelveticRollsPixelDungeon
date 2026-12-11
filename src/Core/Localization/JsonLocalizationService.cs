using System.Collections;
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
    private static readonly Regex Placeholder = new(@"\{([\w]+)\}", RegexOptions.CultureInvariant);
    private readonly Dictionary<string, Dictionary<string, string>> _locales = new(StringComparer.Ordinal);
    public string CurrentLocale { get; private set; } = initialLocale;
    public event Action<string>? LanguageChanged;

    internal void Merge(string locale, JsonObject translations)
    {
        if (!_locales.TryGetValue(locale, out var entries))
            _locales.Add(locale, entries = new(StringComparer.Ordinal));
        void Flatten(string prefix, JsonObject node)
        {
            foreach (var (part, child) in node)
            {
                string key = prefix.Length == 0 ? part : $"{prefix}.{part}";
                if (child is JsonObject nested) Flatten(key, nested);
                else if (child is JsonValue leaf && leaf.TryGetValue<string>(out var value)) entries[key] = value;
                else throw new JsonException($"翻译 {key} 需要字符串或嵌套对象。");
            }
        }
        Flatten("", translations);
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
        // 逐键回退：当前语言缺少某条翻译时仍尝试英文，两个语言包均缺失则原样返回键。
        if (!(_locales.TryGetValue(CurrentLocale, out var current) && current.TryGetValue(key, out var text))
            && !(_locales.TryGetValue("en_US", out var english) && english.TryGetValue(key, out text)))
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
