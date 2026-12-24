// Le menu de nos propres commandes (tri, accès rapide, clic droit) : modal, rend l'identifiant choisi (0 = fermé sans choix).
// Rendu : GlassMenu. Le menu de Windows et ses extensions restent dans ShellMenu.
using System;
using System.Collections.Generic;

namespace WinlestiaFiles;

internal static class NativeMenu
{
    // Une entrée null est un séparateur ; « \t » précède le raccourci, « & » la lettre d'accès, Icon est un glyphe Segoe Fluent.
    internal sealed record Item(uint Id, string Text, bool Checked = false, bool Disabled = false,
        IReadOnlyList<Item?>? Sub = null, string? Icon = null);

#if WINLESTIA_SELFTEST
    // Au banc : reçoit le menu et rend le choix, rien ne s'affiche.
    internal static Func<IReadOnlyList<Item?>, uint>? Probe;
#endif

    // `icons` : glyphe par identifiant, pour une famille de commandes.
    internal static uint Show(IntPtr hwnd, IReadOnlyList<Item?> items, IReadOnlyDictionary<uint, string>? icons = null)
    {
#if WINLESTIA_SELFTEST
        if (Probe != null)
            return Probe(items);
#endif
        return GlassMenu.Show(hwnd, items, icons);
    }
}
