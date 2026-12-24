// Logique pure des actions d'un volet (sans WPF, testée) : sélection inversée, extensions, lancement d'un terminal.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace WinlestiaFiles;

internal static class PaneActions
{
    internal static List<T> Invert<T>(IEnumerable<T> all, IEnumerable<T> selected)
    {
        var on = new HashSet<T>(selected);
        return all.Where(i => !on.Contains(i)).ToList();
    }

    // Les dossiers gardent leur nom entier, ainsi que les fichiers qui ne sont qu'une extension (« .gitignore »).
    internal static string DisplayName(string name, bool isDir, bool hideExtension)
    {
        int dot = name.LastIndexOf('.');
        return hideExtension && !isDir && dot > 0 ? name[..dot] : name;
    }

    internal static bool ExtensionChanged(string before, string after, bool isDir) =>
        !isDir && !string.Equals(Path.GetExtension(before), Path.GetExtension(after), StringComparison.OrdinalIgnoreCase);

    // Le dossier ne figure jamais sur la ligne de commande (wt découpe ses arguments sur « ; ») : il est donné comme dossier de
    // travail. Exécutables en chemin absolu pour qu'un fichier homonyme du dossier ne soit jamais lancé.
    internal static ProcessStartInfo Terminal(string folder, string localAppData, string system, Func<string, bool> exists)
    {
        string wt = Path.Combine(localAppData, "Microsoft", "WindowsApps", "wt.exe");
        bool useWt = exists(wt);
        var start = new ProcessStartInfo(useWt ? wt : Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            WorkingDirectory = folder,
            UseShellExecute = false
        };
        if (useWt)
        {
            start.ArgumentList.Add("-d");
            start.ArgumentList.Add(".");
        }
        else
            start.ArgumentList.Add("-NoExit");
        return start;
    }
}
