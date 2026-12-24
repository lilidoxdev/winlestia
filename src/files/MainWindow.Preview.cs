// Volet d'aperçu / détails à droite du contenu : suit la sélection du volet actif, largeur mémorisée, masqué quand la place manque.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    PreviewPane? preview;
    GridSplitter previewGrip = null!;
    Cmd cmdPreview = null!;
    double bodyWidth;
    string previewStamp = "";

    static bool PreviewWanted => FilesSettings.Data.Preview is "preview" or "details";
    internal bool PreviewShown => previewHost.Visibility == Visibility.Visible;

    // Alt+P (aperçu) et Alt+Maj+P (détails) : le même raccourci referme, l'autre change de contenu.
    internal void TogglePreview(PreviewMode mode)
    {
        string name = mode == PreviewMode.Details ? "details" : "preview";
        FilesSettings.Update(d => d.Preview = d.Preview == name ? null : name);
        FitPreview();
    }

    // Seul endroit qui montre, dimensionne ou masque le volet. Le contenu garde toujours sa largeur minimale.
    void FitPreview()
    {
        if (panesHost == null)
            return;
        double side = sidebarColumn.Width.Value + Metrics.Gap;
        double room = bodyWidth - side - (dual ? 2 * Metrics.PaneMin + Metrics.Gap : Metrics.PreviewMainMin) - Metrics.Gap;
        bool show = PreviewWanted && room >= PreviewPane.MinimumWidth;
        if (show)
        {
            if (preview == null)
                BuildPreview();
            preview!.Mode = FilesSettings.Data.Preview == "details" ? PreviewMode.Details : PreviewMode.Preview;
            previewHost.Width = Metrics.Gap + Math.Clamp(FilesSettings.Data.PreviewWidth ?? PreviewPane.PreferredWidth,
                PreviewPane.MinimumWidth, Math.Min(room, Metrics.PreviewMax));
        }
        previewHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
            FollowPreview();
        else
        {
            previewStamp = "";
            preview?.Clear();
        }
        cmdPreview?.SetOn(PreviewWanted);
    }

    internal static bool IsDiskFolder(string path) => !Places.IsPage(path) && System.IO.Path.IsPathFullyQualified(path);

    void BuildPreview()
    {
        preview = new PreviewPane();
        preview.ModeChanged += (_, _) =>
        {
            if (PreviewWanted)
                FilesSettings.Update(d => d.Preview = preview.Mode == PreviewMode.Details ? "details" : "preview");
            previewStamp = "";
            FollowPreview();
        };
        previewGrip = Splitter(L.T("pane.splitter"));
        previewGrip.Visibility = Visibility.Visible;
        previewGrip.ResizeBehavior = GridResizeBehavior.CurrentAndNext;
        previewGrip.PreviewMouseLeftButtonDown += PreviewGripDown;
        previewGrip.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right))
                return;
            SizePreview(previewHost.Width - Metrics.Gap + (e.Key == Key.Left ? previewGrip.KeyboardIncrement
                : -previewGrip.KeyboardIncrement));
            e.Handled = true;
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Metrics.Gap) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(preview, 1);
        grid.Children.Add(previewGrip);
        grid.Children.Add(preview);
        previewHost.Child = grid;
        PaintPanes();     // le volet d'aperçu prend les surfaces du verre
        AutomationProperties.SetName(previewGrip,
            Words.Of("Preview pane width", "Largeur du volet d’aperçu", "Ancho del panel de vista previa",
            "Ширина области просмотра"));
        FileOps.Starting += ReleasePreview;
        Closed += (_, _) => FileOps.Starting -= ReleasePreview;
    }

    // La colonne est automatique : la poignée règle la largeur de l'hôte, enregistrée au relâchement.
    void PreviewGripDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ClickCount == 2)
        {
            FilesSettings.Update(d => d.PreviewWidth = null);
            FitPreview();
            return;
        }
        double from = e.GetPosition(this).X, width = previewHost.Width - Metrics.Gap;
        previewGrip.CaptureMouse();
        void Move(object s, MouseEventArgs a) => SizePreview(width + from - a.GetPosition(this).X, false);
        void Lost(object s, MouseEventArgs a)
        {
            previewGrip.MouseMove -= Move;
            previewGrip.LostMouseCapture -= Lost;
            FilesSettings.Save();
        }
        void Up(object s, MouseButtonEventArgs a)
        {
            previewGrip.PreviewMouseLeftButtonUp -= Up;
            previewGrip.ReleaseMouseCapture();
        }
        previewGrip.MouseMove += Move;
        previewGrip.LostMouseCapture += Lost;
        previewGrip.PreviewMouseLeftButtonUp += Up;
    }

    internal void SizePreview(double width, bool save = true)
    {
        FilesSettings.Data.PreviewWidth = Math.Clamp(Math.Round(width), PreviewPane.MinimumWidth, Metrics.PreviewMax);
        if (save)
            FilesSettings.Save();
        FitPreview();
    }

    // Appelé à chaque changement de sélection, de dossier ou de contenu : ne relit que si l'élément montré a changé.
    internal void FollowPreview()
    {
        if (preview == null || !PreviewShown || activeView == null)
            return;
        IReadOnlyList<FileItem> sel = Active.Virtual == VirtualKind.None ? Selection() : Array.Empty<FileItem>();
        var paths = sel.Select(i => i.FullPath).ToList();
        // Sans sélection, les détails sont ceux du dossier ouvert, comme dans l'Explorateur.
        if (paths.Count == 0 && preview.Mode == PreviewMode.Details && Active.Virtual == VirtualKind.None && IsDiskFolder(Active.Location))
            paths.Add(Active.Location);
        string stamp = string.Join("|", paths) + (sel.Count == 1 ? $"|{sel[0].Modified.Ticks}|{sel[0].Size}" : "");
        if (stamp == previewStamp)
            return;
        bool same = paths.Count == 1 && previewStamp.StartsWith(paths[0] + "|", StringComparison.Ordinal);
        previewStamp = stamp;
        if (paths.Count == 0)
            preview.Clear();
        else if (same)
            preview.Refresh();
        else
            preview.Show(paths);
    }

    // Avant toute copie, tout déplacement, renommage ou suppression : le lecteur rend le fichier.
    void ReleasePreview()
    {
        if (Dispatcher.CheckAccess())
            preview?.StopPlayback();
        else
            Dispatcher.Invoke(() => preview?.StopPlayback());
    }
}
