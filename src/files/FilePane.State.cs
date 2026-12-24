// Ce que le volet montre selon l'état de son dossier : liste, « Ce PC », état vide, tri et ligne d'état.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

internal sealed partial class FilePane
{
    // Partie propre au volet de la mise à jour d'un onglet ; la coque (titre, fil d'Ariane, recherche) suit RefreshShell.
    internal void Refresh()
    {
        if (Tab is not { } tab)
            return;
        NoteFolder(tab.Location);
        ApplyLook();
        PaintSort();
        WatchFolder(tab.Location);
        SyncLocationColumn(tab);
        bool noResult = tab.FilterEmpty;
        bool pc = Places.IsPage(tab.Location);
        // Une page se remplit à l'état Prêt ; repasser par Chargement (Actualiser) la reconstruit.
        if (pc && tab.State == LoadState.Loading)
        {
            ShownKey = "";
            return;
        }
        if (!pc)
            StopPage();
        string key =
            pc ? "page|" + tab.Location : noResult ? "nores|" + tab.Filter : tab.State is LoadState.Loading or LoadState.Ready ? "list"
            : tab.State + "|"
                + tab.Location;
        if (key != ShownKey)
        {
            ShownKey = key;
            Host.Child = ThisPc.Is(tab.Location) ? ThisPcPageView() : pc ? PlacePage(tab.Location) : noResult ? shell.NoResult(tab)
                : tab.State is LoadState.Loading or LoadState.Ready ? ListHost
                : EmptyFor(tab);
        }
        if (Renaming != null && Current.Find(Renaming.FullPath) == null)
            CancelRename();
        UpdateStatus();
    }

    FrameworkElement EmptyFor(FolderTab tab)
    {
        string where = tab.Location;
        Action explorer = () => PathRouter.LaunchExplorer(where);
        return tab.State switch
        {
            LoadState.Denied => UI.EmptyState("",
                                              "",
                                              L.T("empty.denied"),
                                              L.T("empty.denied.body"),
                                              L.T("cx.openexplorer"),
                                              explorer),
            LoadState.NotFound => UI.EmptyState("",
                                                "",
                                                L.T("empty.notfound"),
                                                L.T("empty.notfound.body"),
                                                L.T("empty.goup"),
                                                () => tab.Up()),
            LoadState.Failed => UI.EmptyState("", "", L.T("empty.failed"), tab.Error, L.T("cx.openexplorer"), explorer),
            _ => UI.EmptyState("", "", L.T("empty.empty"), L.T("empty.empty.body"))
        };
    }

    internal void UpdateStatus()
    {
        if (Tab == null)
            return;
        SelActions.Visibility = Visibility.Collapsed;
        if (ThisPc.Is(Current.Location))
        {
            Status.Text = L.N("status.drives.one", "status.drives.many", ThisPcCards.Count);
            StatusChanged();
            return;
        }
        if (Places.IsPage(Current.Location))
        {
            Status.Text = Places.IsHome(Current.Location) || Places.IsLibraries(Current.Location) ? ""
                : L.N("status.items.one", "status.items.many", PageItems.Count);
            StatusChanged();
            return;
        }
        int n = Current.Items.Count, m = List.SelectedItems.Count;
        string count = Current.Filter.Length > 0 ? L.N("status.filtered.one", "status.filtered.many", Current.Total, n, Current.Total)
            : L.N("status.items.one", "status.items.many", n);
        Status.Text = count
            + (m > 0 ? " · " + L.N("status.selected.one", "status.selected.many", m) + SelectionSummary(m) : "")
            + (Current.Searching ? " · " + L.T("status.searching") : Current.SearchNote.Length > 0 ? " · " + Current.SearchNote : "");
        SelActions.Visibility = m > 0 && !shell.DualVisible ? Visibility.Visible : Visibility.Collapsed;
        StatusChanged();
    }

    void StatusChanged()
    {
        if (shell.IsActivePane(this))
        {
            shell.UpdateCommands();
            shell.FollowPreview();
        }
    }

    // « N sélectionnés · taille totale » (fichiers seulement : la taille d'un dossier exigerait un parcours récursif, jamais fait
    // ici).
    string SelectionSummary(int m)
    {
        long total = 0;
        int dirs = 0;
        foreach (FileItem item in List.SelectedItems)
        {
            if (item.IsDir)
                dirs++;
            else
                total += item.Size;
        }
        if (dirs == m)
            return "";
        return " — " + MainWindow.FormatBytes(total) + (dirs > 0 ? " " + L.T("cmd.excl.folders") : "");
    }
}
