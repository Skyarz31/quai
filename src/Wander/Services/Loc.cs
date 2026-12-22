using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wander.Services;

[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class LocJson : JsonSerializerContext { }

/// <summary>
/// Localisation without resource keys: the source text is English and is its own key.
/// <c>Tr("Open")</c> returns the English text, or its translation from <c>Locales/&lt;lang&gt;.json</c> (embedded) when the UI language is not English.
/// A missing translation falls back to English, so a new string never shows up blank.
/// </summary>
public static class Loc
{
    /// <summary>Languages offered in the settings: code and native name. To add one: a <c>Locales/xx.json</c> file and a line here.</summary>
    public static readonly (string Code, string Name)[] Languages =
    {
        ("en", "English"), ("fr", "Français"), ("es", "Español"), ("pt-BR", "Português (Brasil)"), ("de", "Deutsch"),
        ("it", "Italiano"), ("ru", "Русский"), ("pl", "Polski"), ("tr", "Türkçe"), ("ko", "한국어"),
        ("zh-Hans", "简体中文"), ("zh-Hant", "繁體中文"),
    };

    private static Dictionary<string, string>? _table;
    public static string Current { get; private set; } = "en";

    /// <summary>Resolves "auto" (the Windows display language) and loads the translation table. Call once at startup.</summary>
    public static void Init(string setting)
    {
        Current = Resolve(setting, CultureInfo.CurrentUICulture.Name);
        _table = Current == "en" ? null : Load(Current);
    }

    /// <summary>The language to use for a setting ("auto" = follow <paramref name="systemCulture"/>, e.g. "fr-FR", "zh-TW", "pt-PT").</summary>
    public static string Resolve(string setting, string systemCulture)
    {
        string wanted = string.IsNullOrEmpty(setting) || setting == "auto" ? FromCulture(systemCulture) : setting;
        foreach (var l in Languages) if (string.Equals(l.Code, wanted, StringComparison.OrdinalIgnoreCase)) return l.Code;
        return "en";
    }

    private static string FromCulture(string culture)
    {
        if (culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            return culture.Contains("Hant", StringComparison.OrdinalIgnoreCase) || culture.EndsWith("TW", StringComparison.OrdinalIgnoreCase)
                || culture.EndsWith("HK", StringComparison.OrdinalIgnoreCase) || culture.EndsWith("MO", StringComparison.OrdinalIgnoreCase) ? "zh-Hant" : "zh-Hans";
        string two = culture.Split('-')[0];
        return two.Equals("pt", StringComparison.OrdinalIgnoreCase) ? "pt-BR" : two;
    }

    public static Dictionary<string, string>? Load(string code)
    {
        try
        {
            using var s = typeof(Loc).Assembly.GetManifestResourceStream($"Wander.Locales.{code}.json");
            if (s == null) return null;
            return JsonSerializer.Deserialize(s, LocJson.Default.DictionaryStringString);
        }
        catch { return null; }
    }

    /// <summary>Marks a text that is translated later (when it is displayed), so the translation check still sees it.</summary>
    public static string TrLater(string english) => english;

    public static string Tr(string english)
        => _table != null && _table.TryGetValue(english, out var t) ? t : english;

    public static string Tr(string english, params object?[] args)
    {
        try { return string.Format(CultureInfo.CurrentCulture, Tr(english), args); }
        catch (FormatException) { return string.Format(CultureInfo.CurrentCulture, english, args); }
    }

    /// <summary>"1 item" / "5 items": two separate entries so each language can phrase them freely.</summary>
    public static string Plural(int n, string one, string other) => Tr(n == 1 ? one : other, n);
}
