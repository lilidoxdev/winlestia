// language: C# 12, file: RescueLanguage.cs, target: Windows 11 / .NET 8, langue transmise à SECOURS_BUREAU.exe (--lang=xx)
using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
namespace PanneauxGlass;

static class RescueLanguage
{
    static readonly string[] Supported = { "fr", "en", "es", "ru" };

    // Même règle que frontend/localization.py : <DataDir>\Caelestia\language.json, "auto" ou absent -> langue Windows, sinon anglais.
    internal static string Effective()
    {
        string pref = "auto";
        try
        {
            string path = Path.Combine(Store.DataDir, "Caelestia", "language.json");
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("language", out var v)
                    && v.ValueKind == JsonValueKind.String)
                    pref = (v.GetString() ?? "auto").Trim().ToLowerInvariant();
            }
        }
        catch { pref = "auto"; }
        if (Array.IndexOf(Supported, pref) >= 0)
            return pref;
        try
        {
            string sys = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
            return Array.IndexOf(Supported, sys) >= 0 ? sys : "en";
        }
        catch { return "en"; }
    }

    internal static string Argument() => "--lang=" + Effective();
}
