// Contexte d'une opération de fichiers, pris à son DÉBUT : le volet, l'onglet, le dossier et la sélection visés. Après un await,
// une boîte de dialogue ou un menu, l'opération ne relit que ces valeurs, jamais le volet actif (logique pure, testée).
using System.Collections.Generic;
using System.Linq;

namespace WinlestiaFiles;

internal class OpTarget<TPane, TTab, TItem> where TPane : class where TTab : class
{
    internal OpTarget(TPane pane, TTab tab, string folder, IEnumerable<TItem> selection)
    {
        Pane = pane;
        Tab = tab;
        Folder = folder;
        Selection = selection.ToArray();   // copie : la sélection de la liste peut changer ensuite
    }

    internal TPane Pane
    {
        get;
    }
    internal TTab Tab
    {
        get;
    }
    internal string Folder
    {
        get;
    }
    internal IReadOnlyList<TItem> Selection
    {
        get;
    }

    // Vrai tant que le même volet est actif et montre le même onglet : condition pour toucher à l'interface (renommage, focus).
    internal bool Still(TPane active, TTab? shown) => ReferenceEquals(Pane, active) && ReferenceEquals(Tab, shown);
}
