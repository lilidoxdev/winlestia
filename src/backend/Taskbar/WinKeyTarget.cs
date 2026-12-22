// language: C# 12, file: WinKeyTarget.cs, target: Windows 11 / .NET 8, cible de la touche Windows seule (préférence WinKeyTarget)
using System;

namespace PanneauxGlass;

internal static class WinKeyTarget
{
    internal const string Default = "dashboard", None = "none", Dock = "dock";
    static readonly string[] Known = { "dashboard", "dock", "palette", "clipboard", "settings", "tools", "audio", "mixer", "capture", "none" };
    internal static string Normalize(string? value)
    {
        string v = (value ?? "").Trim().ToLowerInvariant();
        return Array.IndexOf(Known, v) >= 0 ? v : Default;
    }
    // Commande envoyée au shell Qt ; null = la touche n'est pas prise en charge. Plein écran : toujours l'ancien chemin (le dock).
    internal static string? Route(string? target, bool fullscreen)
    {
        if (fullscreen)
            return "dock";
        return Normalize(target) switch
        {
            "none" => null,
            "dashboard" => "toggle",
            var other => other
        };
    }
    // La touche Windows reste au système seulement si la cible est none et qu'aucun plein écran n'est actif.
    internal static bool PassThrough(string? target, bool fullscreen) => !fullscreen && Normalize(target) == None;
}
