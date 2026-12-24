// language: C# 12, file: WinKeyTarget.cs, target: Windows 11 / .NET 8, cible de la touche Windows seule (préférence WinKeyTarget)
using System;

namespace PanneauxGlass;

internal static class WinKeyTarget
{
    internal const string Default = "palette", None = "none", Dock = "dock";
    static readonly string[] Known = { "dashboard", "dock", "palette", "clipboard", "settings", "tools", "audio", "mixer", "capture",
        "none" };
    internal static string Normalize(string? value)
    {
        string v = (value ?? "").Trim().ToLowerInvariant();
        return Array.IndexOf(Known, v) >= 0 ? v : Default;
    }
    // Commande envoyée au shell Qt ; null = la touche n'est pas prise en charge. Plein écran : none la laisse à Windows, dock garde
    // le dock, toute autre cible ouvre la palette (seul panneau où le clavier sert d'emblée).
    internal static string? Route(string? target, bool fullscreen)
    {
        string normalized = Normalize(target);
        if (fullscreen)
            return normalized == None ? null : normalized == Dock ? Dock : "palette";
        return normalized switch
        {
            "none" => null,
            "dashboard" => "toggle",
            var other => other
        };
    }
    // La touche Windows reste au système si la cible est none (plein écran compris) ou si l'interface ne répond pas.
    internal static bool PassThrough(string? target, bool responsive = true) => !responsive || Normalize(target) == None;
}
