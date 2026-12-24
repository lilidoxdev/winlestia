// Textes de l'interface, et libellés que le moteur reçoit.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace WinlestiaSetup;

sealed partial class SystemEnv
{
    // En silencieux, rien n'a encore chargé les textes : sans cela les raccourcis portent le nom des clés.
    static partial void Localize(SystemEnv env) => env.Label = key =>
    {
        if (Loc.T(key) == key) Loc.Init(null);
        return Loc.T(key);
    };
}

static class Loc
{
    static Dictionary<string, string> en = new(), cur = new();
    public static string Lang = "en";
    public static readonly string[] Supported = { "en", "fr", "es", "ru" };

    static Dictionary<string, string> Load(string lang)
    {
        string? json = null;
        var ext = Path.Combine(AppContext.BaseDirectory, "Strings", lang + ".json");
        if (File.Exists(ext)) json = File.ReadAllText(ext);
        else
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Strings/" + lang + ".json");
            if (s != null) json = new StreamReader(s).ReadToEnd();
        }
        if (json == null) return new();
        return JsonSerializer.Deserialize<Dictionary<string,
            string>>(json, new JsonSerializerOptions { AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip })
            ?? new();
    }

    public static void Init(string? forced)
    {
        en = Load("en");
        Set((forced ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName).ToLowerInvariant());
    }

    public static void Set(string lang)
    {
        if (!Supported.Contains(lang)) lang = "en";
        Lang = lang;
        cur = lang == "en" ? en : Load(lang);
    }

    public static string T(string key) => cur.TryGetValue(key, out var v) ? v : en.TryGetValue(key, out var e) ? e : key;
    public static string F(string key, params object[] a) => string.Format(T(key), a);
    public static IEnumerable<string> AllValues(string key) =>
        Supported.Select(l => Load(l)).Select(d => d.TryGetValue(key, out var v) ? v : null).Where(v => v != null).Cast<string>()
            .Distinct();
}
