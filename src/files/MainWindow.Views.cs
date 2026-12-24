// Vues (Liste / Détails / Icônes moyennes / Grandes icônes), colonnes de détails redimensionnables, boutons de vue visibles.
// La vue est enregistrée sous "view" dans settings.json. Détails = lignes de ListBox ; les trois autres partagent TilePanel avec une
// taille de cellule différente.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    internal ViewMode CurrentView => view;

    // Ancien point d'entrée à deux états (le test de défilement des grandes icônes).
    internal void SetView(bool grid) => SetView(grid ? ViewMode.Large : ViewMode.Details);

    internal void SetView(ViewMode mode, bool save = true) => ActivePane.SetView(mode, save);

    // ---- affichage par dossier (folders.json) : vue, taille, tri et groupe choisis dans un dossier ne valent que pour lui ----

    static FolderPrefs? prefs;
    internal static FolderPrefs Prefs => prefs ??= new FolderPrefs(System.IO.Path.Combine(FilesSettings.Dir, "folders.json"));

    // Ce que montre un dossier sans choix propre : settings.json.
    internal static FolderView CommonView() => new(ViewZoom.Keys[(int)ViewZoom.Parse(FilesSettings.InitialView())],
        FilesSettings.InitialSort(),
        FilesSettings.InitialGroup(), FilesSettings.Data.IconSize);

    static FolderView ViewOf(FolderTab tab) => new(ViewZoom.Keys[(int)tab.Look.View], tab.Sort, tab.Group,
        tab.Look.Icon == ViewZoom.Standard(tab.Look.View) ? 0 : tab.Look.Icon);

    internal static void RememberView(FolderTab tab)
    {
        if (tab.Location.Length == 0 || Places.IsPage(tab.Location))
            return;
        var now = ViewOf(tab);
        if (now == CommonView())
            Prefs.Reset(tab.Location);
        else
            Prefs.Set(tab.Location, now);
    }

    // « Appliquer à tous les dossiers » : l'affichage de celui-ci devient le réglage commun, les choix par dossier sont oubliés.
    internal void ApplyViewToAll()
    {
        var now = ViewOf(Active);
        FilesSettings.Update(d =>
        {
            (d.View, d.IconSize, d.GroupBy) = (now.View, now.IconSize, FilesSettings.GroupText(now.Group));
            d.Sort = now.Sort == SortSpec.Default ? null : FilesSettings.SortText(now.Sort);
        });
        Prefs.ResetAll();
        ReapplyViews();
        Toast(Words.Of("All folders now use this view.", "Tous les dossiers utilisent maintenant cet affichage.",
            "Todas las carpetas usan ahora esta vista.", "Теперь все папки используют этот вид."));
    }

    internal void ResetFolderView()
    {
        Prefs.Reset(Active.Location);
        ReapplyViews();
    }

    static void ReapplyViews()
    {
        foreach (var window in Windows())
        {
            foreach (var tab in window.AllTabs.ToList())
                tab.UsePrefs(tab.Location);
            foreach (var pane in window.panes)
                pane.ApplyLook();
        }
    }

    // Les huit vues, dans l'ordre de l'Explorateur ; identifiant = at + ViewMode.
    IEnumerable<NativeMenu.Item?> ViewEntries(uint at)
    {
        NativeMenu.Item Of(ViewMode mode, int digit) => new(at + (uint)mode, ViewName(mode) + "\t" + L.Sc("Ctrl+Shift+" + digit),
            view == mode);
        return new NativeMenu.Item?[]
        {
            Of(ViewMode.Huge, 1), Of(ViewMode.Large, 2), Of(ViewMode.Medium, 3), Of(ViewMode.Small, 4), Of(ViewMode.List, 5),
            Of(ViewMode.Details, 6), Of(ViewMode.Tiles, 7), Of(ViewMode.Content, 8)
        };
    }

    internal static string ViewName(ViewMode mode) => mode switch
    {
        ViewMode.List => L.T("view.list"),
        ViewMode.Details => L.T("view.details"),
        ViewMode.Medium => L.T("view.medium"),
        ViewMode.Large => L.T("view.large"),
        ViewMode.Huge => Words.Of("Extra large icons", "Très grandes icônes", "Iconos muy grandes", "Огромные значки"),
        ViewMode.Small => Words.Of("Small icons", "Petites icônes", "Iconos pequeños", "Мелкие значки"),
        ViewMode.Tiles => Words.Of("Tiles", "Mosaïques", "Mosaicos", "Плитка"),
        _ => Words.Of("Content", "Contenu", "Contenido", "Содержимое")
    };

    static readonly ViewMode[] viewDigits = { ViewMode.Huge, ViewMode.Large, ViewMode.Medium, ViewMode.Small, ViewMode.List,
        ViewMode.Details,
        ViewMode.Tiles, ViewMode.Content };

    // Densité des vues Détails et Liste : « confortable » par défaut, « compacte » au choix (menu Affichage).
    internal void SetDensity(bool compact, bool save = true)
    {
        Metrics.Compact = compact;
        Resources["RowH"] = Metrics.RowHeight;
        Resources["ListH"] = Metrics.ListRowHeight;
        foreach (var pane in panes)
            if (pane.View == ViewMode.List)
                pane.ApplyPanel();
        if (!save)
            return;
        FilesSettings.SaveDensity(compact ? "compact" : null);
        foreach (var other in Others())
            other.SetDensity(compact, false);
    }

}
